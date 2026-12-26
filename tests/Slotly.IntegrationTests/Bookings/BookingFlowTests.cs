using System.Net;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Slotly.Application.Bookings;
using Slotly.Domain.Bookings;
using Slotly.Domain.Scheduling;
using Slotly.Infrastructure.Bookings;
using Slotly.IntegrationTests.Support;

namespace Slotly.IntegrationTests.Bookings;

/// <summary>Making and moving bookings over HTTP (FR-5, BR-02 to BR-04, BR-08, BR-10, BR-15, BR-16).</summary>
[Collection(SqlServerCollection.Name)]
public sealed class BookingFlowTests(SqlServerDatabaseFixture db, BookingConcurrencyTests.PatientApi fixture) : IClassFixture<BookingConcurrencyTests.PatientApi>
{
    private readonly SlotlyApiFactory _api = fixture.Api;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DateTime At(int hour, int minute = 0, int day = 0) => BookingApi.At(hour, minute, day);

    // ---- Overlap (BR-02) -------------------------------------------------------------------------

    [Fact]
    public async Task Back_to_back_bookings_without_a_buffer_both_succeed()
    {
        var shop = await AvailabilityShop.OpenAsync(db);

        await _api.BookAsync(shop, shop.Request(At(10)));
        await _api.BookAsync(shop, shop.Request(At(11), BookingApi.Phone(2)));

        var (first, second) = ((await db.BookingsAsync(shop))[0], (await db.BookingsAsync(shop))[1]);
        Assert.Equal(first.OccupiedEndUtc, second.OccupiedStartUtc); // they touch, to the tick
    }

    [Fact]
    public async Task With_a_15_minute_buffer_the_second_of_them_is_rejected()
    {
        var shop = await AvailabilityShop.OpenAsync(db);
        await _api.ChangeServiceAsync(shop, s => s with { BufferAfterMinutes = 15 });
        await _api.BookAsync(shop, shop.Request(At(10)));

        Assert.Equal("booking.slot_taken", await _api.TryBookAsync(shop, shop.Request(At(11), BookingApi.Phone(2))).CodeAsync());

        var booking = Assert.Single(await db.BookingsAsync(shop));
        Assert.Equal((At(10), At(11, 15)), (booking.OccupiedStartUtc, booking.OccupiedEndUtc)); // as the database computed them

        // To the minute, for staff, who are not tied to the slot grid.
        var owner = await _api.SignInAsync(shop);
        Assert.Equal((409, "booking.slot_taken"), await owner.RefusedAsync(HttpMethod.Post, "/api/bookings", shop.AtTheDesk(BookingSource.Phone, At(11, 14))));
        await owner.PostAsync<BookingView>("/api/bookings", shop.AtTheDesk(BookingSource.Phone, At(11, 15)));
    }

    [Fact]
    public async Task A_taken_room_blocks_a_booking_although_the_staff_member_is_free()
    {
        var shop = await AvailabilityShop.OpenAsync(db, staffCount: 2);
        var room = Assert.Single(await _api.AddResourcesAsync(shop, "Room"));
        var noRoomNeeded = await _api.AddServiceAsync(shop, "Consultation");
        await _api.BookAsync(shop, shop.Request(At(10), staff: shop.Staff[0]));

        Assert.Equal("booking.slot_taken", await _api.TryBookAsync(shop, shop.Request(At(10), BookingApi.Phone(2), shop.Staff[1])).CodeAsync());

        // The colleague really was free: the same person at the same time, for something without a room.
        await _api.BookAsync(shop, shop.Request(At(10), BookingApi.Phone(2), shop.Staff[1], noRoomNeeded));
        await _api.BookAsync(shop, shop.Request(At(11), BookingApi.Phone(3), shop.Staff[1]));
        Assert.Equal([[room], [], [room]], (await db.BookingsAsync(shop)).Select(b => b.Resources.Select(r => r.ResourceId).ToArray()));
    }

