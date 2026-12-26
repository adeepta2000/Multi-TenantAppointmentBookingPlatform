using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Slotly.Application.Scheduling;
using Slotly.Domain.Scheduling;
using Slotly.Domain.Scheduling.Availability;
using Slotly.Infrastructure.Bookings;
using Slotly.Infrastructure.Persistence;

namespace Slotly.Infrastructure.Scheduling.Availability;

/// <summary>Somebody who performs every requested service, as the caller may see them.</summary>
public sealed record QualifiedStaff(long Id, string PublicId, string Name, bool IsBookableOnline);

/// <param name="IsBookableOnline">False when any of the requested services is phone-only.</param>
public sealed record LoadedAvailability(AvailabilityInput Input, bool IsBookableOnline, IReadOnlyList<QualifiedStaff> Staff);

/// <summary>
/// Turns the database into the engine's input: ALL of it, for the whole date range, in one round trip (spec §2.3).
/// Runs under the tenant query filter like every other query.
/// </summary>
public sealed class AvailabilityInputLoader(SlotlyDbContext db, IBookingOccupancySource occupancy, TimeProvider clock)
{
    // Provisioning always creates a policy; a tenant without one gets the shape LocationService starts from.
    private static readonly BookingRules StartingRules = new() { MaxHorizonDays = 60, SlotGranularityMinutes = 15 };

    /// <summary>
    /// Everyone qualified, not just a person asked for. Null when the location or a service does not exist, is
    /// switched off, or is not offered there: to the caller those are all the same.
    /// </summary>
    /// <param name="booked">For a booking being moved: what was agreed, in place of the service's length and buffers today (BR-15).</param>
    public async Task<LoadedAvailability?> LoadAsync(
        string locationId, IReadOnlyList<ServiceChoice> choices, DateOnly from, DateOnly to, CancellationToken ct, SlotService? booked = null)
    {
        // One day more on both sides: an appointment or a buffer may cross midnight, and a date's slots must not
        // depend on the range they were asked for in.
        var (first, last) = (from.AddDays(-1), to.AddDays(1));
        var rows = await ReadAsync(locationId, choices.Select(c => c.ServiceId).Distinct().ToArray(), first, last, ct);

        var services = rows.Services.ToDictionary(s => s.PublicId, StringComparer.Ordinal);
        if (rows.TimeZoneIds.SingleOrDefault() is not { } timeZoneId || !choices.All(c => services.ContainsKey(c.ServiceId)))
        {
            return null;
        }

        var wanted = choices.Select(c => new Wanted(services[c.ServiceId], c.VariantId, rows)).ToList();
        var qualified = rows.Staff.Where(s => wanted.All(w => w.IsPerformedBy(s.Id))).ToList();
        var held = rows.HeldResources.ToLookup(h => h.BookingId, h => h.ResourceId);

        var input = new AvailabilityInput
        {
            From = from,
            To = to,
            TimeZoneId = timeZoneId,
            Now = clock.GetUtcNow(),
            Service = booked ?? SlotService.Combine(wanted.Select(w => w.For(staffId: null)).ToList()),
            Policy = rows.Policies.OrderBy(p => p.IsDefault).Select(p => p.Rules).FirstOrDefault() ?? StartingRules,
            BusinessHours = WeeklyHours.Expand(rows.OpeningHours, first, last),
            Holidays = rows.Holidays,
            Staff = qualified.Select(s => new CandidateStaff(
                s.Id,
                WeeklyHours.Expand(rows.Schedules[s.Id].ToList(), first, last),
                WeeklyHours.Expand(rows.Breaks[s.Id].ToList(), first, last),
                rows.TimeOff[s.Id].ToList())
            {
                Duration = booked is not null ? null : SlotService.Combine(wanted.Select(w => w.For(s.Id)).ToList()).Duration,
            }).ToList(),
            Bookings = rows.Bookings.Select(b => new ExistingBooking(
                b.StaffMemberId, b.ServiceId, b.StartUtc, b.EndUtc, b.OccupiedStartUtc, b.OccupiedEndUtc, held[b.BookingId].ToList()) { BookingId = b.BookingId }).ToList(),

            // Services that follow one another never need a resource at the same moment, so the block takes the
            // most any one of them does. It is taken for the whole block, which can hide a slot but never invents one.
            Resources = rows.Requirements.GroupBy(r => r.ResourceTypeId)
                .Select(g => new RequiredResource(g.Key, g.Max(r => r.Quantity), rows.Resources[g.Key].ToList())).ToList(),
        };

        return new LoadedAvailability(input, rows.Services.All(s => s.IsBookableOnline), qualified);
    }

