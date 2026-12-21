namespace Slotly.Domain.Identity;

/// <summary>
/// Account lockout, shared by tenant users and platform users: after <see cref="MaxFailedAttempts"/>
/// consecutive failed sign-ins the account is locked for <see cref="Duration"/>, even to the right
/// password. The counter restarts when the lock is applied and on every successful sign-in.
/// </summary>
public static class LoginLockout
{
    public const int MaxFailedAttempts = 5;

    public static readonly TimeSpan Duration = TimeSpan.FromMinutes(15);

    public static bool IsLockedOut(DateTime? lockoutEndUtc, DateTime nowUtc) => lockoutEndUtc > nowUtc;

    /// <summary>Applies one failed attempt. Returns the new counter and lockout end.</summary>
    public static (int FailedCount, DateTime? LockoutEndUtc) RecordFailure(int failedCount, DateTime? lockoutEndUtc, DateTime nowUtc)
    {
        if (IsLockedOut(lockoutEndUtc, nowUtc))
        {
            // Attempts during a lock neither extend it nor count towards the next one.
            return (failedCount, lockoutEndUtc);
        }

        var count = failedCount + 1;
        return count >= MaxFailedAttempts ? (0, nowUtc + Duration) : (count, lockoutEndUtc);
    }
}
