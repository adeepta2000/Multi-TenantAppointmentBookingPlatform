using Slotly.Domain.Common;
using Slotly.Domain.Scheduling.Availability;
using Slotly.Shared.Ids;

namespace Slotly.Domain.Scheduling;

/// <summary>A kind of room, chair or equipment (FR-3.9): "Treatment room", "Laser machine". Services require types; bookings take instances.</summary>
public sealed class ResourceType : AuditableEntity, IAffectsAvailability
{
    public const int MaxNameLength = 100;

    private ResourceType()
    {
    }

    public long TenantId { get; set; }
    public string PublicId { get; private set; } = null!;
    public string Name { get; private set; } = null!;
    public bool IsActive { get; private set; }

    public static ResourceType Create(string? name, DateTimeOffset nowUtc)
    {
        var type = new ResourceType { PublicId = PublicIds.NewUlid(nowUtc) };
        type.Update(name, isActive: true);
        return type;
    }

    public void Update(string? name, bool isActive)
    {
        Name = Text.Required(name, MaxNameLength, "resource_type.name", "Resource type name");
        IsActive = isActive;
    }
}

/// <summary>
/// One physical instance of a resource type at one location ("Room 2"). A booking occupies it for the same
/// interval, buffers included, as it occupies the staff member (BR-02), so two staff cannot share the one
/// laser machine.
/// </summary>
public sealed class Resource : AuditableEntity, IAffectsAvailability
{
    public const int MaxNameLength = 100;

    private Resource()
    {
    }

    public long TenantId { get; set; }
    public string PublicId { get; private set; } = null!;
    public long ResourceTypeId { get; private set; }
    public long LocationId { get; private set; }
    public string Name { get; private set; } = null!;
    public bool IsActive { get; private set; }

    public static Resource Create(long resourceTypeId, long locationId, string? name, DateTimeOffset nowUtc)
    {
        var resource = new Resource { PublicId = PublicIds.NewUlid(nowUtc), ResourceTypeId = resourceTypeId, LocationId = locationId };
        resource.Update(name, isActive: true);
        return resource;
    }

    public void Update(string? name, bool isActive)
    {
        Name = Text.Required(name, MaxNameLength, "resource.name", "Resource name");
        IsActive = isActive;
    }
}
