import type { BookingPageHours, BookingPageService, DayOfWeek } from '@/lib/api/types'

/**
 * Onboarding calls whose endpoints arrive in later phases. Each one is a stub with the signature the
 * real call will have, so wiring it up is a change to this file only. The screens mark every stubbed
 * save with <NotWiredYet> in development builds, so nobody mistakes a stub for a saved change.
 *
 * Already real (used directly from the steps): signup, tenant settings (time zone), roles and
 * invitations, and the booking page read.
 */

export class NotAvailableYet extends Error {
  constructor(readonly phase: number, what: string) {
    super(`${what} arrives in phase ${phase}.`)
    this.name = 'NotAvailableYet'
  }
}

export interface HoursRow {
  day: DayOfWeek
  isOpen: boolean
  open: string // "HH:mm", local wall-clock time (BR-05: recurring rules are local, never UTC)
  close: string
}

// PHASE 3 (locations and schedules): PUT /api/locations/{locationId}/hours
export async function saveBusinessHours(_locationId: string, _hours: HoursRow[]): Promise<'stubbed'> {
  return 'stubbed'
}

export interface ServiceDraft {
  name: string
  durationMinutes: number
  bufferBeforeMinutes: number
  bufferAfterMinutes: number
  price: number
}

// PHASE 3 (services): PUT /api/services/{serviceId}. Changing a service affects future bookings only (BR-15).
export async function saveService(_serviceId: string, _draft: ServiceDraft): Promise<'stubbed'> {
  return 'stubbed'
}

// PHASE 3 (staff): POST /api/staff. A bookable staff member needs no login (TenantUsers.StaffMemberId is optional).
export async function createStaffMember(_displayName: string): Promise<'stubbed'> {
  return 'stubbed'
}

// PHASE 5 (public booking flow): creates a real booking on the owner's own page, then sends the
// confirmation to the owner, so they see exactly what a customer sees.
export async function sendTestBooking(): Promise<never> {
  throw new NotAvailableYet(5, 'Test bookings')
}

/** The hours provisioning created, as seven editable rows in the business's week order. */
export function toHoursRows(hours: BookingPageHours[], weekStartsOn: DayOfWeek): HoursRow[] {
  const days = Array.from({ length: 7 }, (_, i) => ((weekStartsOn + i) % 7) as DayOfWeek)
  return days.map((day) => {
    const h = hours.find((x) => x.day === day)
    const isOpen = !!h && !h.isClosed && !!h.open && !!h.close
    return { day, isOpen, open: (isOpen && h!.open) || '09:00', close: (isOpen && h!.close) || '17:00' }
  })
}

export function toServiceDraft(s: BookingPageService): ServiceDraft {
  return {
    name: s.name,
    durationMinutes: s.durationMinutes,
    bufferBeforeMinutes: s.bufferBeforeMinutes,
    bufferAfterMinutes: s.bufferAfterMinutes,
    price: s.price,
  }
}
