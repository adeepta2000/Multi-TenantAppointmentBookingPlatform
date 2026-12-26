using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Slotly.Api.Bookings;
using Slotly.Application.Bookings;
using Slotly.Domain.Bookings;
using Slotly.Domain.Identity;
using Slotly.Domain.Scheduling;
using Slotly.Infrastructure.Persistence;

namespace Slotly.IntegrationTests.Support;

/// <summary>Bookings over the real HTTP endpoints, at an <see cref="AvailabilityShop"/>.</summary>
public static class BookingApi
{
    private const string OwnerPassword = "a-long-owner-passphrase";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The UTC instant of a wall-clock time in Dhaka (UTC+6 all year) on the shop's test day.</summary>
    public static DateTime At(int hour, int minute = 0, int day = 0) =>
        DateTime.SpecifyKind(AvailabilityShop.Day.AddDays(day).ToDateTime(new TimeOnly(hour, minute)).AddHours(-6), DateTimeKind.Utc);

    public static string Phone(int n) => $"+88017220{n:00000}";

    public static PublicBookingRequest Request(this AvailabilityShop shop, DateTime start, string? phone = null, string? staff = null, string? service = null) =>
        new(shop.Location, service ?? shop.Service, null, staff, start, new CustomerDetails("Ayesha", "Khan", phone ?? Phone(1)));

    public static DashboardBookingRequest AtTheDesk(this AvailabilityShop shop, BookingSource source, DateTime? start, string? staff = null, string? phone = null) =>
        new(source, shop.Location, shop.Service, null, staff, start, new CustomerDetails("Ayesha", "Khan", phone ?? Phone(1)));

    /// <summary>A customer on the booking page.</summary>
    public static Task<HttpResponseMessage> TryBookAsync(this SlotlyApiFactory api, AvailabilityShop shop, PublicBookingRequest request) =>
        api.SendAsync(HttpMethod.Post, shop.Host, "/api/public/bookings", json: request, ct: Ct);

    public static async Task<PublicBookingResponse> BookAsync(this SlotlyApiFactory api, AvailabilityShop shop, PublicBookingRequest request)
    {
        using var response = await api.TryBookAsync(shop, request);
        return await response.ReadAsync<PublicBookingResponse>(HttpStatusCode.Created);
    }

    /// <summary>The customer's own link: the token travels in a header.</summary>
    public static async Task<HttpResponseMessage> ManageAsync(this SlotlyApiFactory api, AvailabilityShop shop, string? token, HttpMethod method, string path = "", object? body = null)
    {
        using var client = api.CreateClient();
        using var request = new HttpRequestMessage(method, new Uri($"http://{shop.Host}/api/public/bookings/manage{path}"));
        if (token is not null)
        {
            request.Headers.Add(BookingEndpoints.ManageTokenHeader, token);
        }

        request.Content = body is null ? null : JsonContent.Create(body);
        return api.Explain(await client.SendAsync(request, Ct));
    }

    /// <summary>Somebody signed in to the shop's dashboard.</summary>
    public static async Task<SchedulingClient> SignInAsync(this SlotlyApiFactory api, AvailabilityShop shop, string role = SystemRoles.Owner, long? staffId = null)
    {
        var email = $"{role.ToLowerInvariant()}-{Guid.NewGuid():N}@example.test";
        await api.Db.CreateTenantUserAsync(shop.TenantId, email, OwnerPassword, role, isOwner: false, staffId);
        return new SchedulingClient(api, (await api.LoginAsync(shop.Host.Split('.')[0], email, OwnerPassword, Ct)).AccessToken);
    }

    public static async Task<T> ReadAsync<T>(this HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == expected, $"Expected {(int)expected}, got {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<T>(Ct))!;
    }

    /// <summary>A refusal in full: status, code, and the start times it suggests instead.</summary>
    public static async Task<(int Status, string? Code, DateTime[] Alternatives)> RefusalAsync(this HttpResponseMessage response)
    {
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return (
            (int)response.StatusCode,
            problem.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null,
            problem.RootElement.TryGetProperty("alternatives", out var list) ? list.EnumerateArray().Select(a => a.GetProperty("startUtc").GetDateTime()).ToArray() : []);
    }

    public static async Task<string?> CodeAsync(this Task<HttpResponseMessage> sending, int expectedStatus = 409)
    {
        using var response = await sending;
        var (status, code, _) = await response.RefusalAsync();
        Assert.True(status == expectedStatus, $"Expected {expectedStatus}, got {status} {code}");
        return code;
    }

    /// <summary>Makes the service need one of each new resource type, in the order given, and returns the instances' keys.</summary>
    public static async Task<long[]> AddResourcesAsync(this SlotlyApiFactory api, AvailabilityShop shop, params string[] names)
    {
        var instances = new List<Resource>();
        await api.ChangeAsync(shop.TenantId, async context =>
        {
            var now = DateTimeOffset.UtcNow;
            var types = names.Select(n => ResourceType.Create(n, now)).ToList();
            context.ResourceTypes.AddRange(types);
            await context.SaveChangesAsync(Ct);
            instances.AddRange(types.Select(t => Resource.Create(t.Id, shop.LocationId, $"The {t.Name}", now)));
            context.Resources.AddRange(instances);
            (await context.Services.Include(s => s.ResourceTypes).SingleAsync(s => s.Id == shop.ServiceId, Ct)).RequireResources(types.Select(t => (t.Id, 1)).ToList());
        });
        return instances.Select(i => i.Id).ToArray();
    }

