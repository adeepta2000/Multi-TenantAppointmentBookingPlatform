using Slotly.Domain.Common;
using Slotly.Domain.Identity;
using Slotly.Shared.Ids;

namespace Slotly.Domain.Platform;

/// <summary>Stored as TINYINT. Values are explicit and never renumbered.</summary>
public enum PlatformRole : byte
{
    /// <summary>Everything, including plans and feature flags.</summary>
    SuperAdmin = 1,

    /// <summary>Tenant support: read tenant details and impersonate (audited, non-destructive).</summary>
    Support = 2,
}

/// <summary>
/// Slotly's own staff. A SEPARATE table from <see cref="TenantUser"/>, with its own sign-in, its own
/// token audience and its own signing key. Platform users are not tenant users, and no tenant role,
/// flag or claim can make a tenant user a platform user: conflating the two is how privilege
/// escalation happens. Not tenant-scoped: platform users belong to no tenant.
/// </summary>
public sealed class PlatformUser : AuditableEntity
{
    public const int MaxDisplayNameLength = 100;

    private PlatformUser()
    {
    }

    public string PublicId { get; private set; } = null!;

    /// <summary>Normalised; unique across the platform (platform staff are one organisation).</summary>
    public string Email { get; private set; } = null!;

    public string PasswordHash { get; private set; } = null!;
    public string DisplayName { get; private set; } = null!;
    public PlatformRole Role { get; private set; }
    public bool IsActive { get; private set; }
    public DateTime? LastLoginUtc { get; private set; }
    public int FailedLoginCount { get; private set; }
    public DateTime? LockoutEndUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    public static PlatformUser Create(string email, string passwordHash, string displayName, PlatformRole role, DateTimeOffset nowUtc)
    {
        if (!Enum.IsDefined(role))
        {
            throw new DomainException("platform_user.role", "Unknown platform role.");
        }

        var name = displayName?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > MaxDisplayNameLength)
        {
            throw new DomainException("platform_user.display_name", $"A display name is required and at most {MaxDisplayNameLength} characters.");
        }

        if (string.IsNullOrWhiteSpace(passwordHash) || passwordHash.Length > TenantUser.MaxPasswordHashLength)
        {
            throw new DomainException("platform_user.password_hash", "A password hash is required.");
        }

        return new PlatformUser
        {
            PublicId = PublicIds.NewUlid(nowUtc),
            Email = EmailAddress.Normalize(email, "platform_user.email"),
            PasswordHash = passwordHash,
            DisplayName = name,
            Role = role,
            IsActive = true,
        };
    }

    public bool IsLockedOut(DateTime nowUtc) => LoginLockout.IsLockedOut(LockoutEndUtc, nowUtc);

    public bool CanSignIn(DateTime nowUtc) => IsActive && !IsLockedOut(nowUtc);

    /// <summary>Both platform roles may impersonate; every impersonation is audited and non-destructive (BR-18).</summary>
    public bool CanImpersonate => IsActive && Role is PlatformRole.SuperAdmin or PlatformRole.Support;

    public void RecordFailedLogin(DateTime nowUtc) =>
        (FailedLoginCount, LockoutEndUtc) = LoginLockout.RecordFailure(FailedLoginCount, LockoutEndUtc, nowUtc);

    public void RecordSuccessfulLogin(DateTime nowUtc)
    {
        FailedLoginCount = 0;
        LockoutEndUtc = null;
        LastLoginUtc = nowUtc;
    }

    public void ReplacePasswordHash(string passwordHash) =>
        PasswordHash = string.IsNullOrWhiteSpace(passwordHash) ? throw new DomainException("platform_user.password_hash", "A password hash is required.") : passwordHash;

    public void Deactivate() => IsActive = false;
}
