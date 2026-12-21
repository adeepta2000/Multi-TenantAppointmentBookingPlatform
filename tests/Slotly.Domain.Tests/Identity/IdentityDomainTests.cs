using Slotly.Domain.Common;
using Slotly.Domain.Identity;
using Slotly.Domain.Platform;
using Slotly.Shared.Ids;

namespace Slotly.Domain.Tests.Identity;

public sealed class LoginLockoutTests
{
    private static readonly DateTime Now = new(2026, 12, 14, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Four_failures_do_not_lock_the_fifth_does()
    {
        (int Count, DateTime? End) state = (0, null);
        for (var i = 0; i < LoginLockout.MaxFailedAttempts - 1; i++)
        {
            state = LoginLockout.RecordFailure(state.Count, state.End, Now);
            Assert.Null(state.End);
        }

        state = LoginLockout.RecordFailure(state.Count, state.End, Now);

        Assert.Equal(5, LoginLockout.MaxFailedAttempts);
        Assert.Equal(Now + LoginLockout.Duration, state.End);
        Assert.True(LoginLockout.IsLockedOut(state.End, Now));
        Assert.False(LoginLockout.IsLockedOut(state.End, Now + LoginLockout.Duration));
    }

    [Fact]
    public void Attempts_during_a_lock_neither_extend_it_nor_count()
    {
        var locked = Now + LoginLockout.Duration;

        var after = LoginLockout.RecordFailure(0, locked, Now.AddMinutes(1));

        Assert.Equal((0, (DateTime?)locked), after);
    }

    [Fact]
    public void A_tenant_user_locks_after_five_failures_and_a_success_clears_the_count()
    {
        var user = TenantUser.Create("a@b.example", "hash", "A", "B", null, isOwner: false, Now);

        for (var i = 0; i < 4; i++)
        {
            user.RecordFailedLogin(Now);
        }

        user.RecordSuccessfulLogin(Now);
        Assert.Equal(0, user.FailedLoginCount);

        for (var i = 0; i < 5; i++)
        {
            user.RecordFailedLogin(Now);
        }

        Assert.False(user.CanSignIn(Now));
        Assert.True(user.CanSignIn(Now + LoginLockout.Duration));
    }
}

public sealed class TenantUserTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Email_is_normalized_so_uniqueness_is_case_insensitive()
    {
        var user = TenantUser.Create("  Sam@Shared.EXAMPLE ", "hash", "Sam", "Rahman", null, isOwner: false, Now);
        Assert.Equal("sam@shared.example", user.Email);
    }

    [Theory]
    [InlineData("")]
    [InlineData("no-at-sign")]
    [InlineData("two@@example.com")]
    [InlineData("a@b@c.example")]
    public void Invalid_emails_are_rejected(string email) =>
        Assert.Throws<DomainException>(() => TenantUser.Create(email, "hash", "A", "B", null, isOwner: false, Now));

    [Fact]
    public void The_owner_cannot_be_deactivated()
    {
        var owner = TenantUser.Create("o@b.example", "hash", "O", "W", null, isOwner: true, Now);
        Assert.Equal("user.owner_deactivate", Assert.Throws<DomainException>(owner.Deactivate).Code);
    }

    [Fact]
    public void A_deactivated_user_cannot_sign_in()
    {
        var user = TenantUser.Create("s@b.example", "hash", "S", "T", null, isOwner: false, Now);
        user.Deactivate();
        Assert.False(user.CanSignIn(Now.UtcDateTime));
    }
}

