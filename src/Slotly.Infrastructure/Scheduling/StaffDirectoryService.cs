using Microsoft.EntityFrameworkCore;
using Slotly.Application.Abstractions.Tenancy;
using Slotly.Application.Bookings;
using Slotly.Application.Common;
using Slotly.Application.Scheduling;
using Slotly.Domain.Scheduling;
using Slotly.Infrastructure.Identity;
using Slotly.Infrastructure.Persistence;

namespace Slotly.Infrastructure.Scheduling;

/// <summary>
/// The people who can be booked (FR-3.4), what each performs and on what terms (FR-3.5), their optional
/// login, and deactivation (BR-14). Reads are scoped by <see cref="StaffAccess"/>.
/// </summary>
public sealed class StaffDirectoryService(
    SlotlyDbContext db,
    ITenantContext tenantContext,
    StaffAccess access,
    IStaffBookingReader bookings,
    TenantUserStateCache userCache,
    TimeProvider clock)
{
    public async Task<IReadOnlyList<StaffView>> ListAsync(CancellationToken ct) =>
        await ViewsAsync(
            await WithServices(access.Visible()).AsNoTracking().OrderBy(s => s.DisplayOrder).ThenBy(s => s.DisplayName).ToListAsync(ct), ct);

    public async Task<Result<StaffView>> GetAsync(string id, CancellationToken ct) =>
        await WithServices(access.Visible()).AsNoTracking().ByPublicIdAsync(id, ct) is { } staff ? await OkAsync(staff, ct) : Result<StaffView>.NotFound();

    /// <summary>Creates a bookable person. No account is created or needed (FR-3.4).</summary>
    public async Task<Result<StaffView>> SaveAsync(string? id, SaveStaffRequest request, CancellationToken ct)
    {
        var staff = id is null ? null : await WithServices(db.StaffMembers).ByPublicIdAsync(id, ct);
        if (id is not null && staff is null)
        {
            return Result<StaffView>.NotFound();
        }

        var current = staff?.Details ?? new StaffDetails(null);
        var locationId = current.PrimaryLocationId;
        if (request.PrimaryLocationId is not null)
        {
            var location = request.PrimaryLocationId.Length == 0 ? null : await db.Locations.AsNoTracking().ByPublicIdAsync(request.PrimaryLocationId, ct);
            if (location is null && request.PrimaryLocationId.Length > 0)
            {
                return Result<StaffView>.NotFound();
            }

            locationId = location?.Id;
        }

        var details = new StaffDetails(
            request.FirstName ?? current.FirstName,
            request.LastName ?? current.LastName,
            request.DisplayName ?? current.DisplayName,
            request.Email ?? current.Email,
            request.Phone ?? current.Phone,
            request.Bio ?? current.Bio,
            locationId,
            request.IsBookableOnline ?? current.IsBookableOnline,
            request.DisplayOrder ?? current.DisplayOrder);

        if (staff is null)
        {
            staff = StaffMember.Create(details, clock.GetUtcNow());
            db.StaffMembers.Add(staff);
        }
        else
        {
            staff.Update(details);
        }

        await db.SaveChangesAsync(ct);
        return await OkAsync(staff, ct);
    }

    /// <summary>FR-3.5: replaces the list of services this person performs, with their own duration and price where they differ.</summary>
    public async Task<Result<StaffView>> SetServicesAsync(string id, SetStaffServicesRequest request, CancellationToken ct)
    {
        var items = SchedulingSupport.Items(request.Services, "staff.services");
        if (await WithServices(db.StaffMembers).ByPublicIdAsync(id, ct) is not { } staff
            || await db.Services.KeysAsync(items.Select(i => i.ServiceId), ct) is not { } serviceKeys)
        {
            return Result<StaffView>.NotFound();
        }

        // Only variants of the listed services: a variant of another service is as unknown as a made-up id.
        var ids = serviceKeys.Values.ToList();
        var variants = await db.ServiceVariants.AsNoTracking().Where(v => ids.Contains(v.ServiceId)).ToDictionaryAsync(v => v.PublicId, ct);

        var assignments = new List<ServiceAssignment>();
        foreach (var item in items)
        {
            var serviceId = serviceKeys[item.ServiceId!];
            var overrides = new List<VariantOverride>();
            foreach (var terms in SchedulingSupport.Items(item.Variants, "staff.services"))
            {
                if (!variants.TryGetValue(terms.VariantId ?? string.Empty, out var variant) || variant.ServiceId != serviceId)
                {
                    return Result<StaffView>.NotFound();
                }

                overrides.Add(new VariantOverride(variant.Id, terms.DurationMinutes, terms.Price));
            }

            assignments.Add(new ServiceAssignment(serviceId, item.DurationMinutes, item.Price, overrides));
        }

        staff.SetServices(assignments);
        await db.SaveChangesAsync(ct);
        return await OkAsync(staff, ct);
    }

    /// <summary>
    /// Links (or with null unlinks) the login whose "own calendar" this staff member's is (FR-9.6). One login
    /// per person and one person per login; an existing link is never silently moved.
    /// </summary>
    public async Task<Result<StaffView>> LinkLoginAsync(string id, string? userId, CancellationToken ct)
    {
        if (await WithServices(db.StaffMembers).ByPublicIdAsync(id, ct) is not { } staff)
        {
            return Result<StaffView>.NotFound();
        }

        var linked = await db.TenantUsers.SingleOrDefaultAsync(u => u.StaffMemberId == staff.Id, ct);
        var user = userId is null ? linked : await db.TenantUsers.ByPublicIdAsync(userId, ct);
        if (user is null)
        {
            return userId is null ? await OkAsync(staff, ct) : Result<StaffView>.NotFound();
        }

        if (userId is null)
        {
            user.LinkStaffMember(null);
        }
        else
        {
            if (linked is not null && linked.Id != user.Id)
            {
                return Result<StaffView>.Conflict("staff.login_taken", $"{staff.DisplayName} is already linked to another login. Remove that link first.");
            }

            if (user.StaffMemberId is not null && user.StaffMemberId != staff.Id)
            {
                return Result<StaffView>.Conflict("staff.user_linked", "That login is already linked to another staff member. Remove that link first.");
            }

            user.LinkStaffMember(staff.Id);
        }

        await db.SaveChangesAsync(ct);
        await userCache.InvalidateAsync(tenantContext.RequiredTenantId, user.PublicId, ct); // their scope changes now, not when the cache expires
        return await OkAsync(staff, ct);
    }

    // ---- Deactivation (BR-14) --------------------------------------------------------------------

    /// <summary>What would block a deactivation, to show before anyone presses the button.</summary>
    public async Task<Result<IReadOnlyList<AffectedBooking>>> ListFutureBookingsAsync(string id, CancellationToken ct) =>
        await db.StaffMembers.AsNoTracking().ByPublicIdAsync(id, ct) is { } staff
            ? Result<IReadOnlyList<AffectedBooking>>.Ok(await UpcomingAsync(staff, ct))
            : Result<IReadOnlyList<AffectedBooking>>.NotFound();

    /// <summary>
    /// BR-14: takes a staff member off the calendar, and never touches a booking. While any future booking is
    /// still on them nothing changes and every one of those bookings is returned, to be reassigned or
    /// cancelled explicitly.
    /// </summary>
    public async Task<Result<StaffDeactivation>> DeactivateAsync(string id, CancellationToken ct)
    {
        if (await db.StaffMembers.ByPublicIdAsync(id, ct) is not { } staff)
        {
            return Result<StaffDeactivation>.NotFound();
        }

        var future = staff.IsActive ? await UpcomingAsync(staff, ct) : [];
        if (future.Count == 0)
        {
            staff.Deactivate();
            await db.SaveChangesAsync(ct);
        }

        return Result<StaffDeactivation>.Ok(new StaffDeactivation(future.Count == 0, staff.DisplayName, future));
    }

    public async Task<Result<StaffView>> ActivateAsync(string id, CancellationToken ct)
    {
        if (await WithServices(db.StaffMembers).ByPublicIdAsync(id, ct) is not { } staff)
        {
            return Result<StaffView>.NotFound();
        }

        staff.Activate();
        await db.SaveChangesAsync(ct);
        return await OkAsync(staff, ct);
    }

    private Task<IReadOnlyList<AffectedBooking>> UpcomingAsync(StaffMember staff, CancellationToken ct) =>
        bookings.ListUpcomingAsync(staff.Id, clock.GetUtcNow().UtcDateTime, ct);

    // ----------------------------------------------------------------------------------------------

    private static IQueryable<StaffMember> WithServices(IQueryable<StaffMember> staff) =>
        staff.Include(s => s.Services).ThenInclude(s => s.VariantOverrides).AsSplitQuery();

    private async Task<Result<StaffView>> OkAsync(StaffMember staff, CancellationToken ct) => Result<StaffView>.Ok((await ViewsAsync([staff], ct))[0]);

    private async Task<IReadOnlyList<StaffView>> ViewsAsync(IReadOnlyList<StaffMember> staff, CancellationToken ct)
    {
        var locations = await db.Locations.AsNoTracking().ToDictionaryAsync(l => l.Id, l => l.PublicId, ct);
        var services = await db.Services.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.PublicId, ct);
        var variants = await db.ServiceVariants.AsNoTracking().ToDictionaryAsync(v => v.Id, v => v.PublicId, ct);
        var withLogin = (await db.TenantUsers.Where(u => u.StaffMemberId != null).Select(u => u.StaffMemberId!.Value).ToListAsync(ct)).ToHashSet();

        return staff.Select(s => new StaffView(
            s.PublicId, s.FirstName, s.LastName, s.DisplayName, s.Email, s.Phone, s.Bio,
            s.PrimaryLocationId is { } l ? locations[l] : null, s.IsBookableOnline, s.IsActive, withLogin.Contains(s.Id), s.DisplayOrder,
            s.Services.Select(x => new StaffServiceView(
                    services[x.ServiceId], x.DurationOverrideMinutes, x.PriceOverride,
                    x.VariantOverrides.Select(v => new VariantTermsView(variants[v.ServiceVariantId], v.DurationOverrideMinutes, v.PriceOverride))
                        .OrderBy(v => v.VariantId, StringComparer.Ordinal).ToList()))
                .OrderBy(x => x.ServiceId, StringComparer.Ordinal).ToList())).ToList();
    }
}
