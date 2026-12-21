using Microsoft.EntityFrameworkCore;
using Slotly.Application.Common;
using Slotly.Application.Identity;
using Slotly.Domain.Common;
using Slotly.Domain.Platform;
using Slotly.Infrastructure.Persistence;

namespace Slotly.Infrastructure.Identity;

/// <summary>
/// Platform-staff sign-in. Separate table, separate token audience, separate signing key from tenant
/// sign-in. Platform tokens are short-lived and are not refreshable: staff sign in again.
/// </summary>
public sealed class PlatformAuthService(
    SlotlyDbContext db,
    IPasswordHasher hasher,
    IAccessTokenIssuer tokens,
    TimeProvider clock,
    IdentitySecurityLog securityLog)
{
    public async Task<Result<IssuedAccessToken>> LoginAsync(string? email, string? password, string? ipAddress, string? correlationId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        password ??= string.Empty;

        string normalized;
        try
        {
            normalized = EmailAddress.Normalize(email);
        }
        catch (DomainException)
        {
            hasher.VerifyAgainstDummy(password);
            return Result<IssuedAccessToken>.Unauthorized(AuthFailureCodes.InvalidCredentials);
        }

        var user = await db.PlatformUsers.SingleOrDefaultAsync(u => u.Email == normalized, ct);
        if (user is null)
        {
            hasher.VerifyAgainstDummy(password);
            return Result<IssuedAccessToken>.Unauthorized(AuthFailureCodes.InvalidCredentials);
        }

        if (!user.CanSignIn(now.UtcDateTime))
        {
            hasher.VerifyAgainstDummy(password);
            db.PlatformAuditLogs.Add(PlatformAuditLog.Record(PlatformAuditActions.PlatformLoginFailed, user.Id, null, null, "Account inactive or locked", ipAddress, correlationId));
            await SaveIgnoringConcurrencyAsync(ct);
            return Result<IssuedAccessToken>.Unauthorized(AuthFailureCodes.InvalidCredentials);
        }

        var verification = hasher.Verify(user.PasswordHash, password);
        if (verification == PasswordVerification.Failed)
        {
            user.RecordFailedLogin(now.UtcDateTime);
            db.PlatformAuditLogs.Add(PlatformAuditLog.Record(PlatformAuditActions.PlatformLoginFailed, user.Id, null, null, "Wrong password", ipAddress, correlationId));
            await SaveIgnoringConcurrencyAsync(ct);
            if (user.IsLockedOut(now.UtcDateTime))
            {
                securityLog.LockedOut("Platform user", user.PublicId, null, user.LockoutEndUtc!.Value);
            }

            return Result<IssuedAccessToken>.Unauthorized(AuthFailureCodes.InvalidCredentials);
        }

        if (verification == PasswordVerification.SuccessRehashNeeded)
        {
            user.ReplacePasswordHash(hasher.Hash(password));
        }

        user.RecordSuccessfulLogin(now.UtcDateTime);
        db.PlatformAuditLogs.Add(PlatformAuditLog.Record(PlatformAuditActions.PlatformLoginSucceeded, user.Id, null, null, null, ipAddress, correlationId));

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result<IssuedAccessToken>.Unauthorized(AuthFailureCodes.InvalidCredentials);
        }

        return Result<IssuedAccessToken>.Ok(tokens.IssuePlatformToken(new PlatformAccessTokenRequest(user.PublicId, user.Email, user.DisplayName, user.Role)));
    }

    private async Task SaveIgnoringConcurrencyAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // The attempt is refused either way.
        }
    }
}
