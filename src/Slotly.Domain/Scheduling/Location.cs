using Slotly.Domain.Common;
using Slotly.Domain.Scheduling.Availability;
using Slotly.Shared.Ids;

namespace Slotly.Domain.Scheduling;

/// <summary>The editable facts of a location. Use <c>location.Details with { ... }</c> to change some of them.</summary>
public sealed record LocationDetails(
    string? Name,
    string? TimeZoneId,
    string? AddressLine1 = null,
    string? AddressLine2 = null,
    string? City = null,
    string? Phone = null,
    decimal? Latitude = null,
    decimal? Longitude = null,
    int DisplayOrder = 0);

/// <summary>
/// A place where the business serves customers (FR-3.1). Carries its own IANA time zone, which MAY DIFFER
/// from the tenant's (BR-05, BR-06, spec §2.4): every local rule below it is read in this zone.
/// Locations are deactivated, never deleted.
/// </summary>
public sealed class Location : AuditableEntity, IAffectsAvailability
{
    public const int MaxNameLength = 150;
    public const int MaxAddressLength = 200;
    public const int MaxCityLength = 100;
    public const int MaxPhoneLength = 32;

    private readonly List<BusinessHours> _hours = [];
    private readonly List<LocationHoliday> _holidays = [];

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

    public decimal? Latitude { get; private set; }
    public decimal? Longitude { get; private set; }
    public bool IsActive { get; private set; }
    public int DisplayOrder { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    public IReadOnlyCollection<BusinessHours> Hours => _hours;
    public IReadOnlyCollection<LocationHoliday> Holidays => _holidays;

    public LocationDetails Details => new(Name, TimeZoneId, AddressLine1, AddressLine2, City, Phone, Latitude, Longitude, DisplayOrder);

    public static Location Create(string name, string timeZoneId, string? phone, DateTimeOffset nowUtc) =>
        Create(new LocationDetails(name, timeZoneId, Phone: phone), nowUtc);

    public static Location Create(LocationDetails details, DateTimeOffset nowUtc)
    {
        var location = new Location { PublicId = PublicIds.NewUlid(nowUtc), IsActive = true };
        location.Update(details);
        return location;
    }

    public void Update(LocationDetails details)
    {
        ArgumentNullException.ThrowIfNull(details);

        if (details.Latitude is null != details.Longitude is null
            || details.Latitude is < -90 or > 90
            || details.Longitude is < -180 or > 180)
        {
            throw new DomainException("location.coordinates", "A map pin needs both a latitude (-90 to 90) and a longitude (-180 to 180).");
        }

        Name = Text.Required(details.Name, MaxNameLength, "location.name", "Location name");
        TimeZoneId = IanaTimeZone.Validate(details.TimeZoneId);
        AddressLine1 = Text.Optional(details.AddressLine1, MaxAddressLength, "location.address", "Address line 1");
        AddressLine2 = Text.Optional(details.AddressLine2, MaxAddressLength, "location.address", "Address line 2");
        City = Text.Optional(details.City, MaxCityLength, "location.city", "City");
        Phone = Text.Optional(details.Phone, MaxPhoneLength, "location.phone", "Phone");
        Latitude = details.Latitude;
        Longitude = details.Longitude;
        DisplayOrder = details.DisplayOrder;
    }

    public void Activate() => IsActive = true;

    public void Deactivate() => IsActive = false;

    /// <summary>
    /// Sets the weekly opening hours. Every day of the week has a row: days not listed are closed.
    /// Times are LOCAL wall-clock times in <see cref="TimeZoneId"/> (BR-05), never UTC or an offset.
    /// </summary>
    public void SetWeeklyHours(IEnumerable<(DayOfWeek Day, TimeOnly Open, TimeOnly Close)> openDays)
    {
        var open = openDays.ToList();
        if (open.Select(d => d.Day).Distinct().Count() != open.Count)
        {
            throw new DomainException("location.hours_duplicate_day", "Each day may appear once in the opening hours.");
        }

        foreach (var (day, start, end) in open)
        {
            LocalTime.EnsureDay(day, "location.hours_day");
            LocalTime.EnsureOrder(start, end, "location.hours_order", $"{day}: closing time must be after opening time.");
        }

        foreach (var day in Enum.GetValues<DayOfWeek>())
        {
            var row = _hours.SingleOrDefault(h => h.DayOfWeek == day);
            if (row is null)
            {
                row = new BusinessHours(day);
                _hours.Add(row);
            }

            row.Set(open.Where(o => o.Day == day).Select(o => (LocalTimeRange?)new LocalTimeRange(o.Open, o.Close)).SingleOrDefault());
        }
    }

    /// <summary>
    /// Closes this location, and only this one, on a date: all day when <paramref name="closed"/> is null,
    /// otherwise for that part of the day.
    /// </summary>
    public LocationHoliday AddHoliday(DateOnly date, string? name, LocalTimeRange? closed, DateTimeOffset nowUtc)
    {
        var holiday = LocationHoliday.Create(date, name, closed, nowUtc);
        if (_holidays.Any(h => h.HolidayDate == date && (h.IsFullDay || holiday.IsFullDay)))
        {
            throw new DomainException("holiday.duplicate", $"{date:yyyy-MM-dd} already has a closure here. Remove it first.");
        }

        _holidays.Add(holiday);
        return holiday;
    }

    /// <summary>
    /// The local opening hours on one date: that weekday's hours less any holiday closure. Empty = closed.
    /// Requires <see cref="Hours"/> and <see cref="Holidays"/> to be loaded.
    /// </summary>
    public IReadOnlyList<LocalTimeRange> OpeningHoursOn(DateOnly date)
    {
        IReadOnlyList<LocalTimeRange> open = _hours
            .Where(h => h.DayOfWeek == date.DayOfWeek && !h.IsClosed)
            .Select(h => new LocalTimeRange(h.OpenTime!.Value, h.CloseTime!.Value))
            .ToList();

        foreach (var holiday in _holidays.Where(h => h.HolidayDate == date))
        {
            open = holiday.IsFullDay
                ? []
                : LocalTimeRange.Subtract(open, new LocalTimeRange(holiday.StartTime!.Value, holiday.EndTime!.Value));
        }

        return open;
    }
}

/// <summary>
/// Opening hours of a location for one day of the week (FR-3.1). <c>TIME</c> columns holding LOCAL
/// wall-clock time (BR-05): "opens at 9am" means 9am local in summer and in winter.
/// </summary>
public sealed class BusinessHours : AuditableEntity, IAffectsAvailability
{
    private BusinessHours()
    {
    }

