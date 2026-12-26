using Slotly.Domain.Bookings;
using Slotly.Domain.Common;
using Slotly.Domain.Scheduling;
using Slotly.Domain.Scheduling.Availability;

namespace Slotly.Domain.Tests.Bookings;

public sealed class BookingStateMachineTests
{
    /// <summary>Spec §3.3, written out a second time. Every pair that is not here must be refused.</summary>
    private static readonly Dictionary<(BookingStatus, BookingAction), BookingStatus> Allowed = new()
    {
        [(BookingStatus.Pending, BookingAction.PayDeposit)] = BookingStatus.Confirmed,
        [(BookingStatus.Pending, BookingAction.Expire)] = BookingStatus.Cancelled,
        [(BookingStatus.Pending, BookingAction.Cancel)] = BookingStatus.Cancelled,
        [(BookingStatus.Confirmed, BookingAction.CheckIn)] = BookingStatus.CheckedIn,
        [(BookingStatus.Confirmed, BookingAction.Cancel)] = BookingStatus.Cancelled,
        [(BookingStatus.Confirmed, BookingAction.MarkNoShow)] = BookingStatus.NoShow,
        [(BookingStatus.Confirmed, BookingAction.Reschedule)] = BookingStatus.Rescheduled,
        [(BookingStatus.CheckedIn, BookingAction.Start)] = BookingStatus.InProgress,
        [(BookingStatus.InProgress, BookingAction.Complete)] = BookingStatus.Completed,
    };

    [Fact]
    public void Every_status_and_action_does_what_the_spec_says_or_is_refused()
    {
        foreach (var from in Enum.GetValues<BookingStatus>())
        {
            foreach (var action in Enum.GetValues<BookingAction>())
            {
                if (Allowed.TryGetValue((from, action), out var to))
                {
                    Assert.Equal(to, BookingStateMachine.Next(from, action));
                }
                else
                {
                    Assert.Equal("booking.transition", Assert.Throws<DomainException>(() => BookingStateMachine.Next(from, action)).Code);
                }
            }
        }
    }

    [Fact]
    public void Only_bookings_that_still_stand_take_up_time() =>
        Assert.Equal([BookingStatus.Pending, BookingStatus.Confirmed, BookingStatus.CheckedIn, BookingStatus.InProgress], BookingStateMachine.Active);
}

public sealed class BookingLockKeyTests
{
    private static readonly DateOnly Day = new(2027, 3, 9);

    [Fact]
    public void A_staff_lock_has_the_name_in_the_spec() => Assert.Equal("booking:7:42:2027-03-09", BookingLockKeys.ForStaff(7, 42, Day));

    [Fact]
    public void Locks_are_taken_in_one_order_whatever_order_is_asked_for()
    {
        string[] expected =
        [
            "booking:7:9:2027-03-09", "booking:7:9:2027-03-10", "booking:7:10:2027-03-09", "booking:7:10:2027-03-10",
            "booking:7:resource:2:2027-03-09", "booking:7:resource:2:2027-03-10", "booking:7:resource:11:2027-03-09", "booking:7:resource:11:2027-03-10",
        ];

        Assert.Equal(expected, BookingLockKeys.InOrder(7, [10, 9], [11, 2], [Day.AddDays(1), Day]));
        Assert.Equal(expected, BookingLockKeys.InOrder(7, [9, 10, 9], [2, 11, 2], [Day, Day.AddDays(1), Day]));
    }
}

public sealed class SlotClaimTests
{
    private const long Nadia = 1;
    private const long Rima = 2;
    private const long Haircut = 10;
    private const long Yoga = 11;
    private static readonly RequiredResource Room = new(5, 1, [50, 51]);

    private static DateTime At(int hour, int minute = 0) => new(2027, 3, 9, hour, minute, 0, DateTimeKind.Utc);

    private static ExistingBooking Booked(long staff, DateTime start, DateTime end, long service = Haircut, params long[] resources) =>
        new(staff, service, start, end, start, end, resources);

    private static SlotDemand Wants(DateTime from, DateTime to, long service = Haircut, int capacity = 1, params RequiredResource[] resources) =>
        new(Nadia, service, capacity, from, new TimeRange(from, to), resources);

