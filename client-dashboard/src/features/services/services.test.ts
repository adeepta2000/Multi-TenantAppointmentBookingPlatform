import { describe, expect, it, vi } from 'vitest'
import { blockTimes } from '@/components/duration-bar'
import { DepositType, FeeType, type PolicyView, type ServiceView } from '@/lib/api/types'
import { formatDate, formatMinutes, formatMoney, formatTime, joinNames, todayIn } from '@/lib/format'
import { policyInWords, toPolicyDraft, toPolicyRules, validatePolicy } from '@/features/locations/policy-draft'
import { swapOrder } from '@/features/setup/order'
import { newServiceDraft, saveService, toServiceDraft, toServiceRequest, validateService } from './service-draft'

const service = (changes: Partial<ServiceView> = {}): ServiceView => ({
  id: 's1',
  categoryId: null,
  name: 'Haircut',
  description: null,
  durationMinutes: 45,
  bufferBeforeMinutes: 0,
  bufferAfterMinutes: 15,
  totalBlockMinutes: 60,
  price: 600,
  depositType: DepositType.None,
  depositValue: 0,
  capacity: 1,
  colorHex: '#D9F99D',
  deliveryMode: 1,
  isBookableOnline: true,
  isActive: true,
  displayOrder: 0,
  locationIds: ['L'],
  variants: [],
  resourceTypes: [],
  ...changes,
})

describe('the duration visualiser', () => {
  it('shows the block of §4.5: 45 minutes and 15 of buffer are an hour', () => {
    expect(blockTimes(0, 45, 15)).toEqual({ blockedFrom: '10:00', start: '10:00', end: '10:45', blockedUntil: '11:00', total: 60 })
  })

  it('starts the block before the appointment when there is set-up time', () => {
    expect(blockTimes(10, 30, 5)).toMatchObject({ blockedFrom: '09:50', blockedUntil: '10:35', total: 45 })
  })
})

describe('service editor', () => {
  it('round-trips a service unchanged', () => {
    const { id: _i, isActive: _a, totalBlockMinutes: _t, variants: _v, resourceTypes: _r, displayOrder: _d, ...fields } = service()
    expect(toServiceRequest(toServiceDraft(service()))).toEqual({ ...fields, categoryId: '', description: '' })
  })

  it('names each field the API would refuse', () => {
    const draft = { ...toServiceDraft(service()), name: ' ', duration: '47', bufferAfter: '', price: '1.005', depositType: DepositType.Fixed, depositValue: '700', isGroup: true, capacity: '1' }
    expect(Object.keys(validateService(draft)).sort()).toEqual(['bufferAfter', 'capacity', 'deposit', 'duration', 'name', 'price'])
    expect(validateService(toServiceDraft(service({ price: 19.99, depositType: DepositType.Percentage, depositValue: 25 })))).toEqual({})
  })

  it('refuses two options with one name', () => {
    const option = { id: null, name: 'Long', duration: '60', price: '900', isActive: true }
    expect(Object.keys(validateService({ ...toServiceDraft(service()), variants: [option, { ...option, name: 'long ' }] }))).toEqual(['variant.1.name'])
  })

  it('does not create the service twice when a later step fails and is tried again', async () => {
    const draft = { ...newServiceDraft(['L'], 0), name: 'Haircut', variants: [{ id: null, name: 'Short', duration: '30', price: '600', isActive: true }, { id: null, name: 'Long', duration: '60', price: '900', isActive: true }] }
    let stored = service({ variants: [] })
    let failNext = true
    const calls = {
      createService: vi.fn(async () => stored),
      updateService: vi.fn(async () => stored),
      setResourceTypes: vi.fn(async () => stored),
      updateVariant: vi.fn(async () => stored),
      addVariant: vi.fn(async (_id: string, v: { name: string; durationMinutes: number; price: number; displayOrder: number }) => {
        if (v.name === 'Long' && failNext) throw new Error('network')
        return (stored = { ...stored, variants: [...stored.variants, { ...v, id: v.name, isActive: true }] })
      }),
    }
    let current: ServiceView | null = null
    const attempt = () => saveService(draft, current, 0, (s) => (current = s), calls)

    await expect(attempt()).rejects.toThrow('network')
    failNext = false
    const saved = await attempt()

    expect(calls.createService).toHaveBeenCalledTimes(1)
    expect(calls.setResourceTypes).not.toHaveBeenCalled()
    expect(saved.variants.map((v) => v.name)).toEqual(['Short', 'Long']) // Short was not added again
  })
})

