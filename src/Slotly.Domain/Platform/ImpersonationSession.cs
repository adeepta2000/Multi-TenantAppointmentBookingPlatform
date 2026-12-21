using Slotly.Domain.Common;
using Slotly.Shared.Ids;

namespace Slotly.Domain.Platform;

/// <summary>
/// A platform user acting inside a tenant's dashboard as one of its users (BR-18): audit-logged,
/// banner-visible, time-limited, and unable to perform destructive actions.
/// <para>
/// A PLATFORM record: platform admins list sessions across tenants, so it is not an ITenantEntity.
/// <see cref="TenantId"/> is a reference to the impersonated tenant, not an isolation key.
/// </para>
/// </summary>
public sealed class ImpersonationSession : AuditableEntity
{
    public const int MinReasonLength = 10;
    public const int MaxReasonLength = 500;
    public const int MaxEndReasonLength = 40;
    public const int MaxIpLength = 45;

    public static readonly TimeSpan DefaultDuration = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan MinDuration = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan MaxDuration = TimeSpan.FromMinutes(60);

    private ImpersonationSession()
    {
    }

    public string PublicId { get; private set; } = null!;
    public long PlatformUserId { get; private set; }
    public long TenantId { get; private set; }

    /// <summary>The tenant user being impersonated (usually the owner).</summary>
    public long TenantUserId { get; private set; }

    /// <summary>Typed by the platform user before the session starts; required.</summary>
    public string Reason { get; private set; } = null!;

    public DateTime StartedAtUtc { get; private set; }

    /// <summary>The hard time limit. The access token expires here too and cannot be refreshed.</summary>
    public DateTime ExpiresAtUtc { get; private set; }

    /// <summary>Set when the session is ended early. A session that simply ran out has only <see cref="ExpiresAtUtc"/>.</summary>
    public DateTime? EndedAtUtc { get; private set; }

    public string? EndReason { get; private set; }
    public string? IpAddress { get; private set; }

    public static ImpersonationSession Start(
        long platformUserId,
        long tenantId,
        long tenantUserId,
        string reason,
        TimeSpan? duration,
        string? ipAddress,
        DateTimeOffset nowUtc)
    {
        if (platformUserId <= 0 || tenantId <= 0 || tenantUserId <= 0)
        {
            throw new DomainException("impersonation.target", "An impersonation needs a platform user, a tenant and a tenant user.");
        }

        var typed = reason?.Trim();
        if (string.IsNullOrEmpty(typed) || typed.Length < MinReasonLength || typed.Length > MaxReasonLength)
        {
            throw new DomainException(
                "impersonation.reason",
                $"A reason of {MinReasonLength} to {MaxReasonLength} characters is required to impersonate a tenant.");
        }

        var length = duration ?? DefaultDuration;
        if (length < MinDuration || length > MaxDuration)
        {
            throw new DomainException(
                "impersonation.duration",
                $"An impersonation lasts between {MinDuration.TotalMinutes:0} and {MaxDuration.TotalMinutes:0} minutes.");
        }

        var started = nowUtc.UtcDateTime;
        return new ImpersonationSession
        {
            PublicId = PublicIds.NewUlid(nowUtc),
            PlatformUserId = platformUserId,
            TenantId = tenantId,
            TenantUserId = tenantUserId,
            Reason = typed,
            StartedAtUtc = started,
            ExpiresAtUtc = started + length,
            IpAddress = ipAddress is { Length: > MaxIpLength } ? ipAddress[..MaxIpLength] : ipAddress,
        };
    }

    public bool IsActive(DateTime nowUtc) => EndedAtUtc is null && ExpiresAtUtc > nowUtc;

    /// <summary>Ends the session early. Idempotent: the first end wins.</summary>
    public bool End(DateTime nowUtc, string reason)
    {
        if (!IsActive(nowUtc))
        {
            return false;
        }

        EndedAtUtc = nowUtc;
        EndReason = reason.Length > MaxEndReasonLength ? reason[..MaxEndReasonLength] : reason;
        return true;
    }
}
