namespace Slotly.Application.Abstractions.Security;

/// <summary>
/// Security events are logged under one category so they can be routed to their own sink and alerted
/// on. Event ids are in the 9000 range. Never log a password, token, API key or any other secret.
/// </summary>
public static class SecurityLog
{
    public const string Category = "Slotly.Security";

    // 9001-9005: tenancy (SaveChanges violation, credential mismatch, API key, bearer, unknown tenant).
    public const int LoginLockedOutId = 9010;
    public const int RefreshTokenReuseId = 9011;
    public const int ImpersonationStartedId = 9012;
    public const int ImpersonationEndedId = 9013;
    public const int ImpersonationDestructiveBlockedId = 9014;
    public const int WrongAudienceForRouteId = 9015;
    public const int ImpersonationSessionInactiveId = 9016;
    public const int LoginTenantMismatchId = 9017;
}