    private async Task<Rows> ReadAsync(string locationId, string[] serviceIds, DateOnly first, DateOnly last, CancellationToken ct)
    {
        // Kept shallow on purpose. SQL Server spends far longer compiling these than running them, and it compiles them
        // again whenever it has dropped its plans. So each rule is checked by ONE query (a service must be active and
        // offered here, staff must be active) and the others may bring back a few rows more, which nothing below asks for.
        var location = db.Locations.Where(l => l.IsActive && l.PublicId == locationId);
        var here = location.Select(l => l.Id);
        var asked = db.Services.Where(s => serviceIds.Contains(s.PublicId)).Select(s => s.Id);
        var services = db.Services.Where(s => s.IsActive && serviceIds.Contains(s.PublicId) && s.Locations.Any(l => here.Contains(l.LocationId)));
        var staffIds = db.StaffServices.Where(x => asked.Contains(x.ServiceId)).Select(x => x.StaffMemberId);
        var staff = db.StaffMembers.Where(s => s.IsActive && staffIds.Contains(s.Id));
        var requirements = db.ServiceResourceTypes.Where(r => asked.Contains(r.ServiceId));
        var requiredTypes = requirements.Select(r => r.ResourceTypeId);
        var resources = db.Resources.Where(r => r.IsActive && here.Contains(r.LocationId) && db.ResourceTypes.Any(t => t.Id == r.ResourceTypeId && t.IsActive));
        var requiredResourceIds = db.Resources.Where(r => requiredTypes.Contains(r.ResourceTypeId)).Select(r => r.Id);
        var (windowStart, windowEnd) = (first.ToDateTime(TimeOnly.MinValue), last.AddDays(1).ToDateTime(TimeOnly.MinValue));

        var batch = new TenantQueryBatch(db);

        var timeZoneIds = batch.Add(location.Select(l => new { l.TimeZoneId }), r => r.Get<string>("TimeZoneId"));

        var openingHours = batch.Add(
            db.BusinessHours.Where(h => here.Contains(h.LocationId) && !h.IsClosed).Select(h => new { Day = h.DayOfWeek, Start = h.OpenTime, End = h.CloseTime }),
            r => new WeeklyHours((DayOfWeek)r.Get<byte>("Day"), Hours(r)));

        var holidays = batch.Add(
            db.LocationHolidays.Where(h => here.Contains(h.LocationId) && h.HolidayDate >= first && h.HolidayDate <= last)
                .Select(h => new { Date = h.HolidayDate, h.IsFullDay, Start = h.StartTime, End = h.EndTime }),
            r => r.Get<bool>("IsFullDay") ? TimeRange.WholeDay(r.Get<DateOnly>("Date")) : TimeRange.On(r.Get<DateOnly>("Date"), Hours(r)));

        var policies = batch.Add(
            db.BookingPolicies.Where(p => p.LocationId == null || here.Contains(p.LocationId.Value)).Select(p => new
            {
                p.LocationId,
                p.MinLeadTimeMinutes,
                p.MaxHorizonDays,
                p.SameDayCutoffTime,
                p.SlotGranularityMinutes,
                p.SlotMode,
            }),
            r => (IsDefault: r.GetOrNull<long>("LocationId") is null, Rules: new BookingRules
            {
                MinLeadTimeMinutes = r.Get<int>("MinLeadTimeMinutes"),
                MaxHorizonDays = r.Get<int>("MaxHorizonDays"),
                SameDayCutoffTime = r.GetOrNull<TimeOnly>("SameDayCutoffTime"),
                SlotGranularityMinutes = r.Get<int>("SlotGranularityMinutes"),
                SlotMode = (SlotMode)r.Get<byte>("SlotMode"),
            }));

        var serviceRows = batch.Add(
            services.Select(s => new { s.Id, s.PublicId, s.Name, s.DurationMinutes, s.BufferBeforeMinutes, s.BufferAfterMinutes, s.Capacity, s.IsBookableOnline }),
            r => new ServiceRow(
                r.Get<long>("Id"), r.Get<string>("PublicId"), r.Get<string>("Name"), r.Get<int>("DurationMinutes"),
                r.Get<int>("BufferBeforeMinutes"), r.Get<int>("BufferAfterMinutes"), r.Get<int>("Capacity"), r.Get<bool>("IsBookableOnline")));

        var variants = batch.Add(
            db.ServiceVariants.Where(v => v.IsActive && asked.Contains(v.ServiceId)).Select(v => new { v.Id, v.PublicId, v.ServiceId, v.DurationMinutes }),
            r => (Id: r.Get<long>("Id"), PublicId: r.Get<string>("PublicId"), ServiceId: r.Get<long>("ServiceId"), Minutes: r.Get<int>("DurationMinutes")));

        var requirementRows = batch.Add(
            requirements.Select(q => new { q.ResourceTypeId, q.QuantityRequired }),
            r => (ResourceTypeId: r.Get<long>("ResourceTypeId"), Quantity: r.Get<int>("QuantityRequired")));

        var resourceRows = batch.Add(
            resources.Select(x => new { x.Id, x.ResourceTypeId }),
            r => (Id: r.Get<long>("Id"), ResourceTypeId: r.Get<long>("ResourceTypeId")));

        var staffRows = batch.Add(
            staff.OrderBy(s => s.DisplayOrder).ThenBy(s => s.Id).Select(s => new { s.Id, s.PublicId, s.DisplayName, s.IsBookableOnline }),
            r => new QualifiedStaff(r.Get<long>("Id"), r.Get<string>("PublicId"), r.Get<string>("DisplayName"), r.Get<bool>("IsBookableOnline")));

        var assignments = batch.Add(
            db.StaffServices.Where(x => asked.Contains(x.ServiceId)).Select(x => new { x.StaffMemberId, x.ServiceId, x.DurationOverrideMinutes }),
            r => (StaffId: r.Get<long>("StaffMemberId"), ServiceId: r.Get<long>("ServiceId"), Minutes: r.GetOrNull<int>("DurationOverrideMinutes")));

        var variantOverrides = batch.Add(
            from x in db.StaffServices
            join v in db.StaffServiceVariants on x.Id equals v.StaffServiceId
            where asked.Contains(x.ServiceId)
            select new { x.StaffMemberId, v.ServiceVariantId, v.DurationOverrideMinutes },
            r => (StaffId: r.Get<long>("StaffMemberId"), VariantId: r.Get<long>("ServiceVariantId"), Minutes: r.GetOrNull<int>("DurationOverrideMinutes")));

        var schedules = batch.Add(
            db.StaffSchedules
                .Where(b => b.IsActive && here.Contains(b.LocationId)
                            && b.EffectiveFrom <= last && (b.EffectiveTo == null || b.EffectiveTo >= first))
                .Select(b => new { b.StaffMemberId, Day = b.DayOfWeek, Start = b.StartTime, End = b.EndTime, b.EffectiveFrom, b.EffectiveTo }),
            r => (StaffId: r.Get<long>("StaffMemberId"),
                Hours: new WeeklyHours((DayOfWeek)r.Get<byte>("Day"), Hours(r), r.Get<DateOnly>("EffectiveFrom"), r.GetOrNull<DateOnly>("EffectiveTo"))));

        var breaks = batch.Add(
            db.StaffBreaks
                .Where(b => staffIds.Contains(b.StaffMemberId) && (b.IsRecurring || (b.SpecificDate >= first && b.SpecificDate <= last)))
                .Select(b => new { b.StaffMemberId, Day = b.DayOfWeek, b.SpecificDate, Start = b.StartTime, End = b.EndTime }),
            r => (StaffId: r.Get<long>("StaffMemberId"),
                Hours: r.GetOrNull<DateOnly>("SpecificDate") is { } date
                    ? new WeeklyHours(date.DayOfWeek, Hours(r), date, date)
                    : new WeeklyHours((DayOfWeek)r.Get<byte>("Day"), Hours(r))));

        var timeOff = batch.Add(
            db.StaffTimeOff
                .Where(t => t.Status == TimeOffStatus.Approved && staffIds.Contains(t.StaffMemberId)
                            && t.StartDateTimeLocal < windowEnd && t.EndDateTimeLocal > windowStart)
                .Select(t => new { t.StaffMemberId, t.StartDateTimeLocal, t.EndDateTimeLocal }),
            r => (StaffId: r.Get<long>("StaffMemberId"), Range: new TimeRange(r.Get<DateTime>("StartDateTimeLocal"), r.Get<DateTime>("EndDateTimeLocal"))));

        // The zone is known only once the batch is back, so the window has a day to spare on each side: no zone is
        // that far from UTC.
        var scope = new OccupancyScope(staffIds, requiredResourceIds, Utc(windowStart.AddDays(-1)), Utc(windowEnd.AddDays(1)));
        var bookings = batch.Add(occupancy.Bookings(db, scope), r => new OccupancyRow
        {
            BookingId = r.Get<long>("BookingId"),
            StaffMemberId = r.Get<long>("StaffMemberId"),
            ServiceId = r.Get<long>("ServiceId"),
            StartUtc = Utc(r.Get<DateTime>("StartUtc")),
            EndUtc = Utc(r.Get<DateTime>("EndUtc")),
            OccupiedStartUtc = Utc(r.Get<DateTime>("OccupiedStartUtc")),
            OccupiedEndUtc = Utc(r.Get<DateTime>("OccupiedEndUtc")),
        });
        var held = batch.Add(
            occupancy.HeldResources(db, scope),
            r => new HeldResourceRow { BookingId = r.Get<long>("BookingId"), ResourceId = r.Get<long>("ResourceId") });

        await batch.ExecuteAsync(ct);

        return new Rows(
            timeZoneIds, openingHours, holidays, policies, serviceRows, variants, requirementRows,
            resourceRows.ToLookup(r => r.ResourceTypeId, r => r.Id), staffRows, assignments, variantOverrides,
            schedules.ToLookup(s => s.StaffId, s => s.Hours), breaks.ToLookup(b => b.StaffId, b => b.Hours),
            timeOff.ToLookup(t => t.StaffId, t => t.Range), bookings, held);
    }

