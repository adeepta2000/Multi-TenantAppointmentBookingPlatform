import 'server-only'
import { cache } from 'react'
import { unstable_cache } from 'next/cache'
import { apiGet } from '@/tenancy/api'
import { hostRules, tenantHost } from '@/tenancy/hosts'
import type { BookingPage } from './types'

/** How long a published change (colour, price, hours) can take to appear. */
const REVALIDATE_SECONDS = 60

/** The [host] route segment (next.config.ts puts the request's host there) as the API knows it, or null. */
export function canonicalHost(hostParam: string): string | null {
  return tenantHost(hostParam, hostRules())
}

/**
 * The tenant's shopfront, or null when no business lives at this host.
 *
 * TENANT ISOLATION: the host is part of the cache key, so one tenant's page can never be served to
 * another's visitors. Failures throw and are not cached; ISR then keeps serving the last good page, so
 * the shopfront survives an API restart.
 */
export const loadBookingPage = cache(async (hostParam: string): Promise<BookingPage | null> => {
  const host = canonicalHost(hostParam)
  if (!host) return null

  return unstable_cache(
    async () => {
      const response = await apiGet(host, '/api/public/booking-page')
      if (response.status === 404) return null
      if (response.status !== 200) throw new Error(`Booking page API answered ${response.status} for ${host}`)
      return JSON.parse(response.body.toString('utf8')) as BookingPage
    },
    ['booking-page', host],
    { revalidate: REVALIDATE_SECONDS, tags: [`booking-page:${host}`] },
  )()
})