    internal BusinessHours(DayOfWeek day)
    {
        DayOfWeek = day;
        IsClosed = true;
    }

    public long TenantId { get; set; }
    public long LocationId { get; private set; }
    public DayOfWeek DayOfWeek { get; private set; }
    public TimeOnly? OpenTime { get; private set; }
    public TimeOnly? CloseTime { get; private set; }
    public bool IsClosed { get; private set; }

    internal void Set(LocalTimeRange? open)
    {
        OpenTime = open?.Start;
        CloseTime = open?.End;
        IsClosed = open is null;
    }
}

/// <summary>
/// A closure of ONE location on one date (FR-3.1): the whole day, or the local hours from
/// <see cref="StartTime"/> to <see cref="EndTime"/>. Other locations are unaffected.
/// </summary>
public sealed class LocationHoliday : AuditableEntity, IAffectsAvailability
{
    public const int MaxNameLength = 120;

    private LocationHoliday()
    {
    }

    public long TenantId { get; set; }
    public string PublicId { get; private set; } = null!;
    public long LocationId { get; private set; }

    /// <summary>The date in the location's own calendar.</summary>
    public DateOnly HolidayDate { get; private set; }

    public string Name { get; private set; } = null!;
    public bool IsFullDay { get; private set; }

    /// <summary>Local time the closure starts. Null for a full day.</summary>
    public TimeOnly? StartTime { get; private set; }

    /// <summary>Local time the closure ends. Null for a full day.</summary>
    public TimeOnly? EndTime { get; private set; }

    internal static LocationHoliday Create(DateOnly date, string? name, LocalTimeRange? closed, DateTimeOffset nowUtc)
    {
        LocalTime.EnsurePlausible(date, "holiday.date");
        if (closed is { } hours)
        {
            LocalTime.EnsureOrder(hours.Start, hours.End, "holiday.order", "The closure must end after it starts.");
        }

        return new LocationHoliday
        {
            PublicId = PublicIds.NewUlid(nowUtc),
            HolidayDate = date,
            Name = Text.Required(name, MaxNameLength, "holiday.name", "Holiday name"),
            IsFullDay = closed is null,
            StartTime = closed?.Start,
            EndTime = closed?.End,
        };
    }
}
