using System.Data;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Slotly.Application.Abstractions.Tenancy;
using Slotly.Domain.Bookings;
using Slotly.Infrastructure.Bookings;
using Slotly.IntegrationTests.Support;

namespace Slotly.IntegrationTests.Bookings;

/// <summary>
/// FR-5.5 and BR-03: double booking is impossible, whatever arrives at the same moment. Real HTTP requests, real SQL
/// Server, real locks.
/// </summary>
[Collection(SqlServerCollection.Name)]
public sealed class BookingConcurrencyTests(SqlServerDatabaseFixture db, SlotlyApiFixture fixture, BookingConcurrencyTests.PatientApi patient, ITestOutputHelper output)
    : IClassFixture<SlotlyApiFixture>, IClassFixture<BookingConcurrencyTests.PatientApi>
{
    /// <summary>For tests that hold the lock until everybody is queued: on a slow machine that may take longer than the 5 s of production.</summary>
    public sealed class PatientApi(SqlServerDatabaseFixture db) : IAsyncDisposable
    {
        public SlotlyApiFactory Api { get; } = new(db, services: s => s.AddSingleton(new BookingLockOptions(TimeoutMilliseconds: 60_000)));

        public ValueTask DisposeAsync() => Api.DisposeAsync();
    }

    private const int Contenders = 50;

    private readonly SlotlyApiFactory _api = fixture.Api;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Fifty_parallel_requests_for_one_slot_give_one_201_and_49_clean_409s()
    {
        var shop = await AvailabilityShop.OpenAsync(db);

        var responses = await Task.WhenAll(Enumerable.Range(0, Contenders).Select(i => _api.TryBookAsync(shop, shop.Request(BookingApi.At(10), BookingApi.Phone(i)))));

        await AssertOneWinnerAsync(shop, responses);
    }

    /// <summary>
    /// The same, with luck taken out of it. All fifty are made to pass the check BEFORE the lock while the slot is still
    /// free, and only then let go. So this passes only because each one looks again INSIDE the lock.
    /// </summary>
    [Fact]
    public async Task Fifty_requests_that_all_saw_the_slot_free_still_give_one_201_and_49_clean_409s()
    {
        var shop = await AvailabilityShop.OpenAsync(db);
        await patient.Api.StartsAsync(shop);

        await using var other = await HeldLock.TakeAsync(db, BookingLockKeys.ForStaff(shop.TenantId, shop.StaffIds[0], AvailabilityShop.Day));
        var sending = Enumerable.Range(0, Contenders).Select(i => patient.Api.TryBookAsync(shop, shop.Request(BookingApi.At(10), BookingApi.Phone(i)))).ToList();
        await HeldLock.WaitForQueueAsync(db, Contenders);
        Assert.Empty(await db.BookingsAsync(shop));
        await other.ReleaseAsync();

        await AssertOneWinnerAsync(shop, await Task.WhenAll(sending));
    }

    [Fact]
    public async Task Anybody_who_is_free_means_as_many_bookings_as_there_are_people()
    {
        var shop = await AvailabilityShop.OpenAsync(db, staffCount: 3);

        var responses = await Task.WhenAll(Enumerable.Range(0, 12).Select(i => _api.TryBookAsync(shop, shop.Request(BookingApi.At(10), BookingApi.Phone(i)))));

        Assert.Equal((3, 9), (responses.Count(r => r.StatusCode == HttpStatusCode.Created), responses.Count(r => r.StatusCode == HttpStatusCode.Conflict)));
        Assert.Equal(shop.StaffIds, (await db.BookingsAsync(shop)).Select(b => b.StaffMemberId).Order());
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(15, 1)]
    public async Task Neighbouring_slots_at_the_same_moment_both_go_through_unless_a_buffer_is_between_them(int buffer, int expected)
    {
        var shop = await AvailabilityShop.OpenAsync(db);
        await _api.ChangeServiceAsync(shop, s => s with { BufferAfterMinutes = buffer });

        await using var other = await HeldLock.TakeAsync(db, BookingLockKeys.ForStaff(shop.TenantId, shop.StaffIds[0], AvailabilityShop.Day));
        var sending = new[] { 10, 11 }.Select(hour => patient.Api.TryBookAsync(shop, shop.Request(BookingApi.At(hour), BookingApi.Phone(hour)))).ToList();
        await HeldLock.WaitForQueueAsync(db, 2);
        await other.ReleaseAsync();

        Assert.Equal(expected, (await Task.WhenAll(sending)).Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(expected, (await db.BookingsAsync(shop)).Count);
    }

    [Fact]
    public async Task The_first_two_bookings_of_a_new_customer_at_once_make_one_customer()
    {
        var shop = await AvailabilityShop.OpenAsync(db, staffCount: 4);

        var responses = await Task.WhenAll(shop.Staff.Select(staff => _api.TryBookAsync(shop, shop.Request(BookingApi.At(10), staff: staff))));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        await using var context = db.CreateContext(shop.TenantId);
        Assert.Equal(4, (await context.Customers.SingleAsync(Ct)).TotalBookings);
    }

    // ---- Lock order ------------------------------------------------------------------------------

    [Fact]
    public async Task Bookings_that_need_the_same_two_resources_in_opposite_order_never_deadlock()
    {
        var shop = await AvailabilityShop.OpenAsync(db, staffCount: 2);
        await _api.AddResourcesAsync(shop, "Room", "Laser");
        await using var context = db.CreateContext(shop.TenantId);
        var types = await context.ResourceTypes.OrderBy(t => t.Id).Select(t => t.Id).ToListAsync(Ct);
        var opposite = await _api.AddServiceAsync(shop, "The other way round", types[1], types[0]);

        for (var hour = 9; hour < 17; hour++)
        {
            var responses = await Task.WhenAll(
                _api.TryBookAsync(shop, shop.Request(BookingApi.At(hour), BookingApi.Phone(1), shop.Staff[0])),
                _api.TryBookAsync(shop, shop.Request(BookingApi.At(hour), BookingApi.Phone(2), shop.Staff[1], opposite)));

            // One room, one laser: one of them gets both, and the other is told so. Neither is a victim ("busy").
            Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
            var (status, code, _) = await responses.Single(r => r.StatusCode != HttpStatusCode.Created).RefusalAsync();
            Assert.Equal((409, SlotTaken), (status, code));
        }

        Assert.All(await db.BookingsAsync(shop), b => Assert.Equal(2, b.Resources.Count));
    }

    [Fact]
    public async Task The_lock_itself_is_taken_in_one_order_even_when_asked_in_opposite_orders()
    {
        var shop = await AvailabilityShop.OpenAsync(db, staffCount: 2);
        long[] staff = [.. shop.StaffIds];
        long[] resources = [70, 80, 90];

        async Task<bool> HoldAsync(IEnumerable<long> staffIds, IEnumerable<long> resourceIds)
        {
            var tenant = new TenantContext();
            tenant.SetTenant(shop.TenantId);
            await using var context = db.CreateContext(shop.TenantId);
            await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, Ct);
            var granted = await new BookingSlotLock(context, tenant, new BookingLockOptions()).AcquireAsync(staffIds, resourceIds, [AvailabilityShop.Day], Ct);
            await transaction.CommitAsync(Ct);
            return granted;
        }

        var all = await Task.WhenAll(Enumerable.Range(0, 60).Select(i => Task.Run(() => i % 2 == 0 ? HoldAsync(staff, resources) : HoldAsync(staff.Reverse(), resources.Reverse()))));

        Assert.All(all, Assert.True);
    }

    /// <summary>Control: the two tests above mean something only if the opposite order really does deadlock.</summary>
    [Fact]
    public async Task Control_two_locks_taken_in_opposite_order_do_deadlock()
    {
        await using var one = await HeldLock.TakeAsync(db, "control:a");
        await using var two = await HeldLock.TakeAsync(db, "control:b");

        var codes = await Task.WhenAll(CrossAsync(one, "control:b"), CrossAsync(two, "control:a"));

        Assert.Contains(-3, codes); // chosen as the deadlock victim

        static async Task<int> CrossAsync(HeldLock mine, string theirs)
        {
            var code = await mine.AcquireAsync(theirs);
            await mine.ReleaseAsync(); // lets the other one through
            return code;
        }
    }

    [Fact]
    public async Task A_lock_dies_with_its_transaction_when_the_work_throws()
    {
        var shop = await AvailabilityShop.OpenAsync(db);
        var tenant = new TenantContext();
        tenant.SetTenant(shop.TenantId);

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await using var context = db.CreateContext(shop.TenantId);
            await using var transaction = await context.Database.BeginTransactionAsync(Ct);
            Assert.True(await new BookingSlotLock(context, tenant, new BookingLockOptions()).AcquireAsync(shop.StaffIds, [], [AvailabilityShop.Day], Ct));
            throw new InvalidOperationException("Something went wrong while booking.");
        });

        await _api.BookAsync(shop, shop.Request(BookingApi.At(10)));
    }

    [Fact]
    public async Task The_lock_refuses_to_work_outside_a_transaction()
    {
        var tenant = new TenantContext();
        tenant.SetTenant(db.TenantA);
        await using var context = db.CreateContext(db.TenantA);

        await Assert.ThrowsAsync<InvalidOperationException>(() => new BookingSlotLock(context, tenant, new BookingLockOptions()).AcquireAsync([1], [], [AvailabilityShop.Day], Ct));
    }

    [Fact]
    public async Task When_the_lock_cannot_be_had_in_time_the_answer_is_a_409_and_nothing_is_booked()
    {
        var shop = await AvailabilityShop.OpenAsync(db);
        await using var other = await HeldLock.TakeAsync(db, BookingLockKeys.ForStaff(shop.TenantId, shop.StaffIds[0], AvailabilityShop.Day));

        Assert.Equal("booking.busy", await _api.TryBookAsync(shop, shop.Request(BookingApi.At(10))).CodeAsync());
        await _api.BookAsync(shop, shop.Request(BookingApi.At(10, day: 1))); // another date is another lock

        Assert.Single(await db.BookingsAsync(shop));
    }

    private const string SlotTaken = Application.Bookings.BookingCodes.SlotTaken;

    private async Task AssertOneWinnerAsync(AvailabilityShop shop, HttpResponseMessage[] responses)
    {
        var created = responses.Count(r => r.StatusCode == HttpStatusCode.Created);
        var refusals = new List<(int Status, string? Code, DateTime[] Alternatives)>();
        foreach (var response in responses.Where(r => r.StatusCode != HttpStatusCode.Created))
        {
            refusals.Add(await response.RefusalAsync());
        }

        var bookings = await db.BookingsAsync(shop);
        output.WriteLine($"{responses.Length} requests: {created} x 201, {refusals.Count(r => r.Status == 409)} x 409, {refusals.Count(r => r.Status != 409)} other; {bookings.Count} row(s) in Bookings.");

        Assert.Equal(1, created);
        Assert.Equal(Contenders - 1, refusals.Count);
        Assert.All(refusals, r => Assert.Equal((409, SlotTaken), (r.Status, r.Code)));
        Assert.All(refusals, r => Assert.Equal([BookingApi.At(9), BookingApi.At(11), BookingApi.At(12)], r.Alternatives));

        Assert.Equal((BookingApi.At(10), BookingStatus.Confirmed), (Assert.Single(bookings).StartUtc, bookings[0].Status));
        await using var context = db.CreateContext(shop.TenantId);
        Assert.Equal(1, (await context.Customers.SingleAsync(Ct)).TotalBookings); // the losers left nothing behind
    }
}
