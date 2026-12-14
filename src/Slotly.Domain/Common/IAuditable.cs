namespace Slotly.Domain.Common;

/// <summary>
/// Audit columns present on every table. Stamped by the persistence interceptor, never by hand.
/// </summary>
public interface IAuditable
{
    DateTime CreatedAtUtc { get; }
    long? CreatedById { get; }
    DateTime? UpdatedAtUtc { get; }
    long? UpdatedById { get; }

    void StampCreated(DateTime atUtc, long? byId);
    void StampUpdated(DateTime atUtc, long? byId);
}

public abstract class AuditableEntity : Entity, IAuditable
{
    public DateTime CreatedAtUtc { get; private set; }
    public long? CreatedById { get; private set; }
    public DateTime? UpdatedAtUtc { get; private set; }
    public long? UpdatedById { get; private set; }

    void IAuditable.StampCreated(DateTime atUtc, long? byId)
    {
        CreatedAtUtc = atUtc;
        CreatedById = byId;
    }

    void IAuditable.StampUpdated(DateTime atUtc, long? byId)
    {
        UpdatedAtUtc = atUtc;
        UpdatedById = byId;
    }
}
