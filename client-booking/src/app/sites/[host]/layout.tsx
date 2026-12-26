import type { Metadata, Viewport } from 'next'
import { notFound } from 'next/navigation'
import type { ReactNode } from 'react'
import { canonicalHost, loadBookingPage } from '@/booking/load'
import { deriveAccentTheme } from '@/theme/accent'
import { presetFor } from '@/theme/presets'
import { themeCss } from '@/theme/theme-css'

interface Props {
  params: Promise<{ host: string }>
}

// Pages are rendered on a tenant's first visit and then served from cache (ISR). Nothing is built ahead:
// a new tenant is live the moment signup finishes. Must be a literal; matches REVALIDATE_SECONDS.
export const revalidate = 60
export function generateStaticParams() {
  return []
}

export async function generateMetadata({ params }: Props): Promise<Metadata> {
  const { host } = await params
  const page = await loadBookingPage(host)
  if (!page) return {}
  const theme = deriveAccentTheme(page.accentColorHex)

  const services = page.services.slice(0, 4).map((s) => s.name)
  const title = `${page.businessName} | Book online`
  const description = services.length
    ? `Book an appointment with ${page.businessName} online. ${services.join(', ')} and more, with live prices and durations.`
    : `${page.businessName}: contact details and opening hours.`
  return {
    metadataBase: new URL(`https://${canonicalHost(host)}`),
    title,
    description,
    openGraph: { type: 'website', siteName: page.businessName, title, description, url: '/', images: page.logoUrl ? [page.logoUrl] : undefined },
    // Without their own favicon a tenant still gets a tab icon in their colour, not a 404.
    icons: { icon: page.faviconUrl ?? tileIcon(theme.accent) },
  }
}

function tileIcon(accent: string): string {
  return `data:image/svg+xml,${encodeURIComponent(`<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 32 32"><rect width="32" height="32" rx="9" fill="${accent}"/></svg>`)}`
}

export async function generateViewport({ params }: Props): Promise<Viewport> {
  const page = await loadBookingPage((await params).host)
  return { themeColor: deriveAccentTheme(page?.accentColorHex).accent }
}

export default async function TenantLayout({ children, params }: Props & { children: ReactNode }) {
  const page = await loadBookingPage((await params).host)
  if (!page) notFound()

  const preset = presetFor(page.style)

  return (
    <>
      {/* Before any content, so the first paint already carries the tenant's brand. */}
      <style dangerouslySetInnerHTML={{ __html: themeCss(deriveAccentTheme(page.accentColorHex), preset) }} />
      <div data-preset={preset.name} className="min-h-dvh bg-paper font-body text-body text-ink">
        {children}
        {page.showPoweredBy && <footer className="px-4 pb-8 text-center text-ink-muted">Bookings by Slotly</footer>}
      </div>
    </>
  )
}
