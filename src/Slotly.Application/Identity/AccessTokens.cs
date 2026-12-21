using Slotly.Domain.Platform;

namespace Slotly.Application.Identity;

/// <summary>Marks a tenant access token as minted for a platform impersonation session (BR-18).</summary>
public sealed record ImpersonationGrant(string SessionPublicId, string PlatformUserPublicId, DateTime ExpiresAtUtc);

public sealed record TenantAccessTokenRequest(
    string TenantPublicId,
    string UserPublicId,
    string Email,
    string DisplayName,
    IReadOnlyCollection<string> Roles,
    IReadOnlyCollection<string> Permissions,
    ImpersonationGrant? Impersonation = null);

public sealed record PlatformAccessTokenRequest(string UserPublicId, string Email, string DisplayName, PlatformRole Role);

public sealed record IssuedAccessToken(string Token, DateTime ExpiresAtUtc);

/// <summary>
/// Mints access tokens. Tenant tokens and platform tokens have DIFFERENT audiences, token types and
/// signing keys, so neither can ever authenticate where the other is expected.
/// </summary>
public interface IAccessTokenIssuer
{
    /// <summary>The tenant access-token lifetime (15 minutes).</summary>
    TimeSpan TenantTokenLifetime { get; }

    IssuedAccessToken IssueTenantToken(TenantAccessTokenRequest request);

    IssuedAccessToken IssuePlatformToken(PlatformAccessTokenRequest request);
}

public sealed record TokenPair(
    string AccessToken,
    DateTime AccessTokenExpiresAtUtc,
    string RefreshToken,
    DateTime RefreshTokenExpiresAtUtc);
