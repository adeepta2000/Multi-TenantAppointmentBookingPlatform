namespace Slotly.Application.Abstractions.Storage;

public enum BrandingAssetKind
{
    Logo,
    Favicon,
}

/// <summary>A stored branding image: its bytes and the content type sniffed from them at upload.</summary>
public sealed record BrandingAsset(Stream Content, string ContentType);

/// <summary>
/// Stores tenant logos and favicons (FR-1.5). Paths are tenant-prefixed (<c>tenants/{tenantPublicId}/...</c>,
/// BR-01, spec §2.2) and chosen by the store, never by a client, so a request can only ever reach files
/// under its own tenant's prefix.
/// </summary>
public interface IBrandingAssetStore
{
    /// <summary>Saves an already-validated image and returns its storage path.</summary>
    Task<string> SaveAsync(string tenantPublicId, BrandingAssetKind kind, ReadOnlyMemory<byte> content, string extension, CancellationToken cancellationToken);

    /// <summary>Opens a stored asset, or null when it is missing or not under the tenant's prefix.</summary>
    Task<BrandingAsset?> OpenAsync(string tenantPublicId, string path, CancellationToken cancellationToken);

    Task DeleteAsync(string tenantPublicId, string path, CancellationToken cancellationToken);

    /// <summary>Removes every asset of the tenant (hard deletion, FR-1.7).</summary>
    Task DeleteAllAsync(string tenantPublicId, CancellationToken cancellationToken);
}
