import { apiGet } from '@/tenancy/api'
import { hostRules, tenantHost } from '@/tenancy/hosts'

const ASSETS = new Set(['logo', 'favicon'])

/** The tenant's logo and favicon, from the booking page's own address. The URL is versioned by the API. */
export async function GET(request: Request, { params }: { params: Promise<{ asset: string }> }) {
  const { asset } = await params
  const host = tenantHost(request.headers.get('host'), hostRules())
  if (!host || !ASSETS.has(asset)) return new Response(null, { status: 404 })

  const upstream = await apiGet(host, `/api/public/booking-page/${asset}`)
  if (upstream.status !== 200) return new Response(null, { status: upstream.status === 404 ? 404 : 502 })

  return new Response(new Uint8Array(upstream.body), {
    headers: {
      'Content-Type': upstream.headers['content-type'] ?? 'application/octet-stream',
      'Cache-Control': 'public, max-age=86400',
      'X-Content-Type-Options': 'nosniff',
      // The same path serves a different image on every tenant's host.
      Vary: 'Host',
    },
  })
}
