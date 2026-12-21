using Slotly.Api.Tenancy;
using Slotly.Application.Abstractions.Security;
using Slotly.Application.Abstractions.Tenancy;

namespace Slotly.Api.Security;

/// <summary>
/// Security events, logged under the <see cref="Category"/> category so they can be routed to their own
/// sink and alerted on. Event ids are in the 9000 range (9001 is the SaveChanges isolation violation).
/// Never log a token, an API key or any other secret: only which tenant, which credential, where.
/// </summary>
public sealed partial class SecurityEvents(ILoggerFactory loggerFactory)
{
    public const string Category = SecurityLog.Category;

    public const int TenantCredentialMismatchId = 9002;
    public const int InvalidApiKeyId = 9003;
    public const int BearerTokenRejectedId = 9004;
    public const int TokenTenantUnknownId = 9005;
    public const int WrongAudienceForRouteId = SecurityLog.WrongAudienceForRouteId;
    public const int ImpersonationDestructiveBlockedId = SecurityLog.ImpersonationDestructiveBlockedId;
    public const int ImpersonationSessionInactiveId = SecurityLog.ImpersonationSessionInactiveId;

    private readonly ILogger _logger = loggerFactory.CreateLogger(Category);

    /// <summary>THE critical check: a credential for one tenant presented where another tenant is resolved.</summary>
    public void TenantCredentialMismatch(HttpContext context, string credential, string? credentialTenant, ResolvedTenant resolved, TenantSource resolvedFrom) =>
        LogTenantCredentialMismatch(
            _logger, credential, credentialTenant ?? "(none)", resolved.PublicId, resolvedFrom, context.Request.Host.Value, context.Request.Path, RemoteIp(context));

    public void InvalidApiKey(HttpContext context) =>
        LogInvalidApiKey(_logger, context.Request.Host.Value, context.Request.Path, RemoteIp(context));

    public void BearerTokenRejected(HttpContext context, Exception? failure) =>
        LogBearerTokenRejected(_logger, failure?.GetType().Name ?? "NoResult", context.Request.Host.Value, context.Request.Path, RemoteIp(context));

    public void TokenTenantUnknown(HttpContext context, string? credentialTenant) =>
        LogTokenTenantUnknown(_logger, credentialTenant ?? "(none)", context.Request.Host.Value, context.Request.Path, RemoteIp(context));

    /// <summary>A platform token on a tenant route, or a tenant token on a platform route.</summary>
    public void WrongAudienceForRoute(HttpContext context, string credential, string route) =>
        LogWrongAudienceForRoute(_logger, credential, route, context.Request.Host.Value, context.Request.Path, RemoteIp(context));

    public void ImpersonationDestructiveBlocked(HttpContext context, string sessionId) =>
        LogImpersonationDestructiveBlocked(_logger, sessionId, context.Request.Method, context.Request.Path, RemoteIp(context));

    public void ImpersonationSessionInactive(HttpContext context, string? sessionId) =>
        LogImpersonationSessionInactive(_logger, sessionId ?? "(none)", context.Request.Host.Value, context.Request.Path, RemoteIp(context));

    private static string RemoteIp(HttpContext context) => context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    [LoggerMessage(
        EventId = TenantCredentialMismatchId,
        EventName = "TenantCredentialMismatch",
        Level = LogLevel.Warning,
        Message = "SECURITY: {Credential} for tenant {CredentialTenant} presented to tenant {ResolvedTenant} (resolved from {ResolvedFrom}) on host {Host}, path {Path}, from {RemoteIp}. Rejected with 401.")]
    private static partial void LogTenantCredentialMismatch(
        ILogger logger, string credential, string credentialTenant, string resolvedTenant, TenantSource resolvedFrom, string? host, string path, string remoteIp);

    [LoggerMessage(
        EventId = InvalidApiKeyId,
        EventName = "InvalidApiKey",
        Level = LogLevel.Warning,
        Message = "SECURITY: invalid, revoked or expired API key on host {Host}, path {Path}, from {RemoteIp}. Rejected with 401.")]
    private static partial void LogInvalidApiKey(ILogger logger, string? host, string path, string remoteIp);

    [LoggerMessage(
        EventId = BearerTokenRejectedId,
        EventName = "BearerTokenRejected",
        Level = LogLevel.Warning,
        Message = "SECURITY: bearer token rejected ({Reason}) on host {Host}, path {Path}, from {RemoteIp}. Rejected with 401.")]
    private static partial void LogBearerTokenRejected(ILogger logger, string reason, string? host, string path, string remoteIp);

    [LoggerMessage(
        EventId = TokenTenantUnknownId,
        EventName = "TokenTenantUnknown",
        Level = LogLevel.Warning,
        Message = "SECURITY: validly signed token names tenant {CredentialTenant}, which does not resolve, on host {Host}, path {Path}, from {RemoteIp}. Rejected with 401.")]
    private static partial void LogTokenTenantUnknown(ILogger logger, string credentialTenant, string? host, string path, string remoteIp);

    [LoggerMessage(
        EventId = WrongAudienceForRouteId,
        EventName = "WrongAudienceForRoute",
        Level = LogLevel.Warning,
        Message = "SECURITY: {Credential} presented to a {Route} route on host {Host}, path {Path}, from {RemoteIp}. Rejected with 401.")]
    private static partial void LogWrongAudienceForRoute(ILogger logger, string credential, string route, string? host, string path, string remoteIp);

    [LoggerMessage(
        EventId = ImpersonationDestructiveBlockedId,
        EventName = "ImpersonationDestructiveBlocked",
        Level = LogLevel.Warning,
        Message = "SECURITY: destructive action {Method} {Path} refused during impersonation {SessionId}, from {RemoteIp}.")]
    private static partial void LogImpersonationDestructiveBlocked(ILogger logger, string sessionId, string method, string path, string remoteIp);

    [LoggerMessage(
        EventId = ImpersonationSessionInactiveId,
        EventName = "ImpersonationSessionInactive",
        Level = LogLevel.Warning,
        Message = "SECURITY: impersonation token for session {SessionId}, which is ended, expired or mismatched, on host {Host}, path {Path}, from {RemoteIp}. Rejected with 401.")]
    private static partial void LogImpersonationSessionInactive(ILogger logger, string sessionId, string? host, string path, string remoteIp);
}
