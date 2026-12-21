using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.Extensions.Options;
using Slotly.Api.Errors;
using Slotly.Domain.Platform;

namespace Slotly.Api.Security;

public static class SlotlyPolicies
{
    /// <summary>Any signed-in tenant user (tenant token only: never a platform token or an API key).</summary>
    public const string TenantUser = "tenant-user";

    /// <summary>Any signed-in platform user (platform token only: never a tenant token).</summary>
    public const string Platform = "platform";

    /// <summary>Platform super-admins: tenant lifecycle actions (suspend, reinstate).</summary>
    public const string PlatformSuperAdmin = "platform-super-admin";

    /// <summary>Platform users who may impersonate a tenant.</summary>
    public const string PlatformImpersonate = "platform-impersonate";

    /// <summary>Prefix of the dynamic per-permission policies: <c>perm:{permission key}</c>.</summary>
    public const string PermissionPrefix = "perm:";

    public static string ForPermission(string permission) => PermissionPrefix + permission;
}

/// <summary>Marks an endpoint as destructive: refused during impersonation (BR-18). Every DELETE is destructive too.</summary>
public sealed class DestructiveActionMetadata
{
    public static readonly DestructiveActionMetadata Instance = new();

    private DestructiveActionMetadata()
    {
    }
}

/// <summary>Holds a tenant permission claim.</summary>
public sealed class PermissionRequirement(string permission) : IAuthorizationRequirement
{
    public string Permission { get; } = permission;
}

/// <summary>
/// BR-18, enforced on the token's own impersonation claim: a principal carrying
/// <see cref="SlotlyClaims.ImpersonationSession"/> may not perform a destructive action. Part of EVERY
/// tenant policy and of the default policy, so an endpoint cannot opt out by forgetting it; the only
/// thing an endpoint declares is that it is destructive (DELETE, or <see cref="DestructiveActionMetadata"/>).
/// Fails closed: with no HTTP context to inspect, an impersonated principal is refused.
/// </summary>
public sealed class ImpersonationRestrictionRequirement : IAuthorizationRequirement
{
    public const string BlockedReason = "impersonation.destructive_blocked";

    public static readonly ImpersonationRestrictionRequirement Instance = new();
}

public sealed class PermissionAuthorizationHandler : AuthorizationHandler<PermissionRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        if (context.User.HasClaim(SlotlyClaims.Permission, requirement.Permission))
        {
            context.Succeed(requirement);
        }
        else
        {
            context.Fail(new AuthorizationFailureReason(this, "permission.missing:" + requirement.Permission));
        }

        return Task.CompletedTask;
    }
}

public sealed class ImpersonationRestrictionHandler(SecurityEvents security) : AuthorizationHandler<ImpersonationRestrictionRequirement>
{
    /// <summary>HttpContext item set when a destructive attempt was refused, for the audit middleware.</summary>
    public const string BlockedItem = "Slotly.ImpersonationBlocked";

    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, ImpersonationRestrictionRequirement requirement)
    {
        var session = context.User.FindFirst(SlotlyClaims.ImpersonationSession)?.Value;
        if (session is null)
        {
            context.Succeed(requirement);
            return Task.CompletedTask;
        }

        if (context.Resource is HttpContext http && !IsDestructive(http))
        {
            context.Succeed(requirement);
            return Task.CompletedTask;
        }

        if (context.Resource is HttpContext blocked)
        {
            blocked.Items[BlockedItem] = true;
            security.ImpersonationDestructiveBlocked(blocked, session);
        }

        context.Fail(new AuthorizationFailureReason(this, ImpersonationRestrictionRequirement.BlockedReason));
        return Task.CompletedTask;
    }

    public static bool IsDestructive(HttpContext http) =>
        HttpMethods.IsDelete(http.Request.Method)
        || http.GetEndpoint()?.Metadata.GetMetadata<DestructiveActionMetadata>() is not null;
}

/// <summary>Builds <c>perm:{key}</c> policies on demand; everything else comes from the configured options.</summary>
public sealed class PermissionPolicyProvider(IOptions<AuthorizationOptions> options) : DefaultAuthorizationPolicyProvider(options)
{
    public override async Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (!policyName.StartsWith(SlotlyPolicies.PermissionPrefix, StringComparison.Ordinal))
        {
            return await base.GetPolicyAsync(policyName);
        }

