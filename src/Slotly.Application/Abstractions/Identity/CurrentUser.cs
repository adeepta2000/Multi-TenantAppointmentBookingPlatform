using Slotly.Domain.Identity;

namespace Slotly.Application.Abstractions.Identity;

public enum PrincipalKind
{
    Anonymous,
    TenantUser,
    PlatformUser,
    ApiKey,
}

/// <summary>A live platform impersonation the current request runs under (BR-18).</summary>
public sealed record ImpersonationInfo(
    long SessionId,
    string SessionPublicId,
    long PlatformUserId,
    string PlatformUserPublicId,
    DateTime ExpiresAtUtc);

public enum StaffScopeKind
{
    /// <summary>Sees nothing of this kind.</summary>
    None,

    /// <summary>Sees only rows of their own linked staff member (FR-9.6).</summary>
    Own,

    /// <summary>Sees every row in the tenant.</summary>
    All,
}

/// <summary>
/// Which staff members' calendars, bookings or customers the current user may see (FR-9.6). Queries
/// over staff-owned data apply this ON TOP of the tenant filter. A row outside the scope is not found
/// (404), exactly like a row of another tenant.
/// </summary>
public sealed record StaffScope(StaffScopeKind Kind, long? StaffMemberId)
{
    public static StaffScope All { get; } = new(StaffScopeKind.All, null);

    public static StaffScope None { get; } = new(StaffScopeKind.None, null);

    public static StaffScope Own(long staffMemberId) => new(StaffScopeKind.Own, staffMemberId);

    public bool Includes(long staffMemberId) =>
        Kind == StaffScopeKind.All || (Kind == StaffScopeKind.Own && StaffMemberId == staffMemberId);
}

/// <summary>The authenticated principal of the current request, set once by the API's principal middleware.</summary>
public interface ICurrentUser
{
    PrincipalKind Kind { get; }

    long? TenantUserId { get; }

    string? PublicId { get; }

    long? StaffMemberId { get; }

    long? PlatformUserId { get; }

    IReadOnlySet<string> Permissions { get; }

    ImpersonationInfo? Impersonation { get; }

    bool HasPermission(string permission);

    /// <summary>
    /// The scope granted by a "view all" / "view own" permission pair. "Own" needs a linked staff member:
    /// a Staff-role login that is not linked to one sees nothing rather than everything.
    /// </summary>
    StaffScope ScopeFor(string viewAllPermission, string viewOwnPermission);
}

public interface ICurrentUserSetter
{
    void SetTenantUser(long tenantUserId, string publicId, long? staffMemberId, IEnumerable<string> permissions, ImpersonationInfo? impersonation);

    void SetPlatformUser(long platformUserId, string publicId);

    void SetApiKey();
}

/// <summary>Scoped, set-once. Registered as <see cref="ICurrentUser"/>, <see cref="ICurrentUserSetter"/> and <see cref="ICurrentActor"/>.</summary>
public sealed class CurrentUser : ICurrentUser, ICurrentUserSetter, ICurrentActor
{
    private static readonly IReadOnlySet<string> NoPermissions = new HashSet<string>();

    public PrincipalKind Kind { get; private set; } = PrincipalKind.Anonymous;

    public long? TenantUserId { get; private set; }

    public string? PublicId { get; private set; }

    public long? StaffMemberId { get; private set; }

    public long? PlatformUserId { get; private set; }

    public IReadOnlySet<string> Permissions { get; private set; } = NoPermissions;

    public ImpersonationInfo? Impersonation { get; private set; }

    public long? ActorId => Kind switch
    {
        PrincipalKind.TenantUser when Impersonation is null => TenantUserId,
        PrincipalKind.PlatformUser => PlatformUserId,
        _ => null,
    };

    public StaffScope CalendarScope => ScopeFor(Domain.Identity.Permissions.CalendarViewAll, Domain.Identity.Permissions.CalendarViewOwn);

    public StaffScope BookingScope => ScopeFor(Domain.Identity.Permissions.BookingsViewAll, Domain.Identity.Permissions.BookingsViewOwn);

    public StaffScope CustomerScope => ScopeFor(Domain.Identity.Permissions.CustomersViewAll, Domain.Identity.Permissions.CustomersViewOwn);

    public bool HasPermission(string permission) => Permissions.Contains(permission);

    public StaffScope ScopeFor(string viewAllPermission, string viewOwnPermission)
    {
        if (Kind != PrincipalKind.TenantUser)
        {
            return StaffScope.None;
        }

        if (HasPermission(viewAllPermission))
        {
            return StaffScope.All;
        }

        return HasPermission(viewOwnPermission) && StaffMemberId is { } own ? StaffScope.Own(own) : StaffScope.None;
    }

    public void SetTenantUser(long tenantUserId, string publicId, long? staffMemberId, IEnumerable<string> permissions, ImpersonationInfo? impersonation)
    {
        EnsureUnset();
        Kind = PrincipalKind.TenantUser;
        TenantUserId = tenantUserId;
        PublicId = publicId;
        StaffMemberId = staffMemberId;
        Permissions = permissions.Where(Domain.Identity.Permissions.IsKnown).ToHashSet(StringComparer.Ordinal);
        Impersonation = impersonation;
    }

    public void SetPlatformUser(long platformUserId, string publicId)
    {
        EnsureUnset();
        Kind = PrincipalKind.PlatformUser;
        PlatformUserId = platformUserId;
        PublicId = publicId;
    }

    public void SetApiKey()
    {
        EnsureUnset();
        Kind = PrincipalKind.ApiKey;
    }

    private void EnsureUnset()
    {
        if (Kind != PrincipalKind.Anonymous)
        {
            throw new InvalidOperationException("The current user is already set for this scope.");
        }
    }
}
