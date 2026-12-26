using Slotly.Api.Security;
using Slotly.Api.Tenancy;
using Slotly.Application.Scheduling;
using Slotly.Domain.Identity;
using Slotly.Infrastructure.Scheduling;

namespace Slotly.Api.Scheduling;

/// <summary>
/// Locations, opening hours, holidays (FR-3.1) and booking policies. Any signed-in team member may read them;
/// changing them needs <c>settings.manage</c>. Ids are public ids, and an id from another tenant is not
/// found (404). Cross-tenant cases: tests/Slotly.IntegrationTests/TenantIsolation/SchedulingIsolationTests.cs.
/// </summary>
public static class LocationEndpoints
{
    public static IEndpointRouteBuilder MapLocationEndpoints(this IEndpointRouteBuilder app)
    {
        var read = app.MapGroup("/api").RequireTenant().RequireAuthorization(SlotlyPolicies.TenantUser).WithTags("Locations");
        var write = app.MapGroup("/api").RequireTenant().RequirePermission(Permissions.SettingsManage).WithTags("Locations");

        read.MapGet("/locations", (LocationService locations, CancellationToken ct) => locations.ListAsync(ct));

        read.MapGet("/locations/{id}", (string id, LocationService locations, CancellationToken ct) => locations.GetAsync(id, ct).ToOkAsync());

        write.MapPost("/locations", async (SaveLocationRequest body, LocationService locations, CancellationToken ct) =>
            {
                var created = await locations.CreateAsync(body, ct);
                return TypedResults.Created($"/api/locations/{created.Id}", created);
            })
            .WithSummary("Add a location. Its IANA time zone may differ from the business's; omitted, it is the same. It starts closed every day.");

        write.MapPut("/locations/{id}", (string id, SaveLocationRequest body, LocationService locations, CancellationToken ct) =>
                locations.UpdateAsync(id, body, ct).ToOkAsync())
            .WithSummary("Change a location. Omitted fields keep their value; an empty string clears an optional one.");

        write.MapPut("/locations/{id}/hours", (string id, SetHoursRequest body, LocationService locations, CancellationToken ct) =>
                locations.SetHoursAsync(id, body, ct).ToOkAsync())
            .WithSummary("Set the week's opening hours, as local wall-clock HH:mm (BR-05). Days not listed are closed.");

        write.MapPost("/locations/{id}/holidays", (string id, AddHolidayRequest body, LocationService locations, CancellationToken ct) =>
                locations.AddHolidayAsync(id, body, ct).ToCreatedAsync())
            .WithSummary("Close this location on a date: all day, or between two local times. Other locations are not affected.");

        write.MapDelete("/locations/{id}/holidays/{holidayId}", (string id, string holidayId, LocationService locations, CancellationToken ct) =>
            locations.RemoveHolidayAsync(id, holidayId, ct).ToNoContentAsync());

        write.MapPost("/locations/{id}/deactivate", (string id, LocationService locations, CancellationToken ct) => locations.SetActiveAsync(id, false, ct).ToOkAsync())
            .Destructive();

        write.MapPost("/locations/{id}/activate", (string id, LocationService locations, CancellationToken ct) => locations.SetActiveAsync(id, true, ct).ToOkAsync());

        read.MapGet("/booking-policy", (LocationService locations, CancellationToken ct) => locations.GetBusinessPolicyAsync(ct).ToOkAsync())
            .WithSummary("The business-wide booking policy.");

        write.MapPut("/booking-policy", (SavePolicyRequest body, LocationService locations, CancellationToken ct) =>
            locations.SaveBusinessPolicyAsync(body, ct).ToOkAsync());

        read.MapGet("/locations/{id}/booking-policy", (string id, LocationService locations, CancellationToken ct) =>
                locations.GetPolicyInForceAsync(id, ct).ToOkAsync())
            .WithSummary("The policy in force at a location: its own, or the business-wide one it falls back to.");

        write.MapPut("/locations/{id}/booking-policy", (string id, SavePolicyRequest body, LocationService locations, CancellationToken ct) =>
                locations.SaveLocationPolicyAsync(id, body, ct).ToOkAsync())
            .WithSummary("Give a location its own policy. It replaces the business-wide one there as a whole; omitted fields start from what is in force.");

        write.MapDelete("/locations/{id}/booking-policy", (string id, LocationService locations, CancellationToken ct) =>
                locations.RemoveLocationPolicyAsync(id, ct).ToNoContentAsync())
            .WithSummary("Go back to the business-wide policy at this location.");

        return app;
    }
}
