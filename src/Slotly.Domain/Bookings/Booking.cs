using Slotly.Domain.Common;
using Slotly.Domain.Scheduling;
using Slotly.Domain.Scheduling.Availability;
using Slotly.Shared.Ids;

namespace Slotly.Domain.Bookings;

/// <summary>Where a booking came from (FR-5.8).</summary>
public enum BookingSource : byte
{
    Online = 1,
    Widget = 2,
    Dashboard = 3,
    WalkIn = 4,
    Phone = 5,
    Api = 6,
    Recurring = 7,
}

public static class BookingSources
{
    /// <summary>Made by a customer, with nobody from the business involved: every booking policy applies (BR-08).</summary>
    public static bool IsSelfService(this BookingSource source) => source is BookingSource.Online or BookingSource.Widget or BookingSource.Api;
}

/// <summary>Everything a new booking is made of. All of it is copied onto the booking and never read from the service again (BR-15).</summary>
public sealed record BookingDraft
{
    public required string Reference { get; init; }
    public required long LocationId { get; init; }

    /// <summary>The location's zone, for the display times.</summary>
    public required string TimeZoneId { get; init; }

    public required long ServiceId { get; init; }
    public long? ServiceVariantId { get; init; }
    public required string ServiceName { get; init; }
    public required long StaffMemberId { get; init; }
    public required string StaffName { get; init; }
    public required DateTime StartUtc { get; init; }
    public required ServiceTerms Terms { get; init; }

    /// <summary>0 = no deposit: the booking is confirmed at once.</summary>
    public decimal DepositAmount { get; init; }

    /// <summary>The booking rules in force now. The cancellation part is kept on the booking (BR-09).</summary>
    public required BookingRules Rules { get; init; }

    public required BookingSource Source { get; init; }
    public IReadOnlyCollection<long> ResourceIds { get; init; } = [];
    public string? CustomerNote { get; init; }
    public string? StaffNote { get; init; }
    public string? CustomFieldValuesJson { get; init; }
    public string? ManageTokenHash { get; init; }
}

/// <summary>What cancelling now would cost, by the policy that was shown when the booking was made (BR-09).</summary>
/// <param name="FreeUntilUtc">Cancelling is free up to and including this instant.</param>
/// <param name="RefundDue">How much of the deposit paid goes back to the customer.</param>
public sealed record CancellationTerms(bool IsFree, DateTime FreeUntilUtc, decimal Fee, decimal RefundDue);

/// <summary>
/// One appointment. It occupies <c>[start - buffer before, end + buffer after]</c> on its staff member and on every
/// resource it holds (BR-02), for as long as its status is active.
/// <para>
/// Names, price, duration, buffers and the cancellation policy are snapshots: renaming a service or changing its
/// length never changes a booking that exists (BR-15).
/// </para>
/// </summary>
public sealed class Booking : AuditableEntity, IAffectsAvailability
{
    public const int MaxServiceNameLength = Service.MaxNameLength + ServiceVariant.MaxNameLength + 3;
    public const int MaxNoteLength = 1000;
    public const int MaxReasonLength = 300;

    /// <summary>No booking occupies more than this, so a search for overlaps need not look further back.</summary>
    public static readonly TimeSpan MaxOccupied = TimeSpan.FromMinutes(Service.MaxDurationMinutes + (2 * Service.MaxBufferMinutes));

    private readonly List<BookingResource> _resources = [];
    private readonly List<BookingStatusHistory> _history = [];

    private Booking()
    {
    }

    public long TenantId { get; set; }
    public string PublicId { get; private set; } = null!;
    public string BookingReference { get; private set; } = null!;
    public long LocationId { get; private set; }
    public long ServiceId { get; private set; }

    /// <summary>The option chosen, where the service has options (FR-3.3).</summary>
    public long? ServiceVariantId { get; private set; }

    public long StaffMemberId { get; private set; }
    public long CustomerId { get; private set; }

    public DateTime StartUtc { get; private set; }
    public DateTime EndUtc { get; private set; }

