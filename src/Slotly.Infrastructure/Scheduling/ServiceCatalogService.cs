using Microsoft.EntityFrameworkCore;
using Slotly.Application.Common;
using Slotly.Application.Scheduling;
using Slotly.Domain.Common;
using Slotly.Domain.Scheduling;
using Slotly.Infrastructure.Persistence;

namespace Slotly.Infrastructure.Scheduling;

/// <summary>
/// What the business sells: categories, services (FR-3.2), variants (FR-3.3), the resources a service needs
/// (FR-3.9) and its intake questions (FR-5.3). Changes affect future bookings only: a booking snapshots what
/// it was sold (BR-15). Runs entirely under the tenant query filter.
/// </summary>
public sealed class ServiceCatalogService(SlotlyDbContext db, TimeProvider clock)
{
    private IQueryable<Service> Full =>
        db.Services.Include(s => s.Locations).Include(s => s.Variants).Include(s => s.ResourceTypes).AsSplitQuery();

    // ---- Categories ------------------------------------------------------------------------------

    public async Task<IReadOnlyList<CategoryView>> ListCategoriesAsync(CancellationToken ct) =>
        await db.ServiceCategories.AsNoTracking().OrderBy(c => c.DisplayOrder).ThenBy(c => c.Name)
            .Select(c => new CategoryView(c.PublicId, c.Name, c.DisplayOrder, c.IsActive)).ToListAsync(ct);

