import type { BreakView, DayOfWeek } from '@/lib/api/types'

export interface BreakGroup {
  ids: string[]
  name: string
  start: string
  end: string
  /** For a weekly break, in the business's week order. */
  days: DayOfWeek[]
  /** For a one-off. */
  date: string | null
}

/** The API stores a weekly break as one row per weekday. "Lunch, every day" should read as one line. */
export function groupBreaks(breaks: readonly BreakView[], weekOrder: readonly DayOfWeek[]): BreakGroup[] {
  const groups = new Map<string, BreakGroup>()
  for (const b of breaks) {
    const key = b.day === null ? b.id : [b.name, b.start, b.end].join('|')
    const group = groups.get(key) ?? { ids: [], name: b.name, start: b.start, end: b.end, days: [], date: b.date }
    group.ids.push(b.id)
    if (b.day !== null && !group.days.includes(b.day)) group.days.push(b.day)
    groups.set(key, group)
  }
  for (const g of groups.values()) g.days.sort((a, b) => weekOrder.indexOf(a) - weekOrder.indexOf(b))
  return [...groups.values()].sort((a, b) => (a.date ?? '').localeCompare(b.date ?? '') || a.start.localeCompare(b.start))
}
