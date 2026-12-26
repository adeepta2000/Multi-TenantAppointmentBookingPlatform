using Microsoft.EntityFrameworkCore;
using Slotly.Application.Common;
using Slotly.Application.Scheduling;
using Slotly.Domain.Common;
using Slotly.Domain.Scheduling;
using Slotly.Infrastructure.Persistence;

namespace Slotly.Infrastructure.Scheduling;

/// <summary>
/// Locations, their opening hours and holidays (FR-3.1), and their booking policies (FR-4.3, FR-4.4, FR-6.2).
/// Runs entirely under the tenant query filter.
/// </summary>
public sealed class LocationService(SlotlyDbContext db, TimeProvider clock)
{
    private IQueryable<Location> Full => db.Locations.Include(l => l.Hours).Include(l => l.Holidays).AsSplitQuery();

    public async Task<IReadOnlyList<LocationView>> ListAsync(CancellationToken ct) =>
        (await Full.AsNoTracking().OrderBy(l => l.DisplayOrder).ThenBy(l => l.Name).ToListAsync(ct)).Select(l => l.ToView()).ToList();

    public async Task<Result<LocationView>> GetAsync(string id, CancellationToken ct) =>
        await Full.AsNoTracking().ByPublicIdAsync(id, ct) is { } location ? Result<LocationView>.Ok(location.ToView()) : Result<LocationView>.NotFound();

    /// <summary>Opens closed every day: the hours are set next. The time zone defaults to the business's own.</summary>
    public async Task<LocationView> CreateAsync(SaveLocationRequest request, CancellationToken ct)
    {
        var timeZoneId = request.TimeZoneId ?? await db.Tenants.Select(t => t.TimeZoneId).SingleAsync(ct);
        var location = Location.Create(Merge(new LocationDetails(null, timeZoneId), request), clock.GetUtcNow());
        location.SetWeeklyHours([]);
        db.Locations.Add(location);
        await db.SaveChangesAsync(ct);
        return location.ToView();
    }

    public Task<Result<LocationView>> UpdateAsync(string id, SaveLocationRequest request, CancellationToken ct) =>
        ChangeAsync(id, location => location.Update(Merge(location.Details, request)), ct);

    public Task<Result<LocationView>> SetActiveAsync(string id, bool isActive, CancellationToken ct) =>
        ChangeAsync(id, location =>
        {
            if (isActive)
            {
                location.Activate();
            }
            else
            {
                location.Deactivate();
            }
        }, ct);

    public Task<Result<LocationView>> SetHoursAsync(string id, SetHoursRequest request, CancellationToken ct) =>
        ChangeAsync(id, location => location.SetWeeklyHours(SchedulingSupport.Items(request.Hours, "location.hours")
            .Where(h => !h.IsClosed)
            .Select(h => (h.Day, LocalTime.Parse(h.Open, "location.hours_format"), LocalTime.Parse(h.Close, "location.hours_format")))
            .ToList()), ct);

    public async Task<Result<HolidayView>> AddHolidayAsync(string id, AddHolidayRequest request, CancellationToken ct)
    {
        var location = await db.Locations.Include(l => l.Holidays).ByPublicIdAsync(id, ct);
        if (location is null)
        {
            return Result<HolidayView>.NotFound();
        }

        var date = request.Date ?? throw new DomainException("holiday.date", "A holiday needs a date.");
        var start = LocalTime.ParseOptional(request.StartTime, "holiday.time_format");
        var end = LocalTime.ParseOptional(request.EndTime, "holiday.time_format");
        if (start is null != end is null)
        {
            throw new DomainException("holiday.partial", "A partial closure needs both a start and an end time. Leave both out to close all day.");
        }

        var holiday = location.AddHoliday(date, request.Name, start is null ? null : new LocalTimeRange(start.Value, end!.Value), clock.GetUtcNow());
        db.Touch(location);
        await db.SaveChangesAsync(ct);
        return Result<HolidayView>.Ok(holiday.ToView());
    }

    public async Task<Result<bool>> RemoveHolidayAsync(string id, string holidayId, CancellationToken ct)
    {
        var location = await db.Locations.AsNoTracking().ByPublicIdAsync(id, ct);
        var holiday = location is null ? null : await db.LocationHolidays.Where(h => h.LocationId == location.Id).ByPublicIdAsync(holidayId, ct);
        if (holiday is null)
        {
            return Result<bool>.NotFound();
        }

        db.LocationHolidays.Remove(holiday);
        await db.SaveChangesAsync(ct);
        return Result<bool>.Ok(true);
    }

    // ---- Booking policies ------------------------------------------------------------------------

    public async Task<Result<PolicyView>> GetBusinessPolicyAsync(CancellationToken ct) =>
        await db.BookingPolicies.AsNoTracking().SingleOrDefaultAsync(p => p.LocationId == null, ct) is { } policy
            ? Result<PolicyView>.Ok(ToView(policy))
            : Result<PolicyView>.NotFound();

    /// <summary>The policy in force at a location: its own, or the business default it falls back to.</summary>
    public async Task<Result<PolicyView>> GetPolicyInForceAsync(string locationId, CancellationToken ct)
    {
        if (await db.Locations.AsNoTracking().ByPublicIdAsync(locationId, ct) is not { } location)
        {
            return Result<PolicyView>.NotFound();
        }

        var candidates = await db.BookingPolicies.AsNoTracking().Where(p => p.LocationId == null || p.LocationId == location.Id).ToListAsync(ct);
        return BookingPolicy.InForceAt(location.Id, candidates) is { } policy ? Result<PolicyView>.Ok(ToView(policy)) : Result<PolicyView>.NotFound();
    }

