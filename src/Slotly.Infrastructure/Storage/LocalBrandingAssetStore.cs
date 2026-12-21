using Slotly.Application.Abstractions.Storage;
using Slotly.Shared.Ids;

namespace Slotly.Infrastructure.Storage;

/// <summary>Configuration section <c>Storage:Branding</c>.</summary>
public sealed class BrandingStorageOptions
{
    public const string Section = "Storage:Branding";

    /// <summary>Root folder for branding files. Relative paths are under the app's content root.</summary>
    public string RootPath { get; set; } = "App_Data/branding";
}

/// <summary>
/// Branding files on local disk: development, tests and single-instance hosting. Production swaps in a blob
/// store behind the same interface (phase 14). Paths are <c>tenants/{tenantPublicId}/branding/{kind}-{ulid}.{ext}</c>:
/// tenant-prefixed (BR-01, spec §2.2), built here from validated parts only, and every read or delete
/// checks that the path sits under the CALLER's tenant prefix before touching the disk.
/// </summary>
public sealed class LocalBrandingAssetStore(string rootPath, TimeProvider clock) : IBrandingAssetStore
{
    private static readonly Dictionary<string, string> ContentTypes = new(StringComparer.Ordinal)
    {
        ["png"] = "image/png",
        ["jpg"] = "image/jpeg",
        ["webp"] = "image/webp",
        ["ico"] = "image/x-icon",
    };

    private readonly string _root = Path.GetFullPath(rootPath);

    public async Task<string> SaveAsync(string tenantPublicId, BrandingAssetKind kind, ReadOnlyMemory<byte> content, string extension, CancellationToken cancellationToken)
    {
        if (!ContentTypes.ContainsKey(extension))
        {
            throw new ArgumentException($"Unsupported branding file extension '{extension}'.", nameof(extension));
        }

        var relative = $"{TenantPrefix(tenantPublicId)}{kind.ToString().ToLowerInvariant()}-{PublicIds.NewUlid(clock.GetUtcNow()).ToLowerInvariant()}.{extension}";
        var full = FullPath(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await File.WriteAllBytesAsync(full, content.ToArray(), cancellationToken);
        return relative;
    }

    public Task<BrandingAsset?> OpenAsync(string tenantPublicId, string path, CancellationToken cancellationToken)
    {
        if (!IsUnderTenant(tenantPublicId, path) || !File.Exists(FullPath(path)))
        {
            return Task.FromResult<BrandingAsset?>(null);
        }

        var extension = Path.GetExtension(path).TrimStart('.');
        Stream stream = File.OpenRead(FullPath(path));
        return Task.FromResult<BrandingAsset?>(new BrandingAsset(stream, ContentTypes.GetValueOrDefault(extension, "application/octet-stream")));
    }

    public Task DeleteAsync(string tenantPublicId, string path, CancellationToken cancellationToken)
    {
        if (IsUnderTenant(tenantPublicId, path) && File.Exists(FullPath(path)))
        {
            File.Delete(FullPath(path));
        }

        return Task.CompletedTask;
    }

    public Task DeleteAllAsync(string tenantPublicId, CancellationToken cancellationToken)
    {
        var folder = FullPath($"tenants/{RequirePublicId(tenantPublicId)}");
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }

        return Task.CompletedTask;
    }

    private static string TenantPrefix(string tenantPublicId) => $"tenants/{RequirePublicId(tenantPublicId)}/branding/";

    private static string RequirePublicId(string tenantPublicId) =>
        PublicIds.IsValid(tenantPublicId) ? tenantPublicId : throw new ArgumentException("Not a tenant public id.", nameof(tenantPublicId));

    private bool IsUnderTenant(string tenantPublicId, string path) =>
        path.StartsWith(TenantPrefix(tenantPublicId), StringComparison.Ordinal)
        && !path.Contains("..", StringComparison.Ordinal)
        && FullPath(path).StartsWith(FullPath(TenantPrefix(tenantPublicId)), StringComparison.Ordinal);

    private string FullPath(string relative) => Path.GetFullPath(Path.Combine(_root, relative));
}
