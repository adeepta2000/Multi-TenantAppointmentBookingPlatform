using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Slotly.Application.Abstractions.Tenancy;
using Slotly.Application.Common;
using Slotly.Application.Tenancy;
using Slotly.Domain.Billing;
using Slotly.Domain.Common;
using Slotly.Domain.Identity;
using Slotly.Domain.Notifications;
using Slotly.Domain.Scheduling;
using Slotly.Domain.Tenancy;
using Slotly.Infrastructure.Identity;
using Slotly.Infrastructure.Persistence;

namespace Slotly.Infrastructure.Tenancy;

/// <summary>
/// Self-serve tenant provisioning (FR-1.1). One signup creates, IN ONE TRANSACTION, a tenant that can take
/// a booking straight away: the success criterion is signup to a live, bookable page in under five minutes
/// (§1.8), so this builds a working configuration, not an empty shell.
/// <list type="number">
/// <item>The tenant, with a validated, unique slug (FR-1.2), on a 14-day trial of the Starter plan.</item>
/// <item>A default location in the chosen IANA time zone, with opening hours that fit the business type.</item>
/// <item>A starter service set matched to the business type (<see cref="StarterKit"/>), offered there.</item>
/// <item>The default booking policy: lead time, horizon, granularity, cancellation window.</item>
/// <item>Default notification templates and channel settings.</item>
/// <item>The standard role set and the owner's account.</item>
/// <item>The owner as the first bookable staff member ("it's just me", onboarding step 4), performing every
/// starter service during opening hours. Without a bookable person no slot exists, and the page would not
/// be bookable at all.</item>
/// </list>
/// <para>
/// Provisioning is the one place a tenant is born, so it runs in a scope of its own: the Tenants row is
/// inserted with no tenant context (it is the tenant root, not an ITenantEntity), then the scope's tenant
/// context is set to the new id and everything else is written under the ordinary isolation layers (query
/// filter, interceptor stamping), all inside the same transaction. Nothing here bypasses a filter.
/// </para>
/// </summary>
public sealed partial class TenantProvisioningService(
    IServiceScopeFactory scopes,
    ITenantResolutionStore resolutionStore,
    ITenantResolutionCache resolutionCache,
    TimeProvider clock,
    ILogger<TenantProvisioningService> logger)
{
    public const string SlugIndexName = "IX_Tenants_Slug";
    private const int MaxSlugAttempts = 6;
    private const string SuffixAlphabet = "abcdefghjkmnpqrstuvwxyz23456789";

    public async Task<SlugAvailability> CheckSlugAsync(string? slug, CancellationToken ct)
    {
        if (!TenantSlug.IsValid(slug, out var normalized, out var error))
        {
            return new SlugAvailability(normalized, false, error!.Message);
        }

        return await resolutionStore.SlugExistsAsync(normalized, ct)
            ? new SlugAvailability(normalized, false, $"'{normalized}' is already taken.")
            : new SlugAvailability(normalized, true, null);
    }

    public async Task<Result<ProvisionedTenant>> ProvisionAsync(SignupRequest request, CancellationToken ct)
    {
        // Validate everything that needs no database first, so a bad request never opens a transaction.
        if (request.BusinessType is not { } businessType || !Enum.IsDefined(businessType))
        {
            return Result<ProvisionedTenant>.Invalid("tenant.business_type", "Choose a business type: Salon, Clinic, Tutor, Consultant or Other.");
        }

        var businessName = Text.Required(request.BusinessName, 200, "tenant.business_name", "Business name");
        var email = EmailAddress.Normalize(request.Email, "tenant.owner_email");
        var phone = Text.Required(request.Phone, TenantUser.MaxPhoneLength, "tenant.owner_phone", "Phone");
        var timeZoneId = IanaTimeZone.Validate(request.TimeZoneId);
        PasswordPolicy.Validate(request.Password);

        var region = RegionDefaults.ForTimeZone(timeZoneId);
        var kit = StarterKit.For(businessType);

        var explicitSlug = !string.IsNullOrWhiteSpace(request.Slug);
        var baseSlug = explicitSlug ? TenantSlug.Normalize(request.Slug) : TenantSlug.Suggest(businessName, businessType);

        for (var attempt = 0; attempt < MaxSlugAttempts; attempt++)
        {
            var slug = await PickSlugAsync(baseSlug, explicitSlug, attempt, ct);
            if (slug is null)
            {
                if (explicitSlug)
                {
                    return Result<ProvisionedTenant>.Conflict("slug.taken", $"'{baseSlug}' is already taken. Please choose another.");
                }

                continue;
            }

            try
            {
                var provisioned = await ProvisionInTransactionAsync(request, slug, businessName, businessType, email, phone, timeZoneId, region, kit, ct);
                await resolutionCache.EvictSlugAsync(slug, ct); // a probe of this subdomain may have cached "no such tenant"
                LogProvisioned(logger, provisioned.TenantPublicId, slug, businessType, provisioned.ServiceCount);
                return Result<ProvisionedTenant>.Ok(provisioned);
            }
            catch (DbUpdateException ex) when (SqlErrors.IsUniqueViolation(ex, SlugIndexName))
            {
                // Lost a race for the slug between the check and the insert; the transaction rolled back.
                if (explicitSlug)
                {
                    return Result<ProvisionedTenant>.Conflict("slug.taken", $"'{baseSlug}' is already taken. Please choose another.");
                }
            }
        }

        return Result<ProvisionedTenant>.Conflict("slug.unavailable", "We could not find a free booking address. Please choose one.");
    }

    /// <summary>
    /// The base slug on the first attempt, then the base with a random suffix. An explicitly requested slug
    /// is never altered: it is either free, or the caller is told it is taken.
    /// </summary>
    private async Task<string?> PickSlugAsync(string baseSlug, bool explicitSlug, int attempt, CancellationToken ct)
    {
        string candidate;
        if (attempt == 0)
        {
            candidate = baseSlug;
        }
        else if (explicitSlug)
        {
            return null;
        }
        else
        {
            candidate = $"{baseSlug}-{RandomSuffix()}";
        }

        if (!TenantSlug.IsValid(candidate, out var normalized, out _))
        {
            return null; // e.g. a business called "Admin": reserved, so the next attempt adds a suffix
        }

        return await resolutionStore.SlugExistsAsync(normalized, ct) ? null : normalized;
    }

    private async Task<ProvisionedTenant> ProvisionInTransactionAsync(
        SignupRequest request,
        string slug,
        string businessName,
        BusinessType businessType,
        string email,
        string phone,
        string timeZoneId,
        RegionDefaults region,
        StarterKit kit,
        CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<SlotlyDbContext>();
        var now = clock.GetUtcNow();

        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // 1. The tenant root. No tenant context yet: Tenant is not an ITenantEntity.
        var plan = await db.Plans.AsNoTracking().SingleAsync(p => p.Code == Plan.StarterCode, ct);
        var currency = string.IsNullOrWhiteSpace(request.CurrencyCode) ? region.CurrencyCode : request.CurrencyCode;
        var locale = string.IsNullOrWhiteSpace(request.Locale) ? region.Locale : request.Locale;
        var tenant = Tenant.Create(
            slug, businessName, businessType, email, phone, timeZoneId, currency, locale, region.WeekStartsOn,
            plan.Id, now.UtcDateTime.AddDays(plan.TrialDays), now, kit.Style);
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync(ct);

        // From here on this scope acts AS the new tenant: query filters and the SaveChanges interceptor apply.
        services.GetRequiredService<ITenantContextSetter>().SetTenant(tenant.Id);

        // 2. Default location and opening hours (local wall-clock times, BR-05).
        var hours = kit.HoursFor(region.Weekend);
        var location = Location.Create(businessName.Length <= Location.MaxNameLength ? businessName : "Main location", timeZoneId, phone, now);
        location.SetWeeklyHours(hours.Select(h => (h.Day, h.Open, h.Close)));
        db.Locations.Add(location);

        // 3. Service categories, default booking policy, notification templates and settings.
        var categories = kit.Services.Select(s => s.Category).Distinct(StringComparer.Ordinal)
            .Select((name, i) => ServiceCategory.Create(name, i)).ToList();
        db.ServiceCategories.AddRange(categories);
        db.BookingPolicies.Add(BookingPolicy.CreateDefault(
            kit.Policy.MinLeadTimeMinutes, kit.Policy.MaxHorizonDays, kit.Policy.SlotGranularityMinutes, kit.Policy.FreeCancellationHours));
        db.NotificationTemplates.AddRange(DefaultNotificationTemplates.Templates.Select(t =>
            NotificationTemplate.Create(t.EventKey, t.Channel, t.Subject, t.Body, t.WhatsAppTemplateName)));
        db.NotificationSettings.AddRange(DefaultNotificationTemplates.Settings.Select(s =>
            NotificationSetting.Create(s.EventKey, s.Channel, s.IsEnabled, s.OffsetMinutes)));
        await db.SaveChangesAsync(ct);

        // 4. The starter services, offered at the location, priced in the tenant's currency.
        var serviceRows = kit.Services.Select((s, i) =>
        {
            var service = Service.Create(
                categories.Single(c => c.Name == s.Category).Id,
                s.Name, s.Description, s.DurationMinutes, s.BufferBeforeMinutes, s.BufferAfterMinutes,
                StarterPricing.Convert(s.PriceUsd, tenant.CurrencyCode), s.ColorHex, s.DeliveryMode, i, now);
            service.OfferAt(location.Id);
            return service;
        }).ToList();
        db.Services.AddRange(serviceRows);
        await db.SaveChangesAsync(ct);

        // 5. The standard roles and the owner's account (same path as every other tenant user).
        var identity = services.GetRequiredService<TenantIdentityProvisioner>();
        var (firstName, lastName) = OwnerName(request, businessName);
        var owner = await identity.ProvisionOwnerAsync(email, request.Password!, firstName, lastName, phone, ct);

        // 6. "It's just me": the owner is the first bookable staff member, doing every starter service
        //    whenever the business is open, effective from today in the location's zone.
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, TimeZoneInfo.FindSystemTimeZoneById(timeZoneId)).DateTime);
        var displayName = string.IsNullOrWhiteSpace(request.OwnerFirstName)
            ? businessName[..Math.Min(businessName.Length, StaffMember.MaxDisplayNameLength)]
            : firstName;
        var staff = StaffMember.Create(firstName, lastName, displayName, email, phone, location.Id, now);
        foreach (var service in serviceRows)
        {
            staff.AssignService(service.Id);
        }

        foreach (var day in hours)
        {
            staff.AddWeeklySchedule(location.Id, day.Day, day.Open, day.Close, today);
        }

        db.StaffMembers.Add(staff);
        await db.SaveChangesAsync(ct);

        owner.LinkStaffMember(staff.Id);
        await db.SaveChangesAsync(ct);

        await transaction.CommitAsync(ct);

        return new ProvisionedTenant(tenant.Id, tenant.PublicId, tenant.Slug, owner.PublicId, owner.Email, tenant.TrialEndsAtUtc!.Value, serviceRows.Count);
    }

    private static (string First, string Last) OwnerName(SignupRequest request, string businessName)
    {
        var first = string.IsNullOrWhiteSpace(request.OwnerFirstName) ? "Owner" : request.OwnerFirstName.Trim();
        var last = string.IsNullOrWhiteSpace(request.OwnerLastName)
            ? (businessName.Length <= TenantUser.MaxNameLength ? businessName : businessName[..TenantUser.MaxNameLength])
            : request.OwnerLastName.Trim();
        return (first, last);
    }

    private static string RandomSuffix() =>
        string.Create(4, 0, static (span, _) =>
        {
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = SuffixAlphabet[RandomNumberGenerator.GetInt32(SuffixAlphabet.Length)];
            }
        });

    [LoggerMessage(EventId = 3100, Level = LogLevel.Information, Message = "Provisioned tenant {TenantPublicId} ({Slug}, {BusinessType}) with {ServiceCount} starter services.")]
    private static partial void LogProvisioned(ILogger logger, string tenantPublicId, string slug, BusinessType businessType, int serviceCount);
}
