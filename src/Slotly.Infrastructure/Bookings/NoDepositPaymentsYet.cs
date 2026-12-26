using Slotly.Application.Bookings;

namespace Slotly.Infrastructure.Bookings;

/// <summary>
/// STUB until phase 10 brings a payment provider. A booking with a deposit stays Pending, holding its time, until staff
/// record the deposit as received or cancel the booking. Nothing expires it yet: that needs the job runner (phase 8).
/// </summary>
public sealed class NoDepositPaymentsYet : IDepositPayments
{
    public Task<string?> RequestAsync(string bookingId, decimal amount, CancellationToken ct) => Task.FromResult<string?>(null);
}
