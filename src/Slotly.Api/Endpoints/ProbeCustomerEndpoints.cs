using Microsoft.EntityFrameworkCore;
using Slotly.Api.Errors;
using Slotly.Api.Tenancy;
using Slotly.Infrastructure.Persistence;
using Slotly.Shared.Ids;

namespace Slotly.Api.Endpoints;

// THROWAWAY — phase-1 scaffolding only, deleted with the ProbeCustomer/ProbeNote types.
// These endpoints give the HTTP-level isolation suite real tenant-scoped GET/list/PUT/DELETE routes to
// attack before Customers, Services and Bookings exist. Every real tenant-scoped endpoint that replaces
// them gets the same cases in the cross-tenant suite.

public sealed record ProbeCustomerResponse(string Id, string Name, string Phone);

public sealed record RenameProbeCustomerRequest(string? Name);

public static class ProbeCustomerEndpoints
{
    public static IEndpointRouteBuilder MapProbeCustomerEndpoints(this IEndpointRouteBuilder app)
    {
        // No TenantId anywhere in these handlers: the query filter and the SaveChanges interceptor do
        // the isolating. A row of another tenant is simply not found, so it is a 404 like any missing row.
        var group = app.MapGroup("/api/probe-customers")
            .RequireAuthorization()
            .RequireTenant();

        group.MapGet("/", async (SlotlyDbContext db, CancellationToken ct) =>
            Results.Ok(await db.ProbeCustomers.AsNoTracking()
                .OrderBy(c => c.Id)
                .Select(c => new ProbeCustomerResponse(c.PublicId, c.Name, c.Phone))
                .ToListAsync(ct)));

        group.MapGet("/{id}", async (string id, SlotlyDbContext db, CancellationToken ct) =>
        {
            if (!PublicIds.IsValid(id))
            {
                return ApiProblems.NotFound();
            }

            var customer = await db.ProbeCustomers.AsNoTracking()
                .Where(c => c.PublicId == id)
                .Select(c => new ProbeCustomerResponse(c.PublicId, c.Name, c.Phone))
                .SingleOrDefaultAsync(ct);

            return customer is null ? ApiProblems.NotFound() : Results.Ok(customer);
        });

        group.MapPut("/{id}", async (string id, RenameProbeCustomerRequest request, SlotlyDbContext db, CancellationToken ct) =>
        {
            if (!PublicIds.IsValid(id))
            {
                return ApiProblems.NotFound();
            }

            var customer = await db.ProbeCustomers.SingleOrDefaultAsync(c => c.PublicId == id, ct);
            if (customer is null)
            {
                return ApiProblems.NotFound();
            }

            var name = request.Name?.Trim();
            if (string.IsNullOrEmpty(name) || name.Length > 200)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["name"] = ["A name is required and at most 200 characters."],
                });
            }

            customer.Rename(name);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        group.MapDelete("/{id}", async (string id, SlotlyDbContext db, CancellationToken ct) =>
        {
            if (!PublicIds.IsValid(id))
            {
                return ApiProblems.NotFound();
            }

            var customer = await db.ProbeCustomers.SingleOrDefaultAsync(c => c.PublicId == id, ct);
            if (customer is null)
            {
                return ApiProblems.NotFound();
            }

            db.ProbeCustomers.Remove(customer);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        return app;
    }
}
