import type { AffectedBooking, DayOfWeek } from '@/lib/api/types'
import { DAY_NAMES, dayOfWeek, joinNames } from '@/lib/format'

/** The local date and times of a booking at its location, for display. */
export function localTimes(b: AffectedBooking): { date: string; start: string; end: string } {
  const minutes = (Date.parse(b.endUtc) - Date.parse(b.startUtc)) / 60_000
  const start = asUtc(b.startLocal)
  const end = new Date(start.getTime() + minutes * 60_000)
  return { date: start.toISOString().slice(0, 10), start: start.toISOString().slice(11, 16), end: end.toISOString().slice(11, 16) }
}

/** Reads a wall-clock value without letting the browser's own time zone near it. */
const asUtc = (local: string) => new Date(`${local.replace(/Z$/, '')}Z`)

/**
 * The warning of §4.5: "3 bookings on Thursdays from 5 Oct fall outside the new hours." The effective date is
 * included in the change, hence "from". The list itself always follows it.
 */
export function outsideHoursSummary(bookings: readonly AffectedBooking[], from: string, weekOrder: readonly DayOfWeek[], date: (d: string) => string): string {
  const dates = bookings.map((b) => localTimes(b).date)
  if (bookings.length === 1) {
    return `1 booking on ${DAY_NAMES[dayOfWeek(dates[0]!)]} ${date(dates[0]!)} falls outside the new hours.`
  }
  const days = weekOrder.filter((d) => dates.some((x) => dayOfWeek(x) === d)).map((d) => `${DAY_NAMES[d]}s`)
  return `${bookings.length} bookings on ${joinNames(days)} from ${date(from)} fall outside the new hours.`
}

/** The bookings time off would run into. Time off is local wall-clock time, end exclusive, like the bookings' own local times. */
export function bookingsDuring(
  bookings: readonly AffectedBooking[],
  off: { startDate: string; endDate: string; startTime: string | null; endTime: string | null },
): AffectedBooking[] {
  const from = asUtc(`${off.startDate}T${off.startTime ?? '00:00'}:00`).getTime()
  const to = off.endTime ? asUtc(`${off.endDate}T${off.endTime}:00`).getTime() : asUtc(`${off.endDate}T00:00:00`).getTime() + 86_400_000
  return bookings.filter((b) => {
    const local = asUtc(b.startLocal).getTime()
    // With buffers: a clean-up that runs into the time off is in the way too (BR-02).
    const start = local - (Date.parse(b.startUtc) - Date.parse(b.occupiedStartUtc))
    const end = local + (Date.parse(b.occupiedEndUtc) - Date.parse(b.startUtc))
    return start < to && from < end
  })
}
