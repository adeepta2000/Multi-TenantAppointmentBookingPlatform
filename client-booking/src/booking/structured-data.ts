import { DAY_NAMES } from './format'
import type { BookingPage } from './types'

/** schema.org data, so search results can show the business's phone number and opening hours. */
export function structuredData(page: BookingPage, host: string): string {
  const [location] = page.locations
  const data = {
    '@context': 'https://schema.org',
    '@type': 'LocalBusiness',
    name: page.businessName,
    url: `https://${host}/`,
    image: page.logoUrl ? `https://${host}${page.logoUrl}` : undefined,
    telephone: location?.phone ?? undefined,
    openingHoursSpecification: location?.hours
      .filter((h) => !h.isClosed && h.open && h.close)
      .map((h) => ({ '@type': 'OpeningHoursSpecification', dayOfWeek: DAY_NAMES[h.day], opens: h.open, closes: h.close })),
  }
  // Tenant text goes inside a <script>: escaping "<" means it can never close the tag.
  return JSON.stringify(data).replace(/</g, '\\u003c')
}