    private static LocalTimeRange Hours(DbDataReader r) => new(r.Get<TimeOnly>("Start"), r.Get<TimeOnly>("End"));

    private static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private sealed record ServiceRow(
        long Id, string PublicId, string Name, int Minutes, int BufferBefore, int BufferAfter, int Capacity, bool IsBookableOnline);

    /// <summary>Everything one batch brought back. Lookups are by staff member, and for resources by type.</summary>
    private sealed record Rows(
        List<string> TimeZoneIds,
        List<WeeklyHours> OpeningHours,
        List<TimeRange> Holidays,
        List<(bool IsDefault, BookingRules Rules)> Policies,
        List<ServiceRow> Services,
        List<(long Id, string PublicId, long ServiceId, int Minutes)> Variants,
        List<(long ResourceTypeId, int Quantity)> Requirements,
        ILookup<long, long> Resources,
        List<QualifiedStaff> Staff,
        List<(long StaffId, long ServiceId, int? Minutes)> Assignments,
        List<(long StaffId, long VariantId, int? Minutes)> VariantOverrides,
        ILookup<long, WeeklyHours> Schedules,
        ILookup<long, WeeklyHours> Breaks,
        ILookup<long, TimeRange> TimeOff,
        List<OccupancyRow> Bookings,
        List<HeldResourceRow> HeldResources);

