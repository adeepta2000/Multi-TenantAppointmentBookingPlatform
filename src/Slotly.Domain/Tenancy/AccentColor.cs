using System.Globalization;
using System.Text.RegularExpressions;
using Slotly.Domain.Common;

namespace Slotly.Domain.Tenancy;

/// <summary>
/// A tenant's one accent colour (FR-1.5, spec §2.8) and the contrast guarantee that comes with it.
/// <para>
/// The booking page puts text on the accent (the primary button). The foreground is white or near-black,
/// whichever measures higher contrast, and the pair must reach WCAG AA (4.5:1). For a narrow band of
/// mid-luminance colours NEITHER foreground reaches 4.5:1; those colours are refused here, with the
/// reason, so that no tenant can configure an inaccessible button (spec §2.8, per-tenant theming).
/// </para>
/// </summary>
public static partial class AccentColor
{
    public const string White = "#FFFFFF";

    /// <summary>The booking page's near-black foreground (spec §4.3, <c>--accent-fg</c>).</summary>
    public const string NearBlack = "#18181B";

    public const double MinimumContrast = 4.5;

    /// <summary>Normalises to <c>#RRGGBB</c> upper-case and enforces the contrast guarantee.</summary>
    public static string Normalize(string? hex)
    {
        var value = hex?.Trim().ToUpperInvariant() ?? string.Empty;
        if (!HexColor().IsMatch(value))
        {
            throw new DomainException("tenant.accent_color", "Accent colour must be a #RRGGBB hex value.");
        }

        var (_, contrast) = Foreground(value);
        if (contrast < MinimumContrast)
        {
            throw new DomainException(
                "tenant.accent_contrast",
                $"{value} cannot carry readable button text: the best foreground reaches {contrast:0.00}:1 and buttons need " +
                $"{MinimumContrast}:1. Pick a slightly darker or lighter shade.");
        }

        return value;
    }

    /// <summary>The foreground for text on <paramref name="accentHex"/>, and the contrast it reaches.</summary>
    public static (string Hex, double Contrast) Foreground(string accentHex)
    {
        var accent = RelativeLuminance(accentHex);
        var onWhite = Contrast(accent, RelativeLuminance(White));
        var onDark = Contrast(accent, RelativeLuminance(NearBlack));
        return onWhite >= onDark ? (White, onWhite) : (NearBlack, onDark);
    }

    /// <summary>WCAG 2.1 contrast ratio of two colours.</summary>
    public static double Contrast(string a, string b) => Contrast(RelativeLuminance(a), RelativeLuminance(b));

    private static double Contrast(double l1, double l2) => (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);

    /// <summary>WCAG 2.1 relative luminance of an sRGB <c>#RRGGBB</c> colour.</summary>
    public static double RelativeLuminance(string hex)
    {
        static double Channel(string hex, int offset)
        {
            var c = int.Parse(hex.AsSpan(offset, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
            return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Channel(hex, 1)) + (0.7152 * Channel(hex, 3)) + (0.0722 * Channel(hex, 5));
    }

    [GeneratedRegex("^#[0-9A-F]{6}$", RegexOptions.CultureInvariant)]
    private static partial Regex HexColor();
}
