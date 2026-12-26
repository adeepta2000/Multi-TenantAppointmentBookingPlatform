using Slotly.Api.Errors;
using Slotly.Api.Security;
using Slotly.Api.Tenancy;
using Slotly.Application.Scheduling;
using Slotly.Domain.Identity;
using Slotly.Domain.Scheduling;
using Slotly.Infrastructure.Scheduling;

namespace Slotly.Api.Scheduling;

/// <summary>
/// Staff, what they perform, and when they work (FR-3.4 to FR-3.8). Reads follow the caller's calendar scope
/// (FR-9.6): the Staff role sees itself only. Changes need <c>staff.manage</c>, except that anyone may
/// request time off for themselves. An id outside the scope, or from another tenant, is not found (404).
/// </summary>
public static class StaffEndpoints
{
    public const string FutureBookingsCode = "staff.future_bookings";
    public const string OutsideNewHoursCode = "schedule.bookings_outside";

    public static IEndpointRouteBuilder MapStaffEndpoints(this IEndpointRouteBuilder app)
    {
        var read = app.MapGroup("/api").RequireTenant().RequireAuthorization(SlotlyPolicies.TenantUser).WithTags("Staff");
        var write = app.MapGroup("/api").RequireTenant().RequirePermission(Permissions.StaffManage).WithTags("Staff");

        read.MapGet("/staff", (StaffDirectoryService staff, CancellationToken ct) => staff.ListAsync(ct));
        read.MapGet("/staff/{id}", (string id, StaffDirectoryService staff, CancellationToken ct) => staff.GetAsync(id, ct).ToOkAsync());

        write.MapPost("/staff", (SaveStaffRequest body, StaffDirectoryService staff, CancellationToken ct) => staff.SaveAsync(null, body, ct).ToCreatedAsync())
            .WithSummary("Add a bookable person. They need no account (FR-3.4).");
        write.MapPut("/staff/{id}", (string id, SaveStaffRequest body, StaffDirectoryService staff, CancellationToken ct) => staff.SaveAsync(id, body, ct).ToOkAsync());
        write.MapPut("/staff/{id}/services", (string id, SetStaffServicesRequest body, StaffDirectoryService staff, CancellationToken ct) =>
                staff.SetServicesAsync(id, body, ct).ToOkAsync())
            .WithSummary("Set every service this person performs, with their own duration and price where they differ (FR-3.5).");

        // A link decides whose bookings a login may see (FR-9.6), so it is managed by whoever manages logins.
        app.MapPut("/api/staff/{id}/login", (string id, LinkLoginRequest body, StaffDirectoryService staff, CancellationToken ct) =>
                staff.LinkLoginAsync(id, body.UserId, ct).ToOkAsync())
            .RequireTenant().RequirePermission(Permissions.UsersManage).WithTags("Staff")
            .WithSummary("Link a login to this person, or with a null userId remove the link. They stay bookable either way.");

        // BR-14
        write.MapGet("/staff/{id}/future-bookings", (string id, StaffDirectoryService staff, CancellationToken ct) => staff.ListFutureBookingsAsync(id, ct).ToOkAsync())
            .WithSummary("The bookings that would block deactivating this person.");
        write.MapPost("/staff/{id}/deactivate", DeactivateAsync)
            .Destructive()
            .WithSummary("Take a person off the calendar. While they have future bookings: 409, every one of them listed, and nothing changed (BR-14).");
        write.MapPost("/staff/{id}/activate", (string id, StaffDirectoryService staff, CancellationToken ct) => staff.ActivateAsync(id, ct).ToOkAsync());

        // Weekly schedule
        read.MapGet("/staff/{id}/schedule", (string id, DateOnly? on, StaffScheduleService schedules, CancellationToken ct) => schedules.GetScheduleAsync(id, on, ct).ToOkAsync())
            .WithSummary("Working blocks, past and planned. With ?on=yyyy-MM-dd, the weekly pattern in force on that date.");
        write.MapPost("/staff/{id}/schedule/check", (string id, ChangeScheduleRequest body, StaffScheduleService schedules, CancellationToken ct) =>
                schedules.CheckScheduleAsync(id, body, ct).ToOkAsync())
            .WithSummary("The bookings a schedule change would leave outside the new hours. Changes nothing.");
        write.MapPut("/staff/{id}/schedule", ChangeScheduleAsync)
            .WithSummary("Change the weekly pattern at one location from a date on. Earlier dates keep the hours they had (FR-3.6). While bookings fall outside the new hours and are not acknowledged by id: 409, every one of them listed, and nothing changed.");

        // Breaks
        read.MapGet("/staff/{id}/breaks", (string id, StaffScheduleService schedules, CancellationToken ct) => schedules.ListBreaksAsync(id, ct).ToOkAsync());
        write.MapPost("/staff/{id}/breaks", (string id, AddBreakRequest body, StaffScheduleService schedules, CancellationToken ct) =>
                schedules.AddBreakAsync(id, body, ct).ToCreatedAsync())
            .WithSummary("Add a break that repeats on the given weekdays, or happens once on a date.");
        write.MapDelete("/staff/{id}/breaks/{breakId}", (string id, string breakId, StaffScheduleService schedules, CancellationToken ct) =>
            schedules.RemoveBreakAsync(id, breakId, ct).ToNoContentAsync());

        // Time off
        read.MapGet("/time-off", (TimeOffStatus? status, StaffScheduleService schedules, CancellationToken ct) => schedules.ListTimeOffAsync(status, ct));
        read.MapPost("/staff/{id}/time-off", (string id, AddTimeOffRequest body, StaffScheduleService schedules, CancellationToken ct) =>
                schedules.AddTimeOffAsync(id, body, ct).ToCreatedAsync())
            .WithSummary("Enter time off (approved at once) as a manager, or request your own.");
        write.MapPost("/time-off/{id}/approve", (string id, DecideTimeOffRequest body, StaffScheduleService schedules, CancellationToken ct) =>
            schedules.DecideTimeOffAsync(id, approve: true, body.Notes, ct).ToOkAsync());
        write.MapPost("/time-off/{id}/reject", (string id, DecideTimeOffRequest body, StaffScheduleService schedules, CancellationToken ct) =>
            schedules.DecideTimeOffAsync(id, approve: false, body.Notes, ct).ToOkAsync());
        read.MapDelete("/time-off/{id}", (string id, StaffScheduleService schedules, CancellationToken ct) => schedules.RemoveTimeOffAsync(id, ct).ToNoContentAsync());
        read.MapGet("/time-off/settings", (StaffScheduleService schedules, CancellationToken ct) => schedules.GetTimeOffSettingsAsync(ct));
        write.MapPut("/time-off/settings", (TimeOffSettings body, StaffScheduleService schedules, CancellationToken ct) => schedules.SaveTimeOffSettingsAsync(body, ct))
            .WithSummary("Whether time off that staff ask for waits for a manager.");

        return app;
    }

