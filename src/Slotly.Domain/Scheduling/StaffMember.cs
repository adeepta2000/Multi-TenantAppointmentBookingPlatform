using Slotly.Domain.Common;
using Slotly.Domain.Scheduling.Availability;
using Slotly.Shared.Ids;

namespace Slotly.Domain.Scheduling;

/// <summary>The editable facts of a staff member. Use <c>staff.Details with { ... }</c> to change some of them.</summary>
public sealed record StaffDetails(
    string? FirstName,
    string? LastName = null,
    string? DisplayName = null,
    string? Email = null,
    string? Phone = null,
    string? Bio = null,
    long? PrimaryLocationId = null,
    bool IsBookableOnline = true,
    int DisplayOrder = 0);

/// <summary>One weekly working block of a schedule, in local wall-clock time.</summary>
public sealed record WeeklyBlock(DayOfWeek Day, TimeOnly Start, TimeOnly End);

/// <summary>A service someone performs, with their own duration and price where they differ (FR-3.5).</summary>
public sealed record ServiceAssignment(
    long ServiceId,
    int? DurationOverrideMinutes = null,
    decimal? PriceOverride = null,
    IReadOnlyCollection<VariantOverride>? Variants = null);

public sealed record VariantOverride(long ServiceVariantId, int? DurationOverrideMinutes, decimal? PriceOverride);

/// <summary>
/// A bookable person (FR-3.4). Bookable with or without a login: <c>TenantUsers.StaffMemberId</c> is an
/// optional link. Staff are deactivated, never deleted, so their bookings survive (BR-14).
/// </summary>
public sealed class StaffMember : AuditableEntity, IAffectsAvailability
{
    public const int MaxNameLength = 100;
    public const int MaxDisplayNameLength = 120;
    public const int MaxPhoneLength = 32;
    public const int MaxBioLength = 2000;
    public const int MaxPhotoPathLength = 500;

    private readonly List<StaffService> _services = [];
    private readonly List<StaffSchedule> _schedules = [];

    private StaffMember()
    {
    }

    public long TenantId { get; set; }
    public string PublicId { get; private set; } = null!;
    public string FirstName { get; private set; } = null!;
    public string LastName { get; private set; } = null!;

    /// <summary>The name customers see ("Nadia").</summary>
    public string DisplayName { get; private set; } = null!;

