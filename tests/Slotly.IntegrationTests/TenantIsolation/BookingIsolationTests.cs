using System.Net;
using Microsoft.EntityFrameworkCore;
using Slotly.Application.Bookings;
using Slotly.Domain.Bookings;
using Slotly.IntegrationTests.Support;

namespace Slotly.IntegrationTests.TenantIsolation;

/// <summary>
/// Layer 4 cases for bookings and customers (BR-01, BR-16). Signed in as A's OWNER, or on A's booking page, every test
/// reaches for B's rows. Each must be a 404, never a 403, and must leave B exactly as it was.
/// </summary>
[Collection(SqlServerCollection.Name)]
public sealed class BookingIsolationTests(SqlServerDatabaseFixture db, BookingIsolationTests.TwoShops two) : IClassFixture<BookingIsolationTests.TwoShops>
{
    public sealed class TwoShops(SqlServerDatabaseFixture db) : IAsyncLifetime
    {
        public SlotlyApiFactory Api { get; } = new(db);
        public AvailabilityShop A { get; private set; } = null!;
        public AvailabilityShop B { get; private set; } = null!;
        public SchedulingClient OwnerOfA { get; private set; } = null!;
        public string BookingOfA { get; private set; } = null!;
        public string BookingOfB { get; private set; } = null!;
        public string TokenOfB { get; private set; } = null!;

        public async ValueTask InitializeAsync()
        {
            (A, B) = (await AvailabilityShop.OpenAsync(db), await AvailabilityShop.OpenAsync(db));
            OwnerOfA = await Api.SignInAsync(A);
            await Api.BookAsync(A, A.Request(BookingApi.At(10)));
            TokenOfB = (await Api.BookAsync(B, B.Request(BookingApi.At(10)))).ManageToken; // the same person, by phone
            (BookingOfA, BookingOfB) = ((await db.BookingsAsync(A))[0].PublicId, (await db.BookingsAsync(B))[0].PublicId);
        }

        public ValueTask DisposeAsync() => Api.DisposeAsync();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("GET", "")]
    [InlineData("POST", "/reschedule")]
    [InlineData("POST", "/cancel")]
    [InlineData("POST", "/deposit-received")]
    [InlineData("POST", "/check-in")]
    [InlineData("POST", "/start")]
    [InlineData("POST", "/complete")]
    [InlineData("POST", "/no-show")]
    public async Task Bs_booking_does_not_exist_for_A(string method, string path)
    {
        var before = await db.SnapshotAsync(two.B);

        using var response = await two.OwnerOfA.SendAsync(
            new HttpMethod(method), $"/api/bookings/{two.BookingOfB}{path}", method == "GET" ? null : new { startUtc = BookingApi.At(13) });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(before, await db.SnapshotAsync(two.B));
    }

    [Fact]
    public async Task Control_As_own_booking_is_found() => await two.OwnerOfA.GetAsync<BookingView>($"/api/bookings/{two.BookingOfA}");

    [Fact]
    public async Task Bs_manage_link_opens_nothing_on_As_page()
    {
        var before = await db.SnapshotAsync(two.B);

        foreach (var (method, path, body) in new (HttpMethod, string, object?)[]
                 {
                     (HttpMethod.Get, "", null), (HttpMethod.Post, "/cancel", new { }), (HttpMethod.Post, "/reschedule", new RescheduleBooking(BookingApi.At(13))),
                 })
        {
            using var response = await two.Api.ManageAsync(two.A, two.TokenOfB, method, path, body);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        Assert.Equal(before, await db.SnapshotAsync(two.B));
        using var control = await two.Api.ManageAsync(two.B, two.TokenOfB, HttpMethod.Get);
        Assert.Equal(HttpStatusCode.OK, control.StatusCode);
    }

    [Fact]
    public async Task A_booking_at_A_cannot_name_Bs_location_service_or_staff()
    {
        var (a, b) = (two.A, two.B);
        var (countA, countB) = ((await db.BookingsAsync(a)).Count, (await db.BookingsAsync(b)).Count);
        var fine = a.Request(BookingApi.At(12));

        foreach (var attempt in new[] { fine with { LocationId = b.Location }, fine with { ServiceId = b.Service }, fine with { StaffId = b.Staff[0] } })
        {
            using var response = await two.Api.TryBookAsync(a, attempt);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        using var toBsStaff = await two.OwnerOfA.SendAsync(HttpMethod.Post, $"/api/bookings/{two.BookingOfA}/reschedule", new RescheduleBooking(BookingApi.At(13), b.Staff[0]));
        Assert.Equal(HttpStatusCode.NotFound, toBsStaff.StatusCode);
        Assert.Equal((countA, countB), ((await db.BookingsAsync(a)).Count, (await db.BookingsAsync(b)).Count));
    }

    [Fact]
    public async Task The_same_person_at_two_businesses_is_two_customers()
    {
        await using var asA = db.CreateContext(two.A.TenantId);
        await using var asB = db.CreateContext(two.B.TenantId);

        var (atA, atB) = (await asA.Customers.SingleAsync(c => c.Phone == BookingApi.Phone(1), Ct), await asB.Customers.SingleAsync(c => c.Phone == BookingApi.Phone(1), Ct));

        Assert.NotEqual(atA.PublicId, atB.PublicId);
        Assert.Equal((two.A.TenantId, two.B.TenantId), (atA.TenantId, atB.TenantId));
        Assert.Null(await asA.Customers.SingleOrDefaultAsync(c => c.Id == atB.Id, Ct));
    }

    /// <summary>The lock is on the raw-SQL allow-list: its names carry the tenant, so B cannot hold up A, even with A's staff id.</summary>
    [Fact]
    public async Task A_lock_of_B_does_not_hold_up_A()
    {
        var shop = await AvailabilityShop.OpenAsync(db);

        await using var ofB = await HeldLock.TakeAsync(db, BookingLockKeys.ForStaff(two.B.TenantId, shop.StaffIds[0], AvailabilityShop.Day));

        await two.Api.BookAsync(shop, shop.Request(BookingApi.At(10)));
    }
}
