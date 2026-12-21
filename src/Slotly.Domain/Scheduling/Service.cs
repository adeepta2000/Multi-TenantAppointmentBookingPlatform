using System.Text.RegularExpressions;
using Slotly.Domain.Common;
using Slotly.Shared.Ids;

namespace Slotly.Domain.Scheduling;

// Enums are stored as TINYINT. Values are explicit and never renumbered.

public enum DepositType : byte
{
    None = 1,
    Fixed = 2,
    Percentage = 3,
}

public enum DeliveryMode : byte
{
    InPerson = 1,
    Online = 2,
    Either = 3,
}

/// <summary>A grouping of services on the booking page ("Hair", "Treatments").</summary>
public sealed class ServiceCategory : AuditableEntity, ITenantEntity
{
    public const int MaxNameLength = 100;

    private ServiceCategory()
    {
    }

    public long TenantId { get; set; }
    public string Name { get; private set; } = null!;
    public int DisplayOrder { get; private set; }
    public bool IsActive { get; private set; }

    public static ServiceCategory Create(string name, int displayOrder) => new()
    {
        Name = Text.Required(name, MaxNameLength, "category.name", "Category name"),
        DisplayOrder = displayOrder,
        IsActive = true,
    };
}

/// <summary>
/// Something a customer can book (FR-3.2). Duration and buffers are what the availability engine
/// reserves: a booking occupies <c>[start − BufferBefore, end + BufferAfter]</c> (BR-02). Bookings
/// snapshot these values, so editing a service affects future bookings only (BR-15).
/// </summary>
public sealed partial class Service : AuditableEntity, ITenantEntity
{
    public const int MaxNameLength = 150;
    public const int MaxDescriptionLength = 1000;
    public const int MinDurationMinutes = 5;
    public const int MaxDurationMinutes = 720;
    public const int MaxBufferMinutes = 240;
    public const int MaxCapacity = 500;

    private readonly List<ServiceLocation> _locations = [];

    private Service()
    {
    }

    public long TenantId { get; set; }
    public string PublicId { get; private set; } = null!;
    public long? CategoryId { get; private set; }
    public string Name { get; private set; } = null!;
    public string? Description { get; private set; }
    public int DurationMinutes { get; private set; }
    public int BufferBeforeMinutes { get; private set; }
    public int BufferAfterMinutes { get; private set; }
    public decimal Price { get; private set; }
    public DepositType DepositType { get; private set; }
    public decimal DepositValue { get; private set; }

    /// <summary>1 = individual appointment, more than 1 = group class (BR-11).</summary>
    public int Capacity { get; private set; }

    /// <summary>Calendar block colour.</summary>
    public string ColorHex { get; private set; } = null!;

    public DeliveryMode DeliveryMode { get; private set; }

    /// <summary>Some services are phone-only.</summary>
    public bool IsBookableOnline { get; private set; }

    public int DisplayOrder { get; private set; }
    public bool IsActive { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    public IReadOnlyCollection<ServiceLocation> Locations => _locations;

    public static Service Create(
        long? categoryId,
        string name,
        string? description,
        int durationMinutes,
        int bufferBeforeMinutes,
        int bufferAfterMinutes,
        decimal price,
        string colorHex,
        DeliveryMode deliveryMode,
        int displayOrder,
        DateTimeOffset nowUtc)
    {
        if (durationMinutes is < MinDurationMinutes or > MaxDurationMinutes || durationMinutes % 5 != 0)
        {
            throw new DomainException("service.duration", $"Duration is {MinDurationMinutes}-{MaxDurationMinutes} minutes, in steps of 5.");
        }

        if (bufferBeforeMinutes is < 0 or > MaxBufferMinutes || bufferAfterMinutes is < 0 or > MaxBufferMinutes)
        {
            throw new DomainException("service.buffer", $"Buffers are 0-{MaxBufferMinutes} minutes.");
        }

        if (price < 0)
        {
            throw new DomainException("service.price", "Price cannot be negative.");
        }

        if (!Enum.IsDefined(deliveryMode))
        {
            throw new DomainException("service.delivery_mode", "Unknown delivery mode.");
        }

        var color = colorHex?.Trim().ToUpperInvariant() ?? string.Empty;
        if (!HexColor().IsMatch(color))
        {
            throw new DomainException("service.color", "Colour must be a #RRGGBB hex value.");
        }

        return new Service
        {
            PublicId = PublicIds.NewUlid(nowUtc),
            CategoryId = categoryId,
            Name = Text.Required(name, MaxNameLength, "service.name", "Service name"),
            Description = Text.Optional(description, MaxDescriptionLength, "service.description", "Description"),
            DurationMinutes = durationMinutes,
            BufferBeforeMinutes = bufferBeforeMinutes,
            BufferAfterMinutes = bufferAfterMinutes,
            Price = price,
            DepositType = DepositType.None,
            DepositValue = 0m,
            Capacity = 1,
            ColorHex = color,
            DeliveryMode = deliveryMode,
            IsBookableOnline = true,
            DisplayOrder = displayOrder,
            IsActive = true,
        };
    }

    /// <summary>Offers this service at a location. Idempotent.</summary>
    public void OfferAt(long locationId)
    {
        if (locationId <= 0)
        {
            throw new DomainException("service.location", "A location id is a positive key.");
        }

        if (_locations.All(l => l.LocationId != locationId))
        {
            _locations.Add(new ServiceLocation(locationId));
        }
    }

    [GeneratedRegex("^#[0-9A-F]{6}$", RegexOptions.CultureInvariant)]
    private static partial Regex HexColor();
}

/// <summary>Which locations offer a service.</summary>
public sealed class ServiceLocation : AuditableEntity, ITenantEntity
{
    private ServiceLocation()
    {
    }

    internal ServiceLocation(long locationId) => LocationId = locationId;

    public long TenantId { get; set; }
    public long ServiceId { get; private set; }
    public long LocationId { get; private set; }
}