    /// <summary>Start less the buffer before. A PERSISTED computed column: the database keeps it true, whoever writes the row.</summary>
    public DateTime OccupiedStartUtc { get; private set; }

    /// <summary>End plus the buffer after. Computed like <see cref="OccupiedStartUtc"/>.</summary>
    public DateTime OccupiedEndUtc { get; private set; }

    /// <summary>The start on the location's clock, for display and reports. Derived, never used in logic.</summary>
    public DateTime StartLocal { get; private set; }

    public DateTime EndLocal { get; private set; }

    public int DurationMinutes { get; private set; }
    public int BufferBeforeMinutes { get; private set; }
    public int BufferAfterMinutes { get; private set; }
    public string ServiceNameSnapshot { get; private set; } = null!;
    public string StaffNameSnapshot { get; private set; } = null!;
    public decimal PriceSnapshot { get; private set; }

    public int FreeCancellationHoursSnapshot { get; private set; }
    public FeeType LateCancellationFeeTypeSnapshot { get; private set; }
    public decimal LateCancellationFeeValueSnapshot { get; private set; }
    public decimal NoShowFeeSnapshot { get; private set; }

    public BookingStatus Status { get; private set; }
    public BookingSource Source { get; private set; }
    public string? CustomerNote { get; private set; }

    /// <summary>Permission-gated, and never shown to the customer (FR-7.4).</summary>
    public string? StaffNote { get; private set; }

    public string? CustomFieldValuesJson { get; private set; }
    public decimal DepositAmount { get; private set; }
    public decimal DepositPaid { get; private set; }
    public decimal PaidAmount { get; private set; }
    public string? CancellationReason { get; private set; }

    /// <summary>Null = the customer, through their own link.</summary>
    public long? CancelledById { get; private set; }

    /// <summary>The series it belongs to. The series table and its foreign key come with recurring bookings (phase 11).</summary>
    public long? RecurringSeriesId { get; private set; }

    /// <summary>See <see cref="ManageToken"/>. Moves to the new booking on a reschedule, so the customer's link keeps working.</summary>
    public string? ManageTokenHash { get; private set; }

    /// <summary>The booking this one replaced: the audit chain.</summary>
    public long? RescheduledFromBookingId { get; private set; }

    public byte[] RowVersion { get; private set; } = [];

    public IReadOnlyCollection<BookingResource> Resources => _resources;

    public IReadOnlyCollection<BookingStatusHistory> History => _history;

    public static Booking Create(BookingDraft draft, long customerId, long? actorId, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var terms = draft.Terms;
        Service.ValidateDuration(terms.DurationMinutes, "booking.duration");
        if (terms.BufferBeforeMinutes is < 0 or > Service.MaxBufferMinutes || terms.BufferAfterMinutes is < 0 or > Service.MaxBufferMinutes)
        {
            throw new DomainException("booking.buffer", $"Buffers are 0-{Service.MaxBufferMinutes} minutes.");
        }

        if (!Enum.IsDefined(draft.Source))
        {
            throw new DomainException("booking.source", "Unknown booking source.");
        }

        var booking = new Booking
        {
            PublicId = PublicIds.NewUlid(nowUtc),
            BookingReference = draft.Reference,
            LocationId = draft.LocationId,
            ServiceId = draft.ServiceId,
            ServiceVariantId = draft.ServiceVariantId,
            CustomerId = customerId,
            DurationMinutes = terms.DurationMinutes,
            BufferBeforeMinutes = terms.BufferBeforeMinutes,
            BufferAfterMinutes = terms.BufferAfterMinutes,
            ServiceNameSnapshot = draft.ServiceName,
            PriceSnapshot = terms.Price,
            FreeCancellationHoursSnapshot = draft.Rules.FreeCancellationHours,
            LateCancellationFeeTypeSnapshot = draft.Rules.LateCancellationFeeType,
            LateCancellationFeeValueSnapshot = draft.Rules.LateCancellationFeeValue,
            NoShowFeeSnapshot = draft.Rules.NoShowFeeValue,
            Source = draft.Source,
            CustomerNote = Text.Optional(draft.CustomerNote, MaxNoteLength, "booking.customer_note", "The note"),
            StaffNote = Text.Optional(draft.StaffNote, MaxNoteLength, "booking.staff_note", "The staff note"),
            CustomFieldValuesJson = draft.CustomFieldValuesJson,
            DepositAmount = draft.DepositAmount,
            ManageTokenHash = draft.ManageTokenHash,
        };
        booking.Place(draft.StartUtc, draft.TimeZoneId, draft.StaffMemberId, draft.StaffName, draft.ResourceIds);
        booking.Enter(BookingStateMachine.InitialStatus(draft.DepositAmount), null, actorId, nowUtc.UtcDateTime);
        return booking;
    }

