using Slotly.Domain.Common;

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

/// <summary>
/// Booking rules (FR-4.3, FR-4.4, FR-6.2): lead time, horizon, same-day cutoff, slot granularity and the
/// cancellation window. <see cref="LocationId"/> null is the tenant default; a location may override it.
/// Bookings snapshot the cancellation policy in force when they were made (BR-09).
/// </summary>
public sealed class BookingPolicy : AuditableEntity, ITenantEntity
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

    /// <summary>Local wall-clock time after which same-day bookings close. Null = no cutoff.</summary>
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

    public static BookingPolicy CreateDefault(int minLeadTimeMinutes, int maxHorizonDays, int slotGranularityMinutes, int freeCancellationHours)
    {
        if (minLeadTimeMinutes is < 0 or > 10_080)
        {
            throw new DomainException("policy.lead_time", "Minimum lead time is 0 minutes to 7 days.");
        }

        if (maxHorizonDays is < 1 or > 730)
        {
            throw new DomainException("policy.horizon", "The booking horizon is 1-730 days.");
        }

        if (!AllowedGranularities.Contains(slotGranularityMinutes))
        {
            throw new DomainException("policy.granularity", $"Slot granularity is one of {string.Join(", ", AllowedGranularities)} minutes.");
        }

        if (freeCancellationHours is < 0 or > 720)
        {
            throw new DomainException("policy.cancellation_window", "The free cancellation window is 0-720 hours.");
        }

        return new BookingPolicy
        {
            LocationId = null,
            MinLeadTimeMinutes = minLeadTimeMinutes,
            MaxHorizonDays = maxHorizonDays,
            SameDayCutoffTime = null,
            SlotGranularityMinutes = slotGranularityMinutes,
            SlotMode = SlotMode.Grid,
            FreeCancellationHours = freeCancellationHours,
            LateCancellationFeeType = FeeType.None,
            LateCancellationFeeValue = 0m,
            NoShowFeeValue = 0m,
            AllowOnlineReschedule = true,
            AnyStaffStrategy = AnyStaffStrategy.LeastBusy,
        };
    }
}
