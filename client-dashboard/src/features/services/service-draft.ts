import { catalogApi } from '@/lib/api/endpoints'
import { DeliveryMode, DepositType, type SaveServiceRequest, type ServiceView } from '@/lib/api/types'

/** The §4.2 calendar tints, given to services in this order. */
export const SERVICE_TINTS = [
  { hex: '#D9F99D', name: 'Lime' },
  { hex: '#DDD6FE', name: 'Violet' },
  { hex: '#FBCFE8', name: 'Pink' },
  { hex: '#A5F3FC', name: 'Cyan' },
] as const

export interface VariantDraft {
  /** Null until it is saved. A saved option can be switched off, never removed: bookings refer to it. */
  id: string | null
  name: string
  duration: string
  price: string
  isActive: boolean
}

/** What the editor holds. Numbers stay as typed, so a field can be empty while someone is editing it. */
export interface ServiceDraft {
  name: string
  categoryId: string
  description: string
  duration: string
  bufferBefore: string
  bufferAfter: string
  price: string
  depositType: DepositType
  depositValue: string
  isGroup: boolean
  capacity: string
  colorHex: string
  deliveryMode: DeliveryMode
  isBookableOnline: boolean
  locationIds: string[]
  variants: VariantDraft[]
  resources: { resourceTypeId: string; quantity: string }[]
}

export function newServiceDraft(locationIds: string[], serviceCount: number): ServiceDraft {
  return {
    name: '',
    categoryId: '',
    description: '',
    duration: '45',
    bufferBefore: '0',
    bufferAfter: '0',
    price: '0',
    depositType: DepositType.None,
    depositValue: '',
    isGroup: false,
    capacity: '10',
    colorHex: SERVICE_TINTS[serviceCount % SERVICE_TINTS.length]!.hex,
    deliveryMode: DeliveryMode.InPerson,
    isBookableOnline: true,
    locationIds: [...locationIds].sort(),
    variants: [],
    resources: [],
  }
}

export function toServiceDraft(s: ServiceView): ServiceDraft {
  return {
    name: s.name,
    categoryId: s.categoryId ?? '',
    description: s.description ?? '',
    duration: String(s.durationMinutes),
    bufferBefore: String(s.bufferBeforeMinutes),
    bufferAfter: String(s.bufferAfterMinutes),
    price: String(s.price),
    depositType: s.depositType,
    depositValue: s.depositType === DepositType.None ? '' : String(s.depositValue),
    isGroup: s.capacity > 1,
    capacity: String(s.capacity > 1 ? s.capacity : 10),
    colorHex: s.colorHex,
    deliveryMode: s.deliveryMode,
    isBookableOnline: s.isBookableOnline,
    locationIds: [...s.locationIds].sort(),
    variants: s.variants.map((v) => ({ id: v.id, name: v.name, duration: String(v.durationMinutes), price: String(v.price), isActive: v.isActive })),
    resources: s.resourceTypes.map((r) => ({ resourceTypeId: r.resourceTypeId, quantity: String(r.quantity) })),
  }
}

/** A typed number, or null when it is empty or not one. */
export function parseNumber(text: string): number | null {
  const value = Number(text)
  return text.trim() === '' || !Number.isFinite(value) ? null : value
}

/** The number as typed for drawing, or 0 while the field is empty. */
export const minutesOf = (text: string) => Math.max(0, Math.round(parseNumber(text) ?? 0))

function whole(text: string, min: number, max: number): boolean {
  const n = parseNumber(text)
  return n !== null && Number.isInteger(n) && n >= min && n <= max
}

export function durationError(text: string): string | null {
  return whole(text, 5, 720) && Number(text) % 5 === 0 ? null : 'Between 5 and 720 minutes, in steps of 5.'
}

export function priceError(text: string): string | null {
  const n = parseNumber(text)
  return n !== null && n >= 0 && Math.abs(Math.round(n * 100) - n * 100) < 1e-6 ? null : 'Enter a price of 0 or more, with at most two decimals.'
}

export type ServiceErrors = Partial<Record<string, string>>

