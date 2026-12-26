using Slotly.Application.Bookings;
using Slotly.Domain.Scheduling;

namespace Slotly.Application.Scheduling;

// Requests and views of the scheduling configuration (FR-3, spec §3.2).
//
//  - Every id is a public id. Internal keys never leave the API.
//  - Times are "HH:mm" strings: LOCAL wall-clock time at the location, with no offset (BR-05).
//  - On update, an omitted (null) field keeps its value and an empty string clears an optional one. Lists,
//    where given, replace the whole list.

// ---- Locations ---------------------------------------------------------------------------------

public sealed record OpeningHoursRequest(DayOfWeek Day, string? Open, string? Close, bool IsClosed = false);

public sealed record SaveLocationRequest(
    string? Name = null,
    string? TimeZoneId = null,
    string? AddressLine1 = null,
    string? AddressLine2 = null,
    string? City = null,
    string? Phone = null,
    decimal? Latitude = null,
    decimal? Longitude = null,
    int? DisplayOrder = null);

public sealed record SetHoursRequest(IReadOnlyList<OpeningHoursRequest>? Hours);

/// <summary>No times = closed all day. Both times = closed only between them.</summary>
public sealed record AddHolidayRequest(DateOnly? Date, string? Name, string? StartTime = null, string? EndTime = null);

public sealed record OpeningHoursView(DayOfWeek Day, string? Open, string? Close, bool IsClosed);

public sealed record HolidayView(string Id, DateOnly Date, string Name, bool IsFullDay, string? StartTime, string? EndTime);

public sealed record LocationView(
    string Id,
    string Name,
    string TimeZoneId,
    string? AddressLine1,
    string? AddressLine2,
    string? City,
    string? Phone,
    decimal? Latitude,
    decimal? Longitude,
    bool IsActive,
    int DisplayOrder,
    IReadOnlyList<OpeningHoursView> Hours,
    IReadOnlyList<HolidayView> Holidays);

// ---- Booking policies --------------------------------------------------------------------------

public sealed record SavePolicyRequest(
    int? MinLeadTimeMinutes = null,
    int? MaxHorizonDays = null,
    string? SameDayCutoffTime = null,
    int? SlotGranularityMinutes = null,
    SlotMode? SlotMode = null,
    int? FreeCancellationHours = null,
    FeeType? LateCancellationFeeType = null,
    decimal? LateCancellationFeeValue = null,
    decimal? NoShowFeeValue = null,
    bool? AllowOnlineReschedule = null,
    AnyStaffStrategy? AnyStaffStrategy = null);

/// <param name="IsBusinessDefault">True when these are the business-wide rules, including at a location that has none of its own.</param>
public sealed record PolicyView(
    bool IsBusinessDefault,
    int MinLeadTimeMinutes,
    int MaxHorizonDays,
    string? SameDayCutoffTime,
    int SlotGranularityMinutes,
    SlotMode SlotMode,
    int FreeCancellationHours,
    FeeType LateCancellationFeeType,
    decimal LateCancellationFeeValue,
    decimal NoShowFeeValue,
    bool AllowOnlineReschedule,
    AnyStaffStrategy AnyStaffStrategy);

// ---- Services ----------------------------------------------------------------------------------

public sealed record SaveCategoryRequest(string? Name = null, int? DisplayOrder = null, bool? IsActive = null);

public sealed record CategoryView(string Id, string Name, int DisplayOrder, bool IsActive);

/// <param name="LocationIds">Omitted on create = offered at every active location.</param>
public sealed record SaveServiceRequest(
    string? Name = null,
    string? CategoryId = null,
    string? Description = null,
    int? DurationMinutes = null,
    int? BufferBeforeMinutes = null,
    int? BufferAfterMinutes = null,
    decimal? Price = null,
    DepositType? DepositType = null,
    decimal? DepositValue = null,
    int? Capacity = null,
    string? ColorHex = null,
    DeliveryMode? DeliveryMode = null,
    bool? IsBookableOnline = null,
    int? DisplayOrder = null,
    IReadOnlyList<string>? LocationIds = null);

public sealed record SaveVariantRequest(string? Name = null, int? DurationMinutes = null, decimal? Price = null, int? DisplayOrder = null, bool? IsActive = null);

public sealed record RequiredResourceRequest(string? ResourceTypeId, int Quantity = 1);

public sealed record SetRequiredResourcesRequest(IReadOnlyList<RequiredResourceRequest>? ResourceTypes);

public sealed record VariantView(string Id, string Name, int DurationMinutes, decimal Price, int DisplayOrder, bool IsActive);

public sealed record RequiredResourceView(string ResourceTypeId, string Name, int Quantity);

/// <param name="TotalBlockMinutes">Buffers included: what a booking really takes out of the day (BR-02).</param>
public sealed record ServiceView(
    string Id,
    string? CategoryId,
    string Name,
    string? Description,
    int DurationMinutes,
    int BufferBeforeMinutes,
    int BufferAfterMinutes,
    int TotalBlockMinutes,
    decimal Price,
    DepositType DepositType,
    decimal DepositValue,
    int Capacity,
    string ColorHex,
    DeliveryMode DeliveryMode,
    bool IsBookableOnline,
    bool IsActive,
    int DisplayOrder,
    IReadOnlyList<string> LocationIds,
    IReadOnlyList<VariantView> Variants,
    IReadOnlyList<RequiredResourceView> ResourceTypes);

// ---- Custom intake fields ----------------------------------------------------------------------

/// <param name="ServiceId">Read on create only. Omitted = asked for every service.</param>
public sealed record SaveCustomFieldRequest(
    string? ServiceId = null,
    string? Label = null,
    CustomFieldType? FieldType = null,
    IReadOnlyList<string>? Options = null,
    bool? IsRequired = null,
    int? DisplayOrder = null);