public sealed class RoleTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void The_staff_system_role_holds_only_own_scope_permissions()
    {
        var staff = Role.CreateSystem(SystemRoles.Staff, Now);

        Assert.True(staff.IsSystem);
        Assert.Equal(
            new[] { Permissions.BookingsViewOwn, Permissions.CalendarViewOwn, Permissions.CustomersViewOwn }.Order(StringComparer.Ordinal),
            staff.PermissionKeys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Owner_holds_every_permission_and_admin_all_but_billing()
    {
        var all = Permissions.All.Select(p => p.Key).ToHashSet();

        Assert.True(all.SetEquals(Role.CreateSystem(SystemRoles.Owner, Now).PermissionKeys));
        Assert.True(all.Except([Permissions.BillingManage]).ToHashSet().SetEquals(Role.CreateSystem(SystemRoles.Admin, Now).PermissionKeys));
    }

    [Fact]
    public void Permission_ids_are_unique_and_stable()
    {
        Assert.Equal(Permissions.All.Count, Permissions.All.Select(p => p.Id).Distinct().Count());
        Assert.Equal(Permissions.All.Count, Permissions.All.Select(p => p.Key).Distinct().Count());
        Assert.Equal(Permissions.CalendarViewAll, Permissions.KeyOf(1)); // ids are persisted: never renumber
    }

    [Theory]
    [InlineData("Owner")]
    [InlineData("owner")]
    [InlineData(" STAFF ")]
    public void A_custom_role_cannot_take_a_system_name(string name) =>
        Assert.Equal("role.name_reserved", Assert.Throws<DomainException>(() => Role.CreateCustom(name, null, [Permissions.CalendarViewAll], Now)).Code);

    [Fact]
    public void A_custom_role_needs_known_permissions()
    {
        Assert.Throws<DomainException>(() => Role.CreateCustom("Front desk", null, [], Now));
        Assert.Throws<DomainException>(() => Role.CreateCustom("Front desk", null, ["platform.everything"], Now));
    }

    [Fact]
    public void System_roles_cannot_be_deleted_or_changed()
    {
        var owner = Role.CreateSystem(SystemRoles.Owner, Now);

        Assert.Equal("role.system_immutable", Assert.Throws<DomainException>(owner.EnsureDeletable).Code);
        Assert.Throws<DomainException>(() => owner.ReplacePermissions([Permissions.CalendarViewAll]));
    }
}

public sealed class TenantScopedTokenTests
{
    private static readonly string Tenant = PublicIds.NewUlid(DateTimeOffset.UtcNow);

    [Fact]
    public void A_token_names_its_tenant_and_carries_256_bits_of_randomness()
    {
        var token = TenantScopedToken.Create(Tenant);

        Assert.True(TenantScopedToken.TryGetTenant(token, out var tenant));
        Assert.Equal(Tenant, tenant);
        Assert.Equal(TenantScopedToken.Length, token.Length);
        Assert.NotEqual(token, TenantScopedToken.Create(Tenant));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-token")]
    [InlineData("01ARZ3NDEKTSV4RRFFQ69G5FAV")]
    public void Malformed_tokens_name_no_tenant(string? token)
    {
        Assert.False(TenantScopedToken.TryGetTenant(token, out var tenant));
        Assert.Equal(string.Empty, tenant);
    }

    [Fact]
    public void A_token_with_a_damaged_secret_names_no_tenant()
    {
        var token = TenantScopedToken.Create(Tenant);
        Assert.False(TenantScopedToken.TryGetTenant(token[..^1] + "!", out _));
    }

    [Fact]
    public void The_hash_is_deterministic_and_is_not_the_token()
    {
        var token = TenantScopedToken.Create(Tenant);

        Assert.Equal(TenantScopedToken.Hash(token), TenantScopedToken.Hash(token));
        Assert.Equal(32, TenantScopedToken.Hash(token).Length);
    }
}

public sealed class RefreshTokenTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 10, 0, 0, TimeSpan.Zero);
    private static readonly string Tenant = PublicIds.NewUlid(Now);

    [Fact]
    public void A_refresh_token_lives_7_days_and_stores_only_its_hash()
    {
        var family = Guid.NewGuid();
        var (token, plaintext) = RefreshToken.Issue(Tenant, 42, family, "203.0.113.7", Now);

        Assert.Equal(Now.UtcDateTime.AddDays(7), token.ExpiresAtUtc);
        Assert.Equal(family, token.FamilyId);
        Assert.Equal(TenantScopedToken.Hash(plaintext), token.TokenHash);
        Assert.False(token.IsSpent);
        Assert.False(token.IsExpired(Now.UtcDateTime.AddDays(7).AddSeconds(-1)));
        Assert.True(token.IsExpired(Now.UtcDateTime.AddDays(7)));
    }

    [Fact]
    public void A_consumed_or_revoked_token_is_spent()
    {
        var (consumed, _) = RefreshToken.Issue(Tenant, 42, Guid.NewGuid(), null, Now);
        consumed.Consume(Now.UtcDateTime);
        Assert.True(consumed.IsSpent);

        var (revoked, _) = RefreshToken.Issue(Tenant, 42, Guid.NewGuid(), null, Now);
        revoked.Revoke(Now.UtcDateTime, RefreshTokenRevocationReasons.ReuseDetected);
        Assert.True(revoked.IsSpent);
        Assert.Equal(RefreshTokenRevocationReasons.ReuseDetected, revoked.RevokedReason);
    }
}

