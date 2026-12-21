using Slotly.Domain.Scheduling;

namespace Slotly.Domain.Tenancy;

/// <summary>A service signup creates. Prices are in US dollars and converted with <see cref="StarterPricing"/>.</summary>
public sealed record StarterService(
    string Category,
    string Name,
    string Description,
    int DurationMinutes,
    int BufferBeforeMinutes,
    int BufferAfterMinutes,
    decimal PriceUsd,
    string ColorHex,
    DeliveryMode DeliveryMode = DeliveryMode.InPerson);

/// <summary>The tenant-default booking policy signup creates.</summary>
public sealed record StarterPolicy(int MinLeadTimeMinutes, int MaxHorizonDays, int SlotGranularityMinutes, int FreeCancellationHours);

/// <summary>One day's opening hours, in local wall-clock time.</summary>
public sealed record StarterHours(DayOfWeek Day, TimeOnly Open, TimeOnly Close);

/// <summary>
/// What a new tenant of each business type starts with (FR-1.1): services with realistic durations and
/// buffers, opening hours that fit the trade, a booking policy and a booking-page style preset (§4.3).
/// <para>
/// This is what makes "signup to a live, bookable page in under five minutes" true (§1.8): a salon owner
/// lands on a booking page that already offers a haircut at sensible times, instead of an empty dashboard.
/// Everything is an ordinary row the owner edits afterwards.
/// </para>
/// </summary>
public sealed record StarterKit(
    BusinessType BusinessType,
    BookingPageStyle Style,
    IReadOnlyList<StarterService> Services,
    StarterPolicy Policy,
    Func<Weekend, IReadOnlyList<StarterHours>> HoursFor)
{
    private static readonly TimeOnly T0900 = new(9, 0);
    private static readonly TimeOnly T1000 = new(10, 0);
    private static readonly TimeOnly T1500 = new(15, 0);
    private static readonly TimeOnly T1600 = new(16, 0);
    private static readonly TimeOnly T1700 = new(17, 0);
    private static readonly TimeOnly T2000 = new(20, 0);

    public static StarterKit For(BusinessType type) => type switch
    {
        // Salons and spas: six days a week into the evening, closed on the main rest day; the second
        // weekend day is the busiest, so it stays open. Warm preset (§4.3: salons, spas).
        BusinessType.Salon => new(
            type,
            BookingPageStyle.Warm,
            [
                new("Hair", "Haircut", "Consultation, wash, cut and finish.", 45, 0, 10, 35m, "#8B5CF6"),
                new("Hair", "Blow-dry", "Wash and blow-dry styling.", 30, 0, 10, 25m, "#A78BFA"),
                new("Hair", "Hair colour", "Full colour, including processing time.", 120, 0, 15, 90m, "#EC4899"),
                new("Treatments", "Facial treatment", "Cleanse, exfoliation, mask and massage.", 60, 0, 10, 55m, "#14B8A6"),
                new("Treatments", "Manicure", "Shape, cuticle care and polish.", 45, 0, 10, 25m, "#F59E0B"),
            ],
            new StarterPolicy(MinLeadTimeMinutes: 60, MaxHorizonDays: 60, SlotGranularityMinutes: 15, FreeCancellationHours: 24),
            weekend => AllDaysExcept([weekend.RestDay], T1000, T2000)),

        // Dental (and other) clinics: office hours on working days. Clinical preset (§4.3: dental, physio).
        BusinessType.Clinic => new(
            type,
            BookingPageStyle.Clinical,
            [
                new("General", "Check-up", "Examination and oral health advice.", 30, 0, 10, 60m, "#0EA5E9"),
                new("General", "Scale and polish", "Professional cleaning by the hygienist.", 45, 0, 15, 90m, "#22C55E"),
                new("Treatment", "Filling", "A tooth-coloured filling, including numbing.", 60, 0, 15, 150m, "#6366F1"),
            ],
            new StarterPolicy(MinLeadTimeMinutes: 120, MaxHorizonDays: 90, SlotGranularityMinutes: 15, FreeCancellationHours: 24),
            weekend => AllDaysExcept([weekend.RestDay, weekend.SecondDay], T0900, T1700)),

        // Tutors: one 60-minute session; after-school hours on weekdays plus a weekend morning.
        BusinessType.Tutor => new(
            type,
            BookingPageStyle.Clean,
            [
                new("Tutoring", "Tutoring session", "A one-to-one 60-minute lesson.", 60, 0, 0, 40m, "#6D28D9", DeliveryMode.Either),
            ],
            new StarterPolicy(MinLeadTimeMinutes: 720, MaxHorizonDays: 60, SlotGranularityMinutes: 30, FreeCancellationHours: 12),
            weekend => [
                .. AllDaysExcept([weekend.RestDay, weekend.SecondDay], T1500, T2000),
                new StarterHours(weekend.SecondDay, T1000, T1600),
            ]),

        BusinessType.Consultant => new(
            type,
            BookingPageStyle.Clean,
            [
                new("Consulting", "Discovery call", "A free 30-minute introductory call.", 30, 0, 0, 0m, "#6D28D9", DeliveryMode.Online),
                new("Consulting", "Consultation", "A 60-minute working session.", 60, 0, 15, 120m, "#4C1D95", DeliveryMode.Either),
            ],
            new StarterPolicy(MinLeadTimeMinutes: 1440, MaxHorizonDays: 90, SlotGranularityMinutes: 30, FreeCancellationHours: 24),
            weekend => AllDaysExcept([weekend.RestDay, weekend.SecondDay], T0900, T1700)),

        BusinessType.Other => new(
            type,
            BookingPageStyle.Clean,
            [
                new("Appointments", "Appointment", "A standard 30-minute appointment.", 30, 0, 10, 30m, "#6D28D9"),
                new("Appointments", "Extended appointment", "A 60-minute appointment.", 60, 0, 10, 55m, "#4C1D95"),
            ],
            new StarterPolicy(MinLeadTimeMinutes: 120, MaxHorizonDays: 60, SlotGranularityMinutes: 15, FreeCancellationHours: 24),
            weekend => AllDaysExcept([weekend.RestDay, weekend.SecondDay], T0900, T1700)),

        _ => throw new Common.DomainException("tenant.business_type", "Unknown business type."),
    };

    private static List<StarterHours> AllDaysExcept(DayOfWeek[] closed, TimeOnly open, TimeOnly close) =>
        Enum.GetValues<DayOfWeek>().Where(d => !closed.Contains(d)).Select(d => new StarterHours(d, open, close)).ToList();
}

