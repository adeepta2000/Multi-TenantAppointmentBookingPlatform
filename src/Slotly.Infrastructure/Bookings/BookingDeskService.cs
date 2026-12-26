using Microsoft.EntityFrameworkCore;
using Slotly.Application.Bookings;
using Slotly.Application.Common;
using Slotly.Domain.Bookings;
using Slotly.Infrastructure.Persistence;

namespace Slotly.Infrastructure.Bookings;

/// <summary>What happens to a booking after it is made, other than moving it: every step of the state machine (FR-6.1, FR-6.6).</summary>
public sealed class BookingDeskService(SlotlyDbContext db, BookingReader reader, TimeProvider clock)
{
    public async Task<Result<BookingView>> GetAsync(string id, CancellationToken ct) =>
        await reader.FindAsync(id, ct) is { } booking
            ? Result<BookingView>.Ok(await reader.ViewAsync(booking.Id, ct))
            : Result<BookingView>.NotFound();

    public async Task<Result<BookingView>> ApplyAsync(string id, BookingAction action, string? reason, CancellationToken ct)
    {
        if (await reader.FindAsync(id, ct) is not { } booking)
        {
            return Result<BookingView>.NotFound();
        }

        if (Refuse<BookingView>(booking, action) is { } refusal)
        {
            return refusal;
        }

        await SaveAsync(booking, action, reader.ActorId, reason, ct);
        return Result<BookingView>.Ok(await reader.ViewAsync(booking.Id, ct));
    }

    public async Task<Result<CancellationOutcome>> CancelAsync(string id, string? reason, CancellationToken ct) =>
        await reader.FindAsync(id, ct) is { } booking
            ? await CancelAsync(booking, reader.ActorId, reason, ct)
            : Result<CancellationOutcome>.NotFound();

    public async Task<Result<CustomerBookingView>> GetByTokenAsync(string? manageToken, CancellationToken ct) =>
        await reader.FindByTokenAsync(manageToken, ct) is { } booking
            ? Result<CustomerBookingView>.Ok(await reader.CustomerViewAsync(booking, ct))
            : Result<CustomerBookingView>.NotFound();

    public async Task<Result<CancellationOutcome>> CancelByTokenAsync(string? manageToken, string? reason, CancellationToken ct)
    {
        if (await reader.FindByTokenAsync(manageToken, ct) is not { } booking)
        {
            return Result<CancellationOutcome>.NotFound();
        }

        return booking.StartUtc <= clock.GetUtcNow().UtcDateTime
            ? Result<CancellationOutcome>.Conflict(BookingCodes.Started, BookingCodes.StartedMessage)
            : await CancelAsync(booking, actorId: null, reason, ct);
    }

    private async Task<Result<CancellationOutcome>> CancelAsync(Booking booking, long? actorId, string? reason, CancellationToken ct)
    {
        if (Refuse<CancellationOutcome>(booking, BookingAction.Cancel) is { } refusal)
        {
            return refusal;
        }

        // What is due is worked out here; no money moves until there is a payment provider (phase 10).
        var terms = booking.CancellationAt(clock.GetUtcNow().UtcDateTime);
        await SaveAsync(booking, BookingAction.Cancel, actorId, reason, ct);
        return Result<CancellationOutcome>.Ok(new CancellationOutcome(await reader.CustomerViewAsync(booking, ct), terms.IsFree, terms.Fee, terms.RefundDue));
    }

    /// <summary>Two people changing one booking at once: its RowVersion lets the first through and the second gets a 409.</summary>
    private async Task SaveAsync(Booking booking, BookingAction action, long? actorId, string? reason, CancellationToken ct)
    {
        booking.Apply(action, actorId, clock.GetUtcNow().UtcDateTime, reason);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.SaveChangesAsync(ct);

        var customer = db.Customers.Where(c => c.Id == booking.CustomerId);
        if (action == BookingAction.MarkNoShow)
        {
            await customer.ExecuteUpdateAsync(s => s.SetProperty(c => c.NoShowCount, c => c.NoShowCount + 1), ct);
        }
        else if (action == BookingAction.Complete)
        {
            var visit = booking.StartUtc;
            await customer.ExecuteUpdateAsync(
                s => s.SetProperty(c => c.CompletedBookings, c => c.CompletedBookings + 1)
                    .SetProperty(c => c.LastVisitAtUtc, c => c.LastVisitAtUtc > visit ? c.LastVisitAtUtc : visit), ct);
        }

        await transaction.CommitAsync(CancellationToken.None);
    }

    internal static Result<T>? Refuse<T>(Booking booking, BookingAction action) =>
        BookingStateMachine.Allows(booking.Status, action)
            ? null
            : Result<T>.Conflict(BookingStateMachine.TransitionCode, BookingStateMachine.Refusal(booking.Status, action));
}
