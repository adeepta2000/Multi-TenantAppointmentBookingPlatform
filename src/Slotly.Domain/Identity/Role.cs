using Slotly.Domain.Common;
using Slotly.Shared.Ids;

namespace Slotly.Domain.Identity;

/// <summary>
/// An entry in the platform-wide permission catalog (<see cref="Permissions"/>). Reference data seeded
/// by migration, shared by every tenant, so NOT tenant-scoped.
/// </summary>
public sealed class Permission : AuditableEntity
{
    private Permission()
    {
    }

    public string Key { get; private set; } = null!;
    public string Description { get; private set; } = null!;
}

/// <summary>
/// A role, TENANT-SCOPED so each tenant can define custom roles alongside the system roles it starts
/// with (<see cref="SystemRoles"/>). Permissions are granted only through roles.
/// </summary>
public sealed class Role : AuditableEntity, ITenantEntity
{
    public const int MaxNameLength = 60;
    public const int MaxDescriptionLength = 200;

    private readonly List<RolePermission> _permissions = [];

    private Role()
    {
    }

    public long TenantId { get; set; }
    public string PublicId { get; private set; } = null!;
    public string Name { get; private set; } = null!;
    public string? Description { get; private set; }

    /// <summary>One of <see cref="SystemRoles"/>: cannot be renamed, edited or deleted.</summary>
    public bool IsSystem { get; private set; }

    public byte[] RowVersion { get; private set; } = [];

    public IReadOnlyCollection<RolePermission> Permissions => _permissions;

    public IEnumerable<string> PermissionKeys => _permissions.Select(p => Identity.Permissions.KeyOf(p.PermissionId));

    public static Role CreateSystem(string systemRoleName, DateTimeOffset nowUtc)
    {
        if (!SystemRoles.PermissionsByRole.TryGetValue(systemRoleName, out var keys))
        {
            throw new DomainException("role.not_system", $"'{systemRoleName}' is not a system role.");
        }

        var role = new Role { PublicId = PublicIds.NewUlid(nowUtc), Name = systemRoleName, IsSystem = true };
        role.SetPermissions(keys);
        return role;
    }

    public static Role CreateCustom(string name, string? description, IEnumerable<string> permissionKeys, DateTimeOffset nowUtc)
    {
        var trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > MaxNameLength)
        {
            throw new DomainException("role.name", $"A role name is required and at most {MaxNameLength} characters.");
        }

        if (SystemRoles.IsSystemName(trimmed))
        {
            throw new DomainException("role.name_reserved", $"'{trimmed}' is the name of a system role.");
        }

        var desc = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        if (desc is { Length: > MaxDescriptionLength })
        {
            throw new DomainException("role.description", $"A role description is at most {MaxDescriptionLength} characters.");
        }

        var role = new Role { PublicId = PublicIds.NewUlid(nowUtc), Name = trimmed, Description = desc, IsSystem = false };
        role.SetPermissions(permissionKeys);
        return role;
    }

    public void ReplacePermissions(IEnumerable<string> permissionKeys)
    {
        if (IsSystem)
        {
            throw new DomainException("role.system_immutable", $"The system role '{Name}' cannot be changed.");
        }

        SetPermissions(permissionKeys);
    }

    public void EnsureDeletable()
    {
        if (IsSystem)
        {
            throw new DomainException("role.system_immutable", $"The system role '{Name}' cannot be deleted.");
        }
    }

    private void SetPermissions(IEnumerable<string> permissionKeys)
    {
        var wanted = (permissionKeys ?? throw new DomainException("role.permissions", "Permissions are required."))
            .Select(k => Identity.Permissions.Get(k?.Trim() ?? string.Empty).Id)
            .ToHashSet();

        if (wanted.Count == 0)
        {
            throw new DomainException("role.permissions", "A role needs at least one permission.");
        }

        _permissions.RemoveAll(p => !wanted.Contains(p.PermissionId));
        foreach (var id in wanted.Where(id => _permissions.All(p => p.PermissionId != id)))
        {
            _permissions.Add(new RolePermission(id));
        }
    }
}

/// <summary>Grants a catalog permission to a tenant role.</summary>
public sealed class RolePermission : AuditableEntity, ITenantEntity
{
    private RolePermission()
    {
    }

    internal RolePermission(long permissionId) => PermissionId = permissionId;

    public long TenantId { get; set; }
    public long RoleId { get; private set; }
    public long PermissionId { get; private set; }
}
