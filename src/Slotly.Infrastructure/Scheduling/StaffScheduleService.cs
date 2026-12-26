using Microsoft.EntityFrameworkCore;
using Slotly.Application.Bookings;
using Slotly.Application.Common;
using Slotly.Application.Scheduling;
using Slotly.Domain.Common;
using Slotly.Domain.Scheduling;
using Slotly.Domain.Tenancy;
using Slotly.Infrastructure.Persistence;

namespace Slotly.Infrastructure.Scheduling;

/// <summary>
/// When each person works: effective-dated weekly schedules (FR-3.6), breaks (FR-3.7) and time off with its
/// optional approval (FR-3.8). All of it is local wall-clock time (BR-05); nothing here converts to UTC.
/// </summary>
public sealed class StaffScheduleService(SlotlyDbContext db, StaffAccess access, IStaffBookingReader bookings, TimeProvider clock)
{
    public const string TimeOffApprovalSetting = "staff.timeOffRequiresApproval";

    // ---- Weekly schedule -------------------------------------------------------------------------

    /// <summary>Every block, past and planned; or with <paramref name="date"/> only the pattern in force on that local date.</summary>
    public async Task<Result<IReadOnlyList<WorkingBlockView>>> GetScheduleAsync(string id, DateOnly? date, CancellationToken ct)
    {
        if (await access.Visible().AsNoTracking().ByPublicIdAsync(id, ct) is not { } staff)
        {
            return Result<IReadOnlyList<WorkingBlockView>>.NotFound();
        }

        return Result<IReadOnlyList<WorkingBlockView>>.Ok(await BlocksAsync(staff.Id, date, ct));
    }

    /// <summary>
    /// The bookings a change would leave outside working hours (§4.5), earliest first, without changing anything.
    /// The change is checked as strictly as if it were saved.
    /// </summary>
    public async Task<Result<IReadOnlyList<AffectedBooking>>> CheckScheduleAsync(string id, ChangeScheduleRequest request, CancellationToken ct)
    {
        var applied = await ApplyScheduleAsync(db.StaffMembers.AsNoTracking(), id, request, ct); // untracked: never written
        return applied.IsOk
            ? Result<IReadOnlyList<AffectedBooking>>.Ok(applied.Value!.OutsideNewHours)
            : applied.FailureAs<IReadOnlyList<AffectedBooking>>();
    }

    /// <summary>
    /// Changes the pattern at one location from a date on. Earlier dates keep the hours they had. While a booking
    /// falls outside the new hours and the caller has not acknowledged that very booking, nothing changes and all
    /// of them are returned: a booking made after the warning was shown is not slipped past the person saving.
    /// </summary>
    public async Task<Result<ScheduleChange>> ChangeScheduleAsync(string id, ChangeScheduleRequest request, CancellationToken ct)
    {
        var applied = await ApplyScheduleAsync(db.StaffMembers, id, request, ct);
        if (!applied.IsOk)
        {
            return applied.FailureAs<ScheduleChange>();
        }

        var (staff, outside) = applied.Value!;
        var acknowledged = (request.AcknowledgedBookingIds ?? []).ToHashSet(StringComparer.Ordinal);
        if (outside.Any(b => !acknowledged.Contains(b.Id)))
        {
            return Result<ScheduleChange>.Ok(new ScheduleChange(false, staff.DisplayName, [], outside));
        }

        db.Touch(staff);
        await db.SaveChangesAsync(ct);
        return Result<ScheduleChange>.Ok(new ScheduleChange(true, staff.DisplayName, await BlocksAsync(staff.Id, date: null, ct), outside));
    }

    private sealed record AppliedSchedule(StaffMember Staff, IReadOnlyList<AffectedBooking> OutsideNewHours);

