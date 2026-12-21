import { describe, expect, it } from 'vitest'
import { toHoursRows } from './api'
import { suggestSlug } from './booking-url'
import { nextStep } from './store'
import { normaliseBusiness } from '@/features/auth/business-field'

describe('hours prefill', () => {
  it('lays the week out from the business week start, with missing days closed', () => {
    const rows = toHoursRows(
      [
        { day: 1, open: '10:00', close: '20:00', isClosed: false },
        { day: 6, open: '10:00', close: '16:00', isClosed: false },
        { day: 5, open: null, close: null, isClosed: true },
      ],
      6, // Saturday, as in Bangladesh
    )
    expect(rows.map((r) => r.day)).toEqual([6, 0, 1, 2, 3, 4, 5])
    expect(rows[0]).toMatchObject({ isOpen: true, open: '10:00', close: '16:00' })
    expect(rows[1]!.isOpen).toBe(false) // Sunday: not in the data
    expect(rows[6]!.isOpen).toBe(false) // Friday: explicitly closed
  })
})

describe('booking address', () => {
  it('suggests a slug from the business name', () => {
    expect(suggestSlug("Nadia's Salon & Spa")).toBe('nadia-s-salon-and-spa')
    expect(suggestSlug('  Café Crème  ')).toBe('cafe-creme')
  })

  it('accepts a pasted booking URL on the sign-in form', () => {
    expect(normaliseBusiness('https://Nadia-Salon.slotly.app/')).toBe('nadia-salon')
    expect(normaliseBusiness('nadia-salon')).toBe('nadia-salon')
  })
})

describe('resuming onboarding', () => {
  it('goes to the first step not done or skipped', () => {
    expect(nextStep({ steps: {}, finished: false }).id).toBe('hours')
    expect(nextStep({ steps: { hours: 'done', service: 'skipped' }, finished: false }).id).toBe('staff')
    expect(nextStep({ steps: { hours: 'done', service: 'done', staff: 'done', live: 'done' }, finished: true }).id).toBe('live')
  })
})
