import type { NextConfig } from 'next'

const config: NextConfig = {
  // This app has its own lockfile inside a larger repository; without this Next guesses the root.
  outputFileTracingRoot: import.meta.dirname,
  poweredByHeader: false,
  // A CDN may serve a page this old while it fetches a new one. The default is a year, which could show a
  // quiet business's old prices to its next visitor.
  expireTime: 3600,

  /*
   * WILDCARD SUBDOMAINS AND CUSTOM DOMAINS (docs/spec.md §2.2, §2.9)
   *
   * nadia.slotly.app/ and booking.nadiasalon.com/ are both served by /sites/{host}/: the host becomes a
   * route segment, so each tenant's page is cached (ISR) under its own key. A page that read the Host
   * header itself would have to render on every request.
   *
   * Every host is captured here and judged in one place, src/tenancy/hosts.ts. A visitor asking for
   * /sites/other-business directly lands on /sites/{host}/sites/other-business, which is a 404.
   *
   * WHY NOT MIDDLEWARE: under `next start` (15.5) a path rewritten by middleware is matched for ISR by its
   * original URL, so the page silently becomes no-store. Check for `x-nextjs-cache: HIT` if this changes.
   */
  async rewrites() {
    const has = [{ type: 'host' as const, value: '(?<host>.+)' }]
    return {
      // Every rule here runs in turn on the result of the one before, so '/' has to come last: first, its
      // result would be rewritten a second time.
      beforeFiles: [
        { source: '/:path((?!_next/|fonts/|api/).+)', has, destination: '/sites/:host/:path' },
        { source: '/', has, destination: '/sites/:host' },
      ],
      afterFiles: [],
      fallback: [],
    }
  },

  async headers() {
    return [
      // Font file names carry a version, so a new cut is a new URL and these never need revalidating.
      { source: '/fonts/:file*.woff2', headers: [{ key: 'Cache-Control', value: 'public, max-age=31536000, immutable' }] },
      {
        source: '/:path*',
        headers: [
          { key: 'X-Content-Type-Options', value: 'nosniff' },
          { key: 'Referrer-Policy', value: 'strict-origin-when-cross-origin' },
        ],
      },
    ]
  },
}

export default config