    /// <summary>Applies the change to the loaded staff member, in memory, and finds the bookings it leaves outside.</summary>
    private async Task<Result<AppliedSchedule>> ApplyScheduleAsync(IQueryable<StaffMember> source, string id, ChangeScheduleRequest request, CancellationToken ct)
    {
        var staff = await source.Include(s => s.Schedules).ByPublicIdAsync(id, ct);
        var location = await db.Locations.AsNoTracking().ByPublicIdAsync(request.LocationId, ct);
        if (staff is null || location is null)
        {
            return Result<AppliedSchedule>.NotFound();
        }

        if (request.Blocks is null)
        {
            return Result<AppliedSchedule>.Invalid("schedule.blocks", "Send the whole weekly pattern. An empty list means not working there.");
        }

        var now = clock.GetUtcNow();
        var today = IanaTimeZone.LocalDate(location.TimeZoneId, now);
        var from = request.EffectiveFrom ?? today;
        var blocks = SchedulingSupport.Items(request.Blocks, "schedule.blocks")
            .Select(b => new WeeklyBlock(b.Day, LocalTime.Parse(b.Start, "schedule.time_format"), LocalTime.Parse(b.End, "schedule.time_format")))
            .ToList();
        staff.ChangeWeeklySchedule(location.Id, blocks, from, request.EffectiveTo, today);

        // Compared in the location's local time, like the hours themselves, and with buffers: a clean-up that
        // runs past the end of the day does not fit either (BR-02, BR-04).
        var outside = (await bookings.ListUpcomingAsync(staff.Id, now.UtcDateTime, ct))
            .Where(b => b.LocationId == location.PublicId)
            .Select(b => (Booking: b, Start: IanaTimeZone.ToLocal(location.TimeZoneId, b.OccupiedStartUtc), End: IanaTimeZone.ToLocal(location.TimeZoneId, b.OccupiedEndUtc)))
            .Where(b => DateOnly.FromDateTime(b.Start) >= from && (request.EffectiveTo is not { } to || DateOnly.FromDateTime(b.Start) <= to))
            .Where(b => !staff.WorksThroughout(location.Id, b.Start, b.End))
            .Select(b => b.Booking)
            .ToList();
        return Result<AppliedSchedule>.Ok(new AppliedSchedule(staff, outside));
    }

    // ---- Breaks ----------------------------------------------------------------------------------

    public async Task<Result<IReadOnlyList<BreakView>>> ListBreaksAsync(string id, CancellationToken ct)
    {
        if (await access.Visible().AsNoTracking().ByPublicIdAsync(id, ct) is not { } staff)
        {
            return Result<IReadOnlyList<BreakView>>.NotFound();
        }

        var rows = await db.StaffBreaks.AsNoTracking().Where(b => b.StaffMemberId == staff.Id)
            .OrderBy(b => b.SpecificDate).ThenBy(b => b.DayOfWeek).ThenBy(b => b.StartTime).ToListAsync(ct);
        return Result<IReadOnlyList<BreakView>>.Ok(rows.Select(ToView).ToList());
    }

    /// <summary>One row per weekday for a repeating break, so Friday's lunch can later move without the others.</summary>
    public async Task<Result<IReadOnlyList<BreakView>>> AddBreakAsync(string id, AddBreakRequest request, CancellationToken ct)
    {
        if (await db.StaffMembers.AsNoTracking().ByPublicIdAsync(id, ct) is not { } staff)
        {
            return Result<IReadOnlyList<BreakView>>.NotFound();
        }

        var days = request.Days?.Distinct().ToList() ?? [];
        if (days.Count > 0 == request.Date is not null)
        {
            return Result<IReadOnlyList<BreakView>>.Invalid("break.when", "Give either the weekdays a break repeats on, or the one date it happens.");
        }

        var start = LocalTime.Parse(request.Start, "break.time_format");
        var end = LocalTime.Parse(request.End, "break.time_format");
        var now = clock.GetUtcNow();
        var added = request.Date is { } date
            ? [StaffBreak.OneOff(staff.Id, date, start, end, request.Name, now)]
            : days.Select(d => StaffBreak.Recurring(staff.Id, d, start, end, request.Name, now)).ToList();

        db.StaffBreaks.AddRange(added);
        await db.SaveChangesAsync(ct);
        return Result<IReadOnlyList<BreakView>>.Ok(added.Select(ToView).ToList());
    }