    public string? Email { get; private set; }
    public string? Phone { get; private set; }
    public string? PhotoPath { get; private set; }
    public string? Bio { get; private set; }
    public long? PrimaryLocationId { get; private set; }
    public bool IsBookableOnline { get; private set; }
    public bool IsActive { get; private set; }
    public int DisplayOrder { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    public IReadOnlyCollection<StaffService> Services => _services;
    public IReadOnlyCollection<StaffSchedule> Schedules => _schedules;

    public StaffDetails Details => new(FirstName, LastName, DisplayName, Email, Phone, Bio, PrimaryLocationId, IsBookableOnline, DisplayOrder);

    public static StaffMember Create(
        string firstName,
        string lastName,
        string? displayName,
        string? email,
        string? phone,
        long? primaryLocationId,
        DateTimeOffset nowUtc) =>
        Create(new StaffDetails(firstName, lastName, displayName, email, phone, PrimaryLocationId: primaryLocationId), nowUtc);

    public static StaffMember Create(StaffDetails details, DateTimeOffset nowUtc)
    {
        var staff = new StaffMember { PublicId = PublicIds.NewUlid(nowUtc), IsActive = true };
        staff.Update(details);
        return staff;
    }

    public void Update(StaffDetails details)
    {
        ArgumentNullException.ThrowIfNull(details);
        FirstName = Text.Required(details.FirstName, MaxNameLength, "staff.first_name", "First name");
        LastName = Text.Optional(details.LastName, MaxNameLength, "staff.last_name", "Last name") ?? string.Empty;
        DisplayName = Text.Optional(details.DisplayName, MaxDisplayNameLength, "staff.display_name", "Display name") ?? FirstName;
        Email = string.IsNullOrWhiteSpace(details.Email) ? null : EmailAddress.Normalize(details.Email, "staff.email");
        Phone = Text.Optional(details.Phone, MaxPhoneLength, "staff.phone", "Phone");
        Bio = Text.Optional(details.Bio, MaxBioLength, "staff.bio", "Bio");
        PrimaryLocationId = details.PrimaryLocationId;
        IsBookableOnline = details.IsBookableOnline;
        DisplayOrder = details.DisplayOrder;
    }

    public void Activate() => IsActive = true;

    /// <summary>
    /// Takes the person off the calendar. Bookings, schedules and history stay (BR-14). The caller must
    /// first have shown that no future booking is left on them; this object cannot see bookings.
    /// </summary>
    public void Deactivate() => IsActive = false;

    /// <summary>FR-3.5: this staff member performs the service, on its standard terms. Idempotent.</summary>
    public void AssignService(long serviceId)
    {
        if (serviceId <= 0)
        {
            throw new DomainException("staff.service", "A service id is a positive key.");
        }

        if (_services.All(s => s.ServiceId != serviceId))
        {
            _services.Add(new StaffService(serviceId));
        }
    }

    /// <summary>FR-3.5: this staff member performs exactly these services, on these terms.</summary>
    public void SetServices(IReadOnlyCollection<ServiceAssignment> assignments)
    {
        if (assignments.Select(a => a.ServiceId).Distinct().Count() != assignments.Count)
        {
            throw new DomainException("staff.service_duplicate", "Each service may be listed once.");
        }

        _services.RemoveAll(s => assignments.All(a => a.ServiceId != s.ServiceId));
        foreach (var assignment in assignments)
        {
            AssignService(assignment.ServiceId);
            _services.Single(s => s.ServiceId == assignment.ServiceId).SetOverrides(assignment);
        }
    }

    /// <summary>FR-3.6: a recurring weekly working block, effective from a local date, open-ended.</summary>
    public void AddWeeklySchedule(long locationId, DayOfWeek day, TimeOnly start, TimeOnly end, DateOnly effectiveFrom) =>
        _schedules.Add(StaffSchedule.Create(locationId, new WeeklyBlock(day, start, end), effectiveFrom, effectiveTo: null));

    /// <summary>
    /// FR-3.6: replaces the weekly pattern at one location from <paramref name="effectiveFrom"/> on, WITHOUT
    /// rewriting history: the pattern in force is ended the day before, not edited, so any earlier date still
    /// resolves to the hours that applied then. With an <paramref name="effectiveTo"/> the change is
    /// temporary (Ramadan hours, exam season) and the pattern it interrupts resumes the day after.
    /// No blocks = does not work there in that period.
    /// </summary>
    /// <param name="today">Today at the location. A change may not start earlier: that would rewrite the past.</param>
    public void ChangeWeeklySchedule(long locationId, IReadOnlyCollection<WeeklyBlock> blocks, DateOnly effectiveFrom, DateOnly? effectiveTo, DateOnly today)
    {
        LocalTime.EnsurePlausible(effectiveFrom, "schedule.effective_from");
        if (effectiveFrom < today)
        {
            throw new DomainException("schedule.effective_from_past", "A schedule change starts today or later, so past calendars stay as they were.");
        }

        if (effectiveTo is { } end)
        {
            LocalTime.EnsurePlausible(end, "schedule.effective_to");
            if (end < effectiveFrom)
            {
                throw new DomainException("schedule.effective_range", "The last day of a schedule cannot be before its first.");
            }
        }

        var added = blocks.Select(b => StaffSchedule.Create(locationId, b, effectiveFrom, effectiveTo)).ToList();
        EnsureNoOverlap(blocks);

        foreach (var current in _schedules.Where(s => s.LocationId == locationId && s.IsActive && s.Touches(effectiveFrom, effectiveTo)).ToList())
        {
            if (effectiveTo is { } last && (current.EffectiveTo is null || current.EffectiveTo > last))
            {
                added.Add(current.ResumedFrom(last.AddDays(1)));
            }

            if (current.EffectiveFrom < effectiveFrom)
            {
                current.EndOn(effectiveFrom.AddDays(-1));
            }
            else
            {
                _schedules.Remove(current); // never took effect: there is no history to keep
            }
        }

        _schedules.AddRange(added);
    }

    /// <summary>
    /// The local working hours on one date at one location, from the pattern in force ON THAT DATE.
    /// Breaks, time off and opening hours are separate inputs of the availability engine.
    /// Requires <see cref="Schedules"/> to be loaded.
    /// </summary>
    public IReadOnlyList<LocalTimeRange> WorkingHoursOn(DateOnly date, long locationId) =>
        _schedules
            .Where(s => s.LocationId == locationId && s.IsActive && s.Weekly().AppliesOn(date))
            .OrderBy(s => s.StartTime)
            .Select(s => new LocalTimeRange(s.StartTime, s.EndTime))
            .ToList();

    /// <summary>
    /// True when the whole local interval lies inside working hours at that location, by the pattern in force on
    /// that date (BR-04). Blocks that touch (9 to 1, 1 to 5) are one stretch. Working blocks end within their
    /// day, so an interval that runs past midnight is never inside them.
    /// </summary>
    public bool WorksThroughout(long locationId, DateTime startLocal, DateTime endLocal)
    {
        if (endLocal <= startLocal || startLocal.Date != endLocal.Date)
        {
            return false;
        }

        var (covered, end) = (TimeOnly.FromDateTime(startLocal), TimeOnly.FromDateTime(endLocal));
        foreach (var block in WorkingHoursOn(DateOnly.FromDateTime(startLocal), locationId))
        {
            if (block.Start <= covered && block.End > covered)
            {
                covered = block.End;
            }
        }

        return covered >= end;
    }

    private static void EnsureNoOverlap(IEnumerable<WeeklyBlock> blocks)
    {
        foreach (var day in blocks.GroupBy(b => b.Day))
        {
            var ordered = day.OrderBy(b => b.Start).ToList();
            for (var i = 1; i < ordered.Count; i++)
            {
                if (ordered[i].Start < ordered[i - 1].End)
                {
                    throw new DomainException("schedule.overlap", $"{day.Key}: working blocks may not overlap.");
                }
            }
        }
    }
}

/// <summary>Who performs what (FR-3.5); optional per-staff duration and price overrides.</summary>
public sealed class StaffService : AuditableEntity, IAffectsAvailability
{
    private readonly List<StaffServiceVariant> _variantOverrides = [];