    /// <summary>
    /// BR-10, first half: the booking that will replace this one, at its new time. It keeps what was agreed: length,
    /// price, deposit and cancellation policy. This booking is not touched. Release it with <see cref="Apply"/> and
    /// <see cref="BookingAction.Reschedule"/> once the new one is saved.
    /// </summary>
    public Booking Successor(
        string reference, DateTime startUtc, string timeZoneId, long staffMemberId, string staffName, IReadOnlyCollection<long> resourceIds, long? actorId, DateTimeOffset nowUtc)
    {
        BookingStateMachine.Next(Status, BookingAction.Reschedule);
        var successor = new Booking
        {
            PublicId = PublicIds.NewUlid(nowUtc),
            BookingReference = reference,
            LocationId = LocationId,
            ServiceId = ServiceId,
            ServiceVariantId = ServiceVariantId,
            CustomerId = CustomerId,
            DurationMinutes = DurationMinutes,
            BufferBeforeMinutes = BufferBeforeMinutes,
            BufferAfterMinutes = BufferAfterMinutes,
            ServiceNameSnapshot = ServiceNameSnapshot,
            PriceSnapshot = PriceSnapshot,
            FreeCancellationHoursSnapshot = FreeCancellationHoursSnapshot,
            LateCancellationFeeTypeSnapshot = LateCancellationFeeTypeSnapshot,
            LateCancellationFeeValueSnapshot = LateCancellationFeeValueSnapshot,
            NoShowFeeSnapshot = NoShowFeeSnapshot,
            Source = Source,
            CustomerNote = CustomerNote,
            StaffNote = StaffNote,
            CustomFieldValuesJson = CustomFieldValuesJson,
            DepositAmount = DepositAmount,
            DepositPaid = DepositPaid,
            PaidAmount = PaidAmount,
            RecurringSeriesId = RecurringSeriesId,
            ManageTokenHash = ManageTokenHash,
            RescheduledFromBookingId = Id,
        };
        successor.Place(startUtc, timeZoneId, staffMemberId, staffName, resourceIds);
        successor.Enter(BookingStatus.Confirmed, $"Rescheduled from {BookingReference}", actorId, nowUtc.UtcDateTime);
        return successor;
    }

    /// <summary>Takes one step of the state machine and records it (FR-6.6).</summary>
    /// <param name="actorId">The tenant user who did it. Null = the customer, or the system.</param>
    public void Apply(BookingAction action, long? actorId, DateTime nowUtc, string? reason = null)
    {
        var next = BookingStateMachine.Next(Status, action);
        var why = Text.Optional(reason, MaxReasonLength, "booking.reason", "The reason");

        switch (action)
        {
            case BookingAction.PayDeposit:
                DepositPaid = DepositAmount;
                PaidAmount += DepositAmount;
                break;

            case BookingAction.MarkNoShow when nowUtc < StartUtc:
                throw new DomainException("booking.not_started", "A customer cannot have missed an appointment that has not started.");

            case BookingAction.Cancel or BookingAction.Expire:
                CancellationReason = why;
                CancelledById = actorId;
                break;

            case BookingAction.Reschedule:
                ManageTokenHash = null; // the successor has it
                break;
        }

        Enter(next, why, actorId, nowUtc);
    }

