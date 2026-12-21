namespace Slotly.Domain.Tenancy;

// Enums are stored as TINYINT, hence the byte underlying type. Values are explicit and never renumbered.

public enum BusinessType : byte
{
    Salon = 1,
    Clinic = 2,
    Tutor = 3,
    Consultant = 4,
    Other = 5,
}

public enum TenantStatus : byte
{
    Trial = 1,
    Active = 2,
    PastDue = 3,
    Suspended = 4,
    Cancelled = 5,
    Deleted = 6,
}

public enum BookingPageStyle : byte
{
    Clean = 1,
    Warm = 2,
    Clinical = 3,
}

public enum SslStatus : byte
{
    Pending = 1,
    Provisioning = 2,
    Active = 3,
    Failed = 4,
}

public enum SettingDataType : byte
{
    String = 1,
    Integer = 2,
    Decimal = 3,
    Boolean = 4,
    Json = 5,
}

/// <summary>How the dashboard and booking page show times of day (FR-1.4).</summary>
public enum TimeFormat : byte
{
    TwelveHour = 1,
    TwentyFourHour = 2,
}

/// <summary>How the dashboard and booking page show dates (FR-1.4). The order of day, month and year.</summary>
public enum DateFormat : byte
{
    DayMonthYear = 1,
    MonthDayYear = 2,
    YearMonthDay = 3,
}