    public async Task<Result<PolicyView>> SaveBusinessPolicyAsync(SavePolicyRequest request, CancellationToken ct)
    {
        var policy = await db.BookingPolicies.SingleOrDefaultAsync(p => p.LocationId == null, ct);
        if (policy is null)
        {
            // Provisioning always creates it; a tenant from before that starts from the same shape here.
            policy = BookingPolicy.Create(null, Merge(StartingRules, request));
            db.BookingPolicies.Add(policy);
        }
        else
        {
            policy.Update(Merge(policy.Rules, request));
        }

        await db.SaveChangesAsync(ct);
        return Result<PolicyView>.Ok(ToView(policy));
    }

    /// <summary>
    /// Gives a location its own policy, or changes the one it has. A first override starts from the rules in
    /// force there, so changing the lead time alone does not silently reset the cancellation fee.
    /// </summary>
    public async Task<Result<PolicyView>> SaveLocationPolicyAsync(string locationId, SavePolicyRequest request, CancellationToken ct)
    {
        if (await db.Locations.AsNoTracking().ByPublicIdAsync(locationId, ct) is not { } location)
        {
            return Result<PolicyView>.NotFound();
        }

        var candidates = await db.BookingPolicies.Where(p => p.LocationId == null || p.LocationId == location.Id).ToListAsync(ct);
        var inForce = BookingPolicy.InForceAt(location.Id, candidates);
        var rules = Merge(inForce?.Rules ?? StartingRules, request);

        if (inForce?.LocationId is not null)
        {
            inForce.Update(rules);
        }
        else
        {
            inForce = BookingPolicy.Create(location.Id, rules);
            db.BookingPolicies.Add(inForce);
        }

        await db.SaveChangesAsync(ct);
        return Result<PolicyView>.Ok(ToView(inForce));
    }

    /// <summary>Removes a location's own policy, so it follows the business default again.</summary>
    public async Task<Result<bool>> RemoveLocationPolicyAsync(string locationId, CancellationToken ct)
    {
        var location = await db.Locations.AsNoTracking().ByPublicIdAsync(locationId, ct);
        var policy = location is null ? null : await db.BookingPolicies.SingleOrDefaultAsync(p => p.LocationId == location.Id, ct);
        if (policy is null)
        {
            return Result<bool>.NotFound();
        }

        db.BookingPolicies.Remove(policy);
        await db.SaveChangesAsync(ct);
        return Result<bool>.Ok(true);
    }

    private static readonly BookingRules StartingRules = new() { MaxHorizonDays = 60, SlotGranularityMinutes = 15, FreeCancellationHours = 24 };

    private async Task<Result<LocationView>> ChangeAsync(string id, Action<Location> change, CancellationToken ct)
    {
        if (await Full.ByPublicIdAsync(id, ct) is not { } location)
        {
            return Result<LocationView>.NotFound();
        }

        change(location);
        await db.SaveChangesAsync(ct);
        return Result<LocationView>.Ok(location.ToView());
    }

    private static LocationDetails Merge(LocationDetails current, SaveLocationRequest r) => new(
        r.Name ?? current.Name,
        r.TimeZoneId ?? current.TimeZoneId,
        r.AddressLine1 ?? current.AddressLine1,
        r.AddressLine2 ?? current.AddressLine2,
        r.City ?? current.City,
        r.Phone ?? current.Phone,
        r.Latitude ?? current.Latitude,
        r.Longitude ?? current.Longitude,
        r.DisplayOrder ?? current.DisplayOrder);

    private static BookingRules Merge(BookingRules current, SavePolicyRequest r)
    {
        var feeType = r.LateCancellationFeeType ?? current.LateCancellationFeeType;
        return new BookingRules
        {
            MinLeadTimeMinutes = r.MinLeadTimeMinutes ?? current.MinLeadTimeMinutes,
            MaxHorizonDays = r.MaxHorizonDays ?? current.MaxHorizonDays,
            SameDayCutoffTime = r.SameDayCutoffTime is null ? current.SameDayCutoffTime : LocalTime.ParseOptional(r.SameDayCutoffTime, "policy.cutoff_format"),
            SlotGranularityMinutes = r.SlotGranularityMinutes ?? current.SlotGranularityMinutes,
            SlotMode = r.SlotMode ?? current.SlotMode,
            FreeCancellationHours = r.FreeCancellationHours ?? current.FreeCancellationHours,
            LateCancellationFeeType = feeType,
            // Switching the fee off clears its amount without making the caller say so twice.
            LateCancellationFeeValue = r.LateCancellationFeeValue ?? (feeType == FeeType.None ? 0 : current.LateCancellationFeeValue),
            NoShowFeeValue = r.NoShowFeeValue ?? current.NoShowFeeValue,
            AllowOnlineReschedule = r.AllowOnlineReschedule ?? current.AllowOnlineReschedule,
            AnyStaffStrategy = r.AnyStaffStrategy ?? current.AnyStaffStrategy,
        };
    }

    private static PolicyView ToView(BookingPolicy p) => new(
        p.LocationId is null, p.MinLeadTimeMinutes, p.MaxHorizonDays, LocalTime.Text(p.SameDayCutoffTime), p.SlotGranularityMinutes, p.SlotMode,
        p.FreeCancellationHours, p.LateCancellationFeeType, p.LateCancellationFeeValue, p.NoShowFeeValue, p.AllowOnlineReschedule, p.AnyStaffStrategy);
}