    [Fact]
    public async Task A_time_the_business_does_not_offer_is_not_called_taken_and_nearby_times_are_suggested()
    {
        var shop = await AvailabilityShop.OpenAsync(db);

        using var response = await _api.TryBookAsync(shop, shop.Request(At(20)));
        var refusal = await response.RefusalAsync();

        Assert.Equal((409, "booking.slot_not_offered"), (refusal.Status, refusal.Code));
        Assert.Equal([At(14), At(15), At(16)], refusal.Alternatives);
        Assert.Equal("booking.slot_not_offered", await _api.TryBookAsync(shop, shop.Request(At(10, 30))).CodeAsync()); // off the grid
        Assert.Equal("booking.slot_not_offered", await _api.TryBookAsync(shop, shop.Request(At(10, day: 70))).CodeAsync()); // past the horizon
        Assert.Equal("booking.start", await _api.TryBookAsync(shop, shop.Request(DateTime.SpecifyKind(At(10), DateTimeKind.Unspecified))).CodeAsync(400));
    }

    [Fact]
    public async Task A_group_class_takes_as_many_as_it_has_places()
    {
        var shop = await AvailabilityShop.OpenAsync(db);
        await _api.ChangeServiceAsync(shop, s => s with { Capacity = 2 });

        await _api.BookAsync(shop, shop.Request(At(10)));
        await _api.BookAsync(shop, shop.Request(At(10), BookingApi.Phone(2)));

        Assert.Equal("booking.slot_taken", await _api.TryBookAsync(shop, shop.Request(At(10), BookingApi.Phone(3))).CodeAsync());
    }

    [Fact]
    public async Task A_new_booking_disappears_from_the_offered_slots_at_once()
    {
        var shop = await AvailabilityShop.OpenAsync(db);
        Assert.Contains("10:00", await _api.StartsAsync(shop)); // cached now

        var booking = await _api.BookAsync(shop, shop.Request(At(10)));
        Assert.DoesNotContain("10:00", await _api.StartsAsync(shop));

        using var cancelled = await _api.ManageAsync(shop, booking.ManageToken, HttpMethod.Post, "/cancel", new { });
        Assert.Contains("10:00", await _api.StartsAsync(shop));
    }

    // ---- What is kept on a booking ---------------------------------------------------------------

    [Fact]
    public async Task Changing_the_service_afterwards_changes_nothing_about_a_booking()
    {
        var shop = await AvailabilityShop.OpenAsync(db);
        await _api.ChangeServiceAsync(shop, s => s with { BufferBeforeMinutes = 5, BufferAfterMinutes = 10 });
        await _api.BookAsync(shop, shop.Request(At(10)));
        var before = await db.SnapshotAsync(shop);

        await _api.ChangeServiceAsync(shop, s => s with { Name = "Deluxe cut", Price = 9000, DurationMinutes = 120, BufferBeforeMinutes = 0, BufferAfterMinutes = 60 });
        await _api.ChangeAsync(shop.TenantId, async context =>
        {
            var staff = await context.StaffMembers.SingleAsync(Ct);
            staff.Update(staff.Details with { DisplayName = "Somebody else" });
        });

        Assert.Equal(before, await db.SnapshotAsync(shop));
        var booking = Assert.Single(await db.BookingsAsync(shop));
        Assert.Equal(("Haircut", "Stylist 1", 500m, 60, 5, 10),
            (booking.ServiceNameSnapshot, booking.StaffNameSnapshot, booking.PriceSnapshot, booking.DurationMinutes, booking.BufferBeforeMinutes, booking.BufferAfterMinutes));

        // It keeps its length when it is moved, too (BR-15).
        var owner = await _api.SignInAsync(shop);
        var moved = await owner.PostAsync<BookingView>($"/api/bookings/{booking.PublicId}/reschedule", new RescheduleBooking(At(13)));
        Assert.Equal((At(14), 500m, "Haircut"), (moved.EndUtc, moved.Price, moved.ServiceName));
    }