    /// <summary>One requested service with its option, and who performs it at what length (FR-3.3, FR-3.5).</summary>
    private sealed class Wanted
    {
        private const long NoSuchVariant = 0; // never a key, so ServiceTerms refuses it as unknown

        private readonly ServiceRow _service;
        private readonly long? _variantId;
        private readonly Dictionary<long, int> _variants;
        private readonly HashSet<long> _performers;
        private readonly Dictionary<long, int?> _ownMinutes;

        public Wanted(ServiceRow service, string? variantPublicId, Rows rows)
        {
            _service = service;

            var variants = rows.Variants.Where(v => v.ServiceId == service.Id).ToList();
            _variants = variants.ToDictionary(v => v.Id, v => v.Minutes);
            _variantId = variantPublicId is null
                ? null
                : variants.Where(v => v.PublicId == variantPublicId).Select(v => v.Id).DefaultIfEmpty(NoSuchVariant).Single();

            var assignments = rows.Assignments.Where(a => a.ServiceId == service.Id).ToList();
            _performers = assignments.Select(a => a.StaffId).ToHashSet();
            _ownMinutes = _variantId is null
                ? assignments.ToDictionary(a => a.StaffId, a => a.Minutes)
                : rows.VariantOverrides.Where(o => o.VariantId == _variantId).ToDictionary(o => o.StaffId, o => o.Minutes);
        }

        public bool IsPerformedBy(long staffId) => _performers.Contains(staffId);

        /// <param name="staffId">Null = at the service's standard length.</param>
        public SlotService For(long? staffId)
        {
            var own = staffId is { } id ? _ownMinutes.GetValueOrDefault(id) : null;
            return new SlotService(
                _service.Id,
                TimeSpan.FromMinutes(ServiceTerms.DurationFor(_service.Name, _service.Minutes, _variants, _variantId, own)),
                TimeSpan.FromMinutes(_service.BufferBefore),
                TimeSpan.FromMinutes(_service.BufferAfter),
                _service.Capacity);
        }
    }
}
