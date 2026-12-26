using Microsoft.AspNetCore.Mvc;
using Slotly.Api.Errors;
using Slotly.Api.Scheduling;
using Slotly.Api.Security;
using Slotly.Api.Tenancy;
using Slotly.Application.Abstractions.Identity;
using Slotly.Application.Bookings;
using Slotly.Application.Common;
using Slotly.Domain.Bookings;
using Slotly.Domain.Identity;
using Slotly.Infrastructure.Bookings;

namespace Slotly.Api.Bookings;

/// <param name="StaffId">Null = anybody who is free.</param>
/// <param name="IsWidget">Sent by the embedded widget, so the business can see where its bookings come from (FR-5.8).</param>
public sealed record PublicBookingRequest(
    string? LocationId,
    string? ServiceId,
    string? VariantId,
    string? StaffId,
    DateTime? StartUtc,
    CustomerDetails? Customer,
    string? Note = null,
    IReadOnlyList<IntakeAnswer>? Answers = null,
    bool IsWidget = false);

/// <param name="ManageToken">For the customer's own link. Shown once: only its hash is stored (FR-5.7).</param>
/// <param name="PaymentUrl">Where to pay the deposit, when the booking is Pending and can be paid online.</param>
public sealed record PublicBookingResponse(CustomerBookingView Booking, string ManageToken, string? PaymentUrl);

/// <param name="Source">Dashboard, Phone or WalkIn.</param>
/// <param name="StartUtc">May be left out for a walk-in: now.</param>
public sealed record DashboardBookingRequest(
    BookingSource Source,
    string? LocationId,
    string? ServiceId,
    string? VariantId,
    string? StaffId,
    DateTime? StartUtc,
    CustomerDetails? Customer,
    string? CustomerNote = null,
    string? StaffNote = null,
    IReadOnlyList<IntakeAnswer>? Answers = null,
    bool WaiveDeposit = false);

public sealed record BookingReasonRequest(string? Reason = null);

/// <summary>
/// Bookings (FR-5, FR-6). A time that cannot be had is a 409 that names the reason and lists the nearest times that are
/// free. Everything is under the resolved tenant's filter; another tenant's id is a 404.
/// </summary>
public static class BookingEndpoints
{
    /// <summary>A header and not part of the URL: URLs end up in logs and in the browser history.</summary>
    public const string ManageTokenHeader = "X-Booking-Token";

    public static IEndpointRouteBuilder MapBookingEndpoints(this IEndpointRouteBuilder app)
    {
        MapPublic(app.MapGroup("/api/public/bookings").RequireTenant().AllowAnonymous().WithTags("Public booking"));

        var read = app.MapGroup("/api/bookings").RequireTenant().RequireAuthorization(SlotlyPolicies.TenantUser).WithTags("Bookings");
        read.MapGet("/{id}", (string id, BookingDeskService desk, CancellationToken ct) => desk.GetAsync(id, ct).ToOkAsync());

        MapDashboard(app.MapGroup("/api/bookings").RequireTenant().RequirePermission(Permissions.BookingsManage).WithTags("Bookings"));
        return app;
    }

    private static void MapPublic(RouteGroupBuilder group)
    {
        group.MapPost("/", async (PublicBookingRequest body, ICurrentUser user, BookingService bookings, CancellationToken ct) =>
            {
                var source = user.Kind == PrincipalKind.ApiKey ? BookingSource.Api : body.IsWidget ? BookingSource.Widget : BookingSource.Online;
                var result = await bookings.CreateAsync(
                    new CreateBooking(source, body.LocationId, body.ServiceId, body.VariantId, body.StaffId, body.StartUtc, body.Customer, body.Note, Answers: body.Answers), ct);
                return Respond(result, b => TypedResults.Created((string?)null, new PublicBookingResponse(b.ForCustomer!, b.ManageToken!, b.PaymentUrl)));
            })
            .WithSummary("Book a time, without an account. 409 when somebody else has it, with the nearest free times (FR-5.5).");

        group.MapGet("/manage", ([FromHeader(Name = ManageTokenHeader)] string? token, BookingDeskService desk, CancellationToken ct) =>
                desk.GetByTokenAsync(token, ct).ToOkAsync())
            .WithSummary("The customer's own booking, by the token of their link (FR-5.7).");
        group.MapPost("/manage/cancel", ([FromHeader(Name = ManageTokenHeader)] string? token, BookingReasonRequest body, BookingDeskService desk, CancellationToken ct) =>
            desk.CancelByTokenAsync(token, body.Reason, ct).ToOkAsync());
        group.MapPost("/manage/reschedule", async ([FromHeader(Name = ManageTokenHeader)] string? token, RescheduleBooking body, BookingService bookings, CancellationToken ct) =>
                Respond(await bookings.RescheduleByTokenAsync(token, body, ct), b => TypedResults.Ok(b.ForCustomer)))
            .WithSummary("Move the booking. The link stays good. If the new time cannot be had: 409, and the booking is as it was (BR-10).");
    }

    private static void MapDashboard(RouteGroupBuilder group)
    {
        group.MapPost("/", async (DashboardBookingRequest body, BookingService bookings, CancellationToken ct) =>
            {
                if (body.Source is not (BookingSource.Dashboard or BookingSource.Phone or BookingSource.WalkIn))
                {
                    return ApiProblems.Problem(StatusCodes.Status400BadRequest, "Bad Request", "booking.source", "Staff make Dashboard, Phone and WalkIn bookings.");
                }

                var result = await bookings.CreateAsync(
                    new CreateBooking(
                        body.Source, body.LocationId, body.ServiceId, body.VariantId, body.StaffId, body.StartUtc, body.Customer, body.CustomerNote,
                        body.StaffNote, body.Answers, body.WaiveDeposit), ct);
                return Respond(result, b => TypedResults.Created((string?)null, b.Booking));
            })
            .WithSummary("Book for a customer. Free of the lead time and the same-day cutoff (BR-08); a walk-in is free of the opening hours too (FR-6.5).");

        group.MapPost("/{id}/reschedule", async (string id, RescheduleBooking body, BookingService bookings, CancellationToken ct) =>
                Respond(await bookings.RescheduleAsync(id, body, ct), b => TypedResults.Ok(b.Booking)))
            .WithSummary("Move the booking, to another person too. If the new time cannot be had: 409, and the booking is as it was (BR-10).");

        group.MapPost("/{id}/cancel", (string id, BookingReasonRequest body, BookingDeskService desk, CancellationToken ct) => desk.CancelAsync(id, body.Reason, ct).ToOkAsync())
            .Destructive();

        foreach (var (path, action) in new[]
                 {
                     ("deposit-received", BookingAction.PayDeposit),
                     ("check-in", BookingAction.CheckIn),
                     ("start", BookingAction.Start),
                     ("complete", BookingAction.Complete),
                     ("no-show", BookingAction.MarkNoShow),
                 })
        {
            group.MapPost($"/{{id}}/{path}", (string id, BookingReasonRequest body, BookingDeskService desk, CancellationToken ct) =>
                desk.ApplyAsync(id, action, body.Reason, ct).ToOkAsync());
        }
    }

    private static IResult Respond(Result<BookingOutcome> result, Func<BookingOutcome, IResult> booked)
    {
        if (!result.IsOk)
        {
            return ApiProblems.From(result);
        }

        return result.Value!.Refusal is { } refusal
            ? ApiProblems.Problem(StatusCodes.Status409Conflict, "Conflict", refusal.Code, refusal.Message, ("alternatives", refusal.Alternatives))
            : booked(result.Value);
    }
}
