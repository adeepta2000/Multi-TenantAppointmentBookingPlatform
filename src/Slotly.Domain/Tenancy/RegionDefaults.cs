namespace Slotly.Domain.Tenancy;

/// <summary>The weekend of a region: the main rest day first, then the second weekend day.</summary>
public sealed record Weekend(DayOfWeek RestDay, DayOfWeek SecondDay)
{
    public bool Contains(DayOfWeek day) => day == RestDay || day == SecondDay;
}

/// <summary>Currency, locale, week start and weekend that signup assumes for a time zone, unless the request says otherwise.</summary>
public sealed record RegionDefaults(string CurrencyCode, string Locale, DayOfWeek WeekStartsOn, Weekend Weekend)
{
    private static readonly Weekend SaturdaySunday = new(DayOfWeek.Sunday, DayOfWeek.Saturday);

    public static RegionDefaults Fallback { get; } = new("USD", "en-US", DayOfWeek.Monday, SaturdaySunday);

    // A short, explicit list for the markets Slotly targets first. Anything else falls back, and the
    // signup form (and later the settings screen) lets the owner pick.
    private static readonly Dictionary<string, RegionDefaults> ByZone = new(StringComparer.Ordinal)
    {
        ["Asia/Dhaka"] = new("BDT", "bn-BD", DayOfWeek.Saturday, new Weekend(DayOfWeek.Friday, DayOfWeek.Saturday)),
        ["Asia/Kolkata"] = new("INR", "en-IN", DayOfWeek.Monday, SaturdaySunday),
        ["Asia/Dubai"] = new("AED", "en-AE", DayOfWeek.Monday, SaturdaySunday),
        ["Asia/Singapore"] = new("SGD", "en-SG", DayOfWeek.Monday, SaturdaySunday),
        ["Europe/London"] = new("GBP", "en-GB", DayOfWeek.Monday, SaturdaySunday),
        ["Europe/Dublin"] = new("EUR", "en-IE", DayOfWeek.Monday, SaturdaySunday),
        ["Europe/Paris"] = new("EUR", "fr-FR", DayOfWeek.Monday, SaturdaySunday),
        ["Europe/Berlin"] = new("EUR", "de-DE", DayOfWeek.Monday, SaturdaySunday),
        ["Europe/Madrid"] = new("EUR", "es-ES", DayOfWeek.Monday, SaturdaySunday),
        ["Europe/Amsterdam"] = new("EUR", "nl-NL", DayOfWeek.Monday, SaturdaySunday),
        ["America/New_York"] = new("USD", "en-US", DayOfWeek.Sunday, SaturdaySunday),
        ["America/Chicago"] = new("USD", "en-US", DayOfWeek.Sunday, SaturdaySunday),
        ["America/Denver"] = new("USD", "en-US", DayOfWeek.Sunday, SaturdaySunday),
        ["America/Los_Angeles"] = new("USD", "en-US", DayOfWeek.Sunday, SaturdaySunday),
        ["America/Toronto"] = new("CAD", "en-CA", DayOfWeek.Sunday, SaturdaySunday),
        ["America/Vancouver"] = new("CAD", "en-CA", DayOfWeek.Sunday, SaturdaySunday),
        ["Australia/Sydney"] = new("AUD", "en-AU", DayOfWeek.Monday, SaturdaySunday),
        ["Australia/Melbourne"] = new("AUD", "en-AU", DayOfWeek.Monday, SaturdaySunday),
    };

    public static IReadOnlyCollection<string> KnownZones => ByZone.Keys;

    public static RegionDefaults ForTimeZone(string timeZoneId) =>
        ByZone.TryGetValue(timeZoneId, out var defaults) ? defaults : Fallback;
}
