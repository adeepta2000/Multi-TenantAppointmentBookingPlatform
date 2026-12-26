using Slotly.Domain.Bookings;

namespace Slotly.Application.Bookings;

// Every id is a public id; internal keys never leave the API. Instants are UTC.

public sealed record CustomerDetails(string? FirstName, string? LastName = null, string? Phone = null, string? Email = null);

/// <summary>The answer to one of the business's own questions (FR-5.3).</summary>
public sealed record IntakeAnswer(string? FieldId, string? Value);

/// <summary>A booking to make. Whoever calls decides the <see cref="Source"/>; it is never taken from a customer's word alone.</summary>
/// <param name="StaffId">Null = anybody who is free (FR-4.5).</param>
/// <param name="StartUtc">Null = now, for a walk-in only.</param>
/// <param name="WaiveDeposit">Staff may let a customer off the deposit. Ignored for a self-service booking.</param>
public sealed record CreateBooking(
    BookingSource Source,
    string? LocationId,
    string? ServiceId,
    string? VariantId,
    string? StaffId,
    DateTime? StartUtc,
    CustomerDetails? Customer,
    string? CustomerNote = null,
    string? StaffNote = null,
    IReadOnlyList<IntakeAnswer>? Answers = null,
    bool WaiveDeposit = false);

/// <param name="StaffId">Null = the same person.</param>
public sealed record RescheduleBooking(DateTime? StartUtc, string? StaffId = null);

public sealed record DepositView(decimal Amount, decimal Paid);

public sealed record BookingCustomerView(string Id, string FirstName, string LastName, string Phone, string? Email);

public sealed record BookingHistoryView(BookingStatus? From, BookingStatus To, string? Reason, string? ChangedById, DateTime ChangedAtUtc);

/// <summary>A booking as the business sees it.</summary>
/// <param name="StaffNote">Null for a caller who may not read staff notes (FR-7.4).</param>
public sealed record BookingView(
    string Id,
    string Reference,
    BookingStatus Status,
    BookingSource Source,
    string LocationId,
    string ServiceId,
    string ServiceName,
    string StaffId,
    string StaffName,
    BookingCustomerView Customer,
    DateTime StartUtc,
    DateTime EndUtc,
    DateTime OccupiedStartUtc,
    DateTime OccupiedEndUtc,
    DateTime StartLocal,
    DateTime EndLocal,
    string TimeZoneId,
    int DurationMinutes,
    int BufferBeforeMinutes,
    int BufferAfterMinutes,
    decimal Price,
    DepositView Deposit,
    IReadOnlyList<string> ResourceIds,
    string? CustomerNote,
    string? StaffNote,
    string? CancellationReason,
    string? RescheduledFromId,
    IReadOnlyList<BookingHistoryView> History);

/// <summary>A booking as the customer who made it sees it. Nothing about the business's side, and no stored customer details.</summary>
/// <param name="FreeCancellationUntilUtc">By the policy that was in force when the booking was made (BR-09).</param>
public sealed record CustomerBookingView(
    string Reference,
    BookingStatus Status,
    string ServiceName,
    string StaffName,
    string LocationName,
    DateTime StartUtc,
    DateTime EndUtc,
    DateTime StartLocal,
    string TimeZoneId,
    decimal Price,
    DepositView Deposit,
    DateTime FreeCancellationUntilUtc);

/// <param name="Staff">Everybody who is free then.</param>
public sealed record AlternativeSlot(DateTime StartUtc, DateTime StartLocal, IReadOnlyList<AlternativeStaff> Staff);

public sealed record AlternativeStaff(string Id, string Name);

/// <summary>The time could not be had. Nothing was changed (FR-5.5).</summary>
public sealed record SlotRefusal(string Code, string Message, IReadOnlyList<AlternativeSlot> Alternatives);

/// <summary>Either a booking or the reason there is none.</summary>
/// <param name="ManageToken">For the customer's link. The only copy there will ever be; null after a reschedule, when the old link stays good.</param>
/// <param name="PaymentUrl">Where to pay the deposit of a Pending booking, once there is a payment provider (phase 10).</param>
public sealed record BookingOutcome(BookingView? Booking, CustomerBookingView? ForCustomer, string? ManageToken, string? PaymentUrl, SlotRefusal? Refusal)
{
    public static BookingOutcome Refused(SlotRefusal refusal) => new(null, null, null, null, refusal);
}

public sealed record CancellationOutcome(CustomerBookingView Booking, bool WasFree, decimal Fee, decimal RefundDue);

public static class BookingCodes
{
    /// <summary>Somebody else has the time, the room or the last place.</summary>
    public const string SlotTaken = "booking.slot_taken";

    /// <summary>Nobody took it: the business does not offer that time.</summary>
    public const string SlotNotOffered = "booking.slot_not_offered";

    public const string Busy = "booking.busy";

    /// <summary>Too late for the customer to change it themselves.</summary>
    public const string Started = "booking.started";

    public const string StartedMessage = "This appointment has already started. Please contact the business.";
}

/// <summary>
/// Asks a payment provider for the deposit of a Pending booking (BR-09, FR-5.4). The seam for phase 10; until then
/// <c>NoDepositPaymentsYet</c> asks nobody and staff record the deposit by hand.
/// </summary>
public interface IDepositPayments
{
    /// <summary>Called after the booking is committed. Returns where the customer pays, or null when they cannot pay online.</summary>
    Task<string?> RequestAsync(string bookingId, decimal amount, CancellationToken ct);
}
