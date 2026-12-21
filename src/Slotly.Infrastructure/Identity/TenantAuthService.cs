using Microsoft.EntityFrameworkCore;
using Slotly.Application.Abstractions.Tenancy;
using Slotly.Application.Common;
using Slotly.Application.Identity;
using Slotly.Domain.Common;
using Slotly.Domain.Identity;
using Slotly.Infrastructure.Persistence;

namespace Slotly.Infrastructure.Identity;

public static class AuthFailureCodes
{
    /// <summary>Wrong email, wrong password, inactive or locked account: deliberately one code, one message.</summary>
    public const string InvalidCredentials = "auth.invalid_credentials";

    public const string InvalidToken = "auth.invalid_token";
    public const string TokenReused = "auth.token_reused";
}

/// <summary>
/// Tenant-user sign-in, refresh-token rotation and sign-out. Every query runs under the tenant query
/// filter: the caller resolves the tenant (from the route, the token's tenant prefix, or the host) and
/// sets the tenant context BEFORE resolving this service.
/// </summary>
public sealed class TenantAuthService(
    SlotlyDbContext db,
    ITenantContext tenantContext,
    IPasswordHasher hasher,
    IAccessTokenIssuer tokens,
    TimeProvider clock,
    IdentitySecurityLog securityLog)
{
    public async Task<Result<TokenPair>> LoginAsync(string tenantPublicId, string? email, string? password, string? ipAddress, CancellationToken ct)
    {
        _ = tenantContext.RequiredTenantId; // throws when the caller forgot to bind the tenant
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
            return InvalidCredentials();
        }

        var user = await db.WithRoles().SingleOrDefaultAsync(u => u.Email == normalized, ct);

        // Unknown, inactive and locked-out accounts burn the same hashing time and get the same answer as
        // a wrong password, so neither timing nor wording reveals which emails have accounts here.
        if (user is null || !user.CanSignIn(now.UtcDateTime))
        {
            hasher.VerifyAgainstDummy(password);
            return InvalidCredentials();
        }

        var verification = hasher.Verify(user.PasswordHash, password);
        if (verification == PasswordVerification.Failed)
        {
            user.RecordFailedLogin(now.UtcDateTime);
            await SaveIgnoringConcurrencyAsync(ct);
            if (user.IsLockedOut(now.UtcDateTime))
            {
                securityLog.LockedOut("Tenant user", user.PublicId, user.TenantId, user.LockoutEndUtc!.Value);
            }

            return InvalidCredentials();
        }

        if (verification == PasswordVerification.SuccessRehashNeeded)
        {
            user.ReplacePasswordHash(hasher.Hash(password));
        }

        user.RecordSuccessfulLogin(now.UtcDateTime);
        var (refresh, plaintext) = RefreshToken.Issue(tenantPublicId, user.Id, Guid.NewGuid(), ipAddress, now);
        db.RefreshTokens.Add(refresh);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // A concurrent sign-in attempt changed this account first. Refuse; the client retries.
            return InvalidCredentials();
        }

        return Result<TokenPair>.Ok(Pair(tenantPublicId, user.ToGrant(), plaintext, refresh));
    }

    /// <summary>
    /// Rotates a refresh token: consumes the presented one and issues its successor in the same family.
    /// A token that was already consumed (or revoked) is a REUSE: the whole family is revoked.
    /// </summary>
    public async Task<Result<TokenPair>> RefreshAsync(string tenantPublicId, string presented, string? ipAddress, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var hash = TenantScopedToken.Hash(presented);
        var token = await db.RefreshTokens.SingleOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (token is null || token.IsExpired(now.UtcDateTime))
        {
            return Result<TokenPair>.Unauthorized(AuthFailureCodes.InvalidToken);
        }

        if (token.IsSpent)
        {
            await RevokeReusedFamilyAsync(token, ct);
            return Result<TokenPair>.Unauthorized(AuthFailureCodes.TokenReused);
        }

        var user = await db.WithRoles().SingleOrDefaultAsync(u => u.Id == token.TenantUserId, ct);
        if (user is null || !user.IsActive)
        {
            await RevokeFamilyAsync(token.FamilyId, RefreshTokenRevocationReasons.UserDeactivated, ct);
            return Result<TokenPair>.Unauthorized(AuthFailureCodes.InvalidToken);
        }

        token.Consume(now.UtcDateTime);
        var (next, plaintext) = RefreshToken.Issue(tenantPublicId, user.Id, token.FamilyId, ipAddress, now);
        db.RefreshTokens.Add(next);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Two refreshes raced with the same token: the other one consumed it first. Only one party can
            // legitimately hold a refresh token, so this is reuse too.
            db.ChangeTracker.Clear();
            var reloaded = await db.RefreshTokens.SingleAsync(t => t.TokenHash == hash, ct);
            await RevokeReusedFamilyAsync(reloaded, ct);
            return Result<TokenPair>.Unauthorized(AuthFailureCodes.TokenReused);
        }

        return Result<TokenPair>.Ok(Pair(tenantPublicId, user.ToGrant(), plaintext, next));
    }

    /// <summary>Signs out: revokes the presented token's whole family. Unknown tokens are ignored.</summary>
    public async Task LogoutAsync(string presented, CancellationToken ct)
    {
        var hash = TenantScopedToken.Hash(presented);
        var token = await db.RefreshTokens.AsNoTracking().SingleOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (token is not null)
        {
            await RevokeFamilyAsync(token.FamilyId, RefreshTokenRevocationReasons.Logout, ct);
        }
    }

    /// <summary>Accepts an invitation: creates the tenant user with the invited role. Returns the new user's public id.</summary>
    public async Task<Result<string>> AcceptInvitationAsync(string presented, string? firstName, string? lastName, string? password, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var hash = TenantScopedToken.Hash(presented);
        var invitation = await db.TenantInvitations.Include(i => i.Role).SingleOrDefaultAsync(i => i.TokenHash == hash, ct);
        if (invitation is null || !invitation.IsPending(now.UtcDateTime))
        {
            return Result<string>.Unauthorized(AuthFailureCodes.InvalidToken);
        }

        PasswordPolicy.Validate(password);

        if (await db.TenantUsers.AnyAsync(u => u.Email == invitation.Email, ct))
        {
            return Result<string>.Conflict("user.email_taken", "This business already has a team member with this email address.");
        }

        var user = TenantUser.Create(invitation.Email, hasher.Hash(password!), firstName!, lastName!, phone: null, isOwner: false, now);
        user.AssignRole(invitation.Role);
        invitation.Accept(now.UtcDateTime);
        db.TenantUsers.Add(user);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex is not DbUpdateConcurrencyException && IsUniqueViolation(ex))
        {
            return Result<string>.Conflict("user.email_taken", "This business already has a team member with this email address.");
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result<string>.Unauthorized(AuthFailureCodes.InvalidToken);
        }

        return Result<string>.Ok(user.PublicId);
    }

    /// <summary>Revokes every live refresh token of a user, e.g. on deactivation.</summary>
    public async Task RevokeAllForUserAsync(long tenantUserId, string reason, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var live = await db.RefreshTokens.Where(t => t.TenantUserId == tenantUserId && t.RevokedAtUtc == null).ToListAsync(ct);
        live.ForEach(t => t.Revoke(now, reason));
        await db.SaveChangesAsync(ct);
    }

    internal static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 };

    private async Task RevokeReusedFamilyAsync(RefreshToken reused, CancellationToken ct)
    {
        var revoked = await RevokeFamilyAsync(reused.FamilyId, RefreshTokenRevocationReasons.ReuseDetected, ct);
        securityLog.RefreshTokenReuse(reused.TenantId, reused.TenantUserId, reused.FamilyId, revoked);
    }

    private async Task<int> RevokeFamilyAsync(Guid familyId, string reason, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var family = await db.RefreshTokens.Where(t => t.FamilyId == familyId && t.RevokedAtUtc == null).ToListAsync(ct);
        family.ForEach(t => t.Revoke(now, reason));

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Raced with another revocation of the same family: retry once on fresh rows.
            db.ChangeTracker.Clear();
            family = await db.RefreshTokens.Where(t => t.FamilyId == familyId && t.RevokedAtUtc == null).ToListAsync(ct);
            family.ForEach(t => t.Revoke(now, reason));
            await db.SaveChangesAsync(ct);
        }

        return family.Count;
    }

    private TokenPair Pair(string tenantPublicId, TenantUserGrant user, string refreshPlaintext, RefreshToken refresh)
    {
        var access = tokens.IssueTenantToken(new TenantAccessTokenRequest(
            tenantPublicId, user.PublicId, user.Email, user.DisplayName, user.Roles, user.Permissions));
        return new TokenPair(access.Token, access.ExpiresAtUtc, refreshPlaintext, refresh.ExpiresAtUtc);
    }

    private async Task SaveIgnoringConcurrencyAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Concurrent failed attempts: this one is refused either way, so losing its count is safe.
        }
    }

    private static Result<TokenPair> InvalidCredentials() => Result<TokenPair>.Unauthorized(AuthFailureCodes.InvalidCredentials);
}
