using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Microsoft.Net.Http.Headers;
using Slotly.Api.Tenancy;
using Slotly.Application.Abstractions.Tenancy;
using Slotly.Infrastructure.Identity;
using Slotly.Shared.Ids;

namespace Slotly.Api.Security;

/// <summary>Claim names in Slotly access tokens. Inbound claim mapping is off, so these arrive verbatim.</summary>
public static class SlotlyClaims
{
    /// <summary>The tenant's PUBLIC id (ULID). Internal BIGINT keys never appear in a token.</summary>
    public const string TenantPublicId = "tid";

    /// <summary>The user's public id: a TenantUser in tenant tokens, a PlatformUser in platform tokens.</summary>
    public const string Subject = "sub";

    public const string Email = "email";
    public const string Name = "name";
    public const string TokenId = "jti";

    /// <summary>Tenant role names (multi-valued).</summary>
    public const string Role = "role";

    /// <summary>Tenant permission keys (multi-valued). Policies check these.</summary>
    public const string Permission = "perm";

    /// <summary>Platform tokens only: the platform role.</summary>
    public const string PlatformRole = "prole";

    /// <summary>
    /// Impersonation tokens only: the ImpersonationSession public id. Its presence is what every tenant
    /// authorization policy checks to refuse destructive actions (BR-18).
    /// </summary>
    public const string ImpersonationSession = "imp";

    /// <summary>Impersonation tokens only: the impersonating platform user's public id.</summary>
    public const string ImpersonatedBy = "imp_by";
}

/// <summary>
/// The JWT <c>typ</c> header of each token kind. Each scheme accepts only its own type, so even a token
/// signed with the right key is refused by the other scheme.
/// </summary>
public static class SlotlyTokenTypes
{
    public const string Tenant = "slotly-tenant+jwt";
    public const string Platform = "slotly-platform+jwt";
}

/// <summary>Configuration section <c>Authentication:Jwt</c>: tenant-user tokens.</summary>
public sealed class JwtOptions
{
    public const string Section = "Authentication:Jwt";
    public const int MinimumKeyBytes = 32;

    public string Issuer { get; set; } = string.Empty;
    public string Audience { get; set; } = string.Empty;

    /// <summary>Base64 HMAC-SHA256 key, at least 32 bytes. A secret: user-secrets or the environment, never appsettings.</summary>
    public string? SigningKey { get; set; }
}

/// <summary>
/// Configuration section <c>Authentication:PlatformJwt</c>: platform-staff tokens. Same issuer, but a
/// DIFFERENT audience and a DIFFERENT signing key from tenant tokens.
/// </summary>
public sealed class PlatformJwtOptions
{
    public const string Section = "Authentication:PlatformJwt";

    public string Audience { get; set; } = string.Empty;

    public string? SigningKey { get; set; }
}

/// <summary>The validated token settings, resolved once at startup.</summary>
public sealed record JwtSettings(string Issuer, string TenantAudience, byte[] TenantKey, string PlatformAudience, byte[] PlatformKey);

public static class SlotlyAuthenticationSchemes
{
    /// <summary>The default: forwards to the scheme that matches the credential presented.</summary>
    public const string Default = "Slotly";

    public const string TenantJwt = "TenantJwt";
    public const string PlatformJwt = "PlatformJwt";
}

/// <summary>
/// Picks the scheme that must validate a presented bearer token, from its <c>typ</c> header, read
/// WITHOUT trusting it: the chosen scheme then validates everything (signature, issuer, audience, type,
/// lifetime). A token claiming to be a platform token is validated as one, and fails unless it is one.
/// </summary>
public static class BearerSchemeSelector
{
    private static readonly JsonWebTokenHandler Reader = new();

    public static bool TryGetBearer(HttpRequest request, out string token)
    {
        token = string.Empty;
        if (!request.Headers.TryGetValue(HeaderNames.Authorization, out var values))
        {
            return false;
        }

        var value = values.FirstOrDefault(v => v is not null && v.StartsWith("Bearer", StringComparison.OrdinalIgnoreCase));
        if (value is null)
        {
            return false;
        }

        token = value.Length > 7 ? value[7..].Trim() : string.Empty;
        return true;
    }

    /// <summary>The bearer scheme for this request, or null when no bearer token is presented.</summary>
    public static string? Select(HttpRequest request)
    {
        if (!TryGetBearer(request, out var token))
        {
            return null;
        }

        try
        {
            if (Reader.CanReadToken(token) && Reader.ReadJsonWebToken(token).Typ == SlotlyTokenTypes.Platform)
            {
                return SlotlyAuthenticationSchemes.PlatformJwt;
            }
        }
        catch (ArgumentException)
        {
            // Unreadable: the tenant scheme will reject it.
        }

        return SlotlyAuthenticationSchemes.TenantJwt;
    }
}

