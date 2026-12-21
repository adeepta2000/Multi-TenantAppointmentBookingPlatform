using Microsoft.EntityFrameworkCore;
using Slotly.Application.Abstractions.Storage;
using Slotly.Application.Abstractions.Tenancy;
using Slotly.Application.Common;
using Slotly.Application.Tenancy;
using Slotly.Domain.Common;
using Slotly.Domain.Tenancy;
using Slotly.Infrastructure.Persistence;

namespace Slotly.Infrastructure.Tenancy;

/// <summary>
/// A tenant's own settings (FR-1.4), branding (FR-1.5) and slug (FR-1.2). Runs in the request's scope,
/// AFTER its tenant is bound: every read is under the Tenants query filter, so a tenant can only ever
/// load and change its own row.
/// </summary>
public sealed class TenantAdministrationService(
    SlotlyDbContext db,
    ITenantContext tenantContext,
    ITenantResolutionStore resolutionStore,
    ITenantResolutionCache resolutionCache,
    IBrandingAssetStore assets,
    TimeProvider clock)
{
    public async Task<TenantSettingsDto> GetSettingsAsync(CancellationToken ct) => ToSettings(await LoadAsync(tracked: false, ct));

    public async Task<TenantSettingsDto> UpdateSettingsAsync(UpdateTenantSettingsRequest request, CancellationToken ct)
    {
        var tenant = await LoadAsync(tracked: true, ct);
        tenant.UpdateSettings(
            request.TimeZoneId ?? tenant.TimeZoneId,
            request.CurrencyCode ?? tenant.CurrencyCode,
            request.Locale ?? tenant.Locale,
            request.WeekStartsOn ?? tenant.WeekStartsOn,
            request.TimeFormat ?? tenant.TimeFormat,
            request.DateFormat ?? tenant.DateFormat);
        await db.SaveChangesAsync(ct);
        return ToSettings(tenant);
    }

    public async Task<TenantBrandingDto> GetBrandingAsync(CancellationToken ct) => ToBranding(await LoadAsync(tracked: false, ct));

    public async Task<TenantBrandingDto> UpdateBrandingAsync(UpdateTenantBrandingRequest request, CancellationToken ct)
    {
        var tenant = await LoadAsync(tracked: true, ct);
        tenant.UpdateBranding(request.AccentColorHex ?? tenant.AccentColorHex, request.BookingPageStyle ?? tenant.BookingPageStyle);
        await db.SaveChangesAsync(ct);
        return ToBranding(tenant);
    }

    /// <summary>Validates the image by its bytes, stores it under the tenant's prefix, and swaps it in.</summary>
    public async Task<TenantBrandingDto> UploadAssetAsync(BrandingAssetKind kind, ReadOnlyMemory<byte> content, CancellationToken ct)
    {
        var isFavicon = kind == BrandingAssetKind.Favicon;
        var (_, extension) = BrandingImage.Validate(content.Span, isFavicon);
        var tenant = await LoadAsync(tracked: true, ct);

        var path = await assets.SaveAsync(tenant.PublicId, kind, content, extension, ct);
        var previous = isFavicon ? tenant.FaviconPath : tenant.LogoPath;
        if (isFavicon)
        {
            tenant.SetFaviconPath(path);
        }
        else
        {
            tenant.SetLogoPath(path);
        }

        await db.SaveChangesAsync(ct);
        if (previous is not null)
        {
            await assets.DeleteAsync(tenant.PublicId, previous, ct);
        }

        return ToBranding(tenant);
    }

    public async Task<TenantBrandingDto> RemoveAssetAsync(BrandingAssetKind kind, CancellationToken ct)
    {
        var tenant = await LoadAsync(tracked: true, ct);
        var previous = kind == BrandingAssetKind.Favicon ? tenant.FaviconPath : tenant.LogoPath;
        if (kind == BrandingAssetKind.Favicon)
        {
            tenant.SetFaviconPath(null);
        }
        else
        {
            tenant.SetLogoPath(null);
        }

        await db.SaveChangesAsync(ct);
        if (previous is not null)
        {
            await assets.DeleteAsync(tenant.PublicId, previous, ct);
        }

        return ToBranding(tenant);
    }

    /// <summary>FR-1.2: changeable within 7 days of signup, unique across the platform, never reserved.</summary>
    public async Task<Result<TenantSettingsDto>> ChangeSlugAsync(string? newSlug, CancellationToken ct)
    {
        var tenant = await LoadAsync(tracked: true, ct);
        var oldSlug = tenant.Slug;
        var normalized = TenantSlug.Normalize(newSlug);
        if (normalized == oldSlug)
        {
            return Result<TenantSettingsDto>.Ok(ToSettings(tenant));
        }

        // The 7-day rule first: after the window, whether the new slug is free is irrelevant.
        tenant.ChangeSlug(normalized, clock.GetUtcNow().UtcDateTime);

        if (await resolutionStore.SlugExistsAsync(normalized, ct))
        {
            return Result<TenantSettingsDto>.Conflict("slug.taken", $"'{normalized}' is already taken. Please choose another.");
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (SqlErrors.IsUniqueViolation(ex, TenantProvisioningService.SlugIndexName))
        {
            return Result<TenantSettingsDto>.Conflict("slug.taken", $"'{normalized}' is already taken. Please choose another.");
        }

        // The old address stops resolving now, the new one starts now.
        await resolutionCache.EvictAsync(new TenantResolutionKeys(tenant.PublicId, [oldSlug, normalized], [], []), ct);
        return Result<TenantSettingsDto>.Ok(ToSettings(tenant));
    }

    private async Task<Tenant> LoadAsync(bool tracked, CancellationToken ct)
    {
        _ = tenantContext.RequiredTenantId;
        var query = tracked ? db.Tenants : db.Tenants.AsNoTracking();

        // The query filter limits this to the current tenant's own row.
        return await query.SingleOrDefaultAsync(ct) ?? throw new TenantNotResolvedException();
    }

    private TenantSettingsDto ToSettings(Tenant t) => new(
        t.TimeZoneId, t.CurrencyCode, t.Locale, t.WeekStartsOn, t.TimeFormat, t.DateFormat,
        t.Slug, t.IsSlugChangeable(clock.GetUtcNow().UtcDateTime), t.SlugChangeableUntilUtc,
        t.Status, t.TrialEndsAtUtc, t.CancelledAtUtc, t.DeletionAvailableFromUtc);

    private static TenantBrandingDto ToBranding(Tenant t)
    {
        var (foreground, contrast) = AccentColor.Foreground(t.AccentColorHex);
        return new TenantBrandingDto(
            t.AccentColorHex, foreground, Math.Round(contrast, 2), t.BookingPageStyle, t.LogoPath is not null, t.FaviconPath is not null, t.RemoveBranding);
    }
}
