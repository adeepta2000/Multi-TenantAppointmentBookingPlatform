using Slotly.Domain.Common;

namespace Slotly.Domain.Platform;

/// <summary>
/// The platform-level audit log (spec §3.2, System): actions by platform staff, including every
/// impersonation start, every request made while impersonating, every blocked destructive attempt and
/// every end. Append-only: rows are inserted, never updated or deleted.
/// <para>
/// A PLATFORM record, readable across tenants by platform admins, so it is not an ITenantEntity.
/// <see cref="TenantId"/> references the affected tenant, when there is one.
/// </para>
/// </summary>
public sealed class PlatformAuditLog : AuditableEntity
{
    public const int MaxActionLength = 60;
    public const int MaxPathLength = 400;
    public const int MaxDetailsLength = 2000;
    public const int MaxCorrelationIdLength = 64;

    private PlatformAuditLog()
    {
    }

    public string Action { get; private set; } = null!;
    public long? PlatformUserId { get; private set; }
    public long? TenantId { get; private set; }
    public long? ImpersonationSessionId { get; private set; }
    public string? HttpMethod { get; private set; }
    public string? Path { get; private set; }
    public int? StatusCode { get; private set; }
    public string? Details { get; private set; }
    public string? IpAddress { get; private set; }
    public string? CorrelationId { get; private set; }

    public static PlatformAuditLog Record(
        string action,
        long? platformUserId,
        long? tenantId,
        long? impersonationSessionId,
        string? details = null,
        string? ipAddress = null,
        string? correlationId = null,
        string? httpMethod = null,
        string? path = null,
        int? statusCode = null)
    {
        if (string.IsNullOrWhiteSpace(action) || action.Length > MaxActionLength)
        {
            throw new DomainException("audit.action", "An audit entry needs an action.");
        }

        return new PlatformAuditLog
        {
            Action = action,
            PlatformUserId = platformUserId,
            TenantId = tenantId,
            ImpersonationSessionId = impersonationSessionId,
            Details = Truncate(details, MaxDetailsLength),
            IpAddress = Truncate(ipAddress, ImpersonationSession.MaxIpLength),
            CorrelationId = Truncate(correlationId, MaxCorrelationIdLength),
            HttpMethod = Truncate(httpMethod, 10),
            Path = Truncate(path, MaxPathLength),
            StatusCode = statusCode,
        };
    }

    /// <summary>
    /// Records the outcome of an entry written AHEAD of the action it describes. Entries are written
    /// before the action runs, so an action that cannot be audited does not run; the outcome is filled
    /// in once, afterwards.
    /// </summary>
    public void Complete(int statusCode)
    {
        if (StatusCode is not null)
        {
            throw new DomainException("audit.immutable", "An audit entry's outcome is recorded once.");
        }

        StatusCode = statusCode;
    }

    private static string? Truncate(string? value, int max) => value is { } v && v.Length > max ? v[..max] : value;
}

public static class PlatformAuditActions
{
    public const string PlatformLoginSucceeded = "platform.login.succeeded";
    public const string PlatformLoginFailed = "platform.login.failed";
    public const string ImpersonationStarted = "impersonation.started";
    public const string ImpersonationEnded = "impersonation.ended";
    public const string ImpersonationRequest = "impersonation.request";
    public const string ImpersonationDestructiveBlocked = "impersonation.destructive_blocked";
}
