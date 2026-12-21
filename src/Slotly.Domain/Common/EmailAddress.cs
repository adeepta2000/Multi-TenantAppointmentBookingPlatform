namespace Slotly.Domain.Common;

/// <summary>
/// Email addresses are compared case-insensitively, so they are stored normalised: trimmed and
/// lower-cased. Shape checks only: deliverability is proven by the invitation or sign-in link.
/// </summary>
public static class EmailAddress
{
    public const int MaxLength = 256;

    public static string Normalize(string? email, string code = "email.invalid")
    {
        var value = email?.Trim().ToLowerInvariant() ?? string.Empty;
        if (value.Length is 0 or > MaxLength)
        {
            throw new DomainException(code, $"An email address is required and at most {MaxLength} characters.");
        }

        var at = value.IndexOf('@', StringComparison.Ordinal);
        if (at <= 0 || at != value.LastIndexOf('@') || at == value.Length - 1 || value.Any(char.IsWhiteSpace))
        {
            throw new DomainException(code, "The email address is not valid.");
        }

        return value;
    }
}
