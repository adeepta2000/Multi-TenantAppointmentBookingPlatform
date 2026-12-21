using Slotly.Domain.Common;

namespace Slotly.Domain.Identity;

/// <summary>
/// Password rules (NIST SP 800-63B style): a minimum length and nothing else. No composition rules,
/// no forced rotation. Long passphrases are welcome; the upper bound only caps hashing cost.
/// </summary>
public static class PasswordPolicy
{
    public const int MinLength = 10;
    public const int MaxLength = 128;

    public static void Validate(string? password)
    {
        if (password is null || password.Length < MinLength || password.Length > MaxLength)
        {
            throw new DomainException("password.length", $"A password must be {MinLength} to {MaxLength} characters long.");
        }

        if (string.IsNullOrWhiteSpace(password))
        {
            throw new DomainException("password.blank", "A password cannot be only spaces.");
        }
    }
}
