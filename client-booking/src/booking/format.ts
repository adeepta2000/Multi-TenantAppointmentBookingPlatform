import { TimeFormat, type DayOfWeek, type OpeningHours } from './types'

export const DAY_NAMES = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'] as const

/** "HH:mm" wall-clock time in the business's own format. Never goes through Date: it has no instant. */
export function formatTime(hhmm: string, format: TimeFormat): string {
  const [h = 0, m = 0] = hhmm.split(':').map(Number)
  const minutes = String(m).padStart(2, '0')
  if (format === TimeFormat.TwentyFourHour) return `${String(h).padStart(2, '0')}:${minutes}`
  return `${h % 12 || 12}:${minutes} ${h < 12 ? 'AM' : 'PM'}`
}

export function formatHours(hours: OpeningHours | undefined, format: TimeFormat): string {
  if (!hours || hours.isClosed || !hours.open || !hours.close) return 'Closed'
  return `${formatTime(hours.open, format)} – ${formatTime(hours.close, format)}`
}

/** The seven days in the order the business starts its week. */
export function weekFrom(start: DayOfWeek): DayOfWeek[] {
  return Array.from({ length: 7 }, (_, i) => ((start + i) % 7) as DayOfWeek)
}

export function formatDuration(minutes: number): string {
  const h = Math.floor(minutes / 60)
  const m = minutes % 60
  if (h === 0) return `${m} min`
  return m === 0 ? `${h} hr` : `${h} hr ${m} min`
}

/**
 * Prices use the tenant's region but English conventions and digits, because the page around them is
 * English: "৳4,200", not "৪,২০০৳" beside "45 min". Use the tenant's full locale once the page is translated.
 */
export function formatPrice(price: number, currency: string, locale: string): string {
  if (price === 0) return 'Free'
  const region = /-([A-Za-z]{2})\b/.exec(locale)?.[1]
  const options = { style: 'currency', currency, currencyDisplay: 'narrowSymbol', maximumFractionDigits: price % 1 === 0 ? 0 : 2 } as const
  try {
    return new Intl.NumberFormat(region ? `en-${region}` : 'en', options).format(price)
  } catch {
    return `${currency} ${price}`
  }
}

export function groupByCategory<T extends { category: string | null }>(items: T[]): [string, T[]][] {
  const groups = new Map<string, T[]>()
  for (const item of items) {
    const key = item.category ?? 'Services'
    groups.set(key, [...(groups.get(key) ?? []), item])
  }
  return [...groups]
}

export function initials(name: string): string {
  return name
    .trim()
    .split(/\s+/)
    .slice(0, 2)
    .map((word) => [...word][0] ?? '')
    .join('')
    .toUpperCase()
}
