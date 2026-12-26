import { CalendarCheck, Clock, MapPin, Phone } from 'lucide-react'
import type { Metadata } from 'next'
import { notFound } from 'next/navigation'
import { DAY_NAMES, formatHours, weekFrom } from '@/booking/format'
import { Hero } from '@/booking/hero'
import { canonicalHost, loadBookingPage } from '@/booking/load'
import { OpenToday } from '@/booking/open-today'
import { ServiceList } from '@/booking/service-list'
import { structuredData } from '@/booking/structured-data'
import type { BookingLocation, BookingPage } from '@/booking/types'
import { presetFor } from '@/theme/presets'

interface Props {
  params: Promise<{ host: string }>
}

export const metadata: Metadata = { alternates: { canonical: '/' } }

/** Screen 1: the booking landing page. */
export default async function BookingLanding({ params }: Props) {
  const { host } = await params
  const page = await loadBookingPage(host)
  if (!page) notFound()

  const [location] = page.locations
  const place = page.locations.length > 1 ? `${page.locations.length} locations` : location?.name
  return (
    <>
      <script type="application/ld+json" dangerouslySetInnerHTML={{ __html: structuredData(page, canonicalHost(host)!) }} />
      <Hero page={page}>
        {/* Signup names the first location after the business; saying it twice helps nobody. */}
        {place && place !== page.businessName && (
          <p className="mt-1 flex items-center gap-1.5">
            <MapPin className="size-4 shrink-0" aria-hidden />
            {place}
          </p>
        )}
      </Hero>

      <main className="mx-auto -mt-10 max-w-5xl px-4 pb-section sm:px-6">
        {(location || page.policy) && (
          <div className="flex flex-wrap items-center gap-x-6 gap-y-2 rounded-card bg-surface p-pad shadow-card">
            {location && (
              <p className="flex items-center gap-2">
                <Clock className="size-4 shrink-0 text-accent-text" aria-hidden />
                <OpenToday
                  timeZone={location.timeZoneId}
                  hoursByDay={DAY_NAMES.map((_, day) => formatHours(location.hours.find((h) => h.day === day), page.timeFormat))}
                />
              </p>
            )}
            {page.policy && page.policy.freeCancellationHours > 0 && (
              <p className="flex items-center gap-2">
                <CalendarCheck className="size-4 shrink-0 text-accent-text" aria-hidden />
                <span>
                  Free cancellation up to <span className="num">{page.policy.freeCancellationHours}</span> hours before
                </span>
              </p>
            )}
          </div>
        )}

        <div className="mt-section grid items-start gap-section lg:grid-cols-[minmax(0,1fr)_19rem]">
          {page.isAcceptingBookings ? (
            <ServiceList page={page} layout={presetFor(page.style).serviceList} />
          ) : (
            <p className="rounded-card bg-surface p-pad shadow-card">{page.closedMessage}</p>
          )}
          {page.locations.length > 0 && (
            <aside className="grid gap-gap">
              {page.locations.map((l) => (
                <LocationCard key={l.id} location={l} page={page} />
              ))}
              {page.staff.length > 1 && <Team names={page.staff.map((s) => s.displayName)} />}
            </aside>
          )}
        </div>
      </main>
    </>
  )
}

function LocationCard({ location, page }: { location: BookingLocation; page: BookingPage }) {
  return (
    <section className="rounded-card border border-rule bg-surface p-pad">
      <h2 className="font-heading text-title font-semibold">{page.locations.length > 1 ? location.name : 'Opening hours'}</h2>
      <dl className="mt-3 grid gap-1.5">
        {weekFrom(page.weekStartsOn).map((day) => (
          <div key={day} className="flex justify-between gap-4">
            <dt className="text-ink-muted">{DAY_NAMES[day]}</dt>
            <dd className="num">{formatHours(location.hours.find((h) => h.day === day), page.timeFormat)}</dd>
          </div>
        ))}
      </dl>
      {location.phone && (
        <a href={`tel:${location.phone}`} className="mt-3 inline-flex min-h-11 items-center gap-2 font-semibold text-accent-text hover:underline">
          <Phone className="size-4" aria-hidden />
          <span className="num">{location.phone}</span>
        </a>
      )}
    </section>
  )
}

function Team({ names }: { names: string[] }) {
  return (
    <section className="rounded-card border border-rule bg-surface p-pad">
      <h2 className="font-heading text-title font-semibold">Our team</h2>
      <ul className="mt-3 flex flex-wrap gap-2">
        {names.map((name, i) => (
          <li key={i} className="rounded-pill bg-accent-subtle px-3 py-1 font-medium text-accent-subtle-fg">
            {name}
          </li>
        ))}
      </ul>
    </section>
  )
}
