namespace Slotly.Domain.Scheduling.Availability;

/// <summary>
/// The time policies of FR-4.4 at one moment: which start times may be offered now. Kept apart from the search for
/// free time because it is the only part that depends on the clock: free time can be cached, this cannot.
/// </summary>
/// <param name="EarliestUtc">Inclusive.</param>
/// <param name="LatestUtc">Inclusive.</param>
/// <param name="ClosedDate">The local date whose same-day bookings have closed, if they have.</param>
public sealed record BookingWindow(DateTime EarliestUtc, DateTime LatestUtc, DateOnly? ClosedDate, LocationClock Clock)
{
    /// <summary>
    /// The lead time and the same-day cutoff both say how short the notice may be, and staff are free of both in
    /// the dashboard (BR-08). Nobody is offered the past or anything beyond the horizon.
    /// </summary>
    public static BookingWindow At(DateTimeOffset now, BookingRules policy, LocationClock clock, BookingChannel channel)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(clock);

        var utc = now.UtcDateTime;
        var local = clock.ToLocal(utc);
        var isPublic = channel == BookingChannel.Public;
        var closed = isPublic && policy.SameDayCutoffTime is { } cutoff && TimeOnly.FromDateTime(local) >= cutoff;

        return new BookingWindow(
            isPublic ? utc.AddMinutes(policy.MinLeadTimeMinutes) : utc,
            utc.AddDays(policy.MaxHorizonDays),
            closed ? DateOnly.FromDateTime(local) : null,
            clock);
    }

    public bool Allows(DateTime startUtc) =>
        startUtc >= EarliestUtc && startUtc <= LatestUtc && (ClosedDate is null || Clock.LocalDate(startUtc) != ClosedDate);
}