    private StaffService()
    {
    }

    internal StaffService(long serviceId) => ServiceId = serviceId;

    public long TenantId { get; set; }
    public long StaffMemberId { get; private set; }
    public long ServiceId { get; private set; }

    /// <summary>Null = the service's own duration. Applies when the service has no variants.</summary>
    public int? DurationOverrideMinutes { get; private set; }

    /// <summary>Null = the service's own price. Applies when the service has no variants.</summary>
    public decimal? PriceOverride { get; private set; }

    /// <summary>The same two overrides per variant: "45 minutes instead of 30" says nothing about the long version.</summary>
    public IReadOnlyCollection<StaffServiceVariant> VariantOverrides => _variantOverrides;

    internal void SetOverrides(ServiceAssignment assignment)
    {
        Validate(assignment.DurationOverrideMinutes, assignment.PriceOverride);

        var wanted = (assignment.Variants ?? []).Where(v => v.DurationOverrideMinutes is not null || v.PriceOverride is not null).ToList();
        if (wanted.Select(v => v.ServiceVariantId).Distinct().Count() != wanted.Count)
        {
            throw new DomainException("staff.variant_duplicate", "Each variant may be listed once.");
        }

        wanted.ForEach(v => Validate(v.DurationOverrideMinutes, v.PriceOverride));

        DurationOverrideMinutes = assignment.DurationOverrideMinutes;
        PriceOverride = assignment.PriceOverride;

        _variantOverrides.RemoveAll(o => wanted.All(v => v.ServiceVariantId != o.ServiceVariantId));
        foreach (var variant in wanted)
        {
            var row = _variantOverrides.SingleOrDefault(o => o.ServiceVariantId == variant.ServiceVariantId);
            if (row is null)
            {
                row = new StaffServiceVariant(variant.ServiceVariantId);
                _variantOverrides.Add(row);
            }

            row.Set(variant.DurationOverrideMinutes, variant.PriceOverride);
        }
    }

