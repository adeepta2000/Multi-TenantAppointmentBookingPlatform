using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Slotly.Application.Bookings;
using Slotly.Domain.Bookings;
using Slotly.Domain.Identity;
using Slotly.Domain.Scheduling;
using Slotly.Infrastructure.Tenancy;
using Slotly.IntegrationTests.Support;

namespace Slotly.IntegrationTests.Bookings;

/// <summary>What happens to a booking after it is made: FR-6, FR-5.7, BR-09, and who may see it (FR-9.6, FR-7.4).</summary>
[Collection(SqlServerCollection.Name)]
public sealed class BookingLifecycleTests(SqlServerDatabaseFixture db, SlotlyApiFixture fixture) : IClassFixture<SlotlyApiFixture>
{
    private readonly SlotlyApiFactory _api = fixture.Api;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DateTime At(int hour, int day = 0) => BookingApi.At(hour, 0, day);

    [Fact]
    public async Task A_visit_runs_from_confirmed_to_completed_and_every_step_is_recorded()
    {
        var shop = await AvailabilityShop.OpenAsync(db);
        var owner = await _api.SignInAsync(shop);
        var booking = await owner.PostAsync<BookingView>("/api/bookings", shop.AtTheDesk(BookingSource.Phone, At(10)) with { StaffNote = "Allergic to henna" });
        var path = $"/api/bookings/{booking.Id}";

        Assert.Equal((409, "booking.transition"), await owner.RefusedAsync(HttpMethod.Post, $"{path}/complete", new { }));
        Assert.Equal((400, "booking.not_started"), await owner.RefusedAsync(HttpMethod.Post, $"{path}/no-show", new { }));
        await owner.PostAsync<BookingView>($"{path}/check-in", new { });
        await owner.PostAsync<BookingView>($"{path}/start", new { });
        var done = await owner.PostAsync<BookingView>($"{path}/complete", new { reason = "All good" });

        Assert.Equal([BookingStatus.Confirmed, BookingStatus.CheckedIn, BookingStatus.InProgress, BookingStatus.Completed], done.History.Select(h => h.To));
        Assert.All(done.History, h => Assert.NotNull(h.ChangedById));
        Assert.Equal(("All good", "Allergic to henna"), (done.History[^1].Reason, done.StaffNote));
        Assert.Equal((409, "booking.transition"), await owner.RefusedAsync(HttpMethod.Post, $"{path}/cancel", new { }));
        await using var context = db.CreateContext(shop.TenantId);
        var customer = await context.Customers.SingleAsync(Ct);
        Assert.Equal((1, 1, At(10)), (customer.TotalBookings, customer.CompletedBookings, customer.LastVisitAtUtc!.Value));
    }

    [Fact]
    public async Task A_deposit_holds_the_time_as_pending_until_it_is_received()
    {
        var shop = await AvailabilityShop.OpenAsync(db);
        await _api.ChangeServiceAsync(shop, s => s with { DepositType = DepositType.Percentage, DepositValue = 20 });
        var owner = await _api.SignInAsync(shop);

        var made = await _api.BookAsync(shop, shop.Request(At(10)));
        Assert.Equal((BookingStatus.Pending, 100m, 0m, null), (made.Booking.Status, made.Booking.Deposit.Amount, made.Booking.Deposit.Paid, made.PaymentUrl));
        Assert.Equal("booking.slot_taken", await _api.TryBookAsync(shop, shop.Request(At(10), BookingApi.Phone(2))).CodeAsync()); // Pending occupies time

        var id = Assert.Single(await db.BookingsAsync(shop)).PublicId;
        var paid = await owner.PostAsync<BookingView>($"/api/bookings/{id}/deposit-received", new { });
        Assert.Equal((BookingStatus.Confirmed, 100m), (paid.Status, paid.Deposit.Paid));

        // Ten days ahead is inside the free window: all of it goes back (BR-09).
        using var cancelled = await _api.ManageAsync(shop, made.ManageToken, HttpMethod.Post, "/cancel", new { reason = "Ill" });
        var outcome = await cancelled.ReadAsync<CancellationOutcome>();
        Assert.Equal((true, 0m, 100m, BookingStatus.Cancelled), (outcome.WasFree, outcome.Fee, outcome.RefundDue, outcome.Booking.Status));

        // Staff may do without a deposit, and somebody standing at the desk is not asked for one.
        var waived = await owner.PostAsync<BookingView>("/api/bookings", shop.AtTheDesk(BookingSource.Phone, At(12)) with { WaiveDeposit = true });
        var walkIn = await owner.PostAsync<BookingView>("/api/bookings", shop.AtTheDesk(BookingSource.WalkIn, null, shop.Staff[0]));
        Assert.Equal((BookingStatus.Confirmed, BookingStatus.Confirmed), (waived.Status, walkIn.Status));
    }

