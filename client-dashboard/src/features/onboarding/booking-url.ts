const ROOT = import.meta.env.VITE_BOOKING_ROOT_DOMAIN ?? 'slotly.app'

/** The public booking page for a slug. Matches TenantHostClassifier.BookingPageUrl in the API. */
export function bookingPageUrl(slug: string): string {
  return `https://${slug}.${ROOT}`
}

export const BOOKING_ROOT_DOMAIN = ROOT

/**
 * Suggests a booking address from a business name while the owner types. The API has the final say
 * (reserved words, collisions get a suffix); this only shows a sensible preview.
 */
export function suggestSlug(businessName: string): string {
  return businessName
    .normalize('NFKD')
    .replace(/[\u0300-\u036f]/g, '')
    .toLowerCase()
    .replace(/&/g, ' and ')
    .replace(/[^a-z0-9]+/g, '-')
    .replace(/-{2,}/g, '-')
    .replace(/^-|-$/g, '')
    .slice(0, 50)
    .replace(/-$/, '')
}

export function cleanSlugInput(input: string): string {
  return input.toLowerCase().replace(/[^a-z0-9-]/g, '').replace(/-{2,}/g, '-').slice(0, 60)
}
