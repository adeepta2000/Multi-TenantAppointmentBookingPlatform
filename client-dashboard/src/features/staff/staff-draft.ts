import type { ServiceView, StaffServiceTerms, StaffView } from '@/lib/api/types'
import { durationError, parseNumber, priceError } from '@/features/services/service-draft'

/** Someone's own duration and price, as typed. Empty = the service's own (FR-3.5). */
export interface TermsDraft {
  duration: string
  price: string
}

export interface StaffDraft {
  firstName: string
  lastName: string
  displayName: string
  email: string
  phone: string
  bio: string
  primaryLocationId: string
  isBookableOnline: boolean
  /** By service id: everything they perform, including services not offered at the moment. */
  services: Record<string, TermsDraft & { variants: Record<string, TermsDraft> }>
}

const text = (n: number | null) => (n === null ? '' : String(n))

export function toStaffDraft(s: StaffView): StaffDraft {
  return {
    firstName: s.firstName,
    lastName: s.lastName,
    displayName: s.displayName,
    email: s.email ?? '',
    phone: s.phone ?? '',
    bio: s.bio ?? '',
    primaryLocationId: s.primaryLocationId ?? '',
    isBookableOnline: s.isBookableOnline,
    services: Object.fromEntries(
      s.services.map((x) => [
        x.serviceId,
        {
          duration: text(x.durationMinutes),
          price: text(x.price),
          variants: Object.fromEntries(x.variants.map((v) => [v.variantId, { duration: text(v.durationMinutes), price: text(v.price) }])),
        },
      ]),
    ),
  }
}

export const toStaffRequest = ({ services: _, ...details }: StaffDraft) => details

/** The API replaces the whole list, so this carries every service, including those the page does not show. */
export function toTerms(services: StaffDraft['services']): StaffServiceTerms[] {
  return Object.entries(services).map(([serviceId, s]) => ({
    serviceId,
    durationMinutes: parseNumber(s.duration),
    price: parseNumber(s.price),
    variants: Object.entries(s.variants)
      .map(([variantId, v]) => ({ variantId, durationMinutes: parseNumber(v.duration), price: parseNumber(v.price) }))
      .filter((v) => v.durationMinutes !== null || v.price !== null),
  }))
}

/** Keys are field names; terms are "serviceId.duration" or "serviceId.variantId.price". */
export function validateStaff(d: StaffDraft): Partial<Record<string, string>> {
  const errors: Partial<Record<string, string>> = {}
  if (!d.firstName.trim()) errors.firstName = 'A first name is needed.'
  const terms = (key: string, t: TermsDraft) => {
    const duration = t.duration.trim() ? durationError(t.duration) : null
    const price = t.price.trim() ? priceError(t.price) : null
    if (duration) errors[`${key}.duration`] = duration
    if (price) errors[`${key}.price`] = price
  }
  for (const [id, s] of Object.entries(d.services)) {
    terms(id, s)
    for (const [variantId, v] of Object.entries(s.variants)) terms(`${id}.${variantId}`, v)
  }
  return errors
}

/** The lines a service takes in the table: itself, or one per option the customer can pick. */
export function termLines(service: ServiceView): { key: string; variantId: string | null; name: string; durationMinutes: number; price: number }[] {
  const options = service.variants.filter((v) => v.isActive)
  return options.length === 0
    ? [{ key: service.id, variantId: null, name: service.name, durationMinutes: service.durationMinutes, price: service.price }]
    : options.map((v) => ({ key: `${service.id}.${v.id}`, variantId: v.id, name: v.name, durationMinutes: v.durationMinutes, price: v.price }))
}
