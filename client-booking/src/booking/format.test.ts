import { describe, expect, it } from 'vitest'
import { formatDuration, formatHours, formatPrice, initials, weekFrom } from './format'
import { structuredData } from './structured-data'
import type { BookingPage, OpeningHours } from './types'

describe('formatting', () => {
  it('writes prices in the page’s language, with the short currency sign', () => {
    expect(formatPrice(4200, 'BDT', 'bn-BD')).toBe('৳4,200')
    expect(formatPrice(35.5, 'GBP', 'en-GB')).toBe('£35.50')
    expect(formatPrice(0, 'USD', 'en-US')).toBe('Free')
  })

  it('writes durations and wall-clock hours', () => {
    expect([45, 60, 90].map(formatDuration)).toEqual(['45 min', '1 hr', '1 hr 30 min'])
    const day: OpeningHours = { day: 1, open: '00:00', close: '12:30', isClosed: false }
    expect(formatHours(day, 1)).toBe('12:00 AM – 12:30 PM')
    expect(formatHours(day, 2)).toBe('00:00 – 12:30')
    expect(formatHours({ ...day, isClosed: true }, 1)).toBe('Closed')
  })

  it('starts the week where the business does', () => expect(weekFrom(6)).toEqual([6, 0, 1, 2, 3, 4, 5]))
  it('takes initials from any script', () => expect(initials('নাদিয়া সেলুন ঢাকা')).toBe('নস'))
})

it('structured data cannot be used to break out of its script tag', () => {
  const page = { businessName: '</script><script>alert(1)</script>', locations: [] } as unknown as BookingPage
  expect(structuredData(page, 'nadia.slotly.app')).not.toContain('<')
})