    [Fact]
    public async Task Forfeiture_follows_the_policy_that_was_shown_when_booking()
    {
        var shop = await AvailabilityShop.OpenAsync(db);
        await _api.ChangeServiceAsync(shop, s => s with { DepositType = DepositType.Fixed, DepositValue = 200 });
        async Task PolicyAsync(int hours, decimal percent) => await _api.ChangeAsync(shop.TenantId, async context =>
        {
            var policy = await context.BookingPolicies.SingleAsync(Ct);
            policy.Update(policy.Rules with { FreeCancellationHours = hours, LateCancellationFeeType = FeeType.Percentage, LateCancellationFeeValue = percent });
        });
        await PolicyAsync(hours: 720, percent: 10); // ten days ahead is late
        var made = await _api.BookAsync(shop, shop.Request(At(10)));
        var owner = await _api.SignInAsync(shop);
        await owner.PostAsync<BookingView>($"/api/bookings/{Assert.Single(await db.BookingsAsync(shop)).PublicId}/deposit-received", new { });
        await PolicyAsync(hours: 0, percent: 100);

        using var cancelled = await _api.ManageAsync(shop, made.ManageToken, HttpMethod.Post, "/cancel", new { });

        var outcome = await cancelled.ReadAsync<CancellationOutcome>();
        Assert.Equal((false, 50m, 150m), (outcome.WasFree, outcome.Fee, outcome.RefundDue)); // 10% of 500
    }

