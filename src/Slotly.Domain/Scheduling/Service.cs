using System.Text.RegularExpressions;
using Slotly.Domain.Common;
using Slotly.Domain.Scheduling.Availability;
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
    public string PublicId { get; private set; } = null!;
    public string Name { get; private set; } = null!;
    public int DisplayOrder { get; private set; }
    public bool IsActive { get; private set; }

    public static ServiceCategory Create(string? name, int displayOrder, DateTimeOffset nowUtc)
    {
        var category = new ServiceCategory { PublicId = PublicIds.NewUlid(nowUtc) };
        category.Update(name, displayOrder, isActive: true);
        return category;
    }

    public void Update(string? name, int displayOrder, bool isActive)
    {
        Name = Text.Required(name, MaxNameLength, "category.name", "Category name");
        DisplayOrder = displayOrder;
        IsActive = isActive;
    }
}

/// <summary>The editable facts of a service. Use <c>service.Details with { ... }</c> to change some of them.</summary>
public sealed record ServiceDetails
{
    public const string DefaultColorHex = "#6D28D9";

    public long? CategoryId { get; init; }
    public string? Name { get; init; }
    public string? Description { get; init; }
    public int DurationMinutes { get; init; }
    public int BufferBeforeMinutes { get; init; }
    public int BufferAfterMinutes { get; init; }
    public decimal Price { get; init; }
    public DepositType DepositType { get; init; } = DepositType.None;

    /// <summary>An amount for <see cref="Scheduling.DepositType.Fixed"/>, a percentage of the price for <see cref="Scheduling.DepositType.Percentage"/>.</summary>
    public decimal DepositValue { get; init; }

    public int Capacity { get; init; } = 1;
    public string? ColorHex { get; init; } = DefaultColorHex;
    public DeliveryMode DeliveryMode { get; init; } = DeliveryMode.InPerson;
    public bool IsBookableOnline { get; init; } = true;
    public int DisplayOrder { get; init; }
}

/// <summary>
/// Something a customer can book (FR-3.2). Duration and buffers are what the availability engine
/// reserves: a booking occupies <c>[start − BufferBefore, end + BufferAfter]</c> (BR-02). Bookings
/// snapshot these values, so editing a service affects future bookings only (BR-15).
/// </summary>
public sealed partial class Service : AuditableEntity, IAffectsAvailability
{
    public const int MaxNameLength = 150;
    public const int MaxDescriptionLength = 1000;
    public const int MinDurationMinutes = 5;
    public const int MaxDurationMinutes = 720;
    public const int MaxBufferMinutes = 240;
    public const int MaxCapacity = 500;
    public const decimal MaxPrice = 1_000_000_000m;

    private readonly List<ServiceLocation> _locations = [];
    private readonly List<ServiceVariant> _variants = [];
    private readonly List<ServiceResourceType> _resourceTypes = [];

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

    /// <summary>FR-3.3. When any is active, the customer picks one; its duration and price replace the service's own.</summary>
    public IReadOnlyCollection<ServiceVariant> Variants => _variants;

    /// <summary>FR-3.9. A booking takes the stated quantity of EVERY one of these for its whole occupied interval.</summary>
    public IReadOnlyCollection<ServiceResourceType> ResourceTypes => _resourceTypes;

