namespace Slotly.Application.Abstractions.Identity;

/// <summary>
/// Who is performing the current operation, for the CreatedById / UpdatedById audit columns.
/// On tenant tables this is the acting tenant user; on platform tables, the acting platform user.
/// Null when no user acts (anonymous requests, background jobs) and during platform impersonation,
/// whose actions are attributed in the platform audit log instead of to the impersonated user.
/// </summary>
public interface ICurrentActor
{
    long? ActorId { get; }
}

public sealed class AnonymousActor : ICurrentActor
{
    public long? ActorId => null;
}
