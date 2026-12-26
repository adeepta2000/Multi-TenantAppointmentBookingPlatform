using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Slotly.Application.Abstractions.Identity;
using Slotly.Application.Bookings;
using Slotly.Application.Common;
using Slotly.Application.Scheduling;
using Slotly.Domain.Bookings;
using Slotly.Domain.Common;
using Slotly.Domain.Scheduling;
using Slotly.Domain.Scheduling.Availability;
using Slotly.Infrastructure.Persistence;
using Slotly.Infrastructure.Persistence.Configurations;
using Slotly.Infrastructure.Scheduling;
using Slotly.Infrastructure.Scheduling.Availability;

namespace Slotly.Infrastructure.Bookings;

/// <summary>
/// Making and moving bookings (FR-5, FR-6.3, FR-6.5). Both go in two steps. First everything is read and checked without
/// a lock, to give a good answer quickly: does the business offer this time, and to whom? Then, in a short transaction,
/// <see cref="SlotReservation"/> takes the lock and checks again. Only the second step prevents double booking (BR-03).
/// </summary>
public sealed class BookingService(
    SlotlyDbContext db,
    SlotReservation slots,
    AvailabilityInputLoader inputs,
    IAvailabilityQuery availability,
    BookingReader reader,
    IDepositPayments deposits,
    ICurrentUser user,
    TimeProvider clock)
{
    private const int AlternativeCount = 3;
    private const int AlternativeDays = 7;

    public async Task<Result<BookingOutcome>> CreateAsync(CreateBooking request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = clock.GetUtcNow();
        var isSelfService = request.Source.IsSelfService();
        var isWalkIn = request.Source == BookingSource.WalkIn;

        var location = await db.Locations.AsNoTracking().Where(l => l.IsActive).ByPublicIdAsync(request.LocationId, ct);
        var service = await db.Services.AsNoTracking().Include(s => s.Variants).Where(s => s.IsActive).ByPublicIdAsync(request.ServiceId, ct);
        if (location is null || service is null)
        {
            return Result<BookingOutcome>.NotFound();
        }

        var start = CheckedStart(isWalkIn ? request.StartUtc ?? WholeMinute(now.UtcDateTime) : request.StartUtc);
        var zone = new LocationClock(location.TimeZoneId);
        var date = zone.LocalDate(start);
        if (isWalkIn && date != zone.LocalDate(now.UtcDateTime))
        {
            throw new DomainException("booking.walk_in_today", "A walk-in is somebody who is here now. Book another day as a normal appointment.");
        }

        // Fresh from the database, not from the slot cache. Null: not offered at this location.
        var choice = new ServiceChoice(service.PublicId, request.VariantId);
        var loaded = await inputs.LoadAsync(location.PublicId, [choice], date, date, ct);
        if (loaded is null || (isSelfService && !loaded.IsBookableOnline))
        {
            return Result<BookingOutcome>.NotFound();
        }

        var staff = Candidates(loaded.Staff, request.StaffId, isSelfService);
        if (request.StaffId is not null && staff.Count == 0)
        {
            return Result<BookingOutcome>.NotFound();
        }

        var wanted = NewCustomer(request.Customer, location.TimeZoneId, now);
        var known = await db.Customers.AsNoTracking().SingleOrDefaultAsync(c => c.Phone == wanted.Phone, ct);
        if (isSelfService && known is { IsBlocked: true })
        {
            // FR-7.5. Does not say why, and staff can still book for them.
            return Result<BookingOutcome>.Conflict("booking.contact_business", "This booking can't be made online. Please contact the business directly.");
        }

        var answers = await ReadAnswersAsync(request.Answers, service.Id, mayBeBlank: !isSelfService, ct);
        var rules = BookingPolicy.InForceAt(location.Id, await db.BookingPolicies.AsNoTracking().ToListAsync(ct))?.Rules ?? loaded.Input.Policy;

        // FR-6.5: somebody at the desk is served by whoever the desk says, whatever the policies and the hours are.
        // That the person is not with someone else is still checked, inside the lock.
        BookingChannel? policies = isWalkIn ? null : isSelfService ? BookingChannel.Public : BookingChannel.Dashboard;
        var free = isWalkIn && request.StaffId is not null ? staff.Select(s => s.Id).ToList() : FreeAt(loaded.Input, staff, start, policies);
        var search = new AvailabilityRequest(
            location.PublicId, [choice], date, date.AddDays(AlternativeDays - 1), request.StaffId,
            Channel: isSelfService ? BookingChannel.Public : BookingChannel.Dashboard);
        if (free.Count == 0)
        {
            return await RefusedAsync(WhyNobodyIsFree(loaded.Input, staff, start, policies), start, search, ct);
        }

        var variant = service.Variants.SingleOrDefault(v => v.PublicId == request.VariantId);
        var assignments = await db.StaffServices.AsNoTracking().Include(a => a.VariantOverrides)
            .Where(a => a.ServiceId == service.Id && free.Contains(a.StaffMemberId)).ToDictionaryAsync(a => a.StaffMemberId, ct);
        var token = ManageToken.Create();
        var reference = await NewReferenceAsync(ct);
        var refused = SlotClaimStatus.StaffTaken;

        foreach (var staffId in await InOrderOfChoiceAsync(free, rules.AnyStaffStrategy, known?.PreferredStaffId, zone, date, ct))
        {
            var terms = ServiceTerms.For(service, variant?.Id, assignments[staffId]);
            var draft = new BookingDraft
            {
                Reference = reference,
                LocationId = location.Id,
                TimeZoneId = location.TimeZoneId,
                ServiceId = service.Id,
                ServiceVariantId = variant?.Id,
                ServiceName = variant is null ? service.Name : $"{service.Name} ({variant.Name})",
                StaffMemberId = staffId,
                StaffName = staff.Single(s => s.Id == staffId).Name,
                StartUtc = start,
                Terms = terms,
                DepositAmount = isWalkIn || (request.WaiveDeposit && !isSelfService) ? 0 : Booking.DepositFor(service, terms.Price),
                Rules = rules,
                Source = request.Source,
                CustomerNote = request.CustomerNote,
                StaffNote = isSelfService ? null : request.StaffNote,
                CustomFieldValuesJson = answers,
                ManageTokenHash = ManageToken.Hash(token),
            };
            var demand = new SlotDemand(
                staffId, service.Id, service.Capacity, start,
                Occupied(start, terms.DurationMinutes, terms.BufferBeforeMinutes, terms.BufferAfterMinutes), loaded.Input.Resources);

            var (booking, status) = await TakeAsync(demand, movingBookingId: null, async resourceIds =>
            {
                var customer = await FindOrAddAsync(wanted, ct);
                var booking = Booking.Create(draft with { ResourceIds = resourceIds }, customer.Id, isSelfService ? null : reader.ActorId, now);
                db.Bookings.Add(booking);
                await db.SaveChangesAsync(ct);
                await db.Customers.Where(c => c.Id == customer.Id).ExecuteUpdateAsync(s => s.SetProperty(c => c.TotalBookings, c => c.TotalBookings + 1), ct);
                return booking;
            }, ct);

            if (booking is not null)
            {
                var paymentUrl = booking.Status == BookingStatus.Pending
                    ? await deposits.RequestAsync(booking.PublicId, booking.DepositAmount, ct)
                    : null;
                return await BookedAsync(booking, token, paymentUrl, ct);
            }

            refused = status; // somebody was faster: try the next person who was free
        }

        return await RefusedAsync(refused, start, search, ct);
    }

    /// <summary>BR-10: takes the new time first, and only then gives up the old one. If it cannot, nothing changes.</summary>
    public async Task<Result<BookingOutcome>> RescheduleAsync(string bookingId, RescheduleBooking request, CancellationToken ct) =>
        await reader.FindAsync(bookingId, ct) is { } booking
            ? await MoveAsync(booking, request, isSelfService: false, ct)
            : Result<BookingOutcome>.NotFound();

    /// <summary>The same, by the customer with their own link (FR-5.7): the booking policies apply.</summary>
    public async Task<Result<BookingOutcome>> RescheduleByTokenAsync(string? manageToken, RescheduleBooking request, CancellationToken ct)
    {
        if (await reader.FindByTokenAsync(manageToken, ct) is not { } booking)
        {
            return Result<BookingOutcome>.NotFound();
        }

        if (booking.StartUtc <= clock.GetUtcNow().UtcDateTime)
        {
            return Result<BookingOutcome>.Conflict(BookingCodes.Started, BookingCodes.StartedMessage);
        }

        return BookingPolicy.InForceAt(booking.LocationId, await db.BookingPolicies.AsNoTracking().ToListAsync(ct)) is { AllowOnlineReschedule: false }
            ? Result<BookingOutcome>.Conflict("booking.reschedule_offline", "This business moves appointments by phone only. Please contact them directly.")
            : await MoveAsync(booking, request, isSelfService: true, ct);
    }

    private async Task<Result<BookingOutcome>> MoveAsync(Booking booking, RescheduleBooking request, bool isSelfService, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (BookingDeskService.Refuse<BookingOutcome>(booking, BookingAction.Reschedule) is { } refusal)
        {
            return refusal;
        }

        var now = clock.GetUtcNow();
        var start = CheckedStart(request.StartUtc);
        var location = await db.Locations.AsNoTracking().SingleAsync(l => l.Id == booking.LocationId, ct);
        var service = await db.Services.AsNoTracking().Include(s => s.Variants).SingleAsync(s => s.Id == booking.ServiceId, ct);
        var staffPublicId = request.StaffId ?? await db.StaffMembers.Where(s => s.Id == booking.StaffMemberId).Select(s => s.PublicId).SingleAsync(ct);
        var date = new LocationClock(location.TimeZoneId).LocalDate(start);
        var choice = new ServiceChoice(service.PublicId, service.Variants.SingleOrDefault(v => v.Id == booking.ServiceVariantId)?.PublicId);
        var channel = isSelfService ? BookingChannel.Public : BookingChannel.Dashboard;
        var search = new AvailabilityRequest(location.PublicId, [choice], date, date.AddDays(AlternativeDays - 1), staffPublicId, Channel: channel);

        // Its length and buffers are what was agreed, not what the service says today (BR-15).
        var agreed = new SlotService(
            service.Id, TimeSpan.FromMinutes(booking.DurationMinutes), TimeSpan.FromMinutes(booking.BufferBeforeMinutes),
            TimeSpan.FromMinutes(booking.BufferAfterMinutes), service.Capacity);
        var loaded = await inputs.LoadAsync(location.PublicId, [choice], date, date, ct, agreed);
        if (loaded is null || (isSelfService && !loaded.IsBookableOnline))
        {
            return await RefusedAsync(null, start, search, ct); // no longer offered here
        }

        var staff = Candidates(loaded.Staff, staffPublicId, isSelfService);
        if (staff.Count == 0)
        {
            return request.StaffId is null ? await RefusedAsync(null, start, search, ct) : Result<BookingOutcome>.NotFound();
        }

        var person = staff.Single();
        if (start == booking.StartUtc && person.Id == booking.StaffMemberId)
        {
            return Result<BookingOutcome>.Invalid("booking.same_time", "The appointment is already at that time.");
        }

        // Its own old time is not in its way: 10:00 can move to 10:30. Where slots start at the end of the previous
        // booking, it was offered slots that start at its own end too, so those count as well.
        var withoutIt = loaded.Input with { Bookings = loaded.Input.Bookings.Where(b => b.BookingId != booking.Id).ToList() };
        if (FreeAt(withoutIt, staff, start, channel).Count == 0 && FreeAt(loaded.Input, staff, start, channel).Count == 0)
        {
            return await RefusedAsync(WhyNobodyIsFree(withoutIt, staff, start, channel), start, search, ct);
        }

        var reference = await NewReferenceAsync(ct);
        var actorId = isSelfService ? null : reader.ActorId;
        var demand = new SlotDemand(
            person.Id, service.Id, service.Capacity, start,
            Occupied(start, booking.DurationMinutes, booking.BufferBeforeMinutes, booking.BufferAfterMinutes), loaded.Input.Resources);

        var (moved, status) = await TakeAsync(demand, booking.Id, async resourceIds =>
        {
            // The order is the rule: the new booking is on the calendar before the old one is touched. One
            // transaction, so nobody ever sees both or neither.
            var successor = booking.Successor(reference, start, location.TimeZoneId, person.Id, person.Name, resourceIds, actorId, now);
            db.Bookings.Add(successor);
            await db.SaveChangesAsync(ct);

            // Moved or cancelled by somebody else in the meantime: its RowVersion fails this, and the new booking goes too.
            booking.Apply(BookingAction.Reschedule, actorId, now.UtcDateTime, $"Rescheduled to {reference}");
            await db.SaveChangesAsync(ct);
            return successor;
        }, ct);

        return moved is not null ? await BookedAsync(moved, null, null, ct) : await RefusedAsync(status, start, search, ct);
    }

    /// <summary>The transaction every booking is written in: lock, check again, write, commit. The commit releases the lock.</summary>
    private async Task<(Booking? Booking, SlotClaimStatus Status)> TakeAsync(
        SlotDemand demand, long? movingBookingId, Func<IReadOnlyList<long>, Task<Booking>> write, CancellationToken ct)
    {
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            var claim = await slots.ClaimAsync(demand, movingBookingId, ct);
            if (!claim.IsGranted)
            {
                await transaction.RollbackAsync(ct);
                return (null, claim.Status);
            }

            var booking = await write(claim.ResourceIds);
            await transaction.CommitAsync(CancellationToken.None);
            return (booking, SlotClaimStatus.Granted);
        }
        catch (Exception ex) when (SqlErrors.IsDeadlock(ex))
        {
            // The lock order rules this out among bookings; something else in the database could still cause one.
            db.ChangeTracker.Clear();
            return (null, SlotClaimStatus.Busy);
        }
    }

    /// <summary>
    /// Those of the candidates who could take the appointment at this time. Not a guarantee: somebody may be faster.
    /// </summary>
    /// <param name="channel">Whose time policies apply. Null = none.</param>
    private static List<long> FreeAt(AvailabilityInput input, IReadOnlyList<QualifiedStaff> staff, DateTime start, BookingChannel? channel)
    {
        if (!IsAllowed(input, start, channel))
        {
            return [];
        }

        // A customer takes a slot that is offered. Staff may start anywhere it fits (BR-08).
        var free = channel == BookingChannel.Public ? AvailabilityEngine.FindFreeTime(input) : AvailabilityEngine.FindFreeAt(input, start);
        return free.Where(s => s.StartUtc == start && staff.Any(c => c.Id == s.StaffId)).Select(s => s.StaffId).Distinct().ToList();
    }

    /// <summary>Taken, if it would have been offered on an empty calendar. Null: the business does not offer that time at all.</summary>
    private static SlotClaimStatus? WhyNobodyIsFree(AvailabilityInput input, IReadOnlyList<QualifiedStaff> staff, DateTime start, BookingChannel? channel)
    {
        // Without a grid, slots start where the previous booking ends. An empty calendar has no such starts, so there
        // the question is only whether it would have fitted.
        var hasGrid = input.Policy.SlotMode != SlotMode.BackToBack;
        var asked = channel == BookingChannel.Public && !hasGrid && IsAllowed(input, start, channel) ? null : channel;
        return FreeAt(input with { Bookings = [] }, staff, start, asked).Count > 0 ? SlotClaimStatus.StaffTaken : null;
    }

    private static bool IsAllowed(AvailabilityInput input, DateTime start, BookingChannel? channel) =>
        channel is not { } asking || BookingWindow.At(input.Now, input.Policy, new LocationClock(input.TimeZoneId), asking).Allows(start);

    private List<QualifiedStaff> Candidates(IReadOnlyList<QualifiedStaff> qualified, string? staffId, bool isSelfService)
    {
        // A signed-in user books for the people whose bookings they may see (FR-9.6).
        var scope = !isSelfService && user.Kind == PrincipalKind.TenantUser ? reader.Scope : StaffScope.All;
        return qualified.Where(s => (staffId is null || s.PublicId == staffId) && (!isSelfService || s.IsBookableOnline) && scope.Includes(s.Id)).ToList();
    }

    /// <summary>FR-4.5: whom "anybody" is, by the business's own strategy. The rest follow, in case the first is just taken.</summary>
    private async Task<List<long>> InOrderOfChoiceAsync(
        List<long> free, AnyStaffStrategy strategy, long? preferredStaffId, LocationClock zone, DateOnly date, CancellationToken ct)
    {
        if (free.Count < 2)
        {
            return free;
        }

        switch (strategy)
        {
            case AnyStaffStrategy.Preferred: // the customer's usual person, else the first on the list
                return free.OrderByDescending(id => id == preferredStaffId).ToList();

            case AnyStaffStrategy.RoundRobin: // whoever has waited longest for a new booking
                var latest = await db.Bookings.Where(b => free.Contains(b.StaffMemberId)).GroupBy(b => b.StaffMemberId)
                    .Select(g => new { StaffId = g.Key, Last = g.Max(b => b.Id) }).ToDictionaryAsync(g => g.StaffId, g => g.Last, ct);
                return free.OrderBy(id => latest.GetValueOrDefault(id)).ToList();

            default: // least busy: the fewest minutes booked that day
                var day = zone.ToUtc(TimeRange.WholeDay(date));
                var minutes = await db.Bookings.Occupying(day.Start, day.End).Where(b => free.Contains(b.StaffMemberId)).GroupBy(b => b.StaffMemberId)
                    .Select(g => new { StaffId = g.Key, Total = g.Sum(b => b.DurationMinutes) }).ToDictionaryAsync(g => g.StaffId, g => g.Total, ct);
                return free.OrderBy(id => minutes.GetValueOrDefault(id)).ToList();
        }
    }

    private static Customer NewCustomer(CustomerDetails? details, string timeZoneId, DateTimeOffset now) =>
        Customer.Create(MobileNumber.Normalize(details?.Phone, timeZoneId), details?.FirstName, details?.LastName, details?.Email, now);

    /// <summary>
    /// BR-16: one customer per mobile number. A known customer's record is left as it is: anybody can type somebody
    /// else's number into the booking page, and must not be able to rename them or change where their emails go.
    /// </summary>
    private async Task<Customer> FindOrAddAsync(Customer wanted, CancellationToken ct)
    {
        Task<Customer?> FindAsync() => db.Customers.AsNoTracking().SingleOrDefaultAsync(c => c.Phone == wanted.Phone, ct);

        if (await FindAsync() is { } known)
        {
            return known;
        }

        db.Customers.Add(wanted);
        try
        {
            await db.SaveChangesAsync(ct);
            return wanted;
        }
        catch (DbUpdateException ex) when (SqlErrors.IsUniqueViolation(ex, CustomerConfiguration.PhoneIndex))
        {
            // Their first two bookings, at the same moment. The other one added them.
            db.Entry(wanted).State = EntityState.Detached;
            return await FindAsync() ?? throw new InvalidOperationException("A customer that exists cannot be found.");
        }
    }

    private async Task<string?> ReadAnswersAsync(IReadOnlyList<IntakeAnswer>? given, long serviceId, bool mayBeBlank, CancellationToken ct)
    {
        const string code = "booking.answers";
        var answers = SchedulingSupport.Items(given, code);
        var fields = await db.CustomFields.AsNoTracking().Where(f => f.ServiceId == null || f.ServiceId == serviceId).OrderBy(f => f.DisplayOrder).ToListAsync(ct);
        if (answers.Any(a => fields.All(f => f.PublicId != a.FieldId)) || answers.DistinctBy(a => a.FieldId).Count() != answers.Count)
        {
            throw new DomainException(code, "Answer each question of this service at most once, and no others.");
        }

        // With the question as it was asked: the business may reword or remove it later.
        var answered = fields
            .Select(f => new { fieldId = f.PublicId, label = f.Label, value = f.ReadAnswer(answers.SingleOrDefault(a => a.FieldId == f.PublicId)?.Value, mayBeBlank) })
            .Where(a => a.value is not null).ToList();
        return answered.Count == 0 ? null : JsonSerializer.Serialize(answered);
    }

    private async Task<string> NewReferenceAsync(CancellationToken ct)
    {
        var slug = await db.Tenants.Select(t => t.Slug).SingleAsync(ct);
        for (var attempt = 0; ; attempt++)
        {
            var reference = BookingReference.Create(slug, attempt);
            if (!await db.Bookings.AnyAsync(b => b.BookingReference == reference, ct))
            {
                return reference;
            }
        }
    }

    private async Task<Result<BookingOutcome>> BookedAsync(Booking booking, string? token, string? paymentUrl, CancellationToken ct) =>
        Result<BookingOutcome>.Ok(new BookingOutcome(
            await reader.ViewAsync(booking.Id, ct), await reader.CustomerViewAsync(booking, ct), token, paymentUrl, Refusal: null));

    /// <param name="status">Null = the business does not offer that time.</param>
    private async Task<Result<BookingOutcome>> RefusedAsync(SlotClaimStatus? status, DateTime start, AvailabilityRequest search, CancellationToken ct)
    {
        var (code, message) = status switch
        {
            null => (BookingCodes.SlotNotOffered, "That time isn't available. Please choose another."),
            SlotClaimStatus.Busy => (BookingCodes.Busy, "A lot of people are booking right now. Nothing was booked; please try again."),
            _ => (BookingCodes.SlotTaken, "That time was just taken. Please choose another."),
        };
        var alternatives = status == SlotClaimStatus.Busy ? [] : await AlternativesAsync(start, search, ct);
        return Result<BookingOutcome>.Ok(BookingOutcome.Refused(new SlotRefusal(code, message, alternatives)));
    }

    /// <summary>FR-5.5: the nearest times that are still free, from the slot cache.</summary>
    private async Task<IReadOnlyList<AlternativeSlot>> AlternativesAsync(DateTime start, AvailabilityRequest search, CancellationToken ct)
    {
        try
        {
            var found = await availability.FindAsync(search, ct);
            return (found.Value?.Slots ?? [])
                .Where(s => s.StartUtc != start)
                .OrderBy(s => (s.StartUtc - start).Duration()).Take(AlternativeCount).OrderBy(s => s.StartUtc)
                .Select(s => new AlternativeSlot(s.StartUtc, s.Business.At.DateTime, s.Staff.Select(p => new AlternativeStaff(p.Id, p.Name)).ToList()))
                .ToList();
        }
        catch (DomainException)
        {
            return []; // moving a booking whose option has been withdrawn: there is nothing to suggest
        }
    }

    private static DateTime CheckedStart(DateTime? start) =>
        start is { Kind: DateTimeKind.Utc, Year: >= 2000 and <= 2100 } given && given == WholeMinute(given)
            ? given
            : throw new DomainException("booking.start", "Give the start as a UTC time on a whole minute, like 2027-01-31T09:30:00Z.");

    private static DateTime WholeMinute(DateTime utc) => utc.AddTicks(-(utc.Ticks % TimeSpan.TicksPerMinute));

    private static TimeRange Occupied(DateTime start, int duration, int bufferBefore, int bufferAfter) =>
        new(start.AddMinutes(-bufferBefore), start.AddMinutes(duration + bufferAfter));
}
