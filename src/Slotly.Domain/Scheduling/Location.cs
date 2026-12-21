using Slotly.Domain.Common;
using Slotly.Shared.Ids;

namespace Slotly.Domain.Scheduling;

/// <summary>
/// A place where the business serves customers (FR-3.1). Carries its own IANA time zone, which may differ
/// from the tenant's (BR-05, BR-06, spec §2.4): every local rule below it is read in this zone.
/// <para>
/// Phase 2 creates the default location at signup with only what the booking page needs; the location
/// editor (addresses, holidays, map pin) arrives in phase 3.
/// </para>
/// </summary>
public sealed class Location : AuditableEntity, ITenantEntity
{
    public const int MaxNameLength = 150;
    public const int MaxAddressLength = 200;
    public const int MaxCityLength = 100;
    public const int MaxPhoneLength = 32;

    private readonly List<BusinessHours> _hours = [];

    private Location()
    {
    }

    public long TenantId { get; set; }
    public string PublicId { get; private set; } = null!;
    public string Name { get; private set; } = null!;
    public string? AddressLine1 { get; private set; }
    public string? AddressLine2 { get; private set; }
    public string? City { get; private set; }
    public string? Phone { get; private set; }

    /// <summary>IANA id. Business hours and staff schedules at this location are wall-clock times in this zone.</summary>
    public string TimeZoneId { get; private set; } = null!;

    public bool IsActive { get; private set; }
    public int DisplayOrder { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    public IReadOnlyCollection<BusinessHours> Hours => _hours;

    public static Location Create(string name, string timeZoneId, string? phone, DateTimeOffset nowUtc) => new()
    {
        PublicId = PublicIds.NewUlid(nowUtc),
        Name = Text.Required(name, MaxNameLength, "location.name", "Location name"),
        TimeZoneId = IanaTimeZone.Validate(timeZoneId),
        Phone = Text.Optional(phone, MaxPhoneLength, "location.phone", "Phone"),
        IsActive = true,
        DisplayOrder = 0,
    };

    /// <summary>
    /// Replaces the weekly opening hours. Every day of the week gets a row: days not listed are closed.
    /// Times are LOCAL wall-clock times in <see cref="TimeZoneId"/> (BR-05), never UTC or an offset.
    /// </summary>
    public void SetWeeklyHours(IEnumerable<(DayOfWeek Day, TimeOnly Open, TimeOnly Close)> openDays)
    {
        var open = openDays.ToList();
        if (open.Select(d => d.Day).Distinct().Count() != open.Count)
        {
            throw new DomainException("location.hours_duplicate_day", "Each day may appear once in the opening hours.");
        }

        _hours.Clear();
        foreach (var day in Enum.GetValues<DayOfWeek>())
        {
            var match = open.Where(o => o.Day == day).Select(o => ((TimeOnly, TimeOnly)?)(o.Open, o.Close)).SingleOrDefault();
            _hours.Add(match is { } hours ? BusinessHours.Open(day, hours.Item1, hours.Item2) : BusinessHours.Closed(day));
        }
    }
}

/// <summary>
/// Opening hours of a location for one day of the week (FR-3.1). <c>TIME</c> columns holding LOCAL
/// wall-clock time (BR-05): "opens at 9am" means 9am local in summer and in winter.
/// </summary>
public sealed class BusinessHours : AuditableEntity, ITenantEntity
{
    private BusinessHours()
    {
    }

    public long TenantId { get; set; }
    public long LocationId { get; private set; }
    public DayOfWeek DayOfWeek { get; private set; }
    public TimeOnly? OpenTime { get; private set; }
    public TimeOnly? CloseTime { get; private set; }
    public bool IsClosed { get; private set; }

    public static BusinessHours Open(DayOfWeek day, TimeOnly open, TimeOnly close)
    {
        if (close <= open)
        {
            throw new DomainException("location.hours_order", $"{day}: closing time must be after opening time.");
        }

        return new BusinessHours { DayOfWeek = day, OpenTime = open, CloseTime = close, IsClosed = false };
    }

    public static BusinessHours Closed(DayOfWeek day) => new() { DayOfWeek = day, IsClosed = true };
}