    /// <summary>
    /// BR-09. Free up to the agreed number of hours before the start. After that the agreed fee applies, and is taken
    /// out of the deposit; what is left of the deposit is refunded.
    /// </summary>
    public CancellationTerms CancellationAt(DateTime nowUtc)
    {
        var freeUntil = StartUtc.AddHours(-FreeCancellationHoursSnapshot);
        var isFree = nowUtc <= freeUntil;
        var fee = isFree ? 0 : LateCancellationFeeTypeSnapshot switch
        {
            FeeType.Fixed => Math.Min(LateCancellationFeeValueSnapshot, PriceSnapshot),
            FeeType.Percentage => decimal.Round(PriceSnapshot * LateCancellationFeeValueSnapshot / 100, 2, MidpointRounding.AwayFromZero),
            _ => 0,
        };
        return new CancellationTerms(isFree, freeUntil, fee, Math.Max(0, DepositPaid - fee));
    }

    /// <summary>What to ask for up front, from the service's setting and the price this customer pays (FR-3.2).</summary>
    public static decimal DepositFor(Service service, decimal price)
    {
        ArgumentNullException.ThrowIfNull(service);
        return service.DepositType switch
        {
            DepositType.Fixed => Math.Min(service.DepositValue, price), // a colleague's own price may be below it
            DepositType.Percentage => decimal.Round(price * service.DepositValue / 100, 2, MidpointRounding.AwayFromZero),
            _ => 0,
        };
    }

    private void Place(DateTime startUtc, string timeZoneId, long staffMemberId, string staffName, IReadOnlyCollection<long> resourceIds)
    {
        if (startUtc.Kind != DateTimeKind.Utc || startUtc.Ticks % TimeSpan.TicksPerMinute != 0)
        {
            throw new DomainException("booking.start", "A booking starts at a UTC instant on a whole minute.");
        }

        var clock = new LocationClock(timeZoneId);
        StaffMemberId = staffMemberId;
        StaffNameSnapshot = staffName;
        StartUtc = startUtc;
        EndUtc = startUtc.AddMinutes(DurationMinutes);
        OccupiedStartUtc = StartUtc.AddMinutes(-BufferBeforeMinutes);
        OccupiedEndUtc = EndUtc.AddMinutes(BufferAfterMinutes);
        StartLocal = clock.ToLocal(StartUtc);
        EndLocal = clock.ToLocal(EndUtc);
        _resources.AddRange(resourceIds.Select(id => new BookingResource(id)));
    }

    private void Enter(BookingStatus status, string? reason, long? actorId, DateTime atUtc)
    {
        _history.Add(new BookingStatusHistory(_history.Count == 0 && Id == 0 ? null : Status, status, reason, actorId, atUtc));
        Status = status;
    }
}

/// <summary>A resource a booking holds for its whole occupied interval (BR-02).</summary>
public sealed class BookingResource : AuditableEntity, IAffectsAvailability
{
    private BookingResource()
    {
    }

    internal BookingResource(long resourceId) => ResourceId = resourceId;

    public long TenantId { get; set; }
    public long BookingId { get; private set; }
    public long ResourceId { get; private set; }
}

/// <summary>One step in a booking's life: who, when and why (FR-6.6). Only ever added to.</summary>
public sealed class BookingStatusHistory : AuditableEntity, ITenantEntity
{
    private BookingStatusHistory()
    {
    }

    internal BookingStatusHistory(BookingStatus? from, BookingStatus to, string? reason, long? changedById, DateTime changedAtUtc)
    {
        FromStatus = from;
        ToStatus = to;
        Reason = reason;
        ChangedById = changedById;
        ChangedAtUtc = changedAtUtc;
    }

    public long TenantId { get; set; }
    public long BookingId { get; private set; }

    /// <summary>Null = the booking was created.</summary>
    public BookingStatus? FromStatus { get; private set; }

    public BookingStatus ToStatus { get; private set; }
    public string? Reason { get; private set; }

    /// <summary>Null = the customer, or the system.</summary>
    public long? ChangedById { get; private set; }

    public DateTime ChangedAtUtc { get; private set; }
}