/** The API's own rules, checked while typing. Keys are field names; options are "variant.0.name". */
export function validateService(d: ServiceDraft): ServiceErrors {
  const errors: ServiceErrors = {}
  const check = (key: string, message: string | null) => {
    if (message) errors[key] = message
  }
  const hasOptions = d.variants.some((v) => v.isActive)

  check('name', d.name.trim() ? null : 'Give the service a name customers will recognise.')
  check('duration', durationError(d.duration))
  check('price', priceError(d.price))
  for (const key of ['bufferBefore', 'bufferAfter'] as const) check(key, whole(d[key], 0, 240) ? null : 'Between 0 and 240 minutes.')
  if (d.isGroup) check('capacity', whole(d.capacity, 2, 500) ? null : 'A group has 2 to 500 places.')

  const deposit = parseNumber(d.depositValue)
  if (d.depositType === DepositType.Percentage) check('deposit', deposit !== null && deposit > 0 && deposit <= 100 ? null : 'Between 1 and 100 percent.')
  if (d.depositType === DepositType.Fixed) {
    const price = parseNumber(d.price) ?? 0
    check(
      'deposit',
      deposit !== null && deposit > 0 && deposit <= price
        ? null
        : hasOptions
          ? "Above 0, and no more than the service's own price."
          : 'Above 0, and no more than the price.',
    )
  }

  d.variants.forEach((v, i) => {
    const name = v.name.trim().toLowerCase()
    const repeated = d.variants.some((other, j) => j < i && other.name.trim().toLowerCase() === name)
    check(`variant.${i}.name`, !name ? 'Name this option.' : repeated ? 'Another option has this name.' : null)
    check(`variant.${i}.duration`, durationError(v.duration))
    check(`variant.${i}.price`, priceError(v.price))
  })
  d.resources.forEach((r, i) => check(`resource.${i}`, whole(r.quantity, 1, 20) ? null : 'Between 1 and 20.'))
  return errors
}

export function toServiceRequest(d: ServiceDraft): SaveServiceRequest {
  return {
    name: d.name.trim(),
    categoryId: d.categoryId, // '' clears it
    description: d.description.trim(),
    durationMinutes: Number(d.duration),
    bufferBeforeMinutes: Number(d.bufferBefore),
    bufferAfterMinutes: Number(d.bufferAfter),
    price: Number(d.price),
    depositType: d.depositType,
    depositValue: d.depositType === DepositType.None ? 0 : Number(d.depositValue),
    capacity: d.isGroup ? Number(d.capacity) : 1,
    colorHex: d.colorHex,
    deliveryMode: d.deliveryMode,
    isBookableOnline: d.isBookableOnline,
    locationIds: d.locationIds,
  }
}

/**
 * Saves the service, then what it needs, then its options: three resources in the API. Each step reports the
 * service as it now stands, so when a later one fails, trying again continues from there instead of creating
 * the service a second time.
 */
export async function saveService(
  draft: ServiceDraft,
  current: ServiceView | null,
  displayOrder: number,
  onProgress: (saved: ServiceView) => void,
  calls: Pick<typeof catalogApi, 'createService' | 'updateService' | 'setResourceTypes' | 'addVariant' | 'updateVariant'> = catalogApi,
): Promise<ServiceView> {
  const request = toServiceRequest(draft)
  let saved = current ? await calls.updateService(current.id, request) : await calls.createService({ ...request, displayOrder })
  onProgress(saved)

  const wanted = draft.resources.map((r) => ({ resourceTypeId: r.resourceTypeId, quantity: Number(r.quantity) }))
  const has = saved.resourceTypes
  if (wanted.length !== has.length || wanted.some((w) => !has.some((h) => h.resourceTypeId === w.resourceTypeId && h.quantity === w.quantity))) {
    saved = await calls.setResourceTypes(saved.id, wanted)
    onProgress(saved)
  }

  for (const [i, v] of draft.variants.entries()) {
    const body = { name: v.name.trim(), durationMinutes: Number(v.duration), price: Number(v.price), displayOrder: i }
    // An option added by an earlier, interrupted attempt has no id in the draft yet: names are unique, so match on that.
    const existing = saved.variants.find((s) => (v.id ? s.id === v.id : s.name.toLowerCase() === body.name.toLowerCase()))
    if (!existing) {
      saved = await calls.addVariant(saved.id, body)
    } else if (
      existing.name !== body.name ||
      existing.durationMinutes !== body.durationMinutes ||
      existing.price !== body.price ||
      existing.displayOrder !== i ||
      existing.isActive !== v.isActive
    ) {
      saved = await calls.updateVariant(saved.id, existing.id, { ...body, isActive: v.isActive })
    } else continue
    onProgress(saved)
  }
  return saved
}