    private static void Validate(int? duration, decimal? price)
    {
        if (duration is { } minutes)
        {
            Service.ValidateDuration(minutes, "staff.duration_override");
        }

        if (price is { } amount)
        {
            Service.ValidatePrice(amount, "staff.price_override");
        }
    }
}

/// <summary>One staff member's duration and price for one variant of a service they perform.</summary>
public sealed class StaffServiceVariant : AuditableEntity, IAffectsAvailability
{
    private StaffServiceVariant()
    {
    }

    internal StaffServiceVariant(long serviceVariantId) => ServiceVariantId = serviceVariantId;

    public long TenantId { get; set; }
    public long StaffServiceId { get; private set; }
    public long ServiceVariantId { get; private set; }
    public int? DurationOverrideMinutes { get; private set; }
    public decimal? PriceOverride { get; private set; }

    internal void Set(int? durationMinutes, decimal? price)
    {
        DurationOverrideMinutes = durationMinutes;
        PriceOverride = price;
    }
}

/// <summary>
/// One recurring weekly working block (FR-3.6), in LOCAL wall-clock time at its location (BR-05).
/// Effective dating means a schedule change never rewrites history: the row in force is ended and a new
/// one starts, so last month's calendar still renders with last month's hours.
/// </summary>
public sealed class StaffSchedule : AuditableEntity, IAffectsAvailability
{
    private StaffSchedule()
    {
    }

    public long TenantId { get; set; }
    public long StaffMemberId { get; private set; }
    public long LocationId { get; private set; }
    public DayOfWeek DayOfWeek { get; private set; }
    public TimeOnly StartTime { get; private set; }
    public TimeOnly EndTime { get; private set; }

    /// <summary>First local date the block applies, inclusive.</summary>
    public DateOnly EffectiveFrom { get; private set; }

    /// <summary>Last local date the block applies, inclusive. Null = open-ended.</summary>
    public DateOnly? EffectiveTo { get; private set; }

    public bool IsActive { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    internal static StaffSchedule Create(long locationId, WeeklyBlock block, DateOnly effectiveFrom, DateOnly? effectiveTo)
    {
        if (locationId <= 0)
        {
            throw new DomainException("schedule.location", "A location id is a positive key.");
        }

        LocalTime.EnsureDay(block.Day, "schedule.day");
        LocalTime.EnsureOrder(block.Start, block.End, "schedule.order", $"{block.Day}: the end of a working block must be after its start.");

        return new StaffSchedule
        {
            LocationId = locationId,
            DayOfWeek = block.Day,
            StartTime = block.Start,
            EndTime = block.End,
            EffectiveFrom = effectiveFrom,
            EffectiveTo = effectiveTo,
            IsActive = true,
        };
    }

    /// <summary>True when the block is effective on any day from <paramref name="from"/> to <paramref name="to"/> (null = no end).</summary>
    internal bool Touches(DateOnly from, DateOnly? to) =>
        (to is null || EffectiveFrom <= to) && (EffectiveTo is null || EffectiveTo >= from);

    internal WeeklyHours Weekly() => new(DayOfWeek, new LocalTimeRange(StartTime, EndTime), EffectiveFrom, EffectiveTo);

    internal void EndOn(DateOnly lastDay) => EffectiveTo = lastDay;

    internal StaffSchedule ResumedFrom(DateOnly firstDay) =>
        Create(LocationId, new WeeklyBlock(DayOfWeek, StartTime, EndTime), firstDay, EffectiveTo);
}
