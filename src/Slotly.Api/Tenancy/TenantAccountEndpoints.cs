using Slotly.Api.Errors;
using Slotly.Api.Security;
using Slotly.Application.Abstractions.Identity;
using Slotly.Application.Abstractions.Storage;
using Slotly.Application.Tenancy;
using Slotly.Domain.Identity;
using Slotly.Domain.Tenancy;
using Slotly.Infrastructure.Tenancy;

namespace Slotly.Api.Tenancy;

/// <summary>
/// The signed-in tenant's own account: settings (FR-1.4), branding (FR-1.5), booking address (FR-1.2), data
/// export, cancellation and hard deletion (FR-1.6, FR-1.7). There is no tenant id in any route: every call
/// acts on the request's own tenant, read under the Tenants query filter, so there is nothing to tamper with.
/// <para>
/// Whole-business actions (export, cancel, reactivate, delete) are the OWNER's, checked fresh from the
/// database; all of them except reactivation are also refused during platform impersonation (BR-18).
/// </para>
/// </summary>
public static class TenantAccountEndpoints
{
    public static IEndpointRouteBuilder MapTenantAccountEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/tenant").RequireTenant().WithTags("Business account");

        api.MapGet("/settings", (TenantAdministrationService admin, CancellationToken ct) => admin.GetSettingsAsync(ct))
            .RequireAuthorization(SlotlyPolicies.TenantUser);

        api.MapPut("/settings", (UpdateTenantSettingsRequest body, TenantAdministrationService admin, CancellationToken ct) =>
                admin.UpdateSettingsAsync(body, ct))
            .RequirePermission(Permissions.SettingsManage)
            .WithSummary("Time zone (IANA), currency, locale, week start, time and date format. Omitted fields keep their value.");

        api.MapPut("/slug", async (ChangeSlugRequest body, TenantAdministrationService admin, CancellationToken ct) =>
            {
                var result = await admin.ChangeSlugAsync(body.Slug, ct);
                return result.IsOk ? TypedResults.Ok(result.Value) : ApiProblems.From(result);
            })
            .RequirePermission(Permissions.SettingsManage)
            .WithSummary("Change the booking address. Allowed only in the first 7 days after signup (FR-1.2).");

        api.MapGet("/branding", (TenantAdministrationService admin, CancellationToken ct) => admin.GetBrandingAsync(ct))
            .RequireAuthorization(SlotlyPolicies.TenantUser);

        api.MapPut("/branding", (UpdateTenantBrandingRequest body, TenantAdministrationService admin, CancellationToken ct) =>
                admin.UpdateBrandingAsync(body, ct))
            .RequirePermission(Permissions.SettingsManage)
            .WithSummary("Accent colour and booking-page style. A colour no button text can be read on (below 4.5:1) is refused.");

        foreach (var (segment, kind, max) in new[]
                 {
                     ("logo", BrandingAssetKind.Logo, BrandingImage.MaxLogoBytes),
                     ("favicon", BrandingAssetKind.Favicon, BrandingImage.MaxFaviconBytes),
                 })
        {
            api.MapPut($"/branding/{segment}", async (HttpContext http, TenantAdministrationService admin, CancellationToken ct) =>
                {
                    var bytes = await ReadBodyAsync(http.Request, max, ct);
                    return bytes is null
                        ? ApiProblems.Problem(StatusCodes.Status413PayloadTooLarge, "Payload Too Large", "branding.image_too_large", $"The image must be at most {max / 1024} KB.")
                        : TypedResults.Ok(await admin.UploadAssetAsync(kind, bytes, ct));
                })
                .RequirePermission(Permissions.SettingsManage)
                .WithSummary($"Upload the {segment} as the raw request body (PNG, JPEG or WebP{(kind == BrandingAssetKind.Favicon ? " or ICO" : string.Empty)}).");

            api.MapDelete($"/branding/{segment}", (TenantAdministrationService admin, CancellationToken ct) => admin.RemoveAssetAsync(kind, ct))
                .RequirePermission(Permissions.SettingsManage);
        }

        api.MapGet("/export", async (TenantDataExporter exporter, CancellationToken ct) =>
            {
                var (zip, fileName) = await exporter.ExportAsync(ct);
                return TypedResults.File(zip, "application/zip", fileName);
            })
            .RequireAuthorization(SlotlyPolicies.TenantUser)
            .RequireOwner()
            .Destructive() // not destructive, but a full copy of the business's data: never to an impersonator
            .WithSummary("Download all of the business's data as a zip of JSON and CSV (FR-1.7). Works while suspended or cancelled.");

        api.MapPost("/cancellation", (TenantLifecycleService lifecycle, CancellationToken ct) => lifecycle.CancelAsync(ct))
            .RequireAuthorization(SlotlyPolicies.TenantUser)
            .RequireOwner()
            .Destructive()
            .AllowedWhileReadOnly()
            .WithSummary("Cancel the business. The booking page closes; data stays readable and exportable. Permanent deletion opens 30 days later.");

        api.MapPost("/reactivation", (TenantLifecycleService lifecycle, CancellationToken ct) => lifecycle.ReactivateAsync(ct))
            .RequireAuthorization(SlotlyPolicies.TenantUser)
            .RequireOwner()
            .AllowedWhileReadOnly()
            .WithSummary("Undo a cancellation while the free trial is still running.");

        api.MapPost("/deletion", async (HardDeleteRequest body, TenantLifecycleService lifecycle, CancellationToken ct) =>
            {
                await lifecycle.HardDeleteAsync(body.Confirmation, ct);
                return TypedResults.NoContent();
            })
            .RequireAuthorization(SlotlyPolicies.TenantUser)
            .RequireOwner()
            .Destructive()
            .AllowedWhileReadOnly()
            .WithSummary("PERMANENTLY delete the business and all its data, 30 days after cancelling. Requires typing 'permanently delete {slug}'.");

        return app;
    }

    /// <summary>Only the business owner, checked against the database (not the token) on every call.</summary>
    private static TBuilder RequireOwner<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            var user = http.RequestServices.GetRequiredService<ICurrentUser>();
            var lifecycle = http.RequestServices.GetRequiredService<TenantLifecycleService>();
            if (user.TenantUserId is not { } id || !await lifecycle.IsOwnerAsync(id, http.RequestAborted))
            {
                return ApiProblems.Forbidden("tenant.owner_only", "Only the business owner can do this.");
            }

            return await next(context);
        });

    /// <summary>Reads at most <paramref name="max"/> bytes; null when the body is larger.</summary>
    private static async Task<byte[]?> ReadBodyAsync(HttpRequest request, int max, CancellationToken ct)
    {
        if (request.ContentLength > max)
        {
            return null;
        }

        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await request.Body.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > max)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }
}
