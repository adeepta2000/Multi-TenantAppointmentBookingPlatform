using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Slotly.Application.Bookings;
using Slotly.ArchitectureTests.Support;
using Slotly.Domain.Bookings;
using Slotly.Domain.Scheduling.Availability;

namespace Slotly.ArchitectureTests.Bookings;

/// <summary>The parts of spec §2.5 and §3.2 that live in the schema, where a careless migration could undo them unnoticed.</summary>
public sealed class BookingSchemaTests
{
    private static readonly IModel Model = ModelFactory.SlotlyDesignTimeModel();
    private static readonly IEntityType Booking = Model.FindEntityType(typeof(Booking))!;

    [Theory]
    [InlineData(nameof(Domain.Bookings.Booking.OccupiedStartUtc), "DATEADD(MINUTE, -[BufferBeforeMinutes], [StartUtc])")]
    [InlineData(nameof(Domain.Bookings.Booking.OccupiedEndUtc), "DATEADD(MINUTE, [BufferAfterMinutes], [EndUtc])")]
    public void The_occupied_interval_is_a_persisted_computed_column(string property, string sql)
    {
        var column = Booking.FindProperty(property)!;

        Assert.Equal(sql, column.GetComputedColumnSql());
        Assert.True(column.GetIsStored());
    }

    [Fact]
    public void The_hot_index_is_exactly_the_one_in_the_spec()
    {
        var index = Booking.GetIndexes().Single(i => i.GetDatabaseName() == "IX_Bookings_Staff_Occupied");

        Assert.Equal(["TenantId", "StaffMemberId", "OccupiedStartUtc", "OccupiedEndUtc"], index.Properties.Select(p => p.Name));
        Assert.Equal(["Status"], index.GetIncludeProperties());
        Assert.False(index.IsUnique);
    }

    [Fact]
    public void Calendar_loads_have_their_index()
    {
        Assert.Contains(Booking.GetIndexes(), i => i.Properties.Select(p => p.Name).SequenceEqual(["TenantId", "StartUtc", "Status"]));
    }

    [Fact]
    public void A_mobile_number_is_unique_per_tenant_and_never_across_tenants()
    {
        var phone = Model.FindEntityType(typeof(Customer))!.GetIndexes().Where(i => i.Properties.Any(p => p.Name == "Phone")).ToList();

        Assert.Equal(["TenantId", "Phone"], Assert.Single(phone).Properties.Select(p => p.Name));
        Assert.True(phone[0].IsUnique);
    }

    [Fact]
    public void Two_people_changing_one_booking_are_told_apart_by_its_RowVersion() =>
        Assert.True(Booking.FindProperty(nameof(Domain.Bookings.Booking.RowVersion))!.IsConcurrencyToken);

    [Fact]
    public void A_booking_and_the_resources_it_holds_invalidate_cached_slots()
    {
        Assert.True(typeof(IAffectsAvailability).IsAssignableFrom(typeof(Booking)));
        Assert.True(typeof(IAffectsAvailability).IsAssignableFrom(typeof(BookingResource)));
    }

    [Fact]
    public void What_a_customer_is_shown_has_no_staff_note_and_no_ids()
    {
        // FR-7.4. The dashboard's view has both, which shows the check can fail.
        string[] Names(Type view) => view.GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name).ToArray();

        Assert.DoesNotContain(Names(typeof(CustomerBookingView)), n => n.Contains("StaffNote", StringComparison.Ordinal) || n.EndsWith("Id", StringComparison.Ordinal) && n != "TimeZoneId");
        Assert.Contains("StaffNote", Names(typeof(BookingView)));
    }
}
