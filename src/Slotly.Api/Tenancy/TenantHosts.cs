using Slotly.Domain.Common;
using Slotly.Domain.Tenancy;

namespace Slotly.Api.Tenancy;

/// <summary>Configuration section <c>Tenancy:Hosts</c>.</summary>
public sealed class TenantHostOptions
{
    public const string Section = "Tenancy:Hosts";

    /// <summary>Tenant subdomains live directly under this domain: <c>{slug}.slotly.app</c>.</summary>
    public string BookingRootDomain { get; set; } = "slotly.app";

    /// <summary>
    /// Hosts that never identify a tenant: the dashboard (<c>app.slotly.io</c>, tenant from the JWT
    /// claim), platform admin, the API host and local development. The booking root itself is added
    /// automatically.
    /// </summary>
    public List<string> PlatformHosts { get; set; } = ["app.slotly.io", "admin.slotly.io", "api.slotly.io", "localhost"];
}

public enum HostKind
{
    /// <summary>A platform host: no tenant from the host. Steps 3-4 (API key, JWT) still apply.</summary>
    Platform,

    /// <summary>Directly under the booking root: <see cref="HostClassification.Slug"/> is the candidate.</summary>
    Subdomain,

    /// <summary>Any other well-formed host: a candidate custom domain.</summary>
    CustomDomain,

    /// <summary>Malformed, an IP address, or a host under our root that no tenant can own.</summary>
    Unresolvable,
}

public readonly record struct HostClassification(HostKind Kind, string? Host = null, string? Slug = null);

/// <summary>
/// Classifies the request host for tenant resolution, from the Host header alone (no I/O).
/// <para>
/// Subdomains and custom domains are mutually exclusive by shape: a host under the booking root is only
/// ever looked up by slug, and any other host only ever as a custom domain. That keeps resolution to
/// one cache lookup per request, and means no tenant can claim <c>someone.slotly.app</c> as a "custom
/// domain" to shadow another tenant's subdomain.
/// </para>
/// </summary>
public sealed class TenantHostClassifier
{
    private readonly string _rootSuffix;
    private readonly HashSet<string> _platformHosts;

    public TenantHostClassifier(TenantHostOptions options)
    {
        var root = options.BookingRootDomain.Trim().TrimEnd('.').ToLowerInvariant();
        _rootSuffix = "." + root;
        _platformHosts = new HashSet<string>(
            options.PlatformHosts.Select(h => h.Trim().TrimEnd('.').ToLowerInvariant()).Append(root),
            StringComparer.Ordinal);
    }

    /// <summary>The public booking page of a slug: <c>https://{slug}.slotly.app</c>.</summary>
    public string BookingPageUrl(string slug) => $"https://{slug}{_rootSuffix}";

    public HostClassification Classify(string? rawHost)
    {
        var host = rawHost?.Trim().TrimEnd('.').ToLowerInvariant();
        if (string.IsNullOrEmpty(host))
        {
            return new(HostKind.Unresolvable);
        }

        if (_platformHosts.Contains(host))
        {
            return new(HostKind.Platform, host);
        }

        if (host.EndsWith(_rootSuffix, StringComparison.Ordinal))
        {
            var label = host[..^_rootSuffix.Length];
            if (label.Contains('.', StringComparison.Ordinal))
            {
                return new(HostKind.Unresolvable, host);
            }

            try
            {
                return new(HostKind.Subdomain, host, TenantSlug.Normalize(label));
            }
            catch (DomainException)
            {
                // Malformed or reserved ("www", "api"...): no tenant can own it.
                return new(HostKind.Unresolvable, host);
            }
        }

        try
        {
            return new(HostKind.CustomDomain, TenantDomain.NormalizeHost(host));
        }
        catch (DomainException)
        {
            return new(HostKind.Unresolvable, host);
        }
    }
}