    public ServiceDetails Details => new()
    {
        CategoryId = CategoryId,
        Name = Name,
        Description = Description,
        DurationMinutes = DurationMinutes,
        BufferBeforeMinutes = BufferBeforeMinutes,
        BufferAfterMinutes = BufferAfterMinutes,
        Price = Price,
        DepositType = DepositType,
        DepositValue = DepositValue,
        Capacity = Capacity,
        ColorHex = ColorHex,
        DeliveryMode = DeliveryMode,
        IsBookableOnline = IsBookableOnline,
        DisplayOrder = DisplayOrder,
    };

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
        DateTimeOffset nowUtc) =>
        Create(
            new ServiceDetails
            {
                CategoryId = categoryId,
                Name = name,
                Description = description,
                DurationMinutes = durationMinutes,
                BufferBeforeMinutes = bufferBeforeMinutes,
                BufferAfterMinutes = bufferAfterMinutes,
                Price = price,
                ColorHex = colorHex,
                DeliveryMode = deliveryMode,
                DisplayOrder = displayOrder,
            },
            nowUtc);

    public static Service Create(ServiceDetails details, DateTimeOffset nowUtc)
    {
        var service = new Service { PublicId = PublicIds.NewUlid(nowUtc), IsActive = true };
        service.Update(details);
        return service;
    }

    /// <summary>Affects future bookings only: existing bookings keep the values they snapshotted (BR-15).</summary>
    public void Update(ServiceDetails details)
    {
        ArgumentNullException.ThrowIfNull(details);
        ValidateDuration(details.DurationMinutes, "service.duration");
        ValidatePrice(details.Price, "service.price");

        if (details.BufferBeforeMinutes is < 0 or > MaxBufferMinutes || details.BufferAfterMinutes is < 0 or > MaxBufferMinutes)
        {
            throw new DomainException("service.buffer", $"Buffers are 0-{MaxBufferMinutes} minutes.");
        }

        if (details.Capacity is < 1 or > MaxCapacity)
        {
            throw new DomainException("service.capacity", $"Capacity is 1 (individual) to {MaxCapacity} (group class).");
        }

        if (!Enum.IsDefined(details.DeliveryMode))
        {
            throw new DomainException("service.delivery_mode", "Unknown delivery mode.");
        }

        ValidateDeposit(details);

        var color = details.ColorHex?.Trim().ToUpperInvariant() ?? string.Empty;
        if (!HexColor().IsMatch(color))
        {
            throw new DomainException("service.color", "Colour must be a #RRGGBB hex value.");
        }

        CategoryId = details.CategoryId;
        Name = Text.Required(details.Name, MaxNameLength, "service.name", "Service name");
        Description = Text.Optional(details.Description, MaxDescriptionLength, "service.description", "Description");
        DurationMinutes = details.DurationMinutes;
        BufferBeforeMinutes = details.BufferBeforeMinutes;
        BufferAfterMinutes = details.BufferAfterMinutes;
        Price = details.Price;
        DepositType = details.DepositType;
        DepositValue = details.DepositValue;
        Capacity = details.Capacity;
        ColorHex = color;
        DeliveryMode = details.DeliveryMode;
        IsBookableOnline = details.IsBookableOnline;
        DisplayOrder = details.DisplayOrder;
    }

    public void Activate() => IsActive = true;

    public void Deactivate() => IsActive = false;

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

    /// <summary>Offers this service at exactly these locations.</summary>
    public void OfferOnlyAt(IReadOnlyCollection<long> locationIds)
    {
        _locations.RemoveAll(l => !locationIds.Contains(l.LocationId));
        foreach (var id in locationIds)
        {
            OfferAt(id);
        }
    }

    public ServiceVariant AddVariant(string? name, int durationMinutes, decimal price, int displayOrder, DateTimeOffset nowUtc)
    {
        var variant = new ServiceVariant(PublicIds.NewUlid(nowUtc));
        ChangeVariant(variant, name, durationMinutes, price, displayOrder, isActive: true);
        _variants.Add(variant);
        return variant;
    }

    /// <summary>Variants are switched off, never removed: bookings will refer to them.</summary>
    public void ChangeVariant(ServiceVariant variant, string? name, int durationMinutes, decimal price, int displayOrder, bool isActive)
    {
        ArgumentNullException.ThrowIfNull(variant);
        var trimmed = Text.Required(name, ServiceVariant.MaxNameLength, "variant.name", "Variant name");
        if (_variants.Any(v => v != variant && string.Equals(v.Name, trimmed, StringComparison.OrdinalIgnoreCase)))
        {
            throw new DomainException("variant.name_taken", $"'{Name}' already has a variant called '{trimmed}'.");
        }

        ValidateDuration(durationMinutes, "variant.duration");
        ValidatePrice(price, "variant.price");
        variant.Set(trimmed, durationMinutes, price, displayOrder, isActive);
    }

    /// <summary>Requires exactly these resource types (FR-3.9): one row per type, with how many of it a booking takes.</summary>
    public void RequireResources(IReadOnlyCollection<(long ResourceTypeId, int Quantity)> required)
    {
        if (required.Select(r => r.ResourceTypeId).Distinct().Count() != required.Count)
        {
            throw new DomainException("service.resource_duplicate", "Each resource type may be listed once. Use the quantity to need more than one.");
        }

        if (required.Any(r => r.Quantity is < 1 or > ServiceResourceType.MaxQuantity))
        {
            throw new DomainException("service.resource_quantity", $"A service needs 1-{ServiceResourceType.MaxQuantity} of a resource type.");
        }

        _resourceTypes.RemoveAll(r => required.All(q => q.ResourceTypeId != r.ResourceTypeId));
        foreach (var (typeId, quantity) in required)
        {
            var row = _resourceTypes.SingleOrDefault(r => r.ResourceTypeId == typeId);
            if (row is null)
            {
                _resourceTypes.Add(new ServiceResourceType(typeId, quantity));
            }
            else
            {
                row.SetQuantity(quantity);
            }
        }
    }

    internal static void ValidateDuration(int minutes, string code)
    {
        if (minutes is < MinDurationMinutes or > MaxDurationMinutes || minutes % 5 != 0)
        {
            throw new DomainException(code, $"Duration is {MinDurationMinutes}-{MaxDurationMinutes} minutes, in steps of 5.");
        }
    }

    internal static void ValidatePrice(decimal price, string code)
    {
        if (price is < 0 or > MaxPrice || decimal.Round(price, 2) != price)
        {
            throw new DomainException(code, $"A price is 0 to {MaxPrice:N0}, with at most two decimal places.");
        }
    }

    private static void ValidateDeposit(ServiceDetails details)
    {
        var valid = details.DepositType switch
        {
            DepositType.None => details.DepositValue == 0,
            DepositType.Fixed => details.DepositValue > 0 && details.DepositValue <= details.Price,
            DepositType.Percentage => details.DepositValue is > 0 and <= 100,
            _ => false,
        };

        if (!valid)
        {
            throw new DomainException(
                "service.deposit",
                "A deposit is None (value 0), Fixed (an amount above 0 and at most the price) or Percentage (above 0, at most 100).");
        }
    }

    [GeneratedRegex("^#[0-9A-F]{6}$", RegexOptions.CultureInvariant)]
    private static partial Regex HexColor();
}

