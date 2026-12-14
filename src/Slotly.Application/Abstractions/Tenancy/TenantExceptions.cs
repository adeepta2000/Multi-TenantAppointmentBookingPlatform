namespace Slotly.Application.Abstractions.Tenancy;

/// <summary>Tenant-scoped work was attempted without a resolved tenant.</summary>
public sealed class TenantNotResolvedException()
    : InvalidOperationException("No tenant is resolved for this operation. Tenant-scoped work requires a tenant context.");

/// <summary>
/// An operation would have crossed a tenant boundary. This is a security event, not a validation
/// error: log it as such. At the HTTP edge it maps to 404, never 403 (a 403 confirms the record exists).
/// </summary>
public sealed class TenantIsolationViolationException(string message) : InvalidOperationException(message);
