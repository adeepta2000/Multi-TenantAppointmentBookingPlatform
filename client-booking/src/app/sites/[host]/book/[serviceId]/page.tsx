import { ArrowLeft, Phone } from 'lucide-react'
import type { Metadata } from 'next'
import { notFound } from 'next/navigation'
import { loadBookingPage } from '@/booking/load'
import { ServiceSummary } from '@/booking/service-list'

interface Props {
  params: Promise<{ host: string; serviceId: string }>
}

export const metadata: Metadata = { robots: { index: false } }

/**
 * PLACEHOLDER for screens 2 to 7 (staff, time, details, confirmation). It exists so that "Book" on the
 * landing page leads somewhere honest instead of to a 404. Replace it with the booking flow.
 */
export default async function BookService({ params }: Props) {
  const { host, serviceId } = await params
  const page = await loadBookingPage(host)
  const service = page?.services.find((s) => s.id === serviceId)
  if (!page || !page.isAcceptingBookings || !service) notFound()

  const phone = page.locations.find((l) => l.phone)?.phone
  return (
    <main className="mx-auto max-w-xl px-4 py-section">
      <a href="/" className="inline-flex min-h-11 items-center gap-2 font-semibold text-accent-text hover:underline">
        <ArrowLeft className="size-4" aria-hidden />
        {page.businessName}
      </a>
      <div className="mt-3 rounded-card bg-surface p-pad shadow-card">
        <ServiceSummary service={service} page={page} />
      </div>
      <h1 className="mt-section font-heading text-section font-semibold">Choosing a time online isn’t available yet</h1>
      <p className="mt-2 text-ink-muted">Please contact {page.businessName} to book this appointment.</p>
      {phone && (
        <a
          href={`tel:${phone}`}
          className="mt-4 inline-flex h-control items-center gap-2 rounded-control border border-accent-edge bg-accent px-5 font-semibold text-accent-fg hover:bg-accent-hover"
        >
          <Phone className="size-4" aria-hidden />
          <span className="num">{phone}</span>
        </a>
      )}
    </main>
  )
}
