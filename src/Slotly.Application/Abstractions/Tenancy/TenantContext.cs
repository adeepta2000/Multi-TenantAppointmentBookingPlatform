namespace Slotly.Application.Abstractions.Tenancy;

/// <summary>Scoped, set-once tenant context. Registered as both <see cref="ITenantContext"/> and <see cref="ITenantContextSetter"/>.</summary>
public sealed class TenantContext : ITenantContext, ITenantContextSetter
{
    private long? _tenantId;

    public long? TenantId => _tenantId;

    public bool IsResolved => _tenantId.HasValue;

    public long RequiredTenantId => _tenantId ?? throw new TenantNotResolvedException();

    public void SetTenant(long tenantId)
    {
        if (tenantId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(tenantId), tenantId, "A tenant id is a positive key.");
        }

        if (_tenantId is { } current && current != tenantId)
        {
            throw new TenantIsolationViolationException(
                $"The tenant context is already set to {current} and cannot change to {tenantId} within the same scope.");
        }

        _tenantId = tenantId;
    }
}
