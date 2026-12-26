using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Slotly.ArchitectureTests.Support;
using Slotly.Domain.Bookings;
using Slotly.Domain.Common;
using Slotly.Domain.Identity;
using Slotly.Domain.Scheduling;
using Slotly.Domain.Scheduling.Availability;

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
    [InlineData(typeof(Customer), typeof(StaffMember))]
    [InlineData(typeof(Booking), typeof(Location))]
    [InlineData(typeof(Booking), typeof(Service))]
    [InlineData(typeof(Booking), typeof(ServiceVariant))]
    [InlineData(typeof(Booking), typeof(StaffMember))]
    [InlineData(typeof(Booking), typeof(Customer))]
    [InlineData(typeof(Booking), typeof(Booking))]
    [InlineData(typeof(Booking), typeof(TenantUser))]
    [InlineData(typeof(BookingResource), typeof(Booking))]
    [InlineData(typeof(BookingResource), typeof(Resource))]
    [InlineData(typeof(BookingStatusHistory), typeof(Booking))]
    public void References_between_tenant_rows_carry_the_tenant(Type child, Type parent)
    {
        // The database itself refuses Tenant A's staff member at Tenant B's location.
        var fk = Model.FindEntityType(child)!.GetForeignKeys().Single(f => f.PrincipalEntityType.ClrType == parent);

        Assert.Equal(nameof(ITenantEntity.TenantId), fk.Properties[0].Name);
        Assert.Equal(nameof(ITenantEntity.TenantId), fk.PrincipalKey.Properties[0].Name);
    }
}

public sealed class AvailabilityInvalidationTests
{
    /// <summary>Scheduling configuration that no slot depends on. Everything else must invalidate cached slots when it changes.</summary>
    private static readonly Type[] NotAnInput = [typeof(ServiceCategory), typeof(CustomField)];

    [Fact]
    public void Every_scheduling_table_either_invalidates_cached_slots_or_is_listed_as_irrelevant_to_them()
    {
        var scheduling = ModelFactory.SlotlyDesignTimeModel().GetEntityTypes().Select(e => e.ClrType)
            .Where(t => t.Namespace == typeof(Service).Namespace).ToList();
        var forgotten = scheduling.Where(t => !typeof(IAffectsAvailability).IsAssignableFrom(t) && !NotAnInput.Contains(t)).Select(t => t.Name).ToList();

        Assert.True(scheduling.Count > 15, "The scan found too few tables to mean anything.");
        Assert.True(forgotten.Count == 0, $"Mark with {nameof(IAffectsAvailability)}, or list as irrelevant: " + string.Join(", ", forgotten));
    }
}
