using Slotly.Api.Errors;
using Slotly.Api.Observability;
using Slotly.Api.Security;
using Slotly.Api.Tenancy;
using Slotly.Application.Abstractions.Identity;
using Slotly.Domain.Identity;
using Slotly.Infrastructure.Identity;
using Slotly.Shared.Ids;

namespace Slotly.Api.Identity;

public sealed record StaffScopeResponse(string Calendar, string Bookings, string Customers);

public sealed record ImpersonationResponse(string SessionId, string ImpersonatedBy, DateTime ExpiresAtUtc);

public sealed record MeResponse(
    string Id,
    string TenantId,
    string? Email,
    string? Name,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Permissions,
    StaffScopeResponse StaffScope,
    ImpersonationResponse? Impersonation);

public sealed record CreateRoleRequest(string? Name, string? Description, IReadOnlyList<string>? Permissions);

public sealed record InviteRequest(string? Email, string? RoleId);

/// <summary>
/// The signed-in user and the tenant's team. Every route is tenant-scoped and permission-gated; ids are
/// public ids, and an id from another tenant is not found (404). The cross-tenant cases for these
/// routes live in tests/Slotly.IntegrationTests/TenantIsolation/IdentityIsolationTests.cs.
/// </summary>
public static class TeamEndpoints
{
    public static IEndpointRouteBuilder MapTeamEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").RequireTenant().WithTags("Team");

        api.MapGet("/me", Me).RequireAuthorization(SlotlyPolicies.TenantUser)
            .WithSummary("The signed-in user: roles, permissions, FR-9.6 staff scope, and any active impersonation (for the banner).");

        api.MapPost("/me/impersonation/end", EndOwnImpersonationAsync).RequireAuthorization(SlotlyPolicies.TenantUser)
            .AllowedWhileReadOnly()
            .WithSummary("End the impersonation this token belongs to (the banner's 'End session' button).");

        api.MapGet("/users", async (TenantDirectoryService team, CancellationToken ct) => TypedResults.Ok(await team.ListUsersAsync(ct)))
            .RequirePermission(Permissions.UsersView);

        api.MapPost("/users/{id}/deactivate", async (string id, TenantDirectoryService team, CancellationToken ct) =>
            {
                if (!PublicIds.IsValid(id))
                {
                    return ApiProblems.NotFound();
                }

                var result = await team.DeactivateUserAsync(id, ct);
                return result.IsOk ? TypedResults.NoContent() : ApiProblems.From(result);
            })
            .RequirePermission(Permissions.UsersManage)
            .Destructive();

        api.MapGet("/roles", async (TenantDirectoryService team, CancellationToken ct) => TypedResults.Ok(await team.ListRolesAsync(ct)))
            .RequirePermission(Permissions.UsersView);

        api.MapPost("/roles", async (CreateRoleRequest body, TenantDirectoryService team, CancellationToken ct) =>
            {
                var result = await team.CreateRoleAsync(body.Name, body.Description, body.Permissions, ct);
                return result.IsOk ? TypedResults.Created($"/api/roles/{result.Value!.Id}", result.Value) : ApiProblems.From(result);
            })
            .RequirePermission(Permissions.RolesManage);

        api.MapDelete("/roles/{id}", async (string id, TenantDirectoryService team, CancellationToken ct) =>
            {
                if (!PublicIds.IsValid(id))
                {
                    return ApiProblems.NotFound();
                }

                var result = await team.DeleteRoleAsync(id, ct);
                return result.IsOk ? TypedResults.NoContent() : ApiProblems.From(result);
            })
            .RequirePermission(Permissions.RolesManage);

        api.MapPost("/invitations", async (InviteRequest body, HttpContext http, TenantDirectoryService team, CancellationToken ct) =>
            {
                if (body.RoleId is not null && !PublicIds.IsValid(body.RoleId))
                {
                    return ApiProblems.NotFound();
                }

                var tenant = http.GetTenantResolution()!.Tenant!;
                var result = await team.InviteAsync(tenant.PublicId, body.Email, body.RoleId, ct);

                // The token is returned once, to the inviter, until invitation email delivery lands with
                // notifications (phase 8). Only its hash is stored.
                return result.IsOk ? TypedResults.Created((string?)null, result.Value) : ApiProblems.From(result);
            })
            .RequirePermission(Permissions.UsersManage);

        return app;
    }

    private static IResult Me(HttpContext http, ICurrentUser user)
    {
        var principal = http.User;
        var scopes = new StaffScopeResponse(
            Describe(user.ScopeFor(Permissions.CalendarViewAll, Permissions.CalendarViewOwn)),
            Describe(user.ScopeFor(Permissions.BookingsViewAll, Permissions.BookingsViewOwn)),
            Describe(user.ScopeFor(Permissions.CustomersViewAll, Permissions.CustomersViewOwn)));

        return TypedResults.Ok(new MeResponse(
            user.PublicId!,
            http.GetTenantResolution()!.Tenant!.PublicId,
            principal.FindFirst(SlotlyClaims.Email)?.Value,
            principal.FindFirst(SlotlyClaims.Name)?.Value,
            principal.FindAll(SlotlyClaims.Role).Select(c => c.Value).Order(StringComparer.Ordinal).ToList(),
            user.Permissions.Order(StringComparer.Ordinal).ToList(),
            scopes,
            user.Impersonation is { } imp ? new ImpersonationResponse(imp.SessionPublicId, imp.PlatformUserPublicId, imp.ExpiresAtUtc) : null));
    }

    private static async Task<IResult> EndOwnImpersonationAsync(HttpContext http, ICurrentUser user, ImpersonationService impersonations, CancellationToken ct)
    {
        if (user.Impersonation is not { } imp)
        {
            return ApiProblems.NotFound();
        }

        await impersonations.EndAsync(
            imp.SessionPublicId, platformUserId: null, callerIsSuperAdmin: false, "ended-from-banner", AuthEndpoints.RemoteIp(http), http.GetCorrelationId(), ct);
        return TypedResults.NoContent();
    }

    private static string Describe(StaffScope scope) => scope.Kind switch
    {
        StaffScopeKind.All => "all",
        StaffScopeKind.Own => "own",
        _ => "none",
    };
}
