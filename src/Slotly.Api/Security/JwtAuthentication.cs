using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Slotly.Api.Tenancy;

namespace Slotly.Api.Security;

/// <summary>Claim names in Slotly access tokens. Inbound claim mapping is off, so these arrive verbatim.</summary>
public static class SlotlyClaims
{
    /// <summary>The tenant's PUBLIC id (ULID). Internal BIGINT keys never appear in a token.</summary>
    public const string TenantPublicId = "tid";

    public const string Subject = "sub";
}

/// <summary>Configuration section <c>Authentication:Jwt</c>.</summary>
public sealed class JwtOptions
{
    public const string Section = "Authentication:Jwt";
    public const int MinimumKeyBytes = 32;

    public string Issuer { get; set; } = string.Empty;
    public string Audience { get; set; } = string.Empty;

    /// <summary>Base64 HMAC-SHA256 key, at least 32 bytes. A secret: user-secrets or the environment, never appsettings.</summary>
    public string? SigningKey { get; set; }
}

public static class SlotlyAuthenticationSchemes
{
    public const string Default = "Slotly";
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
    /// <summary>
    /// Tenant-user bearer tokens and tenant API keys. Phase 2 adds login and token issue; this phase
    /// validates. PlatformUsers will get their own scheme: platform staff are never tenant users.
    /// </summary>
    public static IServiceCollection AddSlotlyJwtAuthentication(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var options = configuration.GetSection(JwtOptions.Section).Get<JwtOptions>() ?? new JwtOptions();
        if (string.IsNullOrWhiteSpace(options.Issuer) || string.IsNullOrWhiteSpace(options.Audience))
        {
            throw new InvalidOperationException($"{JwtOptions.Section}:Issuer and :Audience must be configured.");
        }

        byte[] key;
        if (string.IsNullOrWhiteSpace(options.SigningKey) && environment.IsDevelopment())
        {
            // Local development without a configured key: an ephemeral key, so tokens die with the process.
            key = RandomNumberGenerator.GetBytes(JwtOptions.MinimumKeyBytes);
        }
        else
        {
            // A configured-but-weak key is always an error, never silently replaced.
            key = DecodeKey(options.SigningKey) ?? throw new InvalidOperationException(
                $"{JwtOptions.Section}:SigningKey must be a base64 key of at least {JwtOptions.MinimumKeyBytes} bytes.");
        }

        services
            .AddAuthentication(SlotlyAuthenticationSchemes.Default)
            .AddPolicyScheme(SlotlyAuthenticationSchemes.Default, "Bearer token or API key", policy =>
            {
                // A bearer token, when present, is THE user credential (and TenantClaimMiddleware checks it
                // against any API key's tenant). Otherwise a verified X-Api-Key authenticates the integration.
                policy.ForwardDefaultSelector = context =>
                    context.Request.Headers.Authorization.Count == 0 && context.Request.Headers.ContainsKey(TenantResolutionMiddleware.ApiKeyHeader)
                        ? ApiKeyAuthenticationHandler.SchemeName
                        : JwtBearerDefaults.AuthenticationScheme;
            })
            .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(ApiKeyAuthenticationHandler.SchemeName, _ => { })
            .AddJwtBearer(jwt =>
            {
                jwt.MapInboundClaims = false;
                jwt.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = options.Issuer,
                    ValidateAudience = true,
                    ValidAudience = options.Audience,
                    ValidateLifetime = true,
                    RequireExpirationTime = true,
                    RequireSignedTokens = true,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(key),
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                    ClockSkew = TimeSpan.FromSeconds(30),
                    NameClaimType = SlotlyClaims.Subject,
                };
            });

        services.AddAuthorization();
        return services;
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
