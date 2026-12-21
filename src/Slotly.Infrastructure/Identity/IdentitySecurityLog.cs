using Microsoft.Extensions.Logging;
using Slotly.Application.Abstractions.Security;

namespace Slotly.Infrastructure.Identity;

/// <summary>Identity security events, under <see cref="SecurityLog.Category"/>. Never logs a secret.</summary>
public sealed partial class IdentitySecurityLog(ILoggerFactory loggerFactory)
{
    private readonly ILogger _logger = loggerFactory.CreateLogger(SecurityLog.Category);

    public void LockedOut(string userKind, string userPublicId, long? tenantId, DateTime lockoutEndUtc) =>
        LogLockedOut(_logger, userKind, userPublicId, tenantId?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "(platform)", lockoutEndUtc);

    public void RefreshTokenReuse(long tenantId, long tenantUserId, Guid familyId, int revoked) =>
        LogRefreshTokenReuse(_logger, tenantId, tenantUserId, familyId, revoked);

    public void ImpersonationStarted(string sessionPublicId, string platformUserPublicId, long tenantId, string tenantUserPublicId, DateTime expiresAtUtc) =>
        LogImpersonationStarted(_logger, sessionPublicId, platformUserPublicId, tenantId, tenantUserPublicId, expiresAtUtc);

    public void ImpersonationEnded(string sessionPublicId, long tenantId, string reason) =>
        LogImpersonationEnded(_logger, sessionPublicId, tenantId, reason);

    [LoggerMessage(EventId = SecurityLog.LoginLockedOutId, EventName = "LoginLockedOut", Level = LogLevel.Warning,
        Message = "SECURITY: {UserKind} {UserPublicId} (tenant {Tenant}) locked out after repeated failed sign-ins, until {LockoutEndUtc:O}.")]
    private static partial void LogLockedOut(ILogger logger, string userKind, string userPublicId, string tenant, DateTime lockoutEndUtc);

    [LoggerMessage(EventId = SecurityLog.RefreshTokenReuseId, EventName = "RefreshTokenReuse", Level = LogLevel.Warning,
        Message = "SECURITY: refresh token reuse for tenant {TenantId}, user {TenantUserId}, family {FamilyId}. Revoked {Revoked} token(s) in the family.")]
    private static partial void LogRefreshTokenReuse(ILogger logger, long tenantId, long tenantUserId, Guid familyId, int revoked);

    [LoggerMessage(EventId = SecurityLog.ImpersonationStartedId, EventName = "ImpersonationStarted", Level = LogLevel.Warning,
        Message = "SECURITY: impersonation {SessionId} started by platform user {PlatformUserId} in tenant {TenantId} as {TenantUserId}, until {ExpiresAtUtc:O}.")]
    private static partial void LogImpersonationStarted(ILogger logger, string sessionId, string platformUserId, long tenantId, string tenantUserId, DateTime expiresAtUtc);

    [LoggerMessage(EventId = SecurityLog.ImpersonationEndedId, EventName = "ImpersonationEnded", Level = LogLevel.Information,
        Message = "SECURITY: impersonation {SessionId} in tenant {TenantId} ended ({Reason}).")]
    private static partial void LogImpersonationEnded(ILogger logger, string sessionId, long tenantId, string reason);
}