    public async Task<Result<CategoryView>> SaveCategoryAsync(string? id, SaveCategoryRequest request, CancellationToken ct)
    {
        ServiceCategory? category;
        if (id is null)
        {
            category = ServiceCategory.Create(request.Name, request.DisplayOrder ?? 0, clock.GetUtcNow());
            db.ServiceCategories.Add(category);
        }
        else
        {
            category = await db.ServiceCategories.ByPublicIdAsync(id, ct);
            if (category is null)
            {
                return Result<CategoryView>.NotFound();
            }

            category.Update(request.Name ?? category.Name, request.DisplayOrder ?? category.DisplayOrder, request.IsActive ?? category.IsActive);
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (SqlErrors.IsUniqueViolation(ex, "IX_ServiceCategories_TenantId_Name"))
        {
            return Result<CategoryView>.Conflict("category.name_taken", $"A category named '{category.Name}' already exists.");
        }

        return Result<CategoryView>.Ok(new CategoryView(category.PublicId, category.Name, category.DisplayOrder, category.IsActive));
    }

    // ---- Services --------------------------------------------------------------------------------

    public async Task<IReadOnlyList<ServiceView>> ListAsync(CancellationToken ct) =>
        await ViewsAsync(await Full.AsNoTracking().OrderBy(s => s.DisplayOrder).ThenBy(s => s.Name).ToListAsync(ct), ct);

    public async Task<Result<ServiceView>> GetAsync(string id, CancellationToken ct) =>
        await Full.AsNoTracking().ByPublicIdAsync(id, ct) is { } service ? await OkAsync(service, ct) : Result<ServiceView>.NotFound();

    public async Task<Result<ServiceView>> SaveAsync(string? id, SaveServiceRequest request, CancellationToken ct)
    {
        var service = id is null ? null : await Full.ByPublicIdAsync(id, ct);
        if (id is not null && service is null)
        {
            return Result<ServiceView>.NotFound();
        }

        var current = service?.Details ?? new ServiceDetails();
        var categoryId = current.CategoryId;
        if (request.CategoryId is not null)
        {
            var category = request.CategoryId.Length == 0 ? null : await db.ServiceCategories.AsNoTracking().ByPublicIdAsync(request.CategoryId, ct);
            if (category is null && request.CategoryId.Length > 0)
            {
                return Result<ServiceView>.NotFound();
            }

            categoryId = category?.Id;
        }

        IReadOnlyCollection<long>? locationIds = null;
        if (request.LocationIds is not null)
        {
            if (await db.Locations.KeysAsync(request.LocationIds, ct) is not { } keys)
            {
                return Result<ServiceView>.NotFound();
            }

            locationIds = keys.Values;
        }

        var details = Merge(current, request, categoryId);
        if (service is null)
        {
            service = Service.Create(details, clock.GetUtcNow());
            locationIds ??= await db.Locations.Where(l => l.IsActive).Select(l => l.Id).ToListAsync(ct);
            db.Services.Add(service);
        }
        else
        {
            service.Update(details);
        }

        if (locationIds is not null)
        {
            service.OfferOnlyAt(locationIds);
        }

        await db.SaveChangesAsync(ct);
        return await OkAsync(service, ct);
    }

    public Task<Result<ServiceView>> SetActiveAsync(string id, bool isActive, CancellationToken ct) =>
        ChangeAsync(id, service =>
        {
            if (isActive)
            {
                service.Activate();
            }
            else
            {
                service.Deactivate();
            }
        }, ct);

    public Task<Result<ServiceView>> AddVariantAsync(string id, SaveVariantRequest request, CancellationToken ct) =>
        ChangeAsync(id, service => service.AddVariant(
            request.Name, request.DurationMinutes ?? 0, request.Price ?? service.Price, request.DisplayOrder ?? service.Variants.Count, clock.GetUtcNow()), ct);

    public async Task<Result<ServiceView>> UpdateVariantAsync(string id, string variantId, SaveVariantRequest request, CancellationToken ct)
    {
        var service = await Full.ByPublicIdAsync(id, ct);
        if (service?.Variants.SingleOrDefault(v => v.PublicId == variantId) is not { } variant)
        {
            return Result<ServiceView>.NotFound();
        }

        service.ChangeVariant(
            variant,
            request.Name ?? variant.Name,
            request.DurationMinutes ?? variant.DurationMinutes,
            request.Price ?? variant.Price,
            request.DisplayOrder ?? variant.DisplayOrder,
            request.IsActive ?? variant.IsActive);
        await db.SaveChangesAsync(ct);
        return await OkAsync(service, ct);
    }

    /// <summary>FR-3.9: the complete set of resource types a booking of this service takes.</summary>
    public async Task<Result<ServiceView>> SetRequiredResourcesAsync(string id, SetRequiredResourcesRequest request, CancellationToken ct)
    {
        var items = SchedulingSupport.Items(request.ResourceTypes, "service.resources");
        if (await db.ResourceTypes.KeysAsync(items.Select(i => i.ResourceTypeId), ct) is not { } keys)
        {
            return Result<ServiceView>.NotFound();
        }

        return await ChangeAsync(id, service => service.RequireResources(items.Select(i => (keys[i.ResourceTypeId!], i.Quantity)).ToList()), ct);
    }

    // ---- Custom intake fields --------------------------------------------------------------------

    /// <summary>The fields defined, or with a service id the ones its booking form asks: its own and those for every service.</summary>
    public async Task<Result<IReadOnlyList<CustomFieldView>>> ListCustomFieldsAsync(string? serviceId, CancellationToken ct)
    {
        IQueryable<CustomField> fields = db.CustomFields.AsNoTracking();
        if (serviceId is not null)
        {
            if (await db.Services.AsNoTracking().ByPublicIdAsync(serviceId, ct) is not { } service)
            {
                return Result<IReadOnlyList<CustomFieldView>>.NotFound();
            }

            fields = fields.Where(f => f.ServiceId == null || f.ServiceId == service.Id);
        }

        var rows = await fields.OrderBy(f => f.DisplayOrder).ThenBy(f => f.Id).ToListAsync(ct);
        var services = await PublicIdsOfServicesAsync(rows, ct);
        return Result<IReadOnlyList<CustomFieldView>>.Ok(rows.Select(f => ToView(f, services)).ToList());
    }

    public async Task<Result<CustomFieldView>> SaveCustomFieldAsync(string? id, SaveCustomFieldRequest request, CancellationToken ct)
    {
        CustomField? field;
        if (id is null)
        {
            var service = request.ServiceId is null ? null : await db.Services.AsNoTracking().ByPublicIdAsync(request.ServiceId, ct);
            if (request.ServiceId is not null && service is null)
            {
                return Result<CustomFieldView>.NotFound();
            }

            field = CustomField.Create(
                service?.Id, request.Label, request.FieldType ?? CustomFieldType.Text, request.Options, request.IsRequired ?? false, request.DisplayOrder ?? 0, clock.GetUtcNow());
            db.CustomFields.Add(field);
        }
        else
        {
            field = await db.CustomFields.ByPublicIdAsync(id, ct);
            if (field is null)
            {
                return Result<CustomFieldView>.NotFound();
            }

            var type = request.FieldType ?? field.FieldType;
            field.Update(
                request.Label ?? field.Label,
                type,
                request.Options ?? (type == CustomFieldType.Select ? field.Options : []),
                request.IsRequired ?? field.IsRequired,
                request.DisplayOrder ?? field.DisplayOrder);
        }

        await db.SaveChangesAsync(ct);
        return Result<CustomFieldView>.Ok(ToView(field, await PublicIdsOfServicesAsync([field], ct)));
    }

    /// <summary>Stops asking the question. Answers already given stay with their bookings.</summary>
    public async Task<Result<bool>> RemoveCustomFieldAsync(string id, CancellationToken ct)
    {
        if (await db.CustomFields.ByPublicIdAsync(id, ct) is not { } field)
        {
            return Result<bool>.NotFound();
        }

        db.CustomFields.Remove(field);
        await db.SaveChangesAsync(ct);
        return Result<bool>.Ok(true);
    }

    // ----------------------------------------------------------------------------------------------

    private async Task<Result<ServiceView>> ChangeAsync(string id, Action<Service> change, CancellationToken ct)
    {
        if (await Full.ByPublicIdAsync(id, ct) is not { } service)
        {
            return Result<ServiceView>.NotFound();
        }

        change(service);
        await db.SaveChangesAsync(ct);
        return await OkAsync(service, ct);
    }

    private static ServiceDetails Merge(ServiceDetails current, SaveServiceRequest r, long? categoryId)
    {
        var depositType = r.DepositType ?? current.DepositType;
        return new ServiceDetails
        {
            CategoryId = categoryId,
            Name = r.Name ?? current.Name,
            Description = r.Description ?? current.Description,
            DurationMinutes = r.DurationMinutes ?? current.DurationMinutes,
            BufferBeforeMinutes = r.BufferBeforeMinutes ?? current.BufferBeforeMinutes,
            BufferAfterMinutes = r.BufferAfterMinutes ?? current.BufferAfterMinutes,
            Price = r.Price ?? current.Price,
            DepositType = depositType,
            DepositValue = r.DepositValue ?? (depositType == DepositType.None ? 0 : current.DepositValue),
            Capacity = r.Capacity ?? current.Capacity,
            ColorHex = r.ColorHex ?? current.ColorHex,
            DeliveryMode = r.DeliveryMode ?? current.DeliveryMode,
            IsBookableOnline = r.IsBookableOnline ?? current.IsBookableOnline,
            DisplayOrder = r.DisplayOrder ?? current.DisplayOrder,
        };
    }

    private async Task<Result<ServiceView>> OkAsync(Service service, CancellationToken ct) => Result<ServiceView>.Ok((await ViewsAsync([service], ct))[0]);

    private async Task<IReadOnlyList<ServiceView>> ViewsAsync(IReadOnlyList<Service> services, CancellationToken ct)
    {
        var categories = await db.ServiceCategories.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.PublicId, ct);
        var locations = await db.Locations.AsNoTracking().ToDictionaryAsync(l => l.Id, l => l.PublicId, ct);
        var types = await db.ResourceTypes.AsNoTracking().ToDictionaryAsync(t => t.Id, t => new { t.PublicId, t.Name }, ct);

        return services.Select(s => new ServiceView(
            s.PublicId, s.CategoryId is { } c ? categories[c] : null, s.Name, s.Description,
            s.DurationMinutes, s.BufferBeforeMinutes, s.BufferAfterMinutes, s.BufferBeforeMinutes + s.DurationMinutes + s.BufferAfterMinutes,
            s.Price, s.DepositType, s.DepositValue, s.Capacity, s.ColorHex, s.DeliveryMode, s.IsBookableOnline, s.IsActive, s.DisplayOrder,
            s.Locations.Select(l => locations[l.LocationId]).Order(StringComparer.Ordinal).ToList(),
            s.Variants.OrderBy(v => v.DisplayOrder).ThenBy(v => v.Id)
                .Select(v => new VariantView(v.PublicId, v.Name, v.DurationMinutes, v.Price, v.DisplayOrder, v.IsActive)).ToList(),
            s.ResourceTypes.Select(r => new RequiredResourceView(types[r.ResourceTypeId].PublicId, types[r.ResourceTypeId].Name, r.QuantityRequired))
                .OrderBy(r => r.Name, StringComparer.Ordinal).ToList())).ToList();
    }

    private async Task<Dictionary<long, string>> PublicIdsOfServicesAsync(IEnumerable<CustomField> fields, CancellationToken ct)
    {
        var ids = fields.Where(f => f.ServiceId is not null).Select(f => f.ServiceId!.Value).Distinct().ToList();
        return await db.Services.AsNoTracking().Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.PublicId, ct);
    }

    private static CustomFieldView ToView(CustomField f, Dictionary<long, string> services) =>
        new(f.PublicId, f.ServiceId is { } s ? services[s] : null, f.Label, f.FieldType, f.Options, f.IsRequired, f.DisplayOrder);
}