/// <summary>
/// Authenticates a request whose <c>X-Api-Key</c> was verified by <see cref="TenantResolutionMiddleware"/>
/// (hash, revocation, expiry, and tenant match with the host). It performs no lookup of its own: the
/// principal it builds says only "an API key of this tenant".
/// </summary>
public sealed class ApiKeyAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "ApiKey";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (Context.GetTenantResolution()?.ApiKeyTenant is not { } tenant)
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var identity = new ClaimsIdentity(
            [new Claim(SlotlyClaims.Subject, "api-key"), new Claim(SlotlyClaims.TenantPublicId, tenant.PublicId)],
            SchemeName,
            SlotlyClaims.Subject,
            roleType: null);

        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }
}

public static class JwtAuthenticationSetup
{
    /// <summary>HttpContext item holding the <see cref="ActiveImpersonation"/> checked during token validation.</summary>
    public const string ActiveImpersonationItem = "Slotly.ActiveImpersonation";

    /// <summary>
    /// Two bearer schemes that can never stand in for each other, plus tenant API keys:
    /// <list type="bullet">
    /// <item><see cref="SlotlyAuthenticationSchemes.TenantJwt"/>: tenant users (and impersonation tokens).
    /// Tenant audience, tenant type, tenant key.</item>
    /// <item><see cref="SlotlyAuthenticationSchemes.PlatformJwt"/>: platform staff. Platform audience,
    /// platform type, a different key. Platform users are not tenant users.</item>
    /// </list>
    /// A token for one scheme fails all three checks of the other.
    /// </summary>
    public static IServiceCollection AddSlotlyJwtAuthentication(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var settings = ResolveSettings(configuration, environment);
        services.AddSingleton(settings);

        services
            .AddAuthentication(SlotlyAuthenticationSchemes.Default)
            .AddPolicyScheme(SlotlyAuthenticationSchemes.Default, "Bearer token or API key", policy =>
            {
                // A bearer token, when present, is THE user credential (and TenantClaimMiddleware checks it
                // against any API key's tenant). Otherwise a verified X-Api-Key authenticates the integration.
                policy.ForwardDefaultSelector = context =>
                    BearerSchemeSelector.Select(context.Request)
                    ?? (context.Request.Headers.ContainsKey(TenantResolutionMiddleware.ApiKeyHeader)
                        ? ApiKeyAuthenticationHandler.SchemeName
                        : SlotlyAuthenticationSchemes.TenantJwt);
            })
            .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(ApiKeyAuthenticationHandler.SchemeName, _ => { })
            .AddJwtBearer(SlotlyAuthenticationSchemes.TenantJwt, jwt =>
            {
                jwt.MapInboundClaims = false;
                jwt.TokenValidationParameters = Parameters(
                    settings.Issuer, settings.TenantAudience, SlotlyTokenTypes.Tenant, settings.TenantKey, SlotlyAuthenticationSchemes.TenantJwt);
                jwt.Events = new JwtBearerEvents { OnTokenValidated = TenantTokenValidatedAsync };
            })
            .AddJwtBearer(SlotlyAuthenticationSchemes.PlatformJwt, jwt =>
            {
                jwt.MapInboundClaims = false;
                jwt.TokenValidationParameters = Parameters(
                    settings.Issuer, settings.PlatformAudience, SlotlyTokenTypes.Platform, settings.PlatformKey, SlotlyAuthenticationSchemes.PlatformJwt);
                jwt.Events = new JwtBearerEvents { OnTokenValidated = PlatformTokenValidatedAsync };
            });

        return services;
    }

    private static TokenValidationParameters Parameters(string issuer, string audience, string tokenType, byte[] key, string authenticationType) => new()
    {
        ValidateIssuer = true,
        ValidIssuer = issuer,
        ValidateAudience = true,
        ValidAudience = audience,
        ValidTypes = [tokenType],
        ValidateLifetime = true,
        RequireExpirationTime = true,
        RequireSignedTokens = true,
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(key),
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
        ClockSkew = TimeSpan.FromSeconds(30),
        NameClaimType = SlotlyClaims.Subject,
        RoleClaimType = SlotlyClaims.Role,
        AuthenticationType = authenticationType,
    };

