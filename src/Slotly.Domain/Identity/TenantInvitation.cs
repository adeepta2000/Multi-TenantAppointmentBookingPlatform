using Slotly.Domain.Common;
using Slotly.Shared.Ids;

namespace Slotly.Domain.Identity;

/// <summary>
/// An invitation to join a tenant with a role. The token (<see cref="TenantScopedToken"/>) is shown to
/// the inviter once and stored only as a SHA-256 hash; it expires after <see cref="Lifetime"/> and can
/// be accepted once.
/// </summary>
public sealed class TenantInvitation : AuditableEntity, ITenantEntity
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    private TenantInvitation()
    {
    }

    public long TenantId { get; set; }
    public string PublicId { get; private set; } = null!;
    public string Email { get; private set; } = null!;
    public long RoleId { get; private set; }
    public Role Role { get; private set; } = null!;
    public byte[] TokenHash { get; private set; } = null!;
    public DateTime ExpiresAtUtc { get; private set; }
    public DateTime? AcceptedAtUtc { get; private set; }
    public DateTime? RevokedAtUtc { get; private set; }

    /// <summary>The inviting tenant user. Null when issued during platform impersonation.</summary>
    public long? InvitedById { get; private set; }

    /// <summary>Issues an invitation. The returned token is the only copy: deliver it, never store it.</summary>
    public static (TenantInvitation Invitation, string Token) Issue(
        string tenantPublicId,
        string email,
        Role role,
        long? invitedById,
        DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(role);
        var token = TenantScopedToken.Create(tenantPublicId);

        var invitation = new TenantInvitation
        {
            PublicId = PublicIds.NewUlid(nowUtc),
            Email = EmailAddress.Normalize(email, "invitation.email"),
            Role = role,
            TokenHash = TenantScopedToken.Hash(token),
            ExpiresAtUtc = nowUtc.UtcDateTime + Lifetime,
            InvitedById = invitedById,
        };

        return (invitation, token);
    }

    public bool IsPending(DateTime nowUtc) => AcceptedAtUtc is null && RevokedAtUtc is null && ExpiresAtUtc > nowUtc;

    public void Accept(DateTime nowUtc)
    {
        if (!IsPending(nowUtc))
        {
            throw new DomainException("invitation.not_pending", "This invitation has expired, was revoked, or has already been used.");
        }

        AcceptedAtUtc = nowUtc;
    }

    public void Revoke(DateTime nowUtc) => RevokedAtUtc ??= nowUtc;
}