        var permission = policyName[SlotlyPolicies.PermissionPrefix.Length..];
        if (!Domain.Identity.Permissions.IsKnown(permission))
        {
            throw new InvalidOperationException($"Unknown permission '{permission}' in policy '{policyName}'.");
        }

        return AuthorizationSetup.TenantUserPolicy().AddRequirements(new PermissionRequirement(permission)).Build();
    }
}

/// <summary>
/// 401 and 403 as ProblemDetails that name the constraint: the missing permission, or the
/// impersonation restriction. Never used for cross-tenant access, which is a 404 before any policy runs.
/// </summary>
public sealed class ProblemDetailsAuthorizationResultHandler : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _default = new();

    public async Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult authorizeResult)
    {
        if (authorizeResult.Challenged)
        {
            await ApiProblems.WriteInvalidCredentialsAsync(context);
            return;
        }

        if (authorizeResult.Forbidden)
        {
            var reasons = authorizeResult.AuthorizationFailure?.FailureReasons.Select(r => r.Message).ToList() ?? [];
            if (reasons.Contains(ImpersonationRestrictionRequirement.BlockedReason))
            {
                await ApiProblems.Forbidden(
                        ImpersonationRestrictionRequirement.BlockedReason,
                        "This action is not available while impersonating a business. Ask the business to do it themselves.")
                    .ExecuteAsync(context);
                return;
            }

            var missing = reasons.FirstOrDefault(r => r.StartsWith("permission.missing:", StringComparison.Ordinal));
            await ApiProblems.Forbidden(
                    "permission.missing",
                    missing is null ? "You do not have permission to do this." : $"This needs the '{missing["permission.missing:".Length..]}' permission.")
                .ExecuteAsync(context);
            return;
        }

        await _default.HandleAsync(next, context, policy, authorizeResult);
    }
}

public static class AuthorizationSetup
{
    public static AuthorizationPolicyBuilder TenantUserPolicy() =>
        new AuthorizationPolicyBuilder(SlotlyAuthenticationSchemes.TenantJwt)
            .RequireAuthenticatedUser()
            .RequireClaim(SlotlyClaims.TenantPublicId)
            .AddRequirements(ImpersonationRestrictionRequirement.Instance);

    private static AuthorizationPolicyBuilder PlatformPolicy() =>
        new AuthorizationPolicyBuilder(SlotlyAuthenticationSchemes.PlatformJwt)
            .RequireAuthenticatedUser()
            .RequireClaim(SlotlyClaims.PlatformRole);

    public static IServiceCollection AddSlotlyAuthorization(this IServiceCollection services)
    {
        services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
        services.AddSingleton<IAuthorizationHandler, PermissionAuthorizationHandler>();
        services.AddSingleton<IAuthorizationHandler, ImpersonationRestrictionHandler>();
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, ProblemDetailsAuthorizationResultHandler>();

        services.AddAuthorization(options =>
        {
            // The default policy (plain RequireAuthorization()) also refuses destructive impersonation.
            options.DefaultPolicy = new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .AddRequirements(ImpersonationRestrictionRequirement.Instance)
                .Build();

            options.AddPolicy(SlotlyPolicies.TenantUser, TenantUserPolicy().Build());
            options.AddPolicy(SlotlyPolicies.Platform, PlatformPolicy().Build());
            options.AddPolicy(
                SlotlyPolicies.PlatformSuperAdmin,
                PlatformPolicy().RequireClaim(SlotlyClaims.PlatformRole, nameof(PlatformRole.SuperAdmin)).Build());
            options.AddPolicy(
                SlotlyPolicies.PlatformImpersonate,
                PlatformPolicy().RequireClaim(SlotlyClaims.PlatformRole, nameof(PlatformRole.SuperAdmin), nameof(PlatformRole.Support)).Build());
        });

        return services;
    }

    public static TBuilder RequirePermission<TBuilder>(this TBuilder builder, string permission)
        where TBuilder : IEndpointConventionBuilder
    {
        if (!Domain.Identity.Permissions.IsKnown(permission))
        {
            throw new ArgumentException($"Unknown permission '{permission}'.", nameof(permission));
        }

        return builder.RequireAuthorization(SlotlyPolicies.ForPermission(permission));
    }

    /// <summary>Declares the endpoint destructive: refused during impersonation (BR-18).</summary>
    public static TBuilder Destructive<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(DestructiveActionMetadata.Instance);
}
