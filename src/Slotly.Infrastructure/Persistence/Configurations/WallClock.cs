using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Slotly.Infrastructure.Persistence.Configurations;

/// <summary>
/// For the DATETIME2 columns whose names end in Local: they hold wall-clock date-times, not instants (BR-05), so they
/// opt out of the UTC converter every other DateTime gets. Read back as UTC they would be converted a second time.
/// </summary>
internal static class WallClock
{
    public static readonly ValueConverter<DateTime, DateTime> Converter = new(
        v => DateTime.SpecifyKind(v, DateTimeKind.Unspecified),
        v => DateTime.SpecifyKind(v, DateTimeKind.Unspecified));
}