    [Fact]
    public void Bookings_that_touch_do_not_conflict_and_one_minute_of_overlap_does()
    {
        ExistingBooking[] standing = [Booked(Nadia, At(10), At(11))];

        Assert.True(SlotClaim.Decide(Wants(At(11), At(12)), standing).IsGranted);
        Assert.True(SlotClaim.Decide(Wants(At(9), At(10)), standing).IsGranted);
        Assert.Equal(SlotClaimStatus.StaffTaken, SlotClaim.Decide(Wants(At(10, 59), At(12)), standing).Status);
        Assert.Equal(SlotClaimStatus.StaffTaken, SlotClaim.Decide(Wants(At(9), At(10, 1)), standing).Status);
        Assert.Equal(SlotClaimStatus.StaffTaken, SlotClaim.Decide(Wants(At(9), At(12)), standing).Status);
        Assert.Equal(SlotClaimStatus.StaffTaken, SlotClaim.Decide(Wants(At(10, 15), At(10, 45)), standing).Status);
    }

    [Fact]
    public void A_colleagues_booking_matters_only_through_what_it_holds()
    {
        Assert.True(SlotClaim.Decide(Wants(At(10), At(11)), [Booked(Rima, At(10), At(11))]).IsGranted);

        var one = SlotClaim.Decide(Wants(At(10), At(11), resources: Room), [Booked(Rima, At(10), At(11), resources: 50)]);
        Assert.Equal([51], one.ResourceIds);

        var both = SlotClaim.Decide(Wants(At(10), At(11), resources: Room), [Booked(Rima, At(10), At(11), resources: 50), Booked(3, At(10, 30), At(12), resources: 51)]);
        Assert.Equal((SlotClaimStatus.ResourceTaken, 0), (both.Status, both.ResourceIds.Count));
    }

    [Fact]
    public void A_group_class_fills_up_and_stays_in_its_room()
    {
        var standing = new List<ExistingBooking> { Booked(Nadia, At(10), At(11), Yoga, 51) };

        var second = SlotClaim.Decide(Wants(At(10), At(11), Yoga, capacity: 2, Room), standing);
        Assert.Equal([51], second.ResourceIds);

        standing.Add(Booked(Nadia, At(10), At(11), Yoga, 51));
        Assert.Equal(SlotClaimStatus.ClassFull, SlotClaim.Decide(Wants(At(10), At(11), Yoga, capacity: 2, Room), standing).Status);

        // The same class at another time, or something else at the same time, is an ordinary conflict.
        Assert.Equal(SlotClaimStatus.StaffTaken, SlotClaim.Decide(Wants(At(10, 30), At(11, 30), Yoga, capacity: 2, Room), standing).Status);
        Assert.Equal(SlotClaimStatus.StaffTaken, SlotClaim.Decide(Wants(At(10), At(11)), standing).Status);
    }
}

public sealed class MobileNumberTests
{
    [Theory]
    [InlineData("01711-000001", "Asia/Dhaka")]
    [InlineData("+880 1711 000001", "Europe/London")]
    [InlineData("8801711000001", "Asia/Dhaka")]
    [InlineData("00880 1711 000001", "Asia/Dhaka")]
    [InlineData("1711000001", "Asia/Dhaka")]
    public void Every_way_of_writing_a_number_is_the_same_number(string typed, string zone) =>
        Assert.Equal("+8801711000001", MobileNumber.Normalize(typed, zone));

    [Fact]
    public void A_number_without_a_country_code_belongs_to_the_locations_country() =>
        Assert.Equal("+447700900123", MobileNumber.Normalize("07700 900123", "Europe/London"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("12")]
    [InlineData("call me")]
    [InlineData("+1711+000001")]
    [InlineData("+88017110000012345")]
    public void Anything_else_is_refused(string? typed) =>
        Assert.Equal("customer.phone", Assert.Throws<DomainException>(() => MobileNumber.Normalize(typed, "Asia/Dhaka")).Code);
}

public sealed class BookingTests
{
    private static readonly DateTimeOffset Now = new(2027, 3, 1, 8, 0, 0, TimeSpan.Zero);
    private static readonly DateTime Start = new(2027, 3, 9, 4, 0, 0, DateTimeKind.Utc);

    private static Booking New(decimal deposit = 0, FeeType fee = FeeType.None, decimal feeValue = 0) => Booking.Create(
        new BookingDraft
        {
            Reference = "NAD-4K7X",
            LocationId = 1,
            TimeZoneId = "Asia/Dhaka",
            ServiceId = 2,
            ServiceName = "Haircut",
            StaffMemberId = 3,
            StaffName = "Nadia",
            StartUtc = Start,
            Terms = new ServiceTerms(60, 5, 15, 1000),
            DepositAmount = deposit,
            Rules = new BookingRules { FreeCancellationHours = 24, LateCancellationFeeType = fee, LateCancellationFeeValue = feeValue },
            Source = BookingSource.Online,
            ManageTokenHash = "hash",
        },
        customerId: 4, actorId: null, Now);

