using System.Globalization;
using System.Net;
using Slotly.Domain.Common;

namespace Slotly.Domain.Tenancy;

/// <summary>A custom domain pointing at a tenant's booking page (<c>booking.nadiasalon.com</c>).</summary>
public sealed class TenantDomain : AuditableEntity, ITenantEntity
{
    public const int MaxDomainLength = 253;

    private TenantDomain()
    {
    }

    public long TenantId { get; set; }

    /// <summary>Normalised ASCII host name. Unique across the platform: one domain maps to one tenant.</summary>
    public string Domain { get; private set; } = null!;

    public bool IsVerified { get; private set; }

    /// <summary>Published by the tenant in a DNS TXT record, so it is not a secret.</summary>
    public string VerificationToken { get; private set; } = null!;

    public DateTime? VerifiedAtUtc { get; private set; }
    public SslStatus SslStatus { get; private set; }

    public static TenantDomain Create(string domain, string verificationToken) => new()
    {
        Domain = NormalizeHost(domain),
        VerificationToken = string.IsNullOrWhiteSpace(verificationToken)
            ? throw new DomainException("domain.token", "A verification token is required.")
            : verificationToken.Trim(),
        IsVerified = false,
        SslStatus = SslStatus.Pending,
    };

    public void MarkVerified(DateTime nowUtc)
    {
        IsVerified = true;
        VerifiedAtUtc = nowUtc;
        SslStatus = SslStatus.Provisioning;
    }

    public static string NormalizeHost(string? host)
    {
        var value = host?.Trim().TrimEnd('.').ToLowerInvariant() ?? string.Empty;
        if (value.Length == 0)
        {
            throw new DomainException("domain.required", "A domain is required.");
        }

        try
        {
            value = new IdnMapping().GetAscii(value);
        }
        catch (ArgumentException)
        {
            throw new DomainException("domain.format", $"'{host}' is not a valid domain name.");
        }

        var labels = value.Split('.');
        var valid = value.Length <= MaxDomainLength
            && labels.Length >= 2
            && !IPAddress.TryParse(value, out _)
            && labels.All(l => l.Length is >= 1 and <= 63
                && l[0] != '-' && l[^1] != '-'
                && l.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-'));

        return valid ? value : throw new DomainException("domain.format", $"'{host}' is not a valid domain name.");
    }
}