    public async Task<Result<bool>> RemoveBreakAsync(string id, string breakId, CancellationToken ct)
    {
        var staff = await db.StaffMembers.AsNoTracking().ByPublicIdAsync(id, ct);
        var row = staff is null ? null : await db.StaffBreaks.Where(b => b.StaffMemberId == staff.Id).ByPublicIdAsync(breakId, ct);
        if (row is null)
        {
            return Result<bool>.NotFound();
        }

        db.StaffBreaks.Remove(row);
        await db.SaveChangesAsync(ct);
        return Result<bool>.Ok(true);
    }

    // ---- Time off --------------------------------------------------------------------------------

    public async Task<IReadOnlyList<TimeOffView>> ListTimeOffAsync(TimeOffStatus? status, CancellationToken ct)
    {
        var staff = await access.Visible().AsNoTracking().ToDictionaryAsync(s => s.Id, ct);
        var ids = staff.Keys.ToList();
        var rows = await db.StaffTimeOff.AsNoTracking()
            .Where(t => ids.Contains(t.StaffMemberId) && (status == null || t.Status == status))
            .OrderBy(t => t.StartDateTimeLocal).ToListAsync(ct);
        return rows.Select(t => ToView(t, staff[t.StaffMemberId])).ToList();
    }

    /// <summary>
    /// A manager's entry is approved as it is made. Staff may ask for time off for themselves, which waits for
    /// a manager unless the business has switched approval off. Only approved time off blocks the calendar.
    /// </summary>
    public async Task<Result<TimeOffView>> AddTimeOffAsync(string id, AddTimeOffRequest request, CancellationToken ct)
    {
        // Someone who can see a colleague's calendar but not manage staff gets the same 404 as for a stranger.
        if (await access.Visible().AsNoTracking().ByPublicIdAsync(id, ct) is not { } staff || !(access.CanManage || access.IsSelf(staff)))
        {
            return Result<TimeOffView>.NotFound();
        }

        var firstDay = request.StartDate ?? throw new DomainException("time_off.dates", "Time off needs a start date.");
        var start = LocalTime.ParseOptional(request.StartTime, "time_off.time_format");
        var end = LocalTime.ParseOptional(request.EndTime, "time_off.time_format");
        if (start is null != end is null)
        {
            throw new DomainException("time_off.partial", "Part of a day needs both a start and an end time. Leave both out for all day.");
        }

        var timeOff = StaffTimeOff.Create(
            staff.Id, firstDay, request.EndDate ?? firstDay, start is null ? null : (start.Value, end!.Value), request.Reason,
            requiresApproval: !access.CanManage && (await GetTimeOffSettingsAsync(ct)).RequiresApproval, clock.GetUtcNow());
        db.StaffTimeOff.Add(timeOff);
        await db.SaveChangesAsync(ct);
        return Result<TimeOffView>.Ok(ToView(timeOff, staff));
    }

    public async Task<Result<TimeOffView>> DecideTimeOffAsync(string timeOffId, bool approve, string? notes, CancellationToken ct)
    {
        if (await db.StaffTimeOff.ByPublicIdAsync(timeOffId, ct) is not { } timeOff)
        {
            return Result<TimeOffView>.NotFound();
        }

        if (timeOff.Status != TimeOffStatus.Requested)
        {
            return Result<TimeOffView>.Conflict("time_off.already_decided", $"This time off is already {timeOff.Status.ToString().ToLowerInvariant()}.");
        }

        if (approve)
        {
            timeOff.Approve(access.ActingUserId, notes);
        }
        else
        {
            timeOff.Reject(access.ActingUserId, notes);
        }

        await db.SaveChangesAsync(ct);
        return Result<TimeOffView>.Ok(ToView(timeOff, await db.StaffMembers.AsNoTracking().SingleAsync(s => s.Id == timeOff.StaffMemberId, ct)));
    }

