using Slotly.Application.Common;
using Slotly.Domain.Scheduling.Availability;

namespace Slotly.Application.Scheduling;

/// <summary>One service the customer wants, with the option chosen where the service has options (FR-3.3).</summary>
public sealed record ServiceChoice(string ServiceId, string? VariantId = null);

/// <summary>FR-4.1. Every id is a public id; dates are on the LOCATION's calendar, both inclusive.</summary>
/// <param name="Services">In the order they will be performed. More than one asks for a single block for all of them (FR-4.8).</param>
/// <param name="StaffId">Null = any available staff (FR-4.5).</param>
/// <param name="CustomerTimeZoneId">IANA, as the browser reports it. Null = the location's own.</param>
public sealed record AvailabilityRequest(
    string LocationId,
    IReadOnlyList<ServiceChoice> Services,
    DateOnly From,
    DateOnly To,
    string? StaffId = null,
    string? CustomerTimeZoneId = null,
    BookingChannel Channel = BookingChannel.Public);

/// <param name="EndUtc">Per person: a senior may take longer over the same service.</param>
public sealed record AvailableStaff(string Id, string Name, DateTime EndUtc, int RemainingCapacity);

/// <param name="Customer">The start on the customer's clock.</param>
/// <param name="Business">The start on the location's clock, to show beside it whenever the zones differ.</param>
public sealed record AvailableSlot(DateTime StartUtc, LocalReading Customer, LocalReading Business, IReadOnlyList<AvailableStaff> Staff);

public sealed record AvailabilityView(string TimeZoneId, string CustomerTimeZoneId, IReadOnlyList<AvailableSlot> Slots);

/// <summary>
/// GetAvailableSlots of spec §2.3. What it returns is an offer, not a reservation: booking creation checks again
/// inside its own lock (BR-03).
/// </summary>
public interface IAvailabilityQuery
{
    /// <summary>The longest range one call may ask for.</summary>
    const int MaxDays = 31;

    /// <summary>The most services one appointment may combine.</summary>
    const int MaxServices = 10;

    Task<Result<AvailabilityView>> FindAsync(AvailabilityRequest request, CancellationToken ct);
}
