using Slotly.Domain.Common;

namespace Slotly.Domain.Bookings;

// Enums are stored as TINYINT. Values are explicit and never renumbered.

public enum BookingStatus : byte
{
    /// <summary>Holds its time while the deposit is awaited.</summary>
    Pending = 1,
    Confirmed = 2,
    CheckedIn = 3,
    InProgress = 4,
    Completed = 5,
    Cancelled = 6,
    NoShow = 7,

    /// <summary>Replaced by another booking, which points back at this one.</summary>
    Rescheduled = 8,
}

/// <summary>What happens to a booking. Policy attaches to these, not to the states (spec §3.3).</summary>
public enum BookingAction
{
    /// <summary>The deposit was paid.</summary>
    PayDeposit,

    /// <summary>The deposit was not paid in time.</summary>
    Expire,
    CheckIn,
    Start,
    Complete,
    Cancel,
    MarkNoShow,
    Reschedule,
}

public sealed record BookingTransition(BookingStatus From, BookingAction Action, BookingStatus To);

/// <summary>
/// The booking state machine of spec §3.3, as a table: what is not listed cannot happen. A booking is created
/// Confirmed, or Pending when it has a deposit to wait for.
/// </summary>
public static class BookingStateMachine
{
    public static IReadOnlyList<BookingTransition> Transitions { get; } =
    [
        new(BookingStatus.Pending, BookingAction.PayDeposit, BookingStatus.Confirmed),
        new(BookingStatus.Pending, BookingAction.Expire, BookingStatus.Cancelled),
        new(BookingStatus.Pending, BookingAction.Cancel, BookingStatus.Cancelled),

        new(BookingStatus.Confirmed, BookingAction.CheckIn, BookingStatus.CheckedIn),
        new(BookingStatus.Confirmed, BookingAction.Cancel, BookingStatus.Cancelled),
        new(BookingStatus.Confirmed, BookingAction.MarkNoShow, BookingStatus.NoShow),
        new(BookingStatus.Confirmed, BookingAction.Reschedule, BookingStatus.Rescheduled),

        new(BookingStatus.CheckedIn, BookingAction.Start, BookingStatus.InProgress),
        new(BookingStatus.InProgress, BookingAction.Complete, BookingStatus.Completed),
    ];

    /// <summary>The statuses that take up time (BR-02). An array, because queries translate it to an IN list.</summary>
    public static readonly BookingStatus[] Active = [BookingStatus.Pending, BookingStatus.Confirmed, BookingStatus.CheckedIn, BookingStatus.InProgress];

    public static BookingStatus InitialStatus(decimal depositAmount) => depositAmount > 0 ? BookingStatus.Pending : BookingStatus.Confirmed;

    public static bool Allows(BookingStatus from, BookingAction action) => Transitions.Any(t => t.From == from && t.Action == action);

    public static BookingStatus Next(BookingStatus from, BookingAction action) =>
        Transitions.SingleOrDefault(t => t.From == from && t.Action == action)?.To
        ?? throw new DomainException(TransitionCode, Refusal(from, action));

    public const string TransitionCode = "booking.transition";

    public static string Refusal(BookingStatus from, BookingAction action) =>
        $"A booking that is {from} cannot take the action {action}.";
}
