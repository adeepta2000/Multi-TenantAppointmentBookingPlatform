using System.ComponentModel;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Slotly.Application.Abstractions.Tenancy;
using Slotly.Application.Common;
using Slotly.Application.Scheduling;
using Slotly.Domain.Common;
using Slotly.Domain.Scheduling;
using Slotly.Domain.Scheduling.Availability;
using Slotly.Infrastructure.Tenancy;
using Slotly.Shared.Ids;

namespace Slotly.Infrastructure.Scheduling.Availability;

/// <summary>
/// The application side of the availability engine (spec §2.3): loads the inputs, calls the engine, caches what
/// it found.
/// <para>
/// Free time is cached per (tenant, location, service, staff, date) for <see cref="Ttl"/>, BEFORE the time policies:
/// lead time, horizon and cutoff move with the clock, so they are applied on every read. A cached slot can
/// therefore never slip inside the lead time while it waits.
/// </para>
/// </summary>
public sealed class AvailabilityService(
    HybridCache cache, SlotCacheVersion versions, TenantScopeRunner scopes, ITenantContext tenant, TimeProvider clock) : IAvailabilityQuery
{
    public static readonly TimeSpan Ttl = TimeSpan.FromMinutes(5);

    // The in-process copy is safe to keep: its key holds the version, which is always read from Redis.
    private static readonly HybridCacheEntryOptions EntryOptions = new() { Expiration = Ttl, LocalCacheExpiration = TimeSpan.FromMinutes(1) };

    public async Task<Result<AvailabilityView>> FindAsync(AvailabilityRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Check(request) is { } refusal)
        {
            return refusal;
        }

        var tenantId = tenant.RequiredTenantId;
        var source = await versions.GetAsync(tenantId, ct) is { } version
            ? new Source(cache, scopes, tenantId, version, request)
            : new Source(null, scopes, tenantId, string.Empty, request);

        var setup = await source.SetupAsync(ct);
        var isPublic = request.Channel == BookingChannel.Public;
        if (setup.TimeZoneId is null || (isPublic && !setup.IsBookableOnline))
        {
            return Result<AvailabilityView>.NotFound();
        }

        var staff = setup.Staff
            .Where(s => (!isPublic || s.IsBookableOnline) && (request.StaffId is null || s.PublicId == request.StaffId))
            .ToList();
        if (request.StaffId is not null && staff.Count == 0)
        {
            return Result<AvailabilityView>.NotFound();
        }

        var dates = Enumerable.Range(0, request.To.DayNumber - request.From.DayNumber + 1).Select(request.From.AddDays);
        var days = await Task.WhenAll(staff.SelectMany(s => dates.Select(d => source.DayAsync(s.Id, d, ct))));
        var window = BookingWindow.At(clock.GetUtcNow(), setup.Policy, new LocationClock(setup.TimeZoneId), request.Channel);
        var slots = AvailabilityEngine.Merge(days.SelectMany(d => d.Slots), window);

        var customerZone = request.CustomerTimeZoneId ?? setup.TimeZoneId;
        var people = staff.ToDictionary(s => s.Id);
        return Result<AvailabilityView>.Ok(new AvailabilityView(setup.TimeZoneId, customerZone, slots.Select(s => new AvailableSlot(
            s.StartUtc,
            LocalReading.Of(s.StartUtc, customerZone),
            LocalReading.Of(s.StartUtc, setup.TimeZoneId),
            s.Staff.Select(f => new AvailableStaff(people[f.StaffId].PublicId, people[f.StaffId].Name, f.EndUtc, f.RemainingCapacity)).ToList())).ToList()));
    }

    /// <summary>Everything that can be refused without touching the cache or the database. Ids end up in cache keys, so malformed ones stop here.</summary>
    private static Result<AvailabilityView>? Check(AvailabilityRequest request)
    {
        if (request.From.Year is < 2000 or > 2100 || request.To < request.From || request.To.DayNumber - request.From.DayNumber >= IAvailabilityQuery.MaxDays)
        {
            return Result<AvailabilityView>.Invalid("availability.range", $"Ask for 1 to {IAvailabilityQuery.MaxDays} days, first day first.");
        }

        if (request.Services is null or { Count: 0 or > IAvailabilityQuery.MaxServices })
        {
            return Result<AvailabilityView>.Invalid("availability.services", $"Choose 1 to {IAvailabilityQuery.MaxServices} services.");
        }

        if (request.CustomerTimeZoneId is { } zone)
        {
            IanaTimeZone.Find(zone);
        }

        return PublicIds.IsValid(request.LocationId)
               && request.Services.All(s => PublicIds.IsValid(s.ServiceId) && (s.VariantId is null || PublicIds.IsValid(s.VariantId)))
               && (request.StaffId is null || PublicIds.IsValid(request.StaffId))
            ? null
            : Result<AvailabilityView>.NotFound();
    }

    /// <summary>What does not depend on the date. No time zone = no such location or service, which is cached like any other answer.</summary>
    [ImmutableObject(true)]
    public sealed record Setup(string? TimeZoneId, bool IsBookableOnline, BookingRules Policy, IReadOnlyList<QualifiedStaff> Staff);

    /// <summary>One person's free time on one local date.</summary>
    [ImmutableObject(true)]
    public sealed record StaffDay(IReadOnlyList<StaffSlot> Slots);

    /// <summary>
    /// One request's view of the cache. The first entry that is missing loads the WHOLE request, once; every other
    /// missing entry is filled from that same load, so a request makes one round trip to the database or none.
    /// </summary>
    private sealed class Source(HybridCache? cache, TenantScopeRunner scopes, long tenantId, string version, AvailabilityRequest request)
    {
        private readonly string _prefix =
            $"availability:v1:{tenantId}:{version}:{request.LocationId}:{string.Join('+', request.Services.Select(s => s.VariantId is null ? s.ServiceId : $"{s.ServiceId}~{s.VariantId}"))}:";

        private readonly Lazy<Task<(Setup Setup, ILookup<(long, DateOnly), StaffSlot> Days)>> _load = new(() => LoadAsync(scopes, tenantId, request));

        public async Task<Setup> SetupAsync(CancellationToken ct) =>
            cache is null
                ? (await _load.Value).Setup
                : await cache.GetOrCreateAsync(_prefix + "setup", _load, static async (load, _) => (await load.Value).Setup, EntryOptions, cancellationToken: ct);

        public async Task<StaffDay> DayAsync(long staffId, DateOnly date, CancellationToken ct) =>
            cache is null
                ? new StaffDay((await _load.Value).Days[(staffId, date)].ToList())
                : await cache.GetOrCreateAsync(
                    $"{_prefix}{staffId}:{date:yyyyMMdd}",
                    (_load, staffId, date),
                    static async (s, _) => new StaffDay((await s._load.Value).Days[(s.staffId, s.date)].ToList()),
                    EntryOptions,
                    cancellationToken: ct);

        /// <summary>
        /// Runs in a scope of its own and is not cancelled with the request: other requests may be waiting for the
        /// same cache entries, and this one's DbContext would be gone.
        /// </summary>
        private static Task<(Setup, ILookup<(long, DateOnly), StaffSlot>)> LoadAsync(TenantScopeRunner scopes, long tenantId, AvailabilityRequest request) =>
            scopes.RunAsync(tenantId, async services =>
            {
                var loader = services.GetRequiredService<AvailabilityInputLoader>();
                var loaded = await loader.LoadAsync(request.LocationId, request.Services, request.From, request.To, CancellationToken.None);
                if (loaded is null)
                {
                    return (new Setup(null, false, new BookingRules(), []), Array.Empty<StaffSlot>().ToLookup(_ => (0L, default(DateOnly))));
                }

                var zone = new LocationClock(loaded.Input.TimeZoneId);
                return (
                    new Setup(loaded.Input.TimeZoneId, loaded.IsBookableOnline, loaded.Input.Policy, loaded.Staff),
                    AvailabilityEngine.FindFreeTime(loaded.Input).ToLookup(s => (s.StaffId, zone.LocalDate(s.StartUtc))));
            });
    }
}