    [Fact]
    public async Task One_mobile_number_is_one_customer_and_a_stranger_cannot_rename_them()
    {
        var shop = await AvailabilityShop.OpenAsync(db);
        await _api.BookAsync(shop, shop.Request(At(10), "01711-000001"));
        await _api.BookAsync(shop, shop.Request(At(11)) with { Customer = new CustomerDetails("Mallory", "X", "+880 1711 000001", "mallory@example.test") });

        await using var context = db.CreateContext(shop.TenantId);
        var customer = await context.Customers.SingleAsync(Ct);
        Assert.Equal(("+8801711000001", "Ayesha", null, 2), (customer.Phone, customer.FirstName, customer.Email, customer.TotalBookings));
    }

    [Fact]
    public async Task Intake_answers_are_checked_and_kept_with_their_question()
    {
        var shop = await AvailabilityShop.OpenAsync(db);
        string field = null!;
        await _api.ChangeAsync(shop.TenantId, context =>
        {
            var question = CustomField.Create(shop.ServiceId, "Date of birth", CustomFieldType.Date, null, isRequired: true, 0, DateTimeOffset.UtcNow);
            field = question.PublicId;
            context.Add(question);
            return Task.CompletedTask;
        });
        var request = shop.Request(At(10));

        Assert.Equal("custom_field.required", await _api.TryBookAsync(shop, request).CodeAsync(400));
        Assert.Equal("custom_field.answer", await _api.TryBookAsync(shop, request with { Answers = [new IntakeAnswer(field, "yesterday")] }).CodeAsync(400));
        Assert.Equal("booking.answers", await _api.TryBookAsync(shop, request with { Answers = [new IntakeAnswer("other", "x")] }).CodeAsync(400));
        await _api.BookAsync(shop, request with { Answers = [new IntakeAnswer(field, "1990-02-28")] });

        Assert.Contains("""label":"Date of birth","value":"1990-02-28""", Assert.Single(await db.BookingsAsync(shop)).CustomFieldValuesJson!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Where_a_booking_came_from_is_recorded()
    {
        var shop = await AvailabilityShop.OpenAsync(db);
        string key = null!;
        await _api.ChangeAsync(shop.TenantId, context =>
        {
            var (apiKey, plaintext) = Domain.Tenancy.ApiKey.Issue("Partner site", DateTimeOffset.UtcNow);
            key = plaintext;
            context.Add(apiKey);
            return Task.CompletedTask;
        });
        var owner = await _api.SignInAsync(shop);

        await _api.BookAsync(shop, shop.Request(At(9)));
        await _api.BookAsync(shop, shop.Request(At(10)) with { IsWidget = true });
        using (var response = await _api.SendAsync(HttpMethod.Post, SlotlyApiFactory.ApiHost, "/api/public/bookings", apiKey: key, json: shop.Request(At(11)), ct: Ct))
        {
            await response.ReadAsync<Slotly.Api.Bookings.PublicBookingResponse>(HttpStatusCode.Created);
        }

        await owner.PostAsync<BookingView>("/api/bookings", shop.AtTheDesk(BookingSource.Dashboard, At(12)));
        await owner.PostAsync<BookingView>("/api/bookings", shop.AtTheDesk(BookingSource.Phone, At(13)));
        await owner.PostAsync<BookingView>("/api/bookings", shop.AtTheDesk(BookingSource.WalkIn, null, shop.Staff[0]));
        Assert.Equal((400, "booking.source"), await owner.RefusedAsync(HttpMethod.Post, "/api/bookings", shop.AtTheDesk(BookingSource.Online, At(14))));

        // Recurring series come in phase 11; the way in for them is there.
        await _api.AsAsync(shop.TenantId, services => services.GetRequiredService<BookingService>().CreateAsync(
            new CreateBooking(BookingSource.Recurring, shop.Location, shop.Service, null, null, At(15), new CustomerDetails("Ayesha", Phone: BookingApi.Phone(1))), Ct));

        Assert.Equal(
            [BookingSource.Online, BookingSource.Widget, BookingSource.Api, BookingSource.Dashboard, BookingSource.Phone, BookingSource.WalkIn, BookingSource.Recurring],
            (await db.BookingsAsync(shop)).Select(b => b.Source));
    }

    // ---- Staff and walk-ins ----------------------------------------------------------------------

    [Fact]
    public async Task A_walk_in_starts_now_whatever_the_lead_time_but_not_on_top_of_somebody_else()
    {
        var shop = await AvailabilityShop.OpenAsync(db);
        await _api.ChangeAsync(shop.TenantId, async context =>
        {
            var policy = await context.BookingPolicies.SingleAsync(Ct);
            policy.Update(policy.Rules with { MinLeadTimeMinutes = 10_080 });
        });
        var owner = await _api.SignInAsync(shop);
        var before = DateTime.UtcNow.AddMinutes(-1);

        var walkIn = await owner.PostAsync<BookingView>("/api/bookings", shop.AtTheDesk(BookingSource.WalkIn, null, shop.Staff[0]));

        Assert.InRange(walkIn.StartUtc, before, DateTime.UtcNow);
        Assert.Equal((BookingStatus.Confirmed, BookingSource.WalkIn), (walkIn.Status, walkIn.Source));
        Assert.Equal((409, "booking.slot_taken"), await owner.RefusedAsync(HttpMethod.Post, "/api/bookings", shop.AtTheDesk(BookingSource.WalkIn, null, shop.Staff[0], BookingApi.Phone(2))));
        Assert.Equal((400, "booking.walk_in_today"), await owner.RefusedAsync(HttpMethod.Post, "/api/bookings", shop.AtTheDesk(BookingSource.WalkIn, At(10), shop.Staff[0])));

        // Control: a customer is held to the lead time.
        var tomorrow = At(10, day: -9);
        Assert.Equal("booking.slot_not_offered", await _api.TryBookAsync(shop, shop.Request(tomorrow)).CodeAsync());
        await owner.PostAsync<BookingView>("/api/bookings", shop.AtTheDesk(BookingSource.Dashboard, tomorrow)); // BR-08
    }

    [Fact]
    public async Task A_walk_in_for_anybody_gets_whoever_is_free_now_and_is_told_when_nobody_is()
    {
        var shop = await AvailabilityShop.OpenAsync(db);
        var hoursToNoon = 12 - DateTime.UtcNow.Hour; // somewhere it is lunchtime, so the shop is open now
        var zone = hoursToNoon >= 0 ? $"Etc/GMT-{hoursToNoon}" : $"Etc/GMT+{-hoursToNoon}"; // these names count the other way
        await using (var context = db.CreateContext(shop.TenantId))
        {
            await context.Locations.ExecuteUpdateAsync(s => s.SetProperty(l => l.TimeZoneId, zone), Ct);
        }

        var owner = await _api.SignInAsync(shop);

        Assert.Equal("Stylist 1", (await owner.PostAsync<BookingView>("/api/bookings", shop.AtTheDesk(BookingSource.WalkIn, null))).StaffName);
        Assert.Equal((409, "booking.slot_taken"), await owner.RefusedAsync(HttpMethod.Post, "/api/bookings", shop.AtTheDesk(BookingSource.WalkIn, null, phone: BookingApi.Phone(2))));
    }

    [Fact]
    public async Task Without_a_grid_a_time_right_after_another_booking_can_be_booked_once_and_is_then_taken()
    {
        var shop = await AvailabilityShop.OpenAsync(db);
        await _api.ChangeAsync(shop.TenantId, async context =>
        {
            var policy = await context.BookingPolicies.SingleAsync(Ct);
            policy.Update(policy.Rules with { SlotMode = SlotMode.BackToBack });
        });

        await _api.BookAsync(shop, shop.Request(At(9)));
        await _api.BookAsync(shop, shop.Request(At(10), BookingApi.Phone(2)));

        Assert.Equal("booking.slot_taken", await _api.TryBookAsync(shop, shop.Request(At(10), BookingApi.Phone(3))).CodeAsync());
        Assert.Equal("booking.slot_not_offered", await _api.TryBookAsync(shop, shop.Request(At(20), BookingApi.Phone(3))).CodeAsync());
    }

    [Fact]
    public async Task A_blocked_customer_can_still_be_booked_by_phone()
    {
        var shop = await AvailabilityShop.OpenAsync(db);
        await _api.BookAsync(shop, shop.Request(At(10)));
        await _api.ChangeAsync(shop.TenantId, async context => (await context.Customers.SingleAsync(Ct)).Block("Three no-shows"));

        Assert.Equal("booking.contact_business", await _api.TryBookAsync(shop, shop.Request(At(11))).CodeAsync());
        await (await _api.SignInAsync(shop)).PostAsync<BookingView>("/api/bookings", shop.AtTheDesk(BookingSource.Phone, At(11)));
    }

    [Theory]
    [InlineData(AnyStaffStrategy.LeastBusy, 2)] // the first and third already have a booking that day
    [InlineData(AnyStaffStrategy.RoundRobin, 2)] // the second has never had one
    [InlineData(AnyStaffStrategy.Preferred, 3)]
    public async Task Any_staff_is_decided_by_the_businesss_strategy(AnyStaffStrategy strategy, int expected)
    {
        var shop = await AvailabilityShop.OpenAsync(db, staffCount: 3);
        await _api.BookAsync(shop, shop.Request(At(9), staff: shop.Staff[2]));
        await _api.BookAsync(shop, shop.Request(At(9), staff: shop.Staff[0]));
        await _api.ChangeAsync(shop.TenantId, async context =>
        {
            var policy = await context.BookingPolicies.SingleAsync(Ct);
            policy.Update(policy.Rules with { AnyStaffStrategy = strategy });
            await context.Customers.ExecuteUpdateAsync(s => s.SetProperty(c => c.PreferredStaffId, shop.StaffIds[2]), Ct);
        });

        var booking = await _api.BookAsync(shop, shop.Request(At(14)));

        Assert.Equal($"Stylist {expected}", booking.Booking.StaffName);
    }

    // ---- Rescheduling (BR-10) --------------------------------------------------------------------

    [Fact]
    public async Task Moving_to_a_time_that_is_taken_leaves_the_original_exactly_as_it_was()
    {
        var shop = await AvailabilityShop.OpenAsync(db);
        var mine = await _api.BookAsync(shop, shop.Request(At(10)));
        await _api.BookAsync(shop, shop.Request(At(14), BookingApi.Phone(2)));
        var before = await db.SnapshotAsync(shop);
        var owner = await _api.SignInAsync(shop);
        var id = (await db.BookingsAsync(shop))[0].PublicId;

        Assert.Equal("booking.slot_taken", await _api.ManageAsync(shop, mine.ManageToken, HttpMethod.Post, "/reschedule", new RescheduleBooking(At(14))).CodeAsync());
        Assert.Equal((409, "booking.slot_taken"), await owner.RefusedAsync(HttpMethod.Post, $"/api/bookings/{id}/reschedule", new RescheduleBooking(At(14))));
        Assert.Equal((409, "booking.slot_not_offered"), await owner.RefusedAsync(HttpMethod.Post, $"/api/bookings/{id}/reschedule", new RescheduleBooking(At(22))));

        Assert.Equal(before, await db.SnapshotAsync(shop)); // every column, RowVersion and history included
        using var link = await _api.ManageAsync(shop, mine.ManageToken, HttpMethod.Get);
        Assert.Equal(At(10), (await link.ReadAsync<CustomerBookingView>()).StartUtc);
    }

    /// <summary>The harder case: the new time was free when the move began, and is lost while it waits for the lock.</summary>
    [Fact]
    public async Task Losing_the_new_time_at_the_last_moment_leaves_the_original_exactly_as_it_was()
    {
        var shop = await AvailabilityShop.OpenAsync(db);
        var mine = await _api.BookAsync(shop, shop.Request(At(10)));
        var before = await db.SnapshotAsync(shop);

        await using var other = await HeldLock.TakeAsync(db, BookingLockKeys.ForStaff(shop.TenantId, shop.StaffIds[0], AvailabilityShop.Day));
        var moving = _api.ManageAsync(shop, mine.ManageToken, HttpMethod.Post, "/reschedule", new RescheduleBooking(At(14)));
        await HeldLock.WaitForQueueAsync(db, 1);
        await other.ExecuteAsync(
            TestBookings.InsertSql("SELECT @staff AS StaffId, @start AS StartUtc"),
            [.. TestBookings.Parameters(shop), new SqlParameter("staff", shop.StaffIds[0]), new SqlParameter("start", System.Data.SqlDbType.DateTime2) { Value = At(14) }]);
        await other.ReleaseAsync();

        Assert.Equal("booking.slot_taken", await moving.CodeAsync());
        var bookings = await db.BookingsAsync(shop);
        Assert.Equal(2, bookings.Count); // mine and theirs: no half-made successor
        Assert.Equal(before, System.Text.Json.JsonSerializer.Serialize(bookings.Take(1)));
    }

    [Fact]
    public async Task A_move_puts_the_new_booking_in_place_and_links_the_old_one_to_it()
    {
        var shop = await AvailabilityShop.OpenAsync(db, staffCount: 2);
        var mine = await _api.BookAsync(shop, shop.Request(At(10), staff: shop.Staff[0]));

        using (var moved = await _api.ManageAsync(shop, mine.ManageToken, HttpMethod.Post, "/reschedule", new RescheduleBooking(At(11), shop.Staff[1])))
        {
            Assert.Equal((At(11), "Stylist 2"), (await moved.ReadAsync<CustomerBookingView>() is var v ? (v.StartUtc, v.StaffName) : default));
        }

        var (old, now) = ((await db.BookingsAsync(shop))[0], (await db.BookingsAsync(shop))[1]);
        Assert.Equal((BookingStatus.Rescheduled, BookingStatus.Confirmed, old.Id), (old.Status, now.Status, now.RescheduledFromBookingId!.Value));
        Assert.Equal([BookingStatus.Confirmed, BookingStatus.Rescheduled], old.History.OrderBy(h => h.Id).Select(h => h.ToStatus));
        using var link = await _api.ManageAsync(shop, mine.ManageToken, HttpMethod.Get); // the customer's link stays good
        Assert.Equal(now.BookingReference, (await link.ReadAsync<CustomerBookingView>()).Reference);
        await _api.BookAsync(shop, shop.Request(At(10), BookingApi.Phone(2), shop.Staff[0])); // the old time is free again
    }

    [Fact]
    public async Task A_booking_is_not_in_its_own_way()
    {
        var shop = await AvailabilityShop.OpenAsync(db);
        await _api.BookAsync(shop, shop.Request(At(10)));
        var owner = await _api.SignInAsync(shop);
        var id = (await db.BookingsAsync(shop))[0].PublicId;

        Assert.Equal((400, "booking.same_time"), await owner.RefusedAsync(HttpMethod.Post, $"/api/bookings/{id}/reschedule", new RescheduleBooking(At(10))));
        Assert.Equal(At(10, 30), (await owner.PostAsync<BookingView>($"/api/bookings/{id}/reschedule", new RescheduleBooking(At(10, 30)))).StartUtc);
    }

    [Fact]
    public async Task Two_moves_of_one_booking_at_once_leave_one_booking()
    {
        var shop = await AvailabilityShop.OpenAsync(db);
        var mine = await _api.BookAsync(shop, shop.Request(At(10)));

        // To different days, so to different locks: only the booking's own RowVersion stands between them.
        var responses = await Task.WhenAll(new[] { 1, 2, 3 }.Select(day => _api.ManageAsync(shop, mine.ManageToken, HttpMethod.Post, "/reschedule", new RescheduleBooking(At(10, day: day)))));

        Assert.True(responses.Count(r => r.IsSuccessStatusCode) >= 1);
        Assert.All(responses.Where(r => !r.IsSuccessStatusCode), r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
        Assert.Single(await db.BookingsAsync(shop), b => BookingStateMachine.Active.Contains(b.Status));
    }
}
