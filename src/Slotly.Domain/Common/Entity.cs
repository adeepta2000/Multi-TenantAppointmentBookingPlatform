namespace Slotly.Domain.Common;

/// <summary>Base for persisted entities. <see cref="Id"/> is the internal BIGINT key and never leaves the API.</summary>
public abstract class Entity
{
    public long Id { get; protected set; }
}
