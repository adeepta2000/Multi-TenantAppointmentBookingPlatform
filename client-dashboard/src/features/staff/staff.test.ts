import { describe, expect, it } from 'vitest'
import type { AffectedBooking, StaffView, WorkingBlockView } from '@/lib/api/types'
import { bookingsDuring, localTimes, outsideHoursSummary } from './affected'
import { groupBreaks } from './breaks'
import { toStaffDraft, toTerms, validateStaff } from './staff-draft'
import { addRange, copyDay, DAY_END, emptyWeek, MONDAY, otherWeekdays, plannedChanges, removeRange, snap, toBlocks, totalMinutes, weekOn } from './week'

const h = (hour: number, minute = 0) => hour * 60 + minute
const range = (a: number, b: number) => ({ start: h(a), end: h(b) })

describe('painting the week', () => {
  it('joins hours that touch or overlap', () => {
    expect(addRange([range(9, 13)], range(13, 17))).toEqual([range(9, 17)])
    expect(addRange([range(9, 12), range(15, 18)], range(11, 16))).toEqual([range(9, 18)])
  })

  it('cuts a gap out of the middle, and whole blocks away', () => {
    expect(removeRange([range(9, 17)], range(13, 14))).toEqual([range(9, 13), range(14, 17)])
    expect(removeRange([range(9, 12), range(14, 17)], range(8, 13))).toEqual([range(14, 17)])
  })

  it('copies Monday to Tuesday to Friday and leaves the weekend alone', () => {
    const week = { ...emptyWeek(), 1: [range(10, 18)], 3: [range(8, 9)], 6: [range(10, 14)] }
    const copied = copyDay(week, MONDAY, otherWeekdays(emptyWeek()))
    for (const day of [1, 2, 3, 4, 5] as const) expect(copied[day]).toEqual([range(10, 18)])
    expect(copied[6]).toEqual([range(10, 14)])
    expect(copied[0]).toEqual([])
    expect(copied[2]).not.toBe(copied[1]) // a later edit of Tuesday must not reach Monday
  })

  it('does not put anyone to work on a day the location is closed', () => {
    const open = (...days: number[]) => Object.fromEntries([0, 1, 2, 3, 4, 5, 6].map((d) => [d, days.includes(d) ? [range(9, 18)] : []])) as unknown as ReturnType<typeof emptyWeek>
    expect(otherWeekdays(open(1, 2, 3, 4, 5, 6))).toEqual([2, 3, 4, 5])
    expect(otherWeekdays(open(1, 2, 4, 5))).toEqual([2, 4, 5])
    expect(otherWeekdays(open(6, 0, 1, 2, 3, 4))).toEqual([0, 2, 3, 4]) // Friday off
  })

  it('ends a day at 23:59, the last time the API can store, and counts it as midnight', () => {
    expect(snap(h(23, 56))).toBe(DAY_END)
    expect(toBlocks({ ...emptyWeek(), 5: [{ start: h(18), end: DAY_END }] })).toEqual([{ day: 5, start: '18:00', end: '23:59' }])
    expect(totalMinutes([{ start: h(18), end: DAY_END }])).toBe(h(6))
  })
})

describe('effective dating', () => {
  const block = (from: string, to: string | null, start: string, locationId = 'A'): WorkingBlockView => ({ locationId, day: 1, start, end: '18:00', effectiveFrom: from, effectiveTo: to })
  const blocks = [block('2026-01-01', '2026-10-04', '09:00'), block('2026-10-05', null, '10:00'), block('2026-01-01', null, '07:00', 'B')]

  it('shows the pattern in force on a date, at one location', () => {
    expect(weekOn(blocks, 'A', '2026-10-04')[1]).toEqual([range(9, 18)])
    expect(weekOn(blocks, 'A', '2026-10-05')[1]).toEqual([range(10, 18)])
    expect(weekOn(blocks, 'A', '2025-12-31')[1]).toEqual([])
  })

  it('knows which planned changes a new one would replace', () => {
    expect(plannedChanges(blocks, 'A', '2026-09-01', null)).toEqual(['2026-10-05'])
    expect(plannedChanges(blocks, 'A', '2026-09-01', '2026-09-30')).toEqual([])
    expect(plannedChanges(blocks, 'A', '2026-10-05', null)).toEqual([])
  })
})

