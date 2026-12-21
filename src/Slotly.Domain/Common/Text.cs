namespace Slotly.Domain.Common;

/// <summary>Trims and length-checks free text, naming the rule in the <see cref="DomainException"/> it throws.</summary>
public static class Text
{
    public static string Required(string? value, int maxLength, string code, string label)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > maxLength)
        {
            throw new DomainException(code, $"{label} is required and at most {maxLength} characters.");
        }

        return trimmed;
    }

    public static string? Optional(string? value, int maxLength, string code, string label)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        return trimmed.Length <= maxLength
            ? trimmed
            : throw new DomainException(code, $"{label} is at most {maxLength} characters.");
    }
}
