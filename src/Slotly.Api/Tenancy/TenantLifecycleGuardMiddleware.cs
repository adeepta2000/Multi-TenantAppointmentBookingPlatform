using Slotly.Api.Errors;
using Slotly.Application.Abstractions.Identity;
using Slotly.Domain.Tenancy;

namespace Slotly.Api.Tenancy;

/// <summary>
/// Enforces the lifecycle at the edge (FR-1.6, BR-13): while a tenant is Suspended or Cancelled, every
/// request that would CHANGE its data is refused, from the dashboard and from the public booking page
/// alike. Reads are untouched, so all data stays readable to the owner.
/// <para>
/// Applied to every endpoint by default; the only exceptions are the few that must keep working on a frozen
/// account, each marked explicitly with <see cref="AllowedWhileReadOnlyMetadata"/>: signing in and out,
/// ending an impersonation, and the owner's own cancel / reactivate / delete actions. The status comes from
/// the resolved tenant, whose cache entry every lifecycle transition evicts.
/// </para>
/// </summary>
public sealed class TenantLifecycleGuardMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var tenant = context.GetTenantResolution()?.Tenant;
        if (tenant is null
            || TenantLifecycle.AllowsDashboardWrites(tenant.Status)
            || HttpMethods.IsGet(context.Request.Method)
            || HttpMethods.IsHead(context.Request.Method)
            || HttpMethods.IsOptions(context.Request.Method)
            || context.GetEndpoint()?.Metadata.GetMetadata<AllowedWhileReadOnlyMetadata>() is not null)
        {
            await next(context);
            return;
        }

        var user = context.RequestServices.GetRequiredService<ICurrentUser>();
        var problem = user.Kind == PrincipalKind.TenantUser
            ? ApiProblems.Problem(
                StatusCodes.Status403Forbidden,
                "Forbidden",
                "tenant.read_only",
                tenant.Status == TenantStatus.Cancelled
                    ? "This business is cancelled. Its data is read-only: you can view and export it, but not change it."
                    : "This business is suspended. Its data is safe and readable, but changes are paused until the account is reinstated.")
            : ApiProblems.Problem(
                StatusCodes.Status403Forbidden,
                "Forbidden",
                "tenant.closed",
                "This business isn't taking online bookings right now. Please contact them directly.");

        await problem.ExecuteAsync(context);
    }
}

/// <summary>Marks an endpoint that must keep working while the tenant is Suspended or Cancelled.</summary>
public sealed class AllowedWhileReadOnlyMetadata
{
    public static readonly AllowedWhileReadOnlyMetadata Instance = new();

    private AllowedWhileReadOnlyMetadata()
    {
    }
}

public static class TenantLifecycleEndpointExtensions
{
    public static TBuilder AllowedWhileReadOnly<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(AllowedWhileReadOnlyMetadata.Instance);
}