    [Fact]
    public async Task The_manage_link_opens_one_booking_and_only_its_hash_is_stored()
    {
        var shop = await AvailabilityShop.OpenAsync(db);
        var (one, two) = (await _api.BookAsync(shop, shop.Request(At(10))), await _api.BookAsync(shop, shop.Request(At(11), BookingApi.Phone(2))));

        using var opened = await _api.ManageAsync(shop, one.ManageToken, HttpMethod.Get);
        var body = await opened.Content.ReadAsStringAsync(Ct);
        Assert.Contains(one.Booking.Reference, body, StringComparison.Ordinal);
        Assert.DoesNotContain(two.Booking.Reference, body, StringComparison.Ordinal);

        Assert.Equal(ManageToken.Hash(one.ManageToken), (await db.BookingsAsync(shop))[0].ManageTokenHash);
        Assert.DoesNotContain(one.ManageToken, await db.SnapshotAsync(shop), StringComparison.Ordinal);
        foreach (var wrong in new[] { null, "nonsense", ManageToken.Create(), ManageToken.Hash(one.ManageToken) })
        {
            using var response = await _api.ManageAsync(shop, wrong, HttpMethod.Get);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }

    [Fact]
    public async Task A_customer_cannot_change_an_appointment_that_has_started_or_that_the_business_moves_itself()
    {
        var shop = await AvailabilityShop.OpenAsync(db);
        var made = await _api.BookAsync(shop, shop.Request(At(10)));
        await _api.ChangeAsync(shop.TenantId, async context =>
        {
            var policy = await context.BookingPolicies.SingleAsync(Ct);
            policy.Update(policy.Rules with { AllowOnlineReschedule = false });
        });
        Assert.Equal("booking.reschedule_offline", await _api.ManageAsync(shop, made.ManageToken, HttpMethod.Post, "/reschedule", new RescheduleBooking(At(12))).CodeAsync());

        await using (var context = db.CreateContext(shop.TenantId))
        {
            var start = DateTime.UtcNow.AddMinutes(-5);
            await context.Bookings.ExecuteUpdateAsync(s => s.SetProperty(b => b.StartUtc, start).SetProperty(b => b.EndUtc, start.AddMinutes(60)), Ct);
        }

        Assert.Equal("booking.started", await _api.ManageAsync(shop, made.ManageToken, HttpMethod.Post, "/reschedule", new RescheduleBooking(At(12))).CodeAsync());
        Assert.Equal("booking.started", await _api.ManageAsync(shop, made.ManageToken, HttpMethod.Post, "/cancel", new { }).CodeAsync());

        // The desk can: they did not come.
        var owner = await _api.SignInAsync(shop);
        Assert.Equal(BookingStatus.NoShow, (await owner.PostAsync<BookingView>($"/api/bookings/{(await db.BookingsAsync(shop))[0].PublicId}/no-show", new { })).Status);
        await using var after = db.CreateContext(shop.TenantId);
        Assert.Equal(1, (await after.Customers.SingleAsync(Ct)).NoShowCount);
    }

    [Fact]
    public async Task The_Staff_role_sees_its_own_bookings_without_the_staff_note_and_changes_none()
    {
        var shop = await AvailabilityShop.OpenAsync(db, staffCount: 2);
        var owner = await _api.SignInAsync(shop);
        async Task<BookingView> BookAsync(int staff) => await owner.PostAsync<BookingView>(
            "/api/bookings", shop.AtTheDesk(BookingSource.Phone, At(10), shop.Staff[staff], BookingApi.Phone(staff)) with { StaffNote = "Private" });
        var (own, colleagues) = (await BookAsync(0), await BookAsync(1));

        var stylist = await _api.SignInAsync(shop, SystemRoles.Staff, shop.StaffIds[0]);

        Assert.Null((await stylist.GetAsync<BookingView>($"/api/bookings/{own.Id}")).StaffNote);
        Assert.Equal(404, (await stylist.RefusedAsync(HttpMethod.Get, $"/api/bookings/{colleagues.Id}")).Status);
        Assert.Equal((403, "permission.missing"), await stylist.RefusedAsync(HttpMethod.Post, $"/api/bookings/{own.Id}/cancel", new { }));
        Assert.Equal((403, "permission.missing"), await stylist.RefusedAsync(HttpMethod.Post, "/api/bookings", shop.AtTheDesk(BookingSource.Phone, At(11))));
    }

    [Fact]
    public async Task Somebody_with_customers_coming_cannot_be_deactivated()
    {
        var shop = await AvailabilityShop.OpenAsync(db);
        var owner = await _api.SignInAsync(shop);
        var booking = await owner.PostAsync<BookingView>("/api/bookings", shop.AtTheDesk(BookingSource.Phone, At(10)));

        Assert.Equal((409, "staff.future_bookings"), await owner.RefusedAsync(HttpMethod.Post, $"/api/staff/{shop.Staff[0]}/deactivate", new { })); // BR-14
        Assert.Equal(booking.Reference, Assert.Single(await owner.GetAsync<List<AffectedBooking>>($"/api/staff/{shop.Staff[0]}/future-bookings")).Reference);

        await owner.PostAsync<CancellationOutcome>($"/api/bookings/{booking.Id}/cancel", new { reason = "Closed that day" });
        using var response = await owner.SendAsync(HttpMethod.Post, $"/api/staff/{shop.Staff[0]}/deactivate", new { });
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task The_export_has_the_bookings_and_customers_but_no_link_secrets()
    {
        var shop = await AvailabilityShop.OpenAsync(db);
        var made = await _api.BookAsync(shop, shop.Request(At(10)));

        var tables = await _api.AsAsync(shop.TenantId, services => services.GetRequiredService<TenantDataExporter>().BuildTablesAsync(Ct));

        Assert.Contains(made.Booking.Reference, Assert.Single(tables.Single(t => t.Name == "bookings").Rows));
        Assert.Contains(BookingApi.Phone(1), Assert.Single(tables.Single(t => t.Name == "customers").Rows));
        Assert.Single(tables.Single(t => t.Name == "booking_status_history").Rows);
        Assert.DoesNotContain(tables.SelectMany(t => t.Rows).SelectMany(r => r), v => v is string s && s.Contains(ManageToken.Hash(made.ManageToken), StringComparison.Ordinal));
    }
}
