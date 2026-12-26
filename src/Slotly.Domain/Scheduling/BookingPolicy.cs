using Slotly.Domain.Common;
using Slotly.Domain.Scheduling.Availability;

namespace Slotly.Domain.Scheduling;

public enum SlotMode : byte
{
    /// <summary>Slots on a fixed grid (every 15/30/60 minutes).</summary>
    Grid = 1,

    /// <summary>Slots start where the previous booking ends.</summary>
    BackToBack = 2,
}

public enum FeeType : byte
{
    None = 1,
    Fixed = 2,
    Percentage = 3,
}

public enum AnyStaffStrategy : byte
{
    LeastBusy = 1,
    RoundRobin = 2,
    Preferred = 3,
}

/// <summary>The booking rules themselves. Use <c>policy.Rules with { ... }</c> to change some of them.</summary>
public sealed record BookingRules
{
    public int MinLeadTimeMinutes { get; init; }
    public int MaxHorizonDays { get; init; }
    public TimeOnly? SameDayCutoffTime { get; init; }
    public int SlotGranularityMinutes { get; init; }
    public SlotMode SlotMode { get; init; } = SlotMode.Grid;
    public int FreeCancellationHours { get; init; }
    public FeeType LateCancellationFeeType { get; init; } = FeeType.None;

    /// <summary>An amount for <see cref="FeeType.Fixed"/>, a percentage of the price for <see cref="FeeType.Percentage"/>.</summary>
    public decimal LateCancellationFeeValue { get; init; }

    public decimal NoShowFeeValue { get; init; }
    public bool AllowOnlineReschedule { get; init; } = true;
    public AnyStaffStrategy AnyStaffStrategy { get; init; } = AnyStaffStrategy.LeastBusy;
}

/// <summary>
/// Booking rules (FR-4.3, FR-4.4, FR-6.2): lead time, horizon, same-day cutoff, slot granularity and the
/// cancellation window. <see cref="LocationId"/> null is the tenant default; a location may override it.
/// Bookings snapshot the cancellation policy in force when they were made (BR-09).
/// </summary>
public sealed class BookingPolicy : AuditableEntity, IAffectsAvailability
{
    public static readonly int[] AllowedGranularities = [5, 10, 15, 20, 30, 60];

    private BookingPolicy()
    {
    }

    public long TenantId { get; set; }

    /// <summary>Null = the tenant-wide default.</summary>
    public long? LocationId { get; private set; }

    /// <summary>Nothing is offered publicly sooner than this (BR-08); staff may still book it.</summary>
    public int MinLeadTimeMinutes { get; private set; }

    /// <summary>Nothing is offered further ahead than this.</summary>
    public int MaxHorizonDays { get; private set; }

    /// <summary>LOCAL wall-clock time after which same-day bookings close (BR-05). Null = no cutoff.</summary>
    public TimeOnly? SameDayCutoffTime { get; private set; }

    public int SlotGranularityMinutes { get; private set; }
    public SlotMode SlotMode { get; private set; }

    /// <summary>Cancelling at least this many hours ahead is free (FR-6.2).</summary>
    public int FreeCancellationHours { get; private set; }

    public FeeType LateCancellationFeeType { get; private set; }
    public decimal LateCancellationFeeValue { get; private set; }
    public decimal NoShowFeeValue { get; private set; }
    public bool AllowOnlineReschedule { get; private set; }
    public AnyStaffStrategy AnyStaffStrategy { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    public BookingRules Rules => new()
    {
        MinLeadTimeMinutes = MinLeadTimeMinutes,
        MaxHorizonDays = MaxHorizonDays,
        SameDayCutoffTime = SameDayCutoffTime,
        SlotGranularityMinutes = SlotGranularityMinutes,
        SlotMode = SlotMode,
        FreeCancellationHours = FreeCancellationHours,
        LateCancellationFeeType = LateCancellationFeeType,
        LateCancellationFeeValue = LateCancellationFeeValue,
        NoShowFeeValue = NoShowFeeValue,
        AllowOnlineReschedule = AllowOnlineReschedule,
        AnyStaffStrategy = AnyStaffStrategy,
    };

    public static BookingPolicy CreateDefault(int minLeadTimeMinutes, int maxHorizonDays, int slotGranularityMinutes, int freeCancellationHours) =>
        Create(null, new BookingRules
        {
            MinLeadTimeMinutes = minLeadTimeMinutes,
            MaxHorizonDays = maxHorizonDays,
            SlotGranularityMinutes = slotGranularityMinutes,
            FreeCancellationHours = freeCancellationHours,
        });

    /// <param name="locationId">Null = the tenant default.</param>
    public static BookingPolicy Create(long? locationId, BookingRules rules)
    {
        var policy = new BookingPolicy { LocationId = locationId };
        policy.Update(rules);
        return policy;
    }

    /// <summary>
    /// The policy in force at a location: its own if it has one, else the tenant default. A location's
    /// policy replaces the default as a whole; it is not merged with it field by field.
    /// </summary>
    public static BookingPolicy? InForceAt(long locationId, IReadOnlyCollection<BookingPolicy> policies) =>
        policies.SingleOrDefault(p => p.LocationId == locationId) ?? policies.SingleOrDefault(p => p.LocationId is null);

    public void Update(BookingRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);

        if (rules.MinLeadTimeMinutes is < 0 or > 10_080)
        {
            throw new DomainException("policy.lead_time", "Minimum lead time is 0 minutes to 7 days.");
        }

        if (rules.MaxHorizonDays is < 1 or > 730)
        {
            throw new DomainException("policy.horizon", "The booking horizon is 1-730 days.");
        }

        if (!AllowedGranularities.Contains(rules.SlotGranularityMinutes))
        {
            throw new DomainException("policy.granularity", $"Slot granularity is one of {string.Join(", ", AllowedGranularities)} minutes.");
        }

        if (rules.FreeCancellationHours is < 0 or > 720)
        {
            throw new DomainException("policy.cancellation_window", "The free cancellation window is 0-720 hours.");
        }

        if (!Enum.IsDefined(rules.SlotMode) || !Enum.IsDefined(rules.AnyStaffStrategy))
        {
            throw new DomainException("policy.mode", "Unknown slot mode or staff assignment strategy.");
        }

        var feeIsValid = rules.LateCancellationFeeType switch
        {
            FeeType.None => rules.LateCancellationFeeValue == 0,
            FeeType.Fixed => rules.LateCancellationFeeValue is > 0 and <= Service.MaxPrice,
            FeeType.Percentage => rules.LateCancellationFeeValue is > 0 and <= 100,
            _ => false,
        };

        if (!feeIsValid || rules.NoShowFeeValue is < 0 or > Service.MaxPrice)
        {
            throw new DomainException(
                "policy.fee",
                "A late cancellation fee is None (value 0), Fixed (above 0) or Percentage (above 0, at most 100). A no-show fee cannot be negative.");
        }

        MinLeadTimeMinutes = rules.MinLeadTimeMinutes;
        MaxHorizonDays = rules.MaxHorizonDays;
        SameDayCutoffTime = rules.SameDayCutoffTime;
        SlotGranularityMinutes = rules.SlotGranularityMinutes;
        SlotMode = rules.SlotMode;
        FreeCancellationHours = rules.FreeCancellationHours;
        LateCancellationFeeType = rules.LateCancellationFeeType;
        LateCancellationFeeValue = rules.LateCancellationFeeValue;
        NoShowFeeValue = rules.NoShowFeeValue;
        AllowOnlineReschedule = rules.AllowOnlineReschedule;
        AnyStaffStrategy = rules.AnyStaffStrategy;
    }
}
