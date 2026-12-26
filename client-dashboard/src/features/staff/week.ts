import type { DayOfWeek, WorkingBlock, WorkingBlockView } from '@/lib/api/types'
import { addDays } from '@/lib/format'

/**
 * The weekly pattern the schedule editor paints, as pure functions. Times are minutes after local midnight:
 * wall-clock rules with no date, zone or offset (BR-05).
 */
export interface Range {
  start: number
  end: number
}

export type Week = Record<DayOfWeek, Range[]>

export const SNAP = 15

/** The API's TIME columns end at 23:59, so that is where a day's last block can end. */
export const DAY_END = 24 * 60 - 1

export const MONDAY: DayOfWeek = 1
/**
 * What "copy Monday to all weekdays" fills: Tuesday to Friday, less the days the location is closed.
 * Where Friday is the day off, as in Bangladesh, the working week starts on Sunday, so Sunday counts.
 */
export function otherWeekdays(opening: Week): DayOfWeek[] {
  const open = (day: DayOfWeek) => opening[day].length > 0
  if (!Object.values(opening).some((ranges) => ranges.length > 0)) return [2, 3, 4, 5] // no opening hours set yet
  const weekdays: DayOfWeek[] = open(5) ? [2, 3, 4, 5] : [0, 2, 3, 4]
  return weekdays.filter(open)
}

export const emptyWeek = (): Week => ({ 0: [], 1: [], 2: [], 3: [], 4: [], 5: [], 6: [] })

export function toMinutes(time: string): number {
  const [h = 0, m = 0] = time.split(':').map(Number)
  return h * 60 + m
}

export function toTime(minutes: number): string {
  const m = Math.min(DAY_END, Math.max(0, minutes))
  return `${String(Math.floor(m / 60)).padStart(2, '0')}:${String(m % 60).padStart(2, '0')}`
}

/** Snaps to the grid; the bottom of the last hour is the end of the day. */
export function snap(minutes: number): number {
  return Math.min(DAY_END, Math.max(0, Math.round(minutes / SNAP) * SNAP))
}

/** In order, with blocks that touch or overlap joined into one. */
export function normalise(ranges: readonly Range[]): Range[] {
  const joined: Range[] = []
  for (const r of [...ranges].filter((x) => x.end > x.start).sort((a, b) => a.start - b.start)) {
    const last = joined.at(-1)
    if (last && r.start <= last.end) last.end = Math.max(last.end, r.end)
    else joined.push({ ...r })
  }
  return joined
}

export function addRange(ranges: readonly Range[], added: Range): Range[] {
  return normalise([...ranges, added])
}

/** Cuts a stretch out: from the middle of a block it leaves two, as a lunch break in the pattern would. */
export function removeRange(ranges: readonly Range[], cut: Range): Range[] {
  return normalise(
    ranges.flatMap((r) => [
      { start: r.start, end: Math.min(r.end, cut.start) },
      { start: Math.max(r.start, cut.end), end: r.end },
    ]),
  )
}

export function copyDay(week: Week, from: DayOfWeek, to: readonly DayOfWeek[]): Week {
  const next = { ...week }
  for (const day of to) next[day] = week[from].map((r) => ({ ...r }))
  return next
}

/** Hours worked, counting a block that ends at 23:59 as running to midnight. */
export function totalMinutes(ranges: readonly Range[]): number {
  return ranges.reduce((sum, r) => sum + (r.end === DAY_END ? DAY_END + 1 : r.end) - r.start, 0)
}

/** The pattern in force at a location on one date. */
export function weekOn(blocks: readonly WorkingBlockView[], locationId: string, date: string): Week {
  const week = emptyWeek()
  for (const b of blocks) {
    if (b.locationId !== locationId || b.effectiveFrom > date || (b.effectiveTo !== null && b.effectiveTo < date)) continue
    week[b.day].push({ start: toMinutes(b.start), end: toMinutes(b.end) })
  }
  for (const day of Object.keys(week)) week[Number(day) as DayOfWeek] = normalise(week[Number(day) as DayOfWeek])
  return week
}

export function toBlocks(week: Week): WorkingBlock[] {
  return (Object.keys(week) as unknown as DayOfWeek[]).flatMap((day) => week[day].map((r) => ({ day: Number(day) as DayOfWeek, start: toTime(r.start), end: toTime(r.end) })))
}

/**
 * The dates after `from` on which this location's pattern already changes. An open-ended change saved now
 * replaces them, and a temporary one replaces those inside it, so the editor says so.
 */
export function plannedChanges(blocks: readonly WorkingBlockView[], locationId: string, from: string, to: string | null): string[] {
  const dates = new Set<string>()
  for (const b of blocks) {
    if (b.locationId !== locationId) continue
    dates.add(b.effectiveFrom)
    if (b.effectiveTo) dates.add(addDays(b.effectiveTo, 1))
  }
  return [...dates].filter((d) => d > from && (to === null || d <= to)).sort()
}
