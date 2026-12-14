namespace Slotly.Application.Abstractions.Identity;

/// <summary>
/// Who is performing the current operation, for the CreatedById / UpdatedById audit columns.
/// Phase 2 (auth) supplies the real implementation; until then the actor is unknown (null).
/// </summary>
public interface ICurrentActor
{
    long? ActorId { get; }
}

public sealed class AnonymousActor : ICurrentActor
{
    public long? ActorId => null;
}