/// <summary>
/// Converts starter prices into the tenant's currency and rounds them to a price a business would charge
/// (৳4,200, not ৳4,187.32). Rates are deliberately approximate: these are placeholders the owner edits.
/// For a currency not listed, starter prices are 0 ("set your price"), never US dollar amounts shown in
/// the wrong currency.
/// </summary>
public static class StarterPricing
{
    private static readonly Dictionary<string, (decimal PerUsd, decimal Step)> Rates = new(StringComparer.Ordinal)
    {
        ["USD"] = (1m, 5m),
        ["BDT"] = (120m, 50m),
        ["INR"] = (85m, 50m),
        ["GBP"] = (0.8m, 5m),
        ["EUR"] = (0.92m, 5m),
        ["CAD"] = (1.4m, 5m),
        ["AUD"] = (1.5m, 5m),
        ["AED"] = (3.67m, 5m),
        ["SGD"] = (1.35m, 5m),
    };

    public static bool IsKnown(string currencyCode) => Rates.ContainsKey(currencyCode);

    public static decimal Convert(decimal priceUsd, string currencyCode)
    {
        if (priceUsd == 0m || !Rates.TryGetValue(currencyCode, out var rate))
        {
            return 0m;
        }

        var rounded = Math.Round(priceUsd * rate.PerUsd / rate.Step, MidpointRounding.AwayFromZero) * rate.Step;
        return Math.Max(rate.Step, rounded);
    }
}