describe('display order', () => {
  it('writes only the rows whose position changes, even when stored orders repeat', () => {
    const rows = [
      { id: 'a', displayOrder: 0 },
      { id: 'b', displayOrder: 1 },
      { id: 'c', displayOrder: 1 },
    ]
    expect(swapOrder(rows, 'b', 'c')).toEqual([{ id: 'b', displayOrder: 2 }])
    expect(swapOrder(rows, 'a', 'b')).toEqual([{ id: 'b', displayOrder: 0 }, { id: 'a', displayOrder: 1 }, { id: 'c', displayOrder: 2 }])
  })
})

describe('booking rules', () => {
  const policy: PolicyView = {
    isBusinessDefault: true,
    minLeadTimeMinutes: 120,
    maxHorizonDays: 60,
    sameDayCutoffTime: null,
    slotGranularityMinutes: 15,
    slotMode: 1,
    freeCancellationHours: 24,
    lateCancellationFeeType: FeeType.Percentage,
    lateCancellationFeeValue: 50,
    noShowFeeValue: 0,
    allowOnlineReschedule: true,
    anyStaffStrategy: 1,
  }

  it('round-trips, with the lead time in the unit that reads best', () => {
    expect(toPolicyDraft(policy)).toMatchObject({ lead: '2', leadUnit: 'hours' })
    expect(toPolicyDraft({ ...policy, minLeadTimeMinutes: 90 })).toMatchObject({ lead: '90', leadUnit: 'minutes' })
    const { isBusinessDefault: _, ...rules } = policy
    expect(toPolicyRules(toPolicyDraft(policy))).toEqual({ ...rules, sameDayCutoffTime: '' })
  })

  it('names each rule the API would refuse', () => {
    const draft = { ...toPolicyDraft(policy), lead: '169', horizon: '0', freeHours: '1.5', lateFee: '101', noShowFee: '' }
    expect(Object.keys(validatePolicy(draft)).sort()).toEqual(['freeHours', 'horizon', 'lateFee', 'lead', 'noShowFee'])
  })

  it('says them in plain words', () => {
    const words = policyInWords({ ...policy, sameDayCutoffTime: '15:00' }, (n) => `৳${n}`, (t) => t)
    expect(words.slice(0, 3)).toEqual([
      'Customers can book until 2 h before, and up to 60 days ahead.',
      'Bookings for the same day close at 15:00.',
      'Cancelling is free until 24 hours before; later it costs 50% of the price.',
    ])
  })
})

describe('formatting', () => {
  it('follows the business, not the browser', () => {
    expect([formatTime('00:05', 1), formatTime('12:00', 1), formatTime('18:30', 1), formatTime('18:30', 2)]).toEqual(['12:05 AM', '12:00 PM', '6:30 PM', '18:30'])
    expect(formatDate('2026-10-05', 1, '2026-12-26')).toBe('5 Oct')
    expect(formatDate('2027-01-05', 2, '2026-12-26', { weekday: true })).toBe('Tue Jan 5, 2027')
    expect(formatDate('2027-01-05', 3, '2026-12-26')).toBe('2027-01-05')
    expect(formatMinutes(75)).toBe('1 h 15 min')
    expect(formatMoney(4200, 'BDT', 'bn-BD')).toBe('৳4,200')
    expect(joinNames(['Mondays', 'Tuesdays', 'Fridays'])).toBe('Mondays, Tuesdays and Fridays')
  })

  it("knows today's date in another zone", () => {
    expect(todayIn('Asia/Dhaka', new Date('2026-10-04T20:00:00Z'))).toBe('2026-10-05')
  })
})
