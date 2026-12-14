using System.Collections.Frozen;
using System.Text.RegularExpressions;
using Slotly.Domain.Common;

namespace Slotly.Domain.Tenancy;

/// <summary>
/// A tenant's slug is its subdomain (<c>nadia.slotly.app</c>). Lower-case letters, digits and single
/// hyphens; 3-60 characters; no reserved words that would collide with platform hosts or routes.
/// </summary>
public static partial class TenantSlug
{
    public const int MinLength = 3;
    public const int MaxLength = 60;

    /// <summary>
    /// Words no tenant may take: platform hosts, auth and billing routes, infrastructure names and
    /// anything that could pass for Slotly itself. Matching is exact, after normalisation.
    /// </summary>
    public static readonly FrozenSet<string> Reserved = new[]
    {
        "about", "abuse", "account", "accounts", "admin", "administrator", "affiliates", "api", "apis", "app", "apps",
        "assets", "auth", "billing", "blog", "book", "booking", "bookings", "careers", "cdn", "checkout", "dashboard",
        "demo", "dev", "dns", "docs", "email", "embed", "files", "ftp", "help", "hostmaster", "images", "img", "imap",
        "internal", "jobs", "legal", "localhost", "login", "logout", "mail", "media", "mx", "ns1", "ns2", "null",
        "oauth", "partners", "platform", "pop", "postmaster", "preview", "pricing", "privacy", "qa", "register",
        "root", "sandbox", "security", "signin", "signup", "slotly", "smtp", "sso", "staging", "static", "status",
        "support", "system", "terms", "test", "undefined", "webhook", "webhooks", "webmaster", "widget", "www",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>Normalises and validates a slug, or throws a <see cref="DomainException"/> naming the rule.</summary>
    public static string Normalize(string? slug)
    {
        var value = slug?.Trim().ToLowerInvariant() ?? string.Empty;

        if (value.Length is < MinLength or > MaxLength)
        {
            throw new DomainException("slug.length", $"A slug must be {MinLength}-{MaxLength} characters.");
        }

        if (!Shape().IsMatch(value))
        {
            throw new DomainException(
                "slug.format",
                "A slug may contain lower-case letters, digits and single hyphens, and must start and end with a letter or digit.");
        }

        // "xn--" is the punycode prefix; banning "--" also rules out look-alike internationalised hosts.
        if (value.Contains("--", StringComparison.Ordinal))
        {
            throw new DomainException("slug.format", "A slug may not contain consecutive hyphens.");
        }

        if (Reserved.Contains(value) || value.StartsWith("slotly", StringComparison.Ordinal))
        {
            throw new DomainException("slug.reserved", $"'{value}' is reserved. Please choose another.");
        }

        return value;
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9-]*[a-z0-9]$", RegexOptions.CultureInvariant)]
    private static partial Regex Shape();
}
