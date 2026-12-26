using Slotly.Api.Security;
using Slotly.Api.Tenancy;
using Slotly.Application.Scheduling;
using Slotly.Domain.Identity;
using Slotly.Infrastructure.Scheduling;

namespace Slotly.Api.Scheduling;

/// <summary>
/// Services, variants, categories, resources and custom intake fields (FR-3.2, FR-3.3, FR-3.9, FR-5.3). Any
/// signed-in team member may read them; changing them needs <c>services.manage</c>. An id from another
/// tenant is not found (404), in the route or in the body.
/// </summary>
public static class CatalogEndpoints
{
    public static IEndpointRouteBuilder MapCatalogEndpoints(this IEndpointRouteBuilder app)
    {
        var read = app.MapGroup("/api").RequireTenant().RequireAuthorization(SlotlyPolicies.TenantUser).WithTags("Services");
        var write = app.MapGroup("/api").RequireTenant().RequirePermission(Permissions.ServicesManage).WithTags("Services");

        // Categories
        read.MapGet("/service-categories", (ServiceCatalogService catalog, CancellationToken ct) => catalog.ListCategoriesAsync(ct));
        write.MapPost("/service-categories", (SaveCategoryRequest body, ServiceCatalogService catalog, CancellationToken ct) =>
            catalog.SaveCategoryAsync(null, body, ct).ToCreatedAsync());
        write.MapPut("/service-categories/{id}", (string id, SaveCategoryRequest body, ServiceCatalogService catalog, CancellationToken ct) =>
            catalog.SaveCategoryAsync(id, body, ct).ToOkAsync());

        // Services
        read.MapGet("/services", (ServiceCatalogService catalog, CancellationToken ct) => catalog.ListAsync(ct));
        read.MapGet("/services/{id}", (string id, ServiceCatalogService catalog, CancellationToken ct) => catalog.GetAsync(id, ct).ToOkAsync());

        write.MapPost("/services", (SaveServiceRequest body, ServiceCatalogService catalog, CancellationToken ct) => catalog.SaveAsync(null, body, ct).ToCreatedAsync())
            .WithSummary("Add a service. Capacity 1 is an individual appointment, more is a group class. Offered at every active location unless locationIds says otherwise.");
        write.MapPut("/services/{id}", (string id, SaveServiceRequest body, ServiceCatalogService catalog, CancellationToken ct) => catalog.SaveAsync(id, body, ct).ToOkAsync())
            .WithSummary("Change a service. Future bookings only: existing bookings keep the duration and price they were made with (BR-15).");
        write.MapPost("/services/{id}/deactivate", (string id, ServiceCatalogService catalog, CancellationToken ct) => catalog.SetActiveAsync(id, false, ct).ToOkAsync())
            .Destructive();
        write.MapPost("/services/{id}/activate", (string id, ServiceCatalogService catalog, CancellationToken ct) => catalog.SetActiveAsync(id, true, ct).ToOkAsync());

        write.MapPost("/services/{id}/variants", (string id, SaveVariantRequest body, ServiceCatalogService catalog, CancellationToken ct) =>
                catalog.AddVariantAsync(id, body, ct).ToCreatedAsync())
            .WithSummary("Add a named length with its own price (FR-3.3), such as 'Long, 45 min'.");
        write.MapPut("/services/{id}/variants/{variantId}", (string id, string variantId, SaveVariantRequest body, ServiceCatalogService catalog, CancellationToken ct) =>
            catalog.UpdateVariantAsync(id, variantId, body, ct).ToOkAsync());

        write.MapPut("/services/{id}/resource-types", (string id, SetRequiredResourcesRequest body, ServiceCatalogService catalog, CancellationToken ct) =>
                catalog.SetRequiredResourcesAsync(id, body, ct).ToOkAsync())
            .WithSummary("Set every resource type a booking of this service takes, and how many of each (FR-3.9).");

        // Custom intake fields
        read.MapGet("/custom-fields", (string? serviceId, ServiceCatalogService catalog, CancellationToken ct) => catalog.ListCustomFieldsAsync(serviceId, ct).ToOkAsync())
            .WithSummary("The intake questions. With serviceId, only those that service's booking form asks.");
        write.MapPost("/custom-fields", (SaveCustomFieldRequest body, ServiceCatalogService catalog, CancellationToken ct) =>
            catalog.SaveCustomFieldAsync(null, body, ct).ToCreatedAsync());
        write.MapPut("/custom-fields/{id}", (string id, SaveCustomFieldRequest body, ServiceCatalogService catalog, CancellationToken ct) =>
            catalog.SaveCustomFieldAsync(id, body, ct).ToOkAsync());
        write.MapDelete("/custom-fields/{id}", (string id, ServiceCatalogService catalog, CancellationToken ct) => catalog.RemoveCustomFieldAsync(id, ct).ToNoContentAsync());

        // Resources
        read.MapGet("/resource-types", (ResourceService resources, CancellationToken ct) => resources.ListTypesAsync(ct));
        write.MapPost("/resource-types", (SaveResourceTypeRequest body, ResourceService resources, CancellationToken ct) => resources.SaveTypeAsync(null, body, ct).ToCreatedAsync());
        write.MapPut("/resource-types/{id}", (string id, SaveResourceTypeRequest body, ResourceService resources, CancellationToken ct) =>
                resources.SaveTypeAsync(id, body, ct).ToOkAsync())
            .WithSummary("Rename or switch off a resource type. A type that active services still require cannot be switched off.");

        read.MapGet("/resources", (ResourceService resources, CancellationToken ct) => resources.ListAsync(ct));
        write.MapPost("/resources", (SaveResourceRequest body, ResourceService resources, CancellationToken ct) => resources.CreateAsync(body, ct).ToCreatedAsync());
        write.MapPut("/resources/{id}", (string id, SaveResourceRequest body, ResourceService resources, CancellationToken ct) => resources.UpdateAsync(id, body, ct).ToOkAsync());

        return app;
    }
}
