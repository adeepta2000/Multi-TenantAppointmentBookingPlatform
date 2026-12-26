using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Slotly.ArchitectureTests.Support;
using Slotly.Domain.Common;
using Slotly.Domain.Identity;
using Slotly.Domain.Scheduling;
using Slotly.Infrastructure.Bookings;

namespace Slotly.ArchitectureTests.Scheduling;

/// <summary>BR-05 in the schema: recurring rules are TIME columns of local wall-clock time, never instants.</summary>
public sealed class LocalTimeSchemaTests
{
    private static readonly IModel Model = ModelFactory.SlotlyDesignTimeModel();

    [Theory]
    [InlineData(typeof(BusinessHours), nameof(BusinessHours.OpenTime))]
    [InlineData(typeof(BusinessHours), nameof(BusinessHours.CloseTime))]
    [InlineData(typeof(LocationHoliday), nameof(LocationHoliday.StartTime))]
    [InlineData(typeof(LocationHoliday), nameof(LocationHoliday.EndTime))]
    [InlineData(typeof(StaffSchedule), nameof(StaffSchedule.StartTime))]
    [InlineData(typeof(StaffSchedule), nameof(StaffSchedule.EndTime))]
    [InlineData(typeof(StaffBreak), nameof(StaffBreak.StartTime))]
    [InlineData(typeof(StaffBreak), nameof(StaffBreak.EndTime))]
    [InlineData(typeof(BookingPolicy), nameof(BookingPolicy.SameDayCutoffTime))]
    public void Recurring_rules_are_TIME_columns(Type entity, string property) =>
        Assert.Equal("time(0)", Model.FindEntityType(entity)!.FindProperty(property)!.GetColumnType());

    [Fact]
    public void A_date_time_column_says_in_its_name_whether_it_is_UTC_or_local()
    {
        var dateTimes = Model.GetEntityTypes().SelectMany(e => e.GetProperties())
            .Where(p => (Nullable.GetUnderlyingType(p.ClrType) ?? p.ClrType) == typeof(DateTime)).ToList();
        var misnamed = dateTimes.Where(p => !p.Name.EndsWith("Utc", StringComparison.Ordinal) && !p.Name.EndsWith("Local", StringComparison.Ordinal))
            .Select(p => $"{p.DeclaringType.ClrType.Name}.{p.Name}").ToList();

        Assert.True(dateTimes.Count > 20, "The scan found too few columns to mean anything.");
        Assert.True(misnamed.Count == 0, "DateTime columns must end in Utc or Local: " + string.Join(", ", misnamed));
    }

    [Theory]
    [InlineData(typeof(Service), typeof(ServiceCategory))]
    [InlineData(typeof(ServiceVariant), typeof(Service))]
    [InlineData(typeof(ServiceResourceType), typeof(ResourceType))]
    [InlineData(typeof(StaffService), typeof(Service))]
    [InlineData(typeof(StaffServiceVariant), typeof(ServiceVariant))]
    [InlineData(typeof(StaffSchedule), typeof(Location))]
    [InlineData(typeof(StaffBreak), typeof(StaffMember))]
    [InlineData(typeof(StaffTimeOff), typeof(StaffMember))]
    [InlineData(typeof(StaffTimeOff), typeof(TenantUser))]
    [InlineData(typeof(Resource), typeof(Location))]
    [InlineData(typeof(Resource), typeof(ResourceType))]
    [InlineData(typeof(BookingPolicy), typeof(Location))]
    [InlineData(typeof(CustomField), typeof(Service))]
    [InlineData(typeof(TenantUser), typeof(StaffMember))]
    public void References_between_tenant_rows_carry_the_tenant(Type child, Type parent)
    {
        // The database itself refuses Tenant A's staff member at Tenant B's location.
        var fk = Model.FindEntityType(child)!.GetForeignKeys().Single(f => f.PrincipalEntityType.ClrType == parent);

        Assert.Equal(nameof(ITenantEntity.TenantId), fk.Properties[0].Name);
        Assert.Equal(nameof(ITenantEntity.TenantId), fk.PrincipalKey.Properties[0].Name);
    }
}

public sealed class BookingContractTests
{
    /// <summary>
    /// BR-14 depends on knowing about future bookings. <see cref="NoBookingsYet"/> is right only while no
    /// booking can exist, so the first build with a Bookings table fails here until it is replaced.
    /// </summary>
    [Fact]
    public void The_no_bookings_placeholder_goes_when_the_Bookings_table_arrives()
    {
        var hasBookings = ModelFactory.SlotlyDesignTimeModel().GetEntityTypes().Any(e => e.GetTableName() == "Bookings");

        Assert.False(
            hasBookings,
            $"The Bookings table exists. Replace {nameof(NoBookingsYet)} with a query over it (and delete this test): " +
            "until then a staff member can be deactivated with customers still booked on them (BR-14).");
    }
}
