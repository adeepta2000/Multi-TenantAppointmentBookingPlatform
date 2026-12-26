using Slotly.Domain.Common;
using Slotly.Domain.Scheduling;

namespace Slotly.Domain.Tests.Scheduling;

public sealed class SchedulingConfigurationTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 6, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly VictoryDay = new(2026, 12, 16); // a Wednesday

    // ---- Local time (BR-05) ----------------------------------------------------------------------

    [Theory]
    [InlineData("09:00Z")]
    [InlineData("09:00+06:00")]
    [InlineData("2026-12-01T09:00:00Z")]
    [InlineData("9am")]
    [InlineData("24:00")]
    [InlineData("")]
    [InlineData(null)]
    public void A_time_with_an_offset_or_any_other_shape_is_refused_not_converted(string? value) =>
        Assert.Equal("x", Assert.Throws<DomainException>(() => LocalTime.Parse(value, "x")).Code);

    [Fact]
    public void Opening_hours_are_the_same_wall_clock_time_in_summer_and_in_winter()
    {
        var london = Location.Create("London", "Europe/London", null, Now);
        london.SetWeeklyHours([(DayOfWeek.Monday, new(9, 0), new(17, 0))]);

        // GMT and BST Mondays: the rule reads 9 to 5 on both. (As a UTC time it could match only one.)
        Assert.Equal([new LocalTimeRange(new(9, 0), new(17, 0))], london.OpeningHoursOn(new DateOnly(2026, 1, 12)));
        Assert.Equal([new LocalTimeRange(new(9, 0), new(17, 0))], london.OpeningHoursOn(new DateOnly(2026, 7, 13)));
    }

    // ---- Holidays --------------------------------------------------------------------------------

    [Fact]
    public void A_holiday_closes_one_location_and_leaves_the_other_open()
    {
        var dhaka = OpenDaily("Dhaka", "Asia/Dhaka");
        var london = OpenDaily("London", "Europe/London");

        dhaka.AddHoliday(VictoryDay, "Victory Day", closed: null, Now);

        Assert.Empty(dhaka.OpeningHoursOn(VictoryDay));
        Assert.Equal([new LocalTimeRange(new(10, 0), new(20, 0))], london.OpeningHoursOn(VictoryDay));
        Assert.NotEmpty(dhaka.OpeningHoursOn(VictoryDay.AddDays(1))); // that date only
        Assert.NotEmpty(dhaka.OpeningHoursOn(VictoryDay.AddDays(7))); // and not every Wednesday
    }

    [Fact]
    public void A_partial_holiday_takes_out_only_its_own_hours()
    {
        var location = OpenDaily("Dhaka", "Asia/Dhaka");

        location.AddHoliday(VictoryDay, "Parade", new LocalTimeRange(new(12, 0), new(15, 0)), Now);

        Assert.Equal(
            [new LocalTimeRange(new(10, 0), new(12, 0)), new LocalTimeRange(new(15, 0), new(20, 0))],
            location.OpeningHoursOn(VictoryDay));
    }

    [Fact]
    public void A_full_day_closure_cannot_be_doubled_up()
    {
        var location = OpenDaily("Dhaka", "Asia/Dhaka");
        location.AddHoliday(VictoryDay, "Victory Day", null, Now);

        var ex = Assert.Throws<DomainException>(() => location.AddHoliday(VictoryDay, "Again", new LocalTimeRange(new(9, 0), new(10, 0)), Now));
        Assert.Equal("holiday.duplicate", ex.Code);
    }

    // ---- Services --------------------------------------------------------------------------------

    [Fact]
    public void A_service_can_require_two_resource_types_with_quantities()
    {
        var laser = NewService();

        laser.RequireResources([(11, 1), (12, 2)]);
        Assert.Equal([(11L, 1), (12L, 2)], laser.ResourceTypes.Select(r => (r.ResourceTypeId, r.QuantityRequired)));

        laser.RequireResources([(12, 1), (13, 1)]);
        Assert.Equal([(12L, 1), (13L, 1)], laser.ResourceTypes.Select(r => (r.ResourceTypeId, r.QuantityRequired)));

        Assert.Equal("service.resource_duplicate", Assert.Throws<DomainException>(() => laser.RequireResources([(11, 1), (11, 1)])).Code);
        Assert.Equal("service.resource_quantity", Assert.Throws<DomainException>(() => laser.RequireResources([(11, 0)])).Code);
    }

    [Theory]
    [InlineData(DepositType.None, 5, false)]
    [InlineData(DepositType.Fixed, 0, false)]
    [InlineData(DepositType.Fixed, 600, true)]
    [InlineData(DepositType.Fixed, 601, false)] // more than the price
    [InlineData(DepositType.Percentage, 100, true)]
    [InlineData(DepositType.Percentage, 101, false)]
    public void A_deposit_makes_sense_for_its_type(DepositType type, int value, bool valid)
    {
        var details = NewService().Details with { DepositType = type, DepositValue = value };

        if (valid)
        {
            Assert.Equal(value, Service.Create(details, Now).DepositValue);
        }
        else
        {
            Assert.Equal("service.deposit", Assert.Throws<DomainException>(() => Service.Create(details, Now)).Code);
        }
    }

    [Fact]
    public void A_senior_stylist_takes_longer_and_charges_more()
    {
        var haircut = NewService();
        var senior = StaffMember.Create(new StaffDetails("Nadia"), Now);
        senior.SetServices([new ServiceAssignment(1, DurationOverrideMinutes: 45, PriceOverride: 900)]);
        var junior = StaffMember.Create(new StaffDetails("Rima"), Now);
        junior.SetServices([new ServiceAssignment(1)]);

        Assert.Equal(new ServiceTerms(45, 5, 10, 900), ServiceTerms.For(haircut, null, senior.Services.Single()));
        Assert.Equal(new ServiceTerms(30, 5, 10, 600), ServiceTerms.For(haircut, null, junior.Services.Single()));
    }

    [Fact]
    public void A_variant_sets_the_duration_and_price_and_must_be_chosen()
    {
        var haircut = NewService();
        haircut.AddVariant("Long", 45, 900, 0, Now);
        var assignment = StaffMember.Create(new StaffDetails("Nadia"), Now);
        assignment.SetServices([new ServiceAssignment(1, 60, 1200, [new VariantOverride(0, 75, null)])]); // unsaved variant: id 0

        // The override for this variant wins; its price has none, so it stays the variant's, not the service-level 1200.
        Assert.Equal(new ServiceTerms(75, 5, 10, 900), ServiceTerms.For(haircut, 0, assignment.Services.Single()));
        Assert.Equal(new ServiceTerms(45, 5, 10, 900), ServiceTerms.For(haircut, 0, null));
        Assert.Equal("service.variant_required", Assert.Throws<DomainException>(() => ServiceTerms.For(haircut, null, null)).Code);
        Assert.Equal("variant.name_taken", Assert.Throws<DomainException>(() => haircut.AddVariant("long", 50, 1, 1, Now)).Code);
    }

    // ---- Breaks and time off ---------------------------------------------------------------------

    [Fact]
    public void Breaks_apply_weekly_or_once()
    {
        var prayer = StaffBreak.Recurring(1, DayOfWeek.Friday, new(13, 0), new(14, 0), "Friday prayer", Now);
        var dentist = StaffBreak.OneOff(1, new DateOnly(2026, 12, 11), new(9, 0), new(10, 0), "Dentist", Now);

        Assert.True(prayer.AppliesOn(new DateOnly(2026, 12, 11)));
        Assert.True(prayer.AppliesOn(new DateOnly(2026, 12, 18)));
        Assert.False(prayer.AppliesOn(new DateOnly(2026, 12, 12)));
        Assert.True(dentist.AppliesOn(new DateOnly(2026, 12, 11)));
        Assert.False(dentist.AppliesOn(new DateOnly(2026, 12, 18)));
    }

    [Fact]
    public void Time_off_is_a_range_of_whole_local_days_or_part_of_them()
    {
        var week = StaffTimeOff.Create(1, new(2026, 12, 14), new(2026, 12, 18), null, "Holiday", requiresApproval: false, Now);
        Assert.Equal((new DateTime(2026, 12, 14), new DateTime(2026, 12, 19)), (week.StartDateTimeLocal, week.EndDateTimeLocal));
        Assert.Equal((new DateOnly(2026, 12, 14), new DateOnly(2026, 12, 18)), (week.FirstDay, week.LastDay));
        Assert.Equal(DateTimeKind.Unspecified, week.StartDateTimeLocal.Kind); // a wall-clock reading, not an instant
        Assert.True(week.BlocksCalendar);

        var afternoon = StaffTimeOff.Create(1, new(2026, 12, 14), new(2026, 12, 14), (new(13, 0), new(17, 0)), null, requiresApproval: false, Now);
        Assert.False(afternoon.IsAllDay);
        Assert.Equal(new DateTime(2026, 12, 14, 13, 0, 0), afternoon.StartDateTimeLocal);

        Assert.Equal("time_off.order", Assert.Throws<DomainException>(() =>
            StaffTimeOff.Create(1, new(2026, 12, 14), new(2026, 12, 13), null, null, false, Now)).Code);
    }

    [Fact]
    public void Requested_time_off_blocks_nothing_until_it_is_approved_and_is_decided_once()
    {
        var request = StaffTimeOff.Create(1, new(2026, 12, 14), new(2026, 12, 14), null, null, requiresApproval: true, Now);
        Assert.False(request.BlocksCalendar);

        request.Approve(7, "Enjoy");

        Assert.True(request.BlocksCalendar);
        Assert.Equal(7, request.ApprovedById);
        Assert.Equal("time_off.already_decided", Assert.Throws<DomainException>(() => request.Reject(7, null)).Code);
    }

    // ---- Policies and intake fields --------------------------------------------------------------

    [Fact]
    public void A_location_without_its_own_policy_falls_back_to_the_business_default()
    {
        var business = BookingPolicy.CreateDefault(60, 60, 15, 24);
        var own = BookingPolicy.Create(2, business.Rules with { MinLeadTimeMinutes = 120, SlotMode = SlotMode.BackToBack });

        Assert.Same(business, BookingPolicy.InForceAt(1, [business, own]));
        Assert.Same(own, BookingPolicy.InForceAt(2, [business, own]));
        Assert.Null(BookingPolicy.InForceAt(1, [own])); // another location's policy is never borrowed
    }

    [Fact]
    public void Only_a_select_field_has_options()
    {
        var select = CustomField.Create(null, "Hair type", CustomFieldType.Select, [" Straight ", "Curly"], true, 0, Now);
        Assert.Equal(["Straight", "Curly"], select.Options);

        Assert.Equal("custom_field.options", Assert.Throws<DomainException>(() =>
            CustomField.Create(1, "Date of birth", CustomFieldType.Date, ["x"], true, 0, Now)).Code);
        Assert.Equal("custom_field.options", Assert.Throws<DomainException>(() =>
            CustomField.Create(1, "Hair type", CustomFieldType.Select, [], true, 0, Now)).Code);
    }

    private static Location OpenDaily(string name, string zone)
    {
        var location = Location.Create(name, zone, null, Now);
        location.SetWeeklyHours(Enum.GetValues<DayOfWeek>().Select(d => (d, new TimeOnly(10, 0), new TimeOnly(20, 0))));
        return location;
    }

    private static Service NewService() =>
        Service.Create(new ServiceDetails { Name = "Haircut", DurationMinutes = 30, BufferBeforeMinutes = 5, BufferAfterMinutes = 10, Price = 600 }, Now);
}
