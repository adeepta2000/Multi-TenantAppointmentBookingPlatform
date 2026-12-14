namespace Slotly.Domain.Common;

/// <summary>A domain invariant was violated. <see cref="Code"/> names the constraint, for ProblemDetails.</summary>
public sealed class DomainException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