    public static Task ChangeServiceAsync(this SlotlyApiFactory api, AvailabilityShop shop, Func<ServiceDetails, ServiceDetails> change) =>
        api.ChangeAsync(shop.TenantId, async context =>
        {
            var service = await context.Services.SingleAsync(s => s.Id == shop.ServiceId, Ct);
            service.Update(change(service.Details));
        });

    /// <summary>Another service everybody at the shop performs.</summary>
    public static async Task<string> AddServiceAsync(this SlotlyApiFactory api, AvailabilityShop shop, string name, params long[] resourceTypesInOrder)
    {
        string id = null!;
        await api.ChangeAsync(shop.TenantId, async context =>
        {
            var service = Service.Create(new ServiceDetails { Name = name, DurationMinutes = 60, Price = 300 }, DateTimeOffset.UtcNow);
            service.OfferAt(shop.LocationId);
            service.RequireResources(resourceTypesInOrder.Select(t => (t, 1)).ToList());
            context.Services.Add(service);
            await context.SaveChangesAsync(Ct);
            (await context.StaffMembers.Include(s => s.Services).ToListAsync(Ct)).ForEach(s => s.AssignService(service.Id));
            id = service.PublicId;
        });
        return id;
    }

    public static async Task<List<Booking>> BookingsAsync(this SqlServerDatabaseFixture db, AvailabilityShop shop)
    {
        await using var context = db.CreateContext(shop.TenantId);
        return await context.Bookings.AsNoTracking().Include(b => b.Resources).Include(b => b.History).OrderBy(b => b.Id).ToListAsync(Ct);
    }

    /// <summary>Every column of every booking of the tenant, RowVersion included, with its resources and history.</summary>
    public static async Task<string> SnapshotAsync(this SqlServerDatabaseFixture db, AvailabilityShop shop) => JsonSerializer.Serialize(await db.BookingsAsync(shop));
}

/// <summary>
/// Holds a booking lock from outside, the way another request in the middle of booking would, so a test can decide
/// exactly when the requests queued behind it go on.
/// </summary>
public sealed class HeldLock : IAsyncDisposable
{
    private readonly SqlConnection _connection;
    private readonly SqlTransaction _transaction;

    private HeldLock(SqlConnection connection, SqlTransaction transaction) => (_connection, _transaction) = (connection, transaction);

    public static async Task<HeldLock> TakeAsync(SqlServerDatabaseFixture db, string key)
    {
        var connection = new SqlConnection(db.ConnectionString);
        await connection.OpenAsync();
        var held = new HeldLock(connection, (SqlTransaction)await connection.BeginTransactionAsync());
        Assert.Equal(0, await held.AcquireAsync(key));
        return held;
    }

    /// <summary>The return code of sp_getapplock.</summary>
    public async Task<int> AcquireAsync(string key, int timeoutMs = 10_000)
    {
        await using var command = new SqlCommand(
            "EXEC @code = sp_getapplock @Resource = @key, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = @timeout", _connection, _transaction);
        var code = command.Parameters.Add(new SqlParameter("@code", System.Data.SqlDbType.Int) { Direction = System.Data.ParameterDirection.Output });
        command.Parameters.AddWithValue("@key", key);
        command.Parameters.AddWithValue("@timeout", timeoutMs);
        await command.ExecuteNonQueryAsync();
        return (int)code.Value;
    }

    public async Task ExecuteAsync(string sql, params SqlParameter[] parameters)
    {
        await using var command = new SqlCommand(sql, _connection, _transaction);
        command.Parameters.AddRange(parameters);
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>Waits until that many others are queued on an application lock in this database.</summary>
    public static async Task WaitForQueueAsync(SqlServerDatabaseFixture db, int length)
    {
        await using var connection = new SqlConnection(db.ConnectionString);
        await connection.OpenAsync();
        var seen = 0;
        for (var i = 0; i < 1200 && seen < length; i++)
        {
            await using var command = new SqlCommand(
                "SELECT COUNT(*) FROM sys.dm_tran_locks WHERE resource_type = 'APPLICATION' AND request_status = 'WAIT' AND resource_database_id = DB_ID()", connection);
            seen = (int)(await command.ExecuteScalarAsync())!;
            await Task.Delay(25);
        }

        Assert.Equal(length, seen);
    }

    /// <summary>Commits, which releases the lock.</summary>
    public Task ReleaseAsync() => _transaction.CommitAsync();

    public async ValueTask DisposeAsync()
    {
        await _transaction.DisposeAsync();
        await _connection.DisposeAsync();
    }
}
