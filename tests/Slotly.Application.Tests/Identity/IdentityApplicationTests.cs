using Slotly.Application.Abstractions.Identity;
using Slotly.Application.Identity;
using Slotly.Domain.Identity;

namespace Slotly.Application.Tests.Identity;

public sealed class Pbkdf2PasswordHasherTests
{
    // The minimum allowed work factor keeps the suite fast; the format and logic are the same.
    private static readonly Pbkdf2PasswordHasher Hasher = new(Pbkdf2PasswordHasher.MinimumIterations);

    [Fact]
    public void A_hash_verifies_the_right_password_only()
    {
        var hash = Hasher.Hash("correct horse battery");

        Assert.StartsWith(Pbkdf2PasswordHasher.Scheme + "$", hash, StringComparison.Ordinal);
        Assert.DoesNotContain("correct horse battery", hash, StringComparison.Ordinal);
        Assert.Equal(PasswordVerification.Success, Hasher.Verify(hash, "correct horse battery"));
        Assert.Equal(PasswordVerification.Failed, Hasher.Verify(hash, "correct horse batterY"));
    }

    [Fact]
    public void Each_hash_is_salted()
    {
        Assert.NotEqual(Hasher.Hash("same password 1"), Hasher.Hash("same password 1"));
    }

    [Fact]
    public void A_hash_made_with_fewer_iterations_is_flagged_for_rehash()
    {
        var stronger = new Pbkdf2PasswordHasher(Pbkdf2PasswordHasher.MinimumIterations + 1000);
        var weak = Hasher.Hash("password-to-upgrade");

        Assert.Equal(PasswordVerification.SuccessRehashNeeded, stronger.Verify(weak, "password-to-upgrade"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("plaintext")]
    [InlineData("pbkdf2-sha512$abc$def$ghi")]
    [InlineData("md5$1$aa$bb")]
    [InlineData("pbkdf2-sha512$1$AAAA$AAAA")]
    public void Malformed_or_weak_stored_hashes_never_verify(string stored)
    {
        Assert.Equal(PasswordVerification.Failed, Hasher.Verify(stored, "anything-at-all"));
    }

    [Fact]
    public void A_work_factor_below_the_minimum_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Pbkdf2PasswordHasher(Pbkdf2PasswordHasher.MinimumIterations - 1));
    }

    [Fact]
    public void Verifying_against_the_dummy_does_not_throw()
    {
        Hasher.VerifyAgainstDummy("whatever");
        Hasher.VerifyAgainstDummy(null!);
    }
}

public sealed class CurrentUserTests
{
    private static CurrentUser Tenant(long? staffMemberId, params string[] permissions)
    {
        var user = new CurrentUser();
        user.SetTenantUser(7, "01ARZ3NDEKTSV4RRFFQ69G5FAV", staffMemberId, permissions, impersonation: null);
        return user;
    }

    [Fact]
    public void Staff_with_a_linked_staff_member_sees_their_own()
    {
        var user = Tenant(42, SystemRoles.PermissionsByRole[SystemRoles.Staff].ToArray());

        Assert.Equal(StaffScope.Own(42), user.CalendarScope);
        Assert.Equal(StaffScope.Own(42), user.BookingScope);
        Assert.Equal(StaffScope.Own(42), user.CustomerScope);
        Assert.True(user.CalendarScope.Includes(42));
        Assert.False(user.CalendarScope.Includes(43));
    }

    [Fact]
    public void Staff_without_a_linked_staff_member_sees_nothing_never_everything()
    {
        var user = Tenant(null, SystemRoles.PermissionsByRole[SystemRoles.Staff].ToArray());

        Assert.Equal(StaffScope.None, user.CalendarScope);
        Assert.False(user.CalendarScope.Includes(42));
    }

    [Fact]
    public void View_all_wins_over_view_own()
    {
        var user = Tenant(42, Permissions.CalendarViewAll, Permissions.CalendarViewOwn);

        Assert.Equal(StaffScope.All, user.CalendarScope);
        Assert.True(user.CalendarScope.Includes(999));
    }

    [Fact]
    public void Unknown_permission_claims_are_dropped()
    {
        var user = Tenant(null, "platform.god_mode", Permissions.UsersView);

        Assert.False(user.HasPermission("platform.god_mode"));
        Assert.True(user.HasPermission(Permissions.UsersView));
    }

    [Fact]
    public void Platform_users_and_api_keys_have_no_staff_scope()
    {
        var platform = new CurrentUser();
        platform.SetPlatformUser(1, "01ARZ3NDEKTSV4RRFFQ69G5FAV");
        Assert.Equal(StaffScope.None, platform.CalendarScope);
        Assert.Equal(1, platform.ActorId);
    }

    [Fact]
    public void An_impersonated_user_is_not_recorded_as_the_actor()
    {
        var user = new CurrentUser();
        user.SetTenantUser(7, "01ARZ3NDEKTSV4RRFFQ69G5FAV", null, [Permissions.UsersView],
            new ImpersonationInfo(1, "01ARZ3NDEKTSV4RRFFQ69G5FAW", 9, "01ARZ3NDEKTSV4RRFFQ69G5FAX", DateTime.UtcNow.AddMinutes(10)));

        Assert.Null(user.ActorId);
        Assert.NotNull(user.Impersonation);
    }

    [Fact]
    public void The_principal_is_set_once_per_request()
    {
        var user = Tenant(null, Permissions.UsersView);
        Assert.Throws<InvalidOperationException>(() => user.SetPlatformUser(1, "01ARZ3NDEKTSV4RRFFQ69G5FAV"));
    }
}
