using Microsoft.EntityFrameworkCore;
using Slotly.Domain.Identity;
using Slotly.Infrastructure.Persistence;

namespace Slotly.Infrastructure.Identity;

/// <summary>What an access token needs to know about a tenant user.</summary>
public sealed record TenantUserGrant(
    long Id,
    string PublicId,
    string Email,
    string DisplayName,
    IReadOnlyCollection<string> Roles,
    IReadOnlyCollection<string> Permissions);

internal static class TenantUserQueries
{
    /// <summary>Users with their roles and the roles' permission grants. Always under the tenant filter.</summary>
    public static IQueryable<TenantUser> WithRoles(this SlotlyDbContext db) =>
        db.TenantUsers
            .Include(u => u.Roles).ThenInclude(r => r.Role).ThenInclude(r => r.Permissions)
            .AsSplitQuery();

    public static TenantUserGrant ToGrant(this TenantUser user) => new(
        user.Id,
        user.PublicId,
        user.Email,
        $"{user.FirstName} {user.LastName}",
        user.Roles.Select(r => r.Role.Name).Order(StringComparer.Ordinal).ToList(),
        user.Roles.SelectMany(r => r.Role.PermissionKeys).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList());
}
