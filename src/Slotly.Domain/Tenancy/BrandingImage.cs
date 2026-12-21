using Slotly.Domain.Common;

namespace Slotly.Domain.Tenancy;

/// <summary>
/// Validates an uploaded logo or favicon by its BYTES, never by the client's file name or content type.
/// PNG, JPEG and WebP for both; ICO for favicons. SVG is refused: it can carry script, and the booking page
/// is served to the tenant's customers.
/// </summary>
public static class BrandingImage
{
    public const int MaxLogoBytes = 2 * 1024 * 1024;
    public const int MaxFaviconBytes = 256 * 1024;

    public static (string ContentType, string Extension) Validate(ReadOnlySpan<byte> bytes, bool isFavicon)
    {
        var max = isFavicon ? MaxFaviconBytes : MaxLogoBytes;
        if (bytes.Length == 0)
        {
            throw new DomainException("branding.image_empty", "The uploaded file is empty.");
        }

        if (bytes.Length > max)
        {
            throw new DomainException("branding.image_too_large", $"The image must be at most {max / 1024} KB.");
        }

        if (bytes.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
        {
            return ("image/png", "png");
        }

        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]))
        {
            return ("image/jpeg", "jpg");
        }

        if (bytes.Length >= 12 && bytes[..4].SequenceEqual("RIFF"u8) && bytes.Slice(8, 4).SequenceEqual("WEBP"u8))
        {
            return ("image/webp", "webp");
        }

        if (isFavicon && bytes.StartsWith((ReadOnlySpan<byte>)[0x00, 0x00, 0x01, 0x00]))
        {
            return ("image/x-icon", "ico");
        }

        throw new DomainException(
            "branding.image_type",
            isFavicon ? "A favicon must be a PNG, JPEG, WebP or ICO image." : "A logo must be a PNG, JPEG or WebP image.");
    }
}
