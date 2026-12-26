import { DateFormat, TimeFormat, type DayOfWeek } from './api/types'

// Display formatting in the business's own conventions (FR-1.4). Local times and dates arrive as "HH:mm" and
// "yyyy-MM-dd" and are only ever re-written here: nothing in this file converts between time zones, except
// todayIn, which asks what the date is somewhere.

export const DAY_NAMES: Record<DayOfWeek, string> = {
  0: 'Sunday',
  1: 'Monday',
  2: 'Tuesday',
  3: 'Wednesday',
  4: 'Thursday',
  5: 'Friday',
  6: 'Saturday',
}

/** The seven days in the business's week order: Saturday first in Bangladesh, Monday first in Britain. */
export function weekDays(weekStartsOn: DayOfWeek): DayOfWeek[] {
  return Array.from({ length: 7 }, (_, i) => ((weekStartsOn + i) % 7) as DayOfWeek)
}

/** "Mondays", "Mondays and Fridays", "Mondays, Tuesdays and Fridays". */
export function joinNames(names: readonly string[]): string {
  return names.length < 2 ? (names[0] ?? '') : `${names.slice(0, -1).join(', ')} and ${names.at(-1)}`
}

export function plural(count: number, one: string, many = `${one}s`): string {
  return `${count} ${count === 1 ? one : many}`
}

/** "09:30" -> "9:30 AM" or "09:30". */
export function formatTime(time: string, format: TimeFormat): string {
  if (format === TimeFormat.TwentyFourHour) return time
  const [h = 0, m = 0] = time.split(':').map(Number)
  return `${h % 12 || 12}:${String(m).padStart(2, '0')} ${h < 12 ? 'AM' : 'PM'}`
}

/** 75 -> "1 h 15 min". */
export function formatMinutes(minutes: number): string {
  const h = Math.floor(minutes / 60)
  const m = minutes % 60
  if (h === 0) return `${m} min`
  return m === 0 ? `${h} h` : `${h} h ${m} min`
}

/** "2026-10-05" -> "5 Oct", with the year when it is not `today`'s, and the weekday when asked for. */
export function formatDate(date: string, format: DateFormat, today: string, options: { weekday?: boolean } = {}): string {
  const day = new Date(`${date}T00:00:00Z`)
  const weekday = options.weekday ? new Intl.DateTimeFormat('en-GB', { weekday: 'short', timeZone: 'UTC' }).format(day) : ''
  if (format === DateFormat.YearMonthDay) return [weekday, date].filter(Boolean).join(' ')
  const text = new Intl.DateTimeFormat(format === DateFormat.MonthDayYear ? 'en-US' : 'en-GB', {
    day: 'numeric',
    month: 'short',
    year: date.slice(0, 4) === today.slice(0, 4) ? undefined : 'numeric',
    timeZone: 'UTC',
  }).format(day)
  return [weekday, text].filter(Boolean).join(' ')
}

/** Money without ".00" on whole amounts: "৳600", "$12.50". */
export function formatMoney(amount: number, currency: string, locale: string): string {
  const digits = Number.isInteger(amount) ? 0 : 2
  try {
    // Bangla locales would print ৪,২০০৳ beside times in Latin digits. The product writes ৳4,200, with
    // the same lakh grouping.
    return new Intl.NumberFormat(locale.startsWith('bn') ? 'en-IN' : locale, {
      style: 'currency',
      currency,
      currencyDisplay: 'narrowSymbol',
      minimumFractionDigits: digits,
      maximumFractionDigits: digits,
    }).format(amount)
  } catch {
    return `${currency} ${amount.toFixed(digits)}`
  }
}

export function currencySymbol(currency: string, locale: string): string {
  try {
    return (
      new Intl.NumberFormat(locale, { style: 'currency', currency, currencyDisplay: 'narrowSymbol' })
        .formatToParts(0)
        .find((p) => p.type === 'currency')?.value ?? currency
    )
  } catch {
    return currency
  }
}

/** Today's date on the calendar of an IANA zone, as "yyyy-MM-dd". */
export function todayIn(timeZoneId: string, now = new Date()): string {
  return new Intl.DateTimeFormat('en-CA', { timeZone: timeZoneId, year: 'numeric', month: '2-digit', day: '2-digit' }).format(now)
}

export function addDays(date: string, days: number): string {
  const d = new Date(`${date}T00:00:00Z`)
  d.setUTCDate(d.getUTCDate() + days)
  return d.toISOString().slice(0, 10)
}

export function dayOfWeek(date: string): DayOfWeek {
  return new Date(`${date}T00:00:00Z`).getUTCDay() as DayOfWeek
}