/** 45 minutes with 15 after, at a wall-clock time in Dhaka (UTC+6). */
function booking(id: string, startLocal: string): AffectedBooking {
  const start = Date.parse(`${startLocal}:00Z`) - 6 * 3_600_000
  const at = (minutes: number) => new Date(start + minutes * 60_000).toISOString()
  return {
    id,
    reference: id,
    serviceName: 'Haircut',
    locationId: 'A',
    startUtc: at(0),
    endUtc: at(45),
    occupiedStartUtc: at(0),
    occupiedEndUtc: at(60),
    startLocal: `${startLocal}:00`,
    timeZoneId: 'Asia/Dhaka',
  }
}

describe('bookings outside the new hours', () => {
  const week = [6, 0, 1, 2, 3, 4, 5] as const // Saturday first
  const say = (list: AffectedBooking[]) => outsideHoursSummary(list, '2026-10-05', week, (d) => d)

  it('names how many, on which days and from when', () => {
    // 8 and 15 October 2026 are Thursdays; 10 October is a Saturday.
    const thursdays = [booking('1', '2026-10-08T18:00'), booking('2', '2026-10-08T19:00'), booking('3', '2026-10-15T18:00')]
    expect(say(thursdays)).toBe('3 bookings on Thursdays from 2026-10-05 fall outside the new hours.')
    expect(say([...thursdays, booking('4', '2026-10-10T18:00')])).toBe('4 bookings on Saturdays and Thursdays from 2026-10-05 fall outside the new hours.')
    expect(say([thursdays[0]!])).toBe('1 booking on Thursday 2026-10-08 falls outside the new hours.')
  })

  it("shows the location's wall-clock time, whatever zone the browser is in", () => {
    expect(localTimes(booking('1', '2026-10-08T18:00'))).toEqual({ date: '2026-10-08', start: '18:00', end: '18:45' })
  })
})

describe('bookings during time off', () => {
  const list = [booking('early', '2026-10-08T12:15'), booking('buffer', '2026-10-08T12:30'), booking('inside', '2026-10-08T15:00'), booking('next-day', '2026-10-09T10:00')]
  const ids = (off: Parameters<typeof bookingsDuring>[1]) => bookingsDuring(list, off).map((b) => b.id)

  it('counts buffers, and treats the edges as free', () => {
    // "early" is done at 13:15 with its buffer, "buffer" at 13:30.
    expect(ids({ startDate: '2026-10-08', endDate: '2026-10-08', startTime: '13:15', endTime: '15:00' })).toEqual(['buffer'])
  })

  it('takes whole days, last one included', () => {
    expect(ids({ startDate: '2026-10-08', endDate: '2026-10-08', startTime: null, endTime: null })).toEqual(['early', 'buffer', 'inside'])
    expect(ids({ startDate: '2026-10-09', endDate: '2026-10-09', startTime: null, endTime: null })).toEqual(['next-day'])
  })
})

describe('breaks', () => {
  it('reads one weekly break as one line, keeping one-offs apart', () => {
    const weekly = (id: string, day: 0 | 1 | 6) => ({ id, name: 'Lunch', start: '13:00', end: '14:00', isRecurring: true, day, date: null })
    const groups = groupBreaks([weekly('a', 0), weekly('b', 1), weekly('c', 6), { id: 'd', name: 'Lunch', start: '13:00', end: '14:00', isRecurring: false, day: null, date: '2027-01-02' }], [6, 0, 1, 2, 3, 4, 5])
    expect(groups.map((g) => [g.ids, g.days, g.date])).toEqual([
      [['a', 'b', 'c'], [6, 0, 1], null],
      [['d'], [], '2027-01-02'],
    ])
  })
})

describe('services someone performs', () => {
  const staff = {
    firstName: 'Rima',
    lastName: '',
    displayName: 'Rima',
    services: [
      { serviceId: 'cut', durationMinutes: 60, price: null, variants: [{ variantId: 'long', durationMinutes: 75, price: 900 }] },
      { serviceId: 'retired', durationMinutes: null, price: 50, variants: [] },
    ],
  } as unknown as StaffView

  it('sends back everything it was given, even services the page does not show', () => {
    expect(toTerms(toStaffDraft(staff).services)).toEqual(staff.services)
  })

  it('takes empty as "the service\'s own" and refuses what the API would', () => {
    const draft = toStaffDraft(staff)
    draft.services.cut = { duration: '', price: ' ', variants: { long: { duration: '', price: '' } } }
    expect(validateStaff(draft)).toEqual({})
    expect(toTerms(draft.services)[0]).toEqual({ serviceId: 'cut', durationMinutes: null, price: null, variants: [] })
    draft.services.cut.duration = '47'
    expect(Object.keys(validateStaff(draft))).toEqual(['cut.duration'])
  })
})
