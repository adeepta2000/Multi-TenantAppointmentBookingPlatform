using Microsoft.EntityFrameworkCore;
using Slotly.Application.Common;
using Slotly.Application.Scheduling;
using Slotly.Domain.Scheduling;
using Slotly.Infrastructure.Persistence;

namespace Slotly.Infrastructure.Scheduling;

/// <summary>Rooms, chairs and equipment (FR-3.9): the types services ask for, and the instances each location has.</summary>
public sealed class ResourceService(SlotlyDbContext db, TimeProvider clock)
{
    public async Task<IReadOnlyList<ResourceTypeView>> ListTypesAsync(CancellationToken ct) =>
        await db.ResourceTypes.AsNoTracking().OrderBy(t => t.Name).Select(t => new ResourceTypeView(t.PublicId, t.Name, t.IsActive)).ToListAsync(ct);

    public async Task<Result<ResourceTypeView>> SaveTypeAsync(string? id, SaveResourceTypeRequest request, CancellationToken ct)
    {
        ResourceType? type;
        if (id is null)
        {
            type = ResourceType.Create(request.Name, clock.GetUtcNow());
            db.ResourceTypes.Add(type);
        }
        else
        {
            type = await db.ResourceTypes.ByPublicIdAsync(id, ct);
            if (type is null)
            {
                return Result<ResourceTypeView>.NotFound();
            }

            if (type.IsActive && request.IsActive == false && await ServicesNeedingAsync(type.Id, ct) is { Count: > 0 } services)
            {
                // Switched off quietly, these services would simply stop having any slots.
                return Result<ResourceTypeView>.Conflict(
                    "resource_type.in_use", $"'{type.Name}' is still required by: {string.Join(", ", services)}. Remove it from those services first.");
            }

            type.Update(request.Name ?? type.Name, request.IsActive ?? type.IsActive);
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (SqlErrors.IsUniqueViolation(ex, "IX_ResourceTypes_TenantId_Name"))
        {
            return Result<ResourceTypeView>.Conflict("resource_type.name_taken", $"A resource type named '{type.Name}' already exists.");
        }

        return Result<ResourceTypeView>.Ok(new ResourceTypeView(type.PublicId, type.Name, type.IsActive));
    }

    public async Task<IReadOnlyList<ResourceView>> ListAsync(CancellationToken ct) =>
        await (from resource in db.Resources.AsNoTracking()
               join type in db.ResourceTypes on resource.ResourceTypeId equals type.Id
               join location in db.Locations on resource.LocationId equals location.Id
               orderby location.DisplayOrder, type.Name, resource.Name
               select new ResourceView(resource.PublicId, resource.Name, type.PublicId, location.PublicId, resource.IsActive)).ToListAsync(ct);

    public async Task<Result<ResourceView>> CreateAsync(SaveResourceRequest request, CancellationToken ct)
    {
        var type = await db.ResourceTypes.AsNoTracking().ByPublicIdAsync(request.ResourceTypeId, ct);
        var location = await db.Locations.AsNoTracking().ByPublicIdAsync(request.LocationId, ct);
        if (type is null || location is null)
        {
            return Result<ResourceView>.NotFound();
        }

        var resource = Resource.Create(type.Id, location.Id, request.Name, clock.GetUtcNow());
        db.Resources.Add(resource);
        return await SaveAsync(resource, type.PublicId, location.PublicId, ct);
    }

    public async Task<Result<ResourceView>> UpdateAsync(string id, SaveResourceRequest request, CancellationToken ct)
    {
        if (await db.Resources.ByPublicIdAsync(id, ct) is not { } resource)
        {
            return Result<ResourceView>.NotFound();
        }

        resource.Update(request.Name ?? resource.Name, request.IsActive ?? resource.IsActive);
        var typeId = await db.ResourceTypes.Where(t => t.Id == resource.ResourceTypeId).Select(t => t.PublicId).SingleAsync(ct);
        var locationId = await db.Locations.Where(l => l.Id == resource.LocationId).Select(l => l.PublicId).SingleAsync(ct);
        return await SaveAsync(resource, typeId, locationId, ct);
    }

    private async Task<Result<ResourceView>> SaveAsync(Resource resource, string typeId, string locationId, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (SqlErrors.IsUniqueViolation(ex, "IX_Resources_TenantId_LocationId_Name"))
        {
            return Result<ResourceView>.Conflict("resource.name_taken", $"This location already has a resource named '{resource.Name}'.");
        }

        return Result<ResourceView>.Ok(new ResourceView(resource.PublicId, resource.Name, typeId, locationId, resource.IsActive));
    }

    private Task<List<string>> ServicesNeedingAsync(long resourceTypeId, CancellationToken ct) =>
        db.Services.Where(s => s.IsActive && s.ResourceTypes.Any(r => r.ResourceTypeId == resourceTypeId)).OrderBy(s => s.Name).Select(s => s.Name).ToListAsync(ct);
}
