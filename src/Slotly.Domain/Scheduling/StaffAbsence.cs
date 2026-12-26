using Slotly.Domain.Common;
using Slotly.Domain.Scheduling.Availability;
using Slotly.Shared.Ids;

namespace Slotly.Domain.Scheduling;

public enum TimeOffStatus : byte
{
    /// <summary>Waiting for a manager. Does not block bookings.</summary>
    Requested = 1,

    /// <summary>Blocks the staff member's calendar.</summary>
    Approved = 2,

    Rejected = 3,
}

/// <summary>
/// A pause in a staff member's working day (FR-3.7), in LOCAL wall-clock time (BR-05). Either recurring on
/// one weekday (a daily lunch is one row per working day; Friday prayer is one row) or one-off on one date.
/// </summary>
public sealed class StaffBreak : AuditableEntity, IAffectsAvailability
{
    public const int MaxNameLength = 100;

    private StaffBreak()
    {
    }

    public long TenantId { get; set; }
    public string PublicId { get; private set; } = null!;
    public long StaffMemberId { get; private set; }

    /// <summary>Set for a recurring break, null for a one-off.</summary>
    public DayOfWeek? DayOfWeek { get; private set; }

    /// <summary>Set for a one-off break, null for a recurring one.</summary>
    public DateOnly? SpecificDate { get; private set; }

    public TimeOnly StartTime { get; private set; }
    public TimeOnly EndTime { get; private set; }
    public string Name { get; private set; } = null!;
    public bool IsRecurring { get; private set; }

    public static StaffBreak Recurring(long staffMemberId, DayOfWeek day, TimeOnly start, TimeOnly end, string? name, DateTimeOffset nowUtc)
    {
        LocalTime.EnsureDay(day, "break.day");
        var row = Create(staffMemberId, start, end, name, nowUtc);
        row.DayOfWeek = day;
        row.IsRecurring = true;
        return row;
    }

    public static StaffBreak OneOff(long staffMemberId, DateOnly date, TimeOnly start, TimeOnly end, string? name, DateTimeOffset nowUtc)
    {
        LocalTime.EnsurePlausible(date, "break.date");
        var row = Create(staffMemberId, start, end, name, nowUtc);
        row.SpecificDate = date;
        return row;
    }

    public bool AppliesOn(DateOnly date) => IsRecurring ? DayOfWeek == date.DayOfWeek : SpecificDate == date;

    private static StaffBreak Create(long staffMemberId, TimeOnly start, TimeOnly end, string? name, DateTimeOffset nowUtc)
    {
        LocalTime.EnsureOrder(start, end, "break.order", "A break must end after it starts.");
        return new StaffBreak
        {
            PublicId = PublicIds.NewUlid(nowUtc),
            StaffMemberId = staffMemberId,
            StartTime = start,
            EndTime = end,
            Name = Text.Required(name, MaxNameLength, "break.name", "Break name"),
        };
    }
}

/// <summary>
/// Time off (FR-3.8): a range of LOCAL date-times, half-open <c>[start, end)</c>. An all-day range runs from
/// midnight on the first day to midnight after the last. The values are wall-clock readings with no zone,
/// read in the zone of whichever location's calendar is being computed, so a day off is that whole local
/// day on either side of a DST change.
/// </summary>
public sealed class StaffTimeOff : AuditableEntity, IAffectsAvailability
{
    public const int MaxReasonLength = 300;
    public const int MaxNotesLength = 1000;

    private StaffTimeOff()
    {
    }

    public long TenantId { get; set; }
    public string PublicId { get; private set; } = null!;
    public long StaffMemberId { get; private set; }

    /// <summary>Local wall-clock start, inclusive. <see cref="DateTimeKind.Unspecified"/>: not an instant.</summary>
    public DateTime StartDateTimeLocal { get; private set; }

    /// <summary>Local wall-clock end, exclusive. <see cref="DateTimeKind.Unspecified"/>: not an instant.</summary>
    public DateTime EndDateTimeLocal { get; private set; }

    public bool IsAllDay { get; private set; }
    public string? Reason { get; private set; }
    public TimeOffStatus Status { get; private set; }

    /// <summary>Who decided the request, whichever way it went. Null while it waits, or when it needed no approval.</summary>
    public long? ApprovedById { get; private set; }

    /// <summary>The manager's note on the decision.</summary>
    public string? Notes { get; private set; }

    public byte[] RowVersion { get; private set; } = [];

    /// <summary>The first and last local calendar days it touches.</summary>
    public DateOnly FirstDay => DateOnly.FromDateTime(StartDateTimeLocal);

    public DateOnly LastDay => DateOnly.FromDateTime(EndDateTimeLocal.AddTicks(-1));

    /// <summary>Only approved time off takes the staff member off the calendar.</summary>
    public bool BlocksCalendar => Status == TimeOffStatus.Approved;

    /// <param name="hours">Null = all day, from the first day to the last inclusive. Otherwise the time it starts on the first day and ends on the last.</param>
    /// <param name="requiresApproval">False when a manager enters it, or the business has switched approval off.</param>
    public static StaffTimeOff Create(
        long staffMemberId,
        DateOnly firstDay,
        DateOnly lastDay,
        (TimeOnly Start, TimeOnly End)? hours,
        string? reason,
        bool requiresApproval,
        DateTimeOffset nowUtc)
    {
        LocalTime.EnsurePlausible(firstDay, "time_off.dates");
        LocalTime.EnsurePlausible(lastDay, "time_off.dates");

        var start = firstDay.ToDateTime(hours?.Start ?? TimeOnly.MinValue);
        var end = hours is { } h ? lastDay.ToDateTime(h.End) : lastDay.AddDays(1).ToDateTime(TimeOnly.MinValue);
        if (end <= start)
        {
            throw new DomainException("time_off.order", "Time off must end after it starts.");
        }

        return new StaffTimeOff
        {
            PublicId = PublicIds.NewUlid(nowUtc),
            StaffMemberId = staffMemberId,
            StartDateTimeLocal = start,
            EndDateTimeLocal = end,
            IsAllDay = hours is null,
            Reason = Text.Optional(reason, MaxReasonLength, "time_off.reason", "Reason"),
            Status = requiresApproval ? TimeOffStatus.Requested : TimeOffStatus.Approved,
        };
    }

    public void Approve(long? byUserId, string? notes) => Decide(TimeOffStatus.Approved, byUserId, notes);

    public void Reject(long? byUserId, string? notes) => Decide(TimeOffStatus.Rejected, byUserId, notes);

    private void Decide(TimeOffStatus status, long? byUserId, string? notes)
    {
        if (Status != TimeOffStatus.Requested)
        {
            throw new DomainException("time_off.already_decided", $"This time off is already {Status.ToString().ToLowerInvariant()}.");
        }

        Status = status;
        ApprovedById = byUserId;
        Notes = Text.Optional(notes, MaxNotesLength, "time_off.notes", "Notes");
    }
}