    private static async Task<IResult> ChangeScheduleAsync(string id, ChangeScheduleRequest body, StaffScheduleService schedules, CancellationToken ct)
    {
        var result = await schedules.ChangeScheduleAsync(id, body, ct);
        if (!result.IsOk)
        {
            return ApiProblems.From(result);
        }

        var outcome = result.Value!;
        if (outcome.Saved)
        {
            return TypedResults.Ok(outcome.Blocks);
        }

        var count = outcome.OutsideNewHours.Count;
        return ApiProblems.Problem(
            StatusCodes.Status409Conflict,
            "Conflict",
            OutsideNewHoursCode,
            $"{count} booking{(count == 1 ? " falls" : "s fall")} outside {outcome.DisplayName}'s new hours, listed here. Review {(count == 1 ? "it" : "them")}, then save again. Nothing was changed.",
            ("bookings", outcome.OutsideNewHours));
    }

    private static async Task<IResult> DeactivateAsync(string id, StaffDirectoryService staff, CancellationToken ct)
    {
        var result = await staff.DeactivateAsync(id, ct);
        if (!result.IsOk)
        {
            return ApiProblems.From(result);
        }

        var outcome = result.Value!;
        if (outcome.Deactivated)
        {
            return TypedResults.NoContent();
        }

        var count = outcome.FutureBookings.Count;
        return ApiProblems.Problem(
            StatusCodes.Status409Conflict,
            "Conflict",
            FutureBookingsCode,
            $"{outcome.DisplayName} still has {count} future booking{(count == 1 ? string.Empty : "s")}, listed here. Reassign or cancel each one, then try again. Nothing was changed.",
            ("bookings", outcome.FutureBookings));
    }
}