public sealed class TenantInvitationTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void An_invitation_expires_after_7_days_and_can_be_accepted_once()
    {
        var role = Role.CreateCustom("Front desk", null, [Permissions.CalendarViewAll], Now);
        var (invitation, token) = TenantInvitation.Issue(PublicIds.NewUlid(Now), "New@Example.com", role, null, Now);

        Assert.Equal("new@example.com", invitation.Email);
        Assert.Equal(TenantScopedToken.Hash(token), invitation.TokenHash);
        Assert.True(invitation.IsPending(Now.UtcDateTime.AddDays(7).AddSeconds(-1)));
        Assert.False(invitation.IsPending(Now.UtcDateTime.AddDays(7)));

        invitation.Accept(Now.UtcDateTime);
        Assert.Equal("invitation.not_pending", Assert.Throws<DomainException>(() => invitation.Accept(Now.UtcDateTime)).Code);
    }

    [Fact]
    public void Expired_and_revoked_invitations_cannot_be_accepted()
    {
        var role = Role.CreateCustom("Front desk", null, [Permissions.CalendarViewAll], Now);
        var (expired, _) = TenantInvitation.Issue(PublicIds.NewUlid(Now), "a@example.com", role, null, Now);
        var (revoked, _) = TenantInvitation.Issue(PublicIds.NewUlid(Now), "b@example.com", role, null, Now);
        revoked.Revoke(Now.UtcDateTime);

        Assert.Throws<DomainException>(() => expired.Accept(Now.UtcDateTime.AddDays(8)));
        Assert.Throws<DomainException>(() => revoked.Accept(Now.UtcDateTime));
    }
}

public sealed class PasswordPolicyTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("          ")]
    public void Weak_passwords_are_refused(string? password) => Assert.Throws<DomainException>(() => PasswordPolicy.Validate(password));

    [Fact]
    public void Overlong_passwords_are_refused() => Assert.Throws<DomainException>(() => PasswordPolicy.Validate(new string('x', 129)));

    [Fact]
    public void A_ten_character_password_is_accepted() => PasswordPolicy.Validate("0123456789");
}

public sealed class ImpersonationSessionTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 10, 0, 0, TimeSpan.Zero);
    private const string Reason = "Ticket #4821: slots missing";

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("         ")]
    [InlineData("too short")]
    public void A_typed_reason_of_10_or_more_characters_is_required(string? reason) =>
        Assert.Equal("impersonation.reason", Assert.Throws<DomainException>(() => ImpersonationSession.Start(1, 2, 3, reason!, null, null, Now)).Code);

    [Theory]
    [InlineData(4)]
    [InlineData(61)]
    public void The_duration_is_between_5_and_60_minutes(int minutes) =>
        Assert.Equal("impersonation.duration", Assert.Throws<DomainException>(() => ImpersonationSession.Start(1, 2, 3, Reason, TimeSpan.FromMinutes(minutes), null, Now)).Code);

    [Fact]
    public void A_session_defaults_to_30_minutes_and_expires_on_its_own()
    {
        var session = ImpersonationSession.Start(1, 2, 3, "  " + Reason + "  ", null, "203.0.113.7", Now);

        Assert.Equal(Reason, session.Reason);
        Assert.Equal(Now.UtcDateTime, session.StartedAtUtc);
        Assert.Equal(Now.UtcDateTime.AddMinutes(30), session.ExpiresAtUtc);
        Assert.Equal("203.0.113.7", session.IpAddress);
        Assert.True(session.IsActive(Now.UtcDateTime.AddMinutes(29)));
        Assert.False(session.IsActive(Now.UtcDateTime.AddMinutes(30)));
    }

    [Fact]
    public void Ending_is_idempotent_and_the_first_end_wins()
    {
        var session = ImpersonationSession.Start(1, 2, 3, Reason, null, null, Now);

        Assert.True(session.End(Now.UtcDateTime.AddMinutes(5), "first"));
        Assert.False(session.End(Now.UtcDateTime.AddMinutes(6), "second"));
        Assert.Equal("first", session.EndReason);
        Assert.False(session.IsActive(Now.UtcDateTime.AddMinutes(5)));
    }

    [Fact]
    public void A_session_must_name_a_platform_user_a_tenant_and_a_tenant_user()
    {
        Assert.Throws<DomainException>(() => ImpersonationSession.Start(0, 2, 3, Reason, null, null, Now));
        Assert.Throws<DomainException>(() => ImpersonationSession.Start(1, 0, 3, Reason, null, null, Now));
        Assert.Throws<DomainException>(() => ImpersonationSession.Start(1, 2, 0, Reason, null, null, Now));
    }

    [Fact]
    public void Audit_entries_complete_once()
    {
        var entry = PlatformAuditLog.Record(PlatformAuditActions.ImpersonationRequest, 1, 2, 3, httpMethod: "GET", path: "/api/me");
        entry.Complete(200);
        Assert.Equal(200, entry.StatusCode);
        Assert.ThrowsAny<Exception>(() => entry.Complete(500));
    }
}