    /// <summary>
    /// An impersonation token is only as good as its session: on EVERY request the session must still be
    /// live (not ended, not expired, platform user active) and must match the token's tenant and actor.
    /// </summary>
    private static async Task TenantTokenValidatedAsync(TokenValidatedContext context)
    {
        var principal = context.Principal!;
        if (principal.FindFirst(SlotlyClaims.PlatformRole) is not null)
        {
            context.Fail("A tenant token cannot carry platform claims.");
            return;
        }

        var sessionId = principal.FindFirst(SlotlyClaims.ImpersonationSession)?.Value;
        if (sessionId is null)
        {
            return;
        }

        var services = context.HttpContext.RequestServices;
        var ct = context.HttpContext.RequestAborted;
        var active = PublicIds.IsValid(sessionId)
            ? await services.GetRequiredService<ImpersonationSessionStore>().FindActiveAsync(sessionId, ct)
            : null;

        var tenantClaim = principal.FindFirst(SlotlyClaims.TenantPublicId)?.Value;
        var tenant = active is not null && tenantClaim is not null
            ? await services.GetRequiredService<ITenantResolver>().ResolveByPublicIdAsync(tenantClaim, ct)
            : null;

        if (active is null
            || tenant is null
            || tenant.TenantId != active.TenantId
            || principal.FindFirst(SlotlyClaims.ImpersonatedBy)?.Value != active.PlatformUserPublicId)
        {
            services.GetRequiredService<SecurityEvents>().ImpersonationSessionInactive(context.HttpContext, sessionId);
            context.Fail("The impersonation session is not active.");
            return;
        }

        context.HttpContext.Items[ActiveImpersonationItem] = active;
    }

    private static Task PlatformTokenValidatedAsync(TokenValidatedContext context)
    {
        var principal = context.Principal!;
        if (principal.FindFirst(SlotlyClaims.PlatformRole) is null
            || principal.FindFirst(SlotlyClaims.TenantPublicId) is not null
            || principal.FindFirst(SlotlyClaims.ImpersonationSession) is not null)
        {
            context.Fail("A platform token must carry a platform role and no tenant claims.");
        }

        return Task.CompletedTask;
    }

    private static JwtSettings ResolveSettings(IConfiguration configuration, IHostEnvironment environment)
    {
        var tenant = configuration.GetSection(JwtOptions.Section).Get<JwtOptions>() ?? new JwtOptions();
        var platform = configuration.GetSection(PlatformJwtOptions.Section).Get<PlatformJwtOptions>() ?? new PlatformJwtOptions();

        if (string.IsNullOrWhiteSpace(tenant.Issuer) || string.IsNullOrWhiteSpace(tenant.Audience) || string.IsNullOrWhiteSpace(platform.Audience))
        {
            throw new InvalidOperationException(
                $"{JwtOptions.Section}:Issuer, {JwtOptions.Section}:Audience and {PlatformJwtOptions.Section}:Audience must be configured.");
        }

        if (string.Equals(tenant.Audience, platform.Audience, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Tenant and platform tokens must have different audiences.");
        }

        var tenantKey = Key(tenant.SigningKey, $"{JwtOptions.Section}:SigningKey", environment);
        var platformKey = Key(platform.SigningKey, $"{PlatformJwtOptions.Section}:SigningKey", environment);
        if (CryptographicOperations.FixedTimeEquals(tenantKey, platformKey))
        {
            throw new InvalidOperationException("Tenant and platform tokens must be signed with different keys.");
        }

        return new JwtSettings(tenant.Issuer, tenant.Audience, tenantKey, platform.Audience, platformKey);
    }

    private static byte[] Key(string? configured, string name, IHostEnvironment environment)
    {
        if (string.IsNullOrWhiteSpace(configured) && environment.IsDevelopment())
        {
            // Local development without a configured key: an ephemeral key, so tokens die with the process.
            return RandomNumberGenerator.GetBytes(JwtOptions.MinimumKeyBytes);
        }

        // A configured-but-weak key is always an error, never silently replaced.
        return DecodeKey(configured) ?? throw new InvalidOperationException(
            $"{name} must be a base64 key of at least {JwtOptions.MinimumKeyBytes} bytes.");
    }

    private static byte[]? DecodeKey(string? base64)
    {
        if (string.IsNullOrWhiteSpace(base64))
        {
            return null;
        }

        try
        {
            var bytes = Convert.FromBase64String(base64);
            return bytes.Length >= JwtOptions.MinimumKeyBytes ? bytes : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
