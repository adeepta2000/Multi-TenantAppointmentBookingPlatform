using Slotly.Domain.Common;

namespace Slotly.Domain.Identity;

/// <summary>
/// A tenant user's refresh token: <see cref="Lifetime"/> long, single use, stored only as a hash.
/// <para>
/// Every sign-in starts a FAMILY (<see cref="FamilyId"/>). Each refresh consumes the presented token and
/// issues its successor in the same family. Presenting a token that was already consumed means two
/// parties hold it, so the legitimate user's token has been stolen (or the attacker's): the whole
/// family is revoked and both must sign in again.
/// </para>
/// </summary>
public sealed class RefreshToken : AuditableEntity, ITenantEntity
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    public const int MaxReasonLength = 40;
    public const int MaxIpLength = 45;

    private RefreshToken()
    {
    }

    public long TenantId { get; set; }
    public long TenantUserId { get; private set; }
    public Guid FamilyId { get; private set; }
    public byte[] TokenHash { get; private set; } = null!;
    public DateTime ExpiresAtUtc { get; private set; }
    public DateTime? ConsumedAtUtc { get; private set; }
    public DateTime? RevokedAtUtc { get; private set; }
    public string? RevokedReason { get; private set; }
    public string? CreatedByIp { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    /// <summary>Issues a token. The returned plaintext is the only copy: hand it to the client, never store it.</summary>
    public static (RefreshToken Token, string Plaintext) Issue(
        string tenantPublicId,
        long tenantUserId,
        Guid familyId,
        string? ipAddress,
        DateTimeOffset nowUtc)
    {
        if (tenantUserId <= 0)
        {
            throw new DomainException("refresh_token.user", "A refresh token belongs to a saved tenant user.");
        }

        var plaintext = TenantScopedToken.Create(tenantPublicId);
        var token = new RefreshToken
        {
            TenantUserId = tenantUserId,
            FamilyId = familyId == Guid.Empty ? throw new DomainException("refresh_token.family", "A family id is required.") : familyId,
            TokenHash = TenantScopedToken.Hash(plaintext),
            ExpiresAtUtc = nowUtc.UtcDateTime + Lifetime,
            CreatedByIp = ipAddress is { Length: > MaxIpLength } ? ipAddress[..MaxIpLength] : ipAddress,
        };

        return (token, plaintext);
    }

    public bool IsExpired(DateTime nowUtc) => ExpiresAtUtc <= nowUtc;

    /// <summary>Already consumed or revoked: presenting it again is a reuse.</summary>
    public bool IsSpent => ConsumedAtUtc is not null || RevokedAtUtc is not null;

    public void Consume(DateTime nowUtc)
    {
        if (IsSpent)
        {
            throw new DomainException("refresh_token.spent", "This refresh token has already been used.");
        }

        ConsumedAtUtc = nowUtc;
    }

    public void Revoke(DateTime nowUtc, string reason)
    {
        if (RevokedAtUtc is not null)
        {
            return;
        }

        RevokedAtUtc = nowUtc;
        RevokedReason = reason.Length > MaxReasonLength ? reason[..MaxReasonLength] : reason;
    }
}

public static class RefreshTokenRevocationReasons
{
    public const string ReuseDetected = "reuse-detected";
    public const string Logout = "logout";
    public const string UserDeactivated = "user-deactivated";
}
