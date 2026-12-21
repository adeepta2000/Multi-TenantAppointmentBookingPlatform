using Slotly.Domain.Common;
using Slotly.Shared.Ids;

namespace Slotly.Domain.Scheduling;

/// <summary>
/// A bookable person (FR-3.4). Bookable with or without a login: <c>TenantUsers.StaffMemberId</c> is an
/// optional link. Staff are deactivated, never deleted, so their bookings survive (BR-14).
/// </summary>
public sealed class StaffMember : AuditableEntity, ITenantEntity
{
    public const int MaxNameLength = 100;
    public const int MaxDisplayNameLength = 120;
    public const int MaxPhoneLength = 32;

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
    public long? PrimaryLocationId { get; private set; }
    public bool IsBookableOnline { get; private set; }
    public bool IsActive { get; private set; }
    public int DisplayOrder { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    public IReadOnlyCollection<StaffService> Services => _services;
    public IReadOnlyCollection<StaffSchedule> Schedules => _schedules;

    public static StaffMember Create(
        string firstName,
        string lastName,
        string? displayName,
        string? email,
        string? phone,
        long? primaryLocationId,
        DateTimeOffset nowUtc)
    {
        var first = Text.Required(firstName, MaxNameLength, "staff.first_name", "First name");
        return new StaffMember
        {
            PublicId = PublicIds.NewUlid(nowUtc),
            FirstName = first,
            LastName = Text.Optional(lastName, MaxNameLength, "staff.last_name", "Last name") ?? string.Empty,
            DisplayName = Text.Optional(displayName, MaxDisplayNameLength, "staff.display_name", "Display name") ?? first,
            Email = email is null ? null : EmailAddress.Normalize(email, "staff.email"),
            Phone = Text.Optional(phone, MaxPhoneLength, "staff.phone", "Phone"),
            PrimaryLocationId = primaryLocationId,
            IsBookableOnline = true,
            IsActive = true,
        };
    }

    /// <summary>FR-3.5: this staff member performs the service. Idempotent.</summary>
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

    /// <summary>FR-3.6: a recurring weekly working block, effective from a local date, open-ended.</summary>
    public void AddWeeklySchedule(long locationId, DayOfWeek day, TimeOnly start, TimeOnly end, DateOnly effectiveFrom) =>
        _schedules.Add(StaffSchedule.Create(locationId, day, start, end, effectiveFrom));
}

/// <summary>Who performs what (FR-3.5); optional per-staff duration and price overrides.</summary>
public sealed class StaffService : AuditableEntity, ITenantEntity
{
    private StaffService()
    {
    }

    internal StaffService(long serviceId) => ServiceId = serviceId;

    public long TenantId { get; set; }
    public long StaffMemberId { get; private set; }
    public long ServiceId { get; private set; }
    public int? DurationOverrideMinutes { get; private set; }
    public decimal? PriceOverride { get; private set; }
}

/// <summary>
/// One recurring weekly working block (FR-3.6), in LOCAL wall-clock time at its location (BR-05).
/// Effective dating means a schedule change never rewrites history.
/// </summary>
public sealed class StaffSchedule : AuditableEntity, ITenantEntity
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
    public DateOnly EffectiveFrom { get; private set; }

    /// <summary>Null = open-ended.</summary>
    public DateOnly? EffectiveTo { get; private set; }

    public bool IsActive { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    internal static StaffSchedule Create(long locationId, DayOfWeek day, TimeOnly start, TimeOnly end, DateOnly effectiveFrom)
    {
        if (locationId <= 0)
        {
            throw new DomainException("schedule.location", "A location id is a positive key.");
        }

        if (!Enum.IsDefined(day))
        {
            throw new DomainException("schedule.day", "Unknown day of the week.");
        }

        if (end <= start)
        {
            throw new DomainException("schedule.order", $"{day}: the end of a working block must be after its start.");
        }

        return new StaffSchedule
        {
            LocationId = locationId,
            DayOfWeek = day,
            StartTime = start,
            EndTime = end,
            EffectiveFrom = effectiveFrom,
            IsActive = true,
        };
    }
}