public sealed record CustomFieldView(
    string Id, string? ServiceId, string Label, CustomFieldType FieldType, IReadOnlyList<string> Options, bool IsRequired, int DisplayOrder);

// ---- Resources ---------------------------------------------------------------------------------

public sealed record SaveResourceTypeRequest(string? Name = null, bool? IsActive = null);

public sealed record ResourceTypeView(string Id, string Name, bool IsActive);

/// <param name="ResourceTypeId">Read on create only, like <paramref name="LocationId"/>: a room does not become a chair.</param>
public sealed record SaveResourceRequest(string? Name = null, string? ResourceTypeId = null, string? LocationId = null, bool? IsActive = null);

public sealed record ResourceView(string Id, string Name, string ResourceTypeId, string LocationId, bool IsActive);

// ---- Staff -------------------------------------------------------------------------------------

public sealed record SaveStaffRequest(
    string? FirstName = null,
    string? LastName = null,
    string? DisplayName = null,
    string? Email = null,
    string? Phone = null,
    string? Bio = null,
    string? PrimaryLocationId = null,
    bool? IsBookableOnline = null,
    int? DisplayOrder = null);

public sealed record VariantTermsRequest(string? VariantId, int? DurationMinutes = null, decimal? Price = null);

/// <summary>Null duration or price = the service's own. For a service with variants, set them per variant.</summary>
public sealed record StaffServiceRequest(
    string? ServiceId, int? DurationMinutes = null, decimal? Price = null, IReadOnlyList<VariantTermsRequest>? Variants = null);

public sealed record SetStaffServicesRequest(IReadOnlyList<StaffServiceRequest>? Services);

/// <param name="UserId">Null = remove the link; the person stays bookable.</param>
public sealed record LinkLoginRequest(string? UserId);

public sealed record VariantTermsView(string VariantId, int? DurationMinutes, decimal? Price);

public sealed record StaffServiceView(string ServiceId, int? DurationMinutes, decimal? Price, IReadOnlyList<VariantTermsView> Variants);

/// <param name="HasLogin">False is normal: a stylist may be bookable without an account (FR-3.4).</param>
public sealed record StaffView(
    string Id,
    string FirstName,
    string LastName,
    string DisplayName,
    string? Email,
    string? Phone,
    string? Bio,
    string? PrimaryLocationId,
    bool IsBookableOnline,
    bool IsActive,
    bool HasLogin,
    int DisplayOrder,
    IReadOnlyList<StaffServiceView> Services);

/// <summary>Deactivated, or refused with every booking that stands in the way (BR-14).</summary>
public sealed record StaffDeactivation(bool Deactivated, string DisplayName, IReadOnlyList<AffectedBooking> FutureBookings);

// ---- Schedules, breaks, time off ---------------------------------------------------------------

public sealed record WorkingBlockRequest(DayOfWeek Day, string? Start, string? End);

/// <param name="EffectiveFrom">Omitted = today at the location. Never earlier: the past is not rewritten.</param>
/// <param name="EffectiveTo">Omitted = open-ended. Given = temporary, and the current pattern resumes afterwards.</param>
/// <param name="Blocks">The whole weekly pattern at this location. Empty = does not work there in that period.</param>
/// <param name="AcknowledgedBookingIds">
/// The bookings the person saving has been shown as falling outside the new hours. Any other such booking refuses the change.
/// </param>
public sealed record ChangeScheduleRequest(
    string? LocationId,
    DateOnly? EffectiveFrom,
    DateOnly? EffectiveTo,
    IReadOnlyList<WorkingBlockRequest>? Blocks,
    IReadOnlyList<string>? AcknowledgedBookingIds = null);

/// <summary>Saved, or refused with every booking that would fall outside the new hours (§4.5). Bookings are never changed.</summary>
public sealed record ScheduleChange(
    bool Saved, string DisplayName, IReadOnlyList<WorkingBlockView> Blocks, IReadOnlyList<AffectedBooking> OutsideNewHours);

public sealed record WorkingBlockView(string LocationId, DayOfWeek Day, string Start, string End, DateOnly EffectiveFrom, DateOnly? EffectiveTo);

/// <summary><paramref name="Days"/> for a break that repeats weekly (all seven for "daily"), or <paramref name="Date"/> for a one-off.</summary>
public sealed record AddBreakRequest(string? Name, string? Start, string? End, IReadOnlyList<DayOfWeek>? Days = null, DateOnly? Date = null);

public sealed record BreakView(string Id, string Name, string Start, string End, bool IsRecurring, DayOfWeek? Day, DateOnly? Date);

/// <param name="EndDate">The last day off, inclusive. Omitted = the same day.</param>
/// <param name="StartTime">Omitted, with <paramref name="EndTime"/>, = all day.</param>
public sealed record AddTimeOffRequest(DateOnly? StartDate, DateOnly? EndDate = null, string? StartTime = null, string? EndTime = null, string? Reason = null);

public sealed record DecideTimeOffRequest(string? Notes = null);

/// <param name="Reason">Shown to the person themself and to whoever manages staff. Null for everyone else, who only need to know they are away.</param>
public sealed record TimeOffView(
    string Id,
    string StaffId,
    DateOnly StartDate,
    DateOnly EndDate,
    string? StartTime,
    string? EndTime,
    bool IsAllDay,
    TimeOffStatus Status,
    string? Reason,
    string? Notes);

/// <summary>Whether time off a staff member asks for waits for a manager. On until switched off.</summary>
public sealed record TimeOffSettings(bool RequiresApproval);