    [Fact]
    public void A_booking_occupies_its_buffers_and_shows_local_time()
    {
        var booking = New();

        Assert.Equal((Start.AddMinutes(-5), Start.AddMinutes(75)), (booking.OccupiedStartUtc, booking.OccupiedEndUtc));
        Assert.Equal((Start.AddMinutes(60), new DateTime(2027, 3, 9, 10, 0, 0)), (booking.EndUtc, booking.StartLocal));
        Assert.Equal((BookingStatus.Confirmed, (BookingStatus?)null), (booking.Status, booking.History.Single().FromStatus));
    }

    [Fact]
    public void With_a_deposit_it_waits_and_paying_confirms_it()
    {
        var booking = New(deposit: 200);
        Assert.Equal(BookingStatus.Pending, booking.Status);

        booking.Apply(BookingAction.PayDeposit, actorId: 9, Now.UtcDateTime);

        Assert.Equal((BookingStatus.Confirmed, 200m, 200m), (booking.Status, booking.DepositPaid, booking.PaidAmount));
        var step = booking.History.Last();
        Assert.Equal((BookingStatus.Pending, BookingStatus.Confirmed, 9L), (step.FromStatus!.Value, step.ToStatus, step.ChangedById!.Value));
    }

    [Theory]
    [InlineData(FeeType.None, 0, 24, 0, 200)] // to the minute: still free
    [InlineData(FeeType.Percentage, 50, 24, 0, 200)]
    [InlineData(FeeType.None, 0, 23, 0, 200)]
    [InlineData(FeeType.Percentage, 10, 23, 100, 100)]
    [InlineData(FeeType.Percentage, 50, 23, 500, 0)]
    [InlineData(FeeType.Fixed, 150, 23, 150, 50)]
    public void Cancelling_costs_what_was_agreed_and_only_outside_the_free_window(FeeType type, int value, int hoursBefore, int fee, int refund)
    {
        var booking = New(deposit: 200, type, value);
        booking.Apply(BookingAction.PayDeposit, null, Now.UtcDateTime);

        var terms = booking.CancellationAt(Start.AddHours(-hoursBefore));

        Assert.Equal((hoursBefore >= 24, fee, refund), (terms.IsFree, terms.Fee, terms.RefundDue));
    }

    [Fact]
    public void A_successor_keeps_what_was_agreed_and_leaves_the_original_alone()
    {
        var booking = New();

        var moved = booking.Successor("NAD-NEW1", Start.AddDays(1), "Asia/Dhaka", 8, "Rima", [50], actorId: 9, Now);

        Assert.Equal((60, 5, 15, 1000m, "Haircut", "hash"),
            (moved.DurationMinutes, moved.BufferBeforeMinutes, moved.BufferAfterMinutes, moved.PriceSnapshot, moved.ServiceNameSnapshot, moved.ManageTokenHash));
        Assert.Equal((8L, "Rima", 50L), (moved.StaffMemberId, moved.StaffNameSnapshot, moved.Resources.Single().ResourceId));
        Assert.Equal((BookingStatus.Confirmed, "hash", 1), (booking.Status, booking.ManageTokenHash, booking.History.Count));
    }

    [Fact]
    public void Nobody_can_miss_an_appointment_that_has_not_started()
    {
        Assert.Equal("booking.not_started", Assert.Throws<DomainException>(() => New().Apply(BookingAction.MarkNoShow, 9, Start.AddMinutes(-1))).Code);
        var booking = New();
        booking.Apply(BookingAction.MarkNoShow, 9, Start);
        Assert.Equal(BookingStatus.NoShow, booking.Status);
    }

    [Fact]
    public void A_start_that_is_not_a_whole_UTC_minute_is_refused()
    {
        foreach (var start in new[] { DateTime.SpecifyKind(Start, DateTimeKind.Unspecified), Start.AddSeconds(1) })
        {
            Assert.Equal("booking.start", Assert.Throws<DomainException>(() => New().Successor("X", start, "Asia/Dhaka", 1, "N", [], null, Now)).Code);
        }
    }

    [Fact]
    public void Manage_tokens_are_long_random_and_stored_as_a_hash()
    {
        var (one, two) = (ManageToken.Create(), ManageToken.Create());

        Assert.NotEqual(one, two);
        Assert.True(ManageToken.IsWellFormed(one));
        Assert.All(new[] { null, "", "short", one + "x", one[..^1] + "!" }, t => Assert.False(ManageToken.IsWellFormed(t)));
        Assert.Equal(ManageToken.HashLength, ManageToken.Hash(one).Length);
        Assert.DoesNotContain(one, ManageToken.Hash(one), StringComparison.Ordinal);
    }
}
