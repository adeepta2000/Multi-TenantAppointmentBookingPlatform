using System.Globalization;
using System.Security.Cryptography;

namespace Slotly.Application.Identity;

public enum PasswordVerification
{
    Failed,
    Success,

    /// <summary>Correct, but hashed with weaker parameters than today's: rehash and store.</summary>
    SuccessRehashNeeded,
}

public interface IPasswordHasher
{
    string Hash(string password);

    PasswordVerification Verify(string storedHash, string password);

    /// <summary>
    /// Burns the same time as a real verification. Called when the account does not exist, so response
    /// timing does not reveal which emails have accounts.
    /// </summary>
    void VerifyAgainstDummy(string password);
}

/// <summary>
/// PBKDF2-HMAC-SHA512 with a per-password random salt (OWASP: 210,000 iterations for SHA-512).
/// Stored as <c>pbkdf2-sha512${iterations}${salt}${hash}</c> (base64), so the work factor can be raised
/// later: older hashes still verify and are flagged for rehash on the next successful sign-in.
/// </summary>
public sealed class Pbkdf2PasswordHasher : IPasswordHasher
{
    public const int DefaultIterations = 210_000;
    public const int MinimumIterations = 100_000;
    public const string Scheme = "pbkdf2-sha512";

    private const int SaltBytes = 16;
    private const int HashBytes = 32;

    private readonly int _iterations;
    private readonly Lazy<string> _dummyHash;

    public Pbkdf2PasswordHasher(int iterations = DefaultIterations)
    {
        if (iterations < MinimumIterations)
        {
            throw new ArgumentOutOfRangeException(nameof(iterations), iterations, $"At least {MinimumIterations} iterations are required.");
        }

        _iterations = iterations;
        _dummyHash = new Lazy<string>(() => Hash(Convert.ToBase64String(RandomNumberGenerator.GetBytes(18))));
    }

    public string Hash(string password)
    {
        ArgumentNullException.ThrowIfNull(password);
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var hash = Derive(password, salt, _iterations);
        return string.Create(CultureInfo.InvariantCulture, $"{Scheme}${_iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}");
    }

    public PasswordVerification Verify(string storedHash, string password)
    {
        if (string.IsNullOrEmpty(storedHash) || password is null)
        {
            return PasswordVerification.Failed;
        }

        var parts = storedHash.Split('$');
        if (parts.Length != 4
            || parts[0] != Scheme
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var iterations)
            || iterations < MinimumIterations)
        {
            return PasswordVerification.Failed;
        }

        byte[] salt, expected;
        try
        {
            salt = Convert.FromBase64String(parts[2]);
            expected = Convert.FromBase64String(parts[3]);
        }
        catch (FormatException)
        {
            return PasswordVerification.Failed;
        }

        if (salt.Length != SaltBytes || expected.Length != HashBytes)
        {
            return PasswordVerification.Failed;
        }

        var actual = Derive(password, salt, iterations);
        if (!CryptographicOperations.FixedTimeEquals(actual, expected))
        {
            return PasswordVerification.Failed;
        }

        return iterations < _iterations ? PasswordVerification.SuccessRehashNeeded : PasswordVerification.Success;
    }

    public void VerifyAgainstDummy(string password) => _ = Verify(_dummyHash.Value, password ?? string.Empty);

    private static byte[] Derive(string password, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA512, HashBytes);
}
