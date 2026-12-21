using Slotly.Domain.Common;

namespace Slotly.Domain.Billing;

/// <summary>
/// A subscription plan. Platform-level reference data shared by every tenant, so NOT tenant-scoped.
/// Limits and features (PlanLimits, PlanFeatures) arrive in phase 9.
/// </summary>
public sealed class Plan : AuditableEntity
{
    /// <summary>The seeded plan self-serve signups start their trial on.</summary>
    public const long StarterId = 1;

    public const string StarterCode = "starter";

    private Plan()
    {
    }

    public string Code { get; private set; } = null!;
    public string Name { get; private set; } = null!;
    public decimal MonthlyPrice { get; private set; }
    public decimal AnnualPrice { get; private set; }
    public string CurrencyCode { get; private set; } = null!;
    public bool IsPublic { get; private set; }
    public int DisplayOrder { get; private set; }
    public int TrialDays { get; private set; }

    public static Plan Create(string code, string name, decimal monthlyPrice, decimal annualPrice, string currencyCode, int trialDays, int displayOrder = 0, bool isPublic = true)
    {
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(name))
        {
            throw new DomainException("plan.required", "A plan needs a code and a name.");
        }

        if (monthlyPrice < 0 || annualPrice < 0 || trialDays < 0)
        {
            throw new DomainException("plan.negative", "Prices and trial days cannot be negative.");
        }

        return new Plan
        {
            Code = code.Trim().ToLowerInvariant(),
            Name = name.Trim(),
            MonthlyPrice = monthlyPrice,
            AnnualPrice = annualPrice,
            CurrencyCode = currencyCode.Trim().ToUpperInvariant(),
            TrialDays = trialDays,
            DisplayOrder = displayOrder,
            IsPublic = isPublic,
        };
    }
}