/// <summary>Which locations offer a service.</summary>
public sealed class ServiceLocation : AuditableEntity, IAffectsAvailability
{
    private ServiceLocation()
    {
    }

    internal ServiceLocation(long locationId) => LocationId = locationId;

    public long TenantId { get; set; }
    public long ServiceId { get; private set; }
    public long LocationId { get; private set; }
}

/// <summary>
/// A named length of one service with its own price (FR-3.3): "Haircut: short 30 min ৳600, long 45 min
/// ৳900". Buffers, deposit, capacity, locations and resources come from the service.
/// </summary>
public sealed class ServiceVariant : AuditableEntity, IAffectsAvailability
{
    public const int MaxNameLength = 100;

    private ServiceVariant()
    {
    }

    internal ServiceVariant(string publicId) => PublicId = publicId;

    public long TenantId { get; set; }
    public string PublicId { get; private set; } = null!;
    public long ServiceId { get; private set; }
    public string Name { get; private set; } = null!;
    public int DurationMinutes { get; private set; }
    public decimal Price { get; private set; }
    public int DisplayOrder { get; private set; }
    public bool IsActive { get; private set; }

    internal void Set(string name, int durationMinutes, decimal price, int displayOrder, bool isActive)
    {
        Name = name;
        DurationMinutes = durationMinutes;
        Price = price;
        DisplayOrder = displayOrder;
        IsActive = isActive;
    }
}

/// <summary>A resource type a service needs, and how many of it one booking takes (FR-3.9).</summary>
public sealed class ServiceResourceType : AuditableEntity, IAffectsAvailability
{
    public const int MaxQuantity = 20;

    private ServiceResourceType()
    {
    }

    internal ServiceResourceType(long resourceTypeId, int quantity)
    {
        ResourceTypeId = resourceTypeId;
        QuantityRequired = quantity;
    }

    public long TenantId { get; set; }
    public long ServiceId { get; private set; }
    public long ResourceTypeId { get; private set; }
    public int QuantityRequired { get; private set; }

    internal void SetQuantity(int quantity) => QuantityRequired = quantity;
}

/// <summary>
/// What one staff member's appointment for a service actually takes and costs: the values a booking
/// snapshots (BR-15). The single place where a variant (FR-3.3) and a per-staff override (FR-3.5) are combined.
/// </summary>
public sealed record ServiceTerms(int DurationMinutes, int BufferBeforeMinutes, int BufferAfterMinutes, decimal Price)
{
    /// <summary>
    /// The base is the chosen variant's duration and price, or the service's own when it has no variants.
    /// The staff member's override for that same choice, where set, wins over it.
    /// </summary>
    public static ServiceTerms For(Service service, long? variantId, StaffService? assignment)
    {
        ArgumentNullException.ThrowIfNull(service);

        var own = assignment?.VariantOverrides.SingleOrDefault(o => o.ServiceVariantId == variantId);
        var duration = DurationFor(
            service.Name,
            service.DurationMinutes,
            service.Variants.Where(v => v.IsActive).ToDictionary(v => v.Id, v => v.DurationMinutes),
            variantId,
            variantId is null ? assignment?.DurationOverrideMinutes : own?.DurationOverrideMinutes);
        var price = variantId is null
            ? assignment?.PriceOverride ?? service.Price
            : own?.PriceOverride ?? service.Variants.Single(v => v.Id == variantId).Price;

        return new ServiceTerms(duration, service.BufferBeforeMinutes, service.BufferAfterMinutes, price);
    }

    /// <summary>The duration part of <see cref="For"/>, for a caller that holds rows rather than loaded entities.</summary>
    /// <param name="activeVariants">Duration by variant key.</param>
    /// <param name="ownMinutes">The staff member's override for this very choice, if any.</param>
    public static int DurationFor(string serviceName, int serviceMinutes, IReadOnlyDictionary<long, int> activeVariants, long? variantId, int? ownMinutes)
    {
        ArgumentNullException.ThrowIfNull(activeVariants);
        if (variantId is not { } id)
        {
            return activeVariants.Count == 0
                ? ownMinutes ?? serviceMinutes
                : throw new DomainException("service.variant_required", $"Choose one of the options for '{serviceName}'.");
        }

        return activeVariants.TryGetValue(id, out var variantMinutes)
            ? ownMinutes ?? variantMinutes
            : throw new DomainException("service.variant_unknown", $"That option is not available for '{serviceName}'.");
    }
}
