using Slotly.Api.Errors;
using Slotly.Api.RateLimiting;
using Slotly.Api.Tenancy;
using Slotly.Application.Abstractions.Tenancy;
using Slotly.Application.Identity;
using Slotly.Domain.Common;
using Slotly.Domain.Identity;
using Slotly.Domain.Tenancy;
using Slotly.Infrastructure.Identity;

namespace Slotly.Api.Identity;

public sealed record LoginRequest(string? Email, string? Password);

public sealed record RefreshRequest(string? RefreshToken);

public sealed record AcceptInvitationRequest(string? Token, string? FirstName, string? LastName, string? Password);

public sealed record AcceptInvitationResponse(string UserId);

/// <summary>
/// An access token (15 minutes) and a rotating refresh token (7 days). The refresh token is shown once,
/// and is empty here when the client asked for cookie mode (<see cref="BrowserSession"/>).
/// </summary>
public sealed record TokenResponse(
    string TokenType,
    string AccessToken,
    DateTime AccessTokenExpiresAtUtc,
    int ExpiresIn,
    string RefreshToken,
    DateTime RefreshTokenExpiresAtUtc)
{
    public static TokenResponse From(TokenPair pair, DateTimeOffset now) => new(
        "Bearer",
        pair.AccessToken,
        pair.AccessTokenExpiresAtUtc,
        (int)Math.Max(0, (pair.AccessTokenExpiresAtUtc - now.UtcDateTime).TotalSeconds),
        pair.RefreshToken,
        pair.RefreshTokenExpiresAtUtc);
}

/// <summary>
/// Tenant-user authentication. Anonymous by nature, so each request names its tenant itself (see
/// <see cref="AuthTenantBinding"/>). Sign-in names it in the route because the same email may hold
/// accounts at several businesses: the email alone does not say which one is signing in.
/// </summary>
public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/auth").AllowAnonymous().WithTags("Tenant authentication");

        auth.MapPost($"/tenants/{{{TenantRateLimitingSetup.TenantRouteValue}}}/login", LoginAsync)
            .RequireRateLimiting(TenantRateLimitingSetup.TenantLoginPolicy)
            .AllowedWhileReadOnly() // a suspended business's owner must still sign in to read their data (BR-13)
            .WithSummary("Sign in to one business. Returns a 15-minute access token and a 7-day refresh token.");

        auth.MapPost("/refresh", RefreshAsync)
            .AllowedWhileReadOnly()
            .WithSummary("Rotate a refresh token. Reusing a spent refresh token revokes its whole family.");

        auth.MapPost("/logout", LogoutAsync)
            .AllowedWhileReadOnly()
            .WithSummary("Sign out: revoke the refresh token's family. Always 204.");

        auth.MapPost("/invitations/accept", AcceptInvitationAsync)
            .WithSummary("Accept a team invitation and create the account.");

        return app;
    }

    private static async Task<IResult> LoginAsync(string tenant, LoginRequest body, HttpContext http, ITenantResolver resolver, TimeProvider clock, CancellationToken ct)
    {
        string slug;
        try
        {
            slug = TenantSlug.Normalize(tenant);
        }
        catch (DomainException)
        {
            return ApiProblems.InvalidCredentials();
        }

        // An unknown business gets the same answer as a wrong password.
        var bound = AuthTenantBinding.Bind(http, await resolver.ResolveBySlugAsync(slug, ct), "Sign-in");
        if (bound is null)
        {
            return ApiProblems.InvalidCredentials();
        }

        var result = await http.RequestServices.GetRequiredService<TenantAuthService>()
            .LoginAsync(bound.PublicId, body.Email, body.Password, RemoteIp(http), ct);

        return result.IsOk
            ? TypedResults.Ok(BrowserSession.Deliver(http, TokenResponse.From(result.Value!, clock.GetUtcNow())))
            : ApiProblems.InvalidCredentials();
    }

    private static async Task<IResult> RefreshAsync(RefreshRequest body, HttpContext http, ITenantResolver resolver, TimeProvider clock, CancellationToken ct)
    {
        // The body wins; a browser in cookie mode sends an empty body and the httpOnly cookie instead.
        var refreshToken = BrowserSession.RefreshTokenFrom(http, body.RefreshToken);
        var bound = await BindTokenTenantAsync(http, resolver, refreshToken, "Refresh token", ct);
        if (bound is null)
        {
            BrowserSession.Clear(http);
            return ApiProblems.From(Application.Common.Result<TokenPair>.Unauthorized(AuthFailureCodes.InvalidToken));
        }

        var result = await http.RequestServices.GetRequiredService<TenantAuthService>()
            .RefreshAsync(bound.PublicId, refreshToken!, RemoteIp(http), ct);

        if (!result.IsOk)
        {
            BrowserSession.Clear(http);
        }

        // A reused token and an unknown one get the same answer; the reuse is in the security log.
        return result.IsOk
            ? TypedResults.Ok(BrowserSession.Deliver(http, TokenResponse.From(result.Value!, clock.GetUtcNow())))
            : ApiProblems.From(Application.Common.Result<TokenPair>.Unauthorized(AuthFailureCodes.InvalidToken));
    }

    private static async Task<IResult> LogoutAsync(RefreshRequest body, HttpContext http, ITenantResolver resolver, CancellationToken ct)
    {
        var refreshToken = BrowserSession.RefreshTokenFrom(http, body.RefreshToken);
        if (await BindTokenTenantAsync(http, resolver, refreshToken, "Refresh token", ct) is not null)
        {
            await http.RequestServices.GetRequiredService<TenantAuthService>().LogoutAsync(refreshToken!, ct);
        }

        BrowserSession.Clear(http);
        return TypedResults.NoContent();
    }

    private static async Task<IResult> AcceptInvitationAsync(AcceptInvitationRequest body, HttpContext http, ITenantResolver resolver, CancellationToken ct)
    {
        var bound = await BindTokenTenantAsync(http, resolver, body.Token, "Invitation token", ct);
        if (bound is null)
        {
            return ApiProblems.From(Application.Common.Result<string>.Unauthorized(AuthFailureCodes.InvalidToken));
        }

        var result = await http.RequestServices.GetRequiredService<TenantAuthService>()
            .AcceptInvitationAsync(body.Token!, body.FirstName, body.LastName, body.Password, ct);

        return result.IsOk
            ? TypedResults.Created((string?)null, new AcceptInvitationResponse(result.Value!))
            : ApiProblems.From(result);
    }

    /// <summary>Binds the tenant named by a token's prefix. Malformed tokens never reach the cache or the database.</summary>
    private static async Task<ResolvedTenant?> BindTokenTenantAsync(HttpContext http, ITenantResolver resolver, string? token, string credential, CancellationToken ct) =>
        TenantScopedToken.TryGetTenant(token, out var tenantPublicId)
            ? AuthTenantBinding.Bind(http, await resolver.ResolveByPublicIdAsync(tenantPublicId, ct), credential)
            : null;

    internal static string? RemoteIp(HttpContext http) => http.Connection.RemoteIpAddress?.ToString();
}
