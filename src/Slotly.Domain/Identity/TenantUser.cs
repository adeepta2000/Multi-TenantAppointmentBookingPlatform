using Slotly.Domain.Common;
using Slotly.Shared.Ids;

namespace Slotly.Domain.Identity;

/// <summary>
/// A person who signs in to ONE tenant's dashboard. Scoped per tenant: the email is unique per tenant,
/// never globally, so the same person may hold accounts at two businesses, and that is a feature.
/// <para>
/// Tenant users are never platform staff. <see cref="Platform.PlatformUser"/> is a separate table with
/// separate authentication; no role, flag or claim turns one into the other.
/// </para>
/// </summary>
public sealed class TenantUser : AuditableEntity, ITenantEntity
{
    public const int MaxNameLength = 100;
    public const int MaxPhoneLength = 32;
    public const int MaxPasswordHashLength = 256;

    private readonly List<TenantUserRole> _roles = [];

    private TenantUser()
    {
    }

    public long TenantId { get; set; }
    public string PublicId { get; private set; } = null!;

    /// <summary>Normalised (trimmed, lower-case). Unique per tenant: <c>(TenantId, Email)</c>.</summary>
    public string Email { get; private set; } = null!;

    public string PasswordHash { get; private set; } = null!;
    public string FirstName { get; private set; } = null!;
    public string LastName { get; private set; } = null!;
    public string? Phone { get; private set; }

    /// <summary>
    /// Optional link to the bookable staff member this login belongs to. Staff may be bookable without
    /// any login, and a Staff-role user's "own" calendar is this staff member's. The StaffMembers table
    /// arrives in phase 3, which adds the foreign key.
    /// </summary>
    public long? StaffMemberId { get; private set; }

    public bool IsOwner { get; private set; }
    public bool IsActive { get; private set; }
    public DateTime? LastLoginUtc { get; private set; }
    public bool MustChangePassword { get; private set; }
    public int FailedLoginCount { get; private set; }
    public DateTime? LockoutEndUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    public IReadOnlyCollection<TenantUserRole> Roles => _roles;

    public static TenantUser Create(
        string email,
        string passwordHash,
        string firstName,
        string lastName,
        string? phone,
        bool isOwner,
        DateTimeOffset nowUtc)
    {
        if (string.IsNullOrWhiteSpace(passwordHash) || passwordHash.Length > MaxPasswordHashLength)
        {
            throw new DomainException("user.password_hash", "A password hash is required.");
        }

        return new TenantUser
        {
            PublicId = PublicIds.NewUlid(nowUtc),
            Email = EmailAddress.Normalize(email, "user.email"),
            PasswordHash = passwordHash,
            FirstName = RequireName(firstName, "user.first_name", "First name"),
            LastName = RequireName(lastName, "user.last_name", "Last name"),
            Phone = string.IsNullOrWhiteSpace(phone) ? null
                : phone.Trim().Length <= MaxPhoneLength ? phone.Trim()
                : throw new DomainException("user.phone", $"A phone number is at most {MaxPhoneLength} characters."),
            IsOwner = isOwner,
            IsActive = true,
        };
    }

    public bool IsLockedOut(DateTime nowUtc) => LoginLockout.IsLockedOut(LockoutEndUtc, nowUtc);

    /// <summary>True when this user may sign in right now (the password is checked separately).</summary>
    public bool CanSignIn(DateTime nowUtc) => IsActive && !IsLockedOut(nowUtc);

    public void RecordFailedLogin(DateTime nowUtc) =>
        (FailedLoginCount, LockoutEndUtc) = LoginLockout.RecordFailure(FailedLoginCount, LockoutEndUtc, nowUtc);

    public void RecordSuccessfulLogin(DateTime nowUtc)
    {
        FailedLoginCount = 0;
        LockoutEndUtc = null;
        LastLoginUtc = nowUtc;
    }

    /// <summary>Replaces the stored hash, e.g. when the hasher's work factor has been raised.</summary>
    public void ReplacePasswordHash(string passwordHash)
    {
        if (string.IsNullOrWhiteSpace(passwordHash) || passwordHash.Length > MaxPasswordHashLength)
        {
            throw new DomainException("user.password_hash", "A password hash is required.");
        }

        PasswordHash = passwordHash;
    }

    public void LinkStaffMember(long? staffMemberId) => StaffMemberId = staffMemberId is > 0 or null
        ? staffMemberId
        : throw new DomainException("user.staff_member", "A staff member id is a positive key.");

    public void AssignRole(Role role)
    {
        ArgumentNullException.ThrowIfNull(role);
        if (_roles.Any(r => ReferenceEquals(r.Role, role) || (role.Id != 0 && r.RoleId == role.Id)))
        {
            return;
        }

        _roles.Add(new TenantUserRole(role));
    }

    public void Deactivate()
    {
        if (IsOwner)
        {
            throw new DomainException("user.owner_deactivate", "The owner's account cannot be deactivated. Transfer ownership first.");
        }

        IsActive = false;
    }

    private static string RequireName(string? value, string code, string label)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > MaxNameLength)
        {
            throw new DomainException(code, $"{label} is required and at most {MaxNameLength} characters.");
        }

        return trimmed;
    }
}

/// <summary>Assigns a tenant role to a tenant user. Both belong to the same tenant (enforced by composite foreign keys).</summary>
public sealed class TenantUserRole : AuditableEntity, ITenantEntity
{
    private TenantUserRole()
    {
    }

    internal TenantUserRole(Role role) => Role = role;

    public long TenantId { get; set; }
    public long TenantUserId { get; private set; }
    public long RoleId { get; private set; }
    public Role Role { get; private set; } = null!;
}
