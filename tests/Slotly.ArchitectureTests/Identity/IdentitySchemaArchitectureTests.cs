using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Slotly.ArchitectureTests.Support;
using Slotly.Domain.Common;
using Slotly.Domain.Identity;
using Slotly.Domain.Platform;

namespace Slotly.ArchitectureTests.Identity;

/// <summary>
/// The two identity systems (tenant users and platform users) stay separate, and tenant emails are unique
/// PER TENANT, never globally (spec §3.2, TenantUsers and PlatformUsers). A global unique index on TenantUsers.Email
/// would silently break the same person working at two businesses.
/// </summary>
public sealed class IdentitySchemaArchitectureTests
{
    private static readonly IModel Model = ModelFactory.SlotlyDesignTimeModel();

    [Fact]
    public void TenantUser_email_is_unique_per_tenant_and_never_globally()
    {
        var entity = Model.FindEntityType(typeof(TenantUser))!;
        var uniqueIndexes = entity.GetIndexes().Where(i => i.IsUnique).Select(Columns).ToList();
        var uniqueKeys = entity.GetKeys().Select(Columns).ToList();

        Assert.Contains(uniqueIndexes, c => c.SequenceEqual([nameof(TenantUser.TenantId), nameof(TenantUser.Email)]));

        // No unique index or key that contains Email but not TenantId.
        Assert.DoesNotContain(uniqueIndexes.Concat(uniqueKeys), c => c.Contains(nameof(TenantUser.Email)) && !c.Contains(nameof(TenantUser.TenantId)));
    }

    [Fact]
    public void Roles_are_tenant_scoped_with_names_unique_per_tenant()
    {
        Assert.True(typeof(ITenantEntity).IsAssignableFrom(typeof(Role)));
        var entity = Model.FindEntityType(typeof(Role))!;
        Assert.Contains(entity.GetIndexes().Where(i => i.IsUnique).Select(Columns), c => c.SequenceEqual([nameof(Role.TenantId), nameof(Role.Name)]));
    }

    [Theory]
    [InlineData(typeof(RolePermission), typeof(Role))]
    [InlineData(typeof(TenantUserRole), typeof(TenantUser))]
    [InlineData(typeof(TenantUserRole), typeof(Role))]
    [InlineData(typeof(RefreshToken), typeof(TenantUser))]
    public void Join_rows_reference_their_parent_through_a_tenant_leading_composite_key(Type child, Type parent)
    {
        // A composite (TenantId, ParentId) foreign key means the DATABASE refuses a row that joins
        // a Tenant A user to a Tenant B role, even if application code were wrong.
        var fk = Model.FindEntityType(child)!.GetForeignKeys().Single(f => f.PrincipalEntityType.ClrType == parent);

        Assert.Equal(nameof(ITenantEntity.TenantId), fk.Properties[0].Name);
        Assert.Equal(nameof(ITenantEntity.TenantId), fk.PrincipalKey.Properties[0].Name);
    }

    [Fact]
    public void Platform_users_are_a_separate_table_and_not_a_tenant_entity()
    {
        Assert.False(typeof(ITenantEntity).IsAssignableFrom(typeof(PlatformUser)));
        Assert.False(typeof(PlatformUser).IsAssignableFrom(typeof(TenantUser)));
        Assert.False(typeof(TenantUser).IsAssignableFrom(typeof(PlatformUser)));

        var platform = Model.FindEntityType(typeof(PlatformUser))!;
        var tenant = Model.FindEntityType(typeof(TenantUser))!;
        Assert.NotEqual(tenant.GetTableName(), platform.GetTableName());
        Assert.Null(platform.FindProperty("TenantId"));

        // No relationship lets a tenant user become (or point at) a platform user.
        Assert.DoesNotContain(tenant.GetForeignKeys(), f => f.PrincipalEntityType.ClrType == typeof(PlatformUser));
        Assert.DoesNotContain(platform.GetForeignKeys(), f => f.PrincipalEntityType.ClrType == typeof(TenantUser));
    }

    [Fact]
    public void Secrets_are_stored_only_as_hashes()
    {
        Assert.Null(Model.FindEntityType(typeof(RefreshToken))!.FindProperty("Token"));
        Assert.NotNull(Model.FindEntityType(typeof(RefreshToken))!.FindProperty(nameof(RefreshToken.TokenHash)));
        Assert.Null(Model.FindEntityType(typeof(TenantInvitation))!.FindProperty("Token"));
        Assert.NotNull(Model.FindEntityType(typeof(TenantInvitation))!.FindProperty(nameof(TenantInvitation.TokenHash)));
        Assert.Null(Model.FindEntityType(typeof(TenantUser))!.FindProperty("Password"));
        Assert.Null(Model.FindEntityType(typeof(PlatformUser))!.FindProperty("Password"));
    }

    [Fact]
    public void Impersonation_sessions_record_who_where_why_when_and_from_which_ip()
    {
        var entity = Model.FindEntityType(typeof(ImpersonationSession))!;
        foreach (var column in new[]
                 {
                     nameof(ImpersonationSession.PlatformUserId), nameof(ImpersonationSession.TenantId), nameof(ImpersonationSession.Reason),
                     nameof(ImpersonationSession.StartedAtUtc), nameof(ImpersonationSession.ExpiresAtUtc), nameof(ImpersonationSession.EndedAtUtc),
                     nameof(ImpersonationSession.IpAddress),
                 })
        {
            Assert.NotNull(entity.FindProperty(column));
        }

        Assert.False(entity.FindProperty(nameof(ImpersonationSession.Reason))!.IsNullable);
    }

    private static string[] Columns(IIndex index) => index.Properties.Select(p => p.Name).ToArray();

    private static string[] Columns(IKey key) => key.Properties.Select(p => p.Name).ToArray();
}