    /// <summary>A manager may remove any entry; staff may withdraw their own request until it is decided.</summary>
    public async Task<Result<bool>> RemoveTimeOffAsync(string timeOffId, CancellationToken ct)
    {
        var timeOff = await db.StaffTimeOff.ByPublicIdAsync(timeOffId, ct);
        var staff = timeOff is null ? null : await access.Visible().AsNoTracking().SingleOrDefaultAsync(s => s.Id == timeOff.StaffMemberId, ct);
        if (staff is null || !(access.CanManage || access.IsSelf(staff)))
        {
            return Result<bool>.NotFound();
        }

        if (!access.CanManage && timeOff!.Status != TimeOffStatus.Requested)
        {
            return Result<bool>.Conflict("time_off.already_decided", "This time off has been decided. Ask a manager to change it.");
        }

        db.StaffTimeOff.Remove(timeOff!);
        await db.SaveChangesAsync(ct);
        return Result<bool>.Ok(true);
    }

    public async Task<TimeOffSettings> GetTimeOffSettingsAsync(CancellationToken ct)
    {
        var value = await db.TenantSettings.AsNoTracking().Where(s => s.Key == TimeOffApprovalSetting).Select(s => s.Value).SingleOrDefaultAsync(ct);
        return new TimeOffSettings(!bool.TryParse(value, out var required) || required);
    }

    /// <summary>Applies to requests made from now on; those already waiting still wait for a decision.</summary>
    public async Task<TimeOffSettings> SaveTimeOffSettingsAsync(TimeOffSettings settings, CancellationToken ct)
    {
        var value = settings.RequiresApproval ? "true" : "false";
        if (await db.TenantSettings.SingleOrDefaultAsync(s => s.Key == TimeOffApprovalSetting, ct) is { } row)
        {
            row.SetValue(value, SettingDataType.Boolean);
        }
        else
        {
            db.TenantSettings.Add(TenantSetting.Create(TimeOffApprovalSetting, value, SettingDataType.Boolean));
        }

        await db.SaveChangesAsync(ct);
        return settings;
    }

    // ----------------------------------------------------------------------------------------------

    private async Task<IReadOnlyList<WorkingBlockView>> BlocksAsync(long staffId, DateOnly? date, CancellationToken ct)
    {
        var rows = await (from block in db.StaffSchedules.AsNoTracking()
                          join location in db.Locations on block.LocationId equals location.Id
                          where block.StaffMemberId == staffId && block.IsActive
                                && (date == null || (block.EffectiveFrom <= date && (block.EffectiveTo == null || block.EffectiveTo >= date)))
                          orderby block.EffectiveFrom, block.DayOfWeek, block.StartTime
                          select new { location.PublicId, block.DayOfWeek, block.StartTime, block.EndTime, block.EffectiveFrom, block.EffectiveTo }).ToListAsync(ct);
        return rows.Select(r => new WorkingBlockView(
            r.PublicId, r.DayOfWeek, LocalTime.Text(r.StartTime)!, LocalTime.Text(r.EndTime)!, r.EffectiveFrom, r.EffectiveTo)).ToList();
    }

    private static BreakView ToView(StaffBreak b) =>
        new(b.PublicId, b.Name, LocalTime.Text(b.StartTime)!, LocalTime.Text(b.EndTime)!, b.IsRecurring, b.DayOfWeek, b.SpecificDate);

    private TimeOffView ToView(StaffTimeOff t, StaffMember staff)
    {
        var seesWhy = access.CanManage || access.IsSelf(staff);
        return new TimeOffView(
            t.PublicId, staff.PublicId, t.FirstDay, t.LastDay,
            t.IsAllDay ? null : LocalTime.Text(TimeOnly.FromDateTime(t.StartDateTimeLocal)),
            t.IsAllDay ? null : LocalTime.Text(TimeOnly.FromDateTime(t.EndDateTimeLocal)),
            t.IsAllDay, t.Status, seesWhy ? t.Reason : null, seesWhy ? t.Notes : null);
    }
}
