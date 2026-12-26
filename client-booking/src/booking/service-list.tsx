import { clsx } from 'clsx'
import { Clock, Video } from 'lucide-react'
import type { StylePreset } from '@/theme/presets'
import { formatDuration, formatPrice, groupByCategory } from './format'
import type { BookingPage, BookingService } from './types'

export function ServiceList({ page, layout }: { page: BookingPage; layout: StylePreset['serviceList'] }) {
  const table = layout === 'table'
  return (
    <div className="grid gap-section">
      {groupByCategory(page.services).map(([category, services]) => (
        <section key={category} aria-label={category}>
          <h2 className="mb-3 font-heading text-section font-semibold">{category}</h2>
          <ul className={table ? 'divide-y divide-rule overflow-hidden rounded-card border border-rule bg-surface' : 'grid gap-gap'}>
            {services.map((service) => (
              <li key={service.id} className={clsx('flex items-center gap-4 p-pad', !table && 'rounded-card bg-surface shadow-card')}>
                <ServiceSummary service={service} page={page} />
                <a
                  href={`/book/${service.id}`}
                  aria-label={`Book ${service.name}`}
                  className="grid h-control shrink-0 place-items-center rounded-control border border-accent-edge bg-accent px-5 font-semibold text-accent-fg transition-colors hover:bg-accent-hover"
                >
                  Book
                </a>
              </li>
            ))}
          </ul>
        </section>
      ))}
    </div>
  )
}

export function ServiceSummary({ service, page }: { service: BookingService; page: BookingPage }) {
  return (
    <div className="min-w-0 flex-1">
      <h3 className="font-heading text-title font-semibold wrap-break-word">{service.name}</h3>
      {service.description && <p className="mt-0.5 line-clamp-2 text-ink-muted">{service.description}</p>}
      <p className="mt-2 flex flex-wrap items-center gap-x-3 gap-y-1.5">
        <span className="num font-semibold">{formatPrice(service.price, page.currencyCode, page.locale)}</span>
        <span className="num inline-flex items-center gap-1.5 rounded-pill bg-accent-subtle px-2.5 py-0.5 font-medium text-accent-subtle-fg">
          <Clock className="size-3.5" aria-hidden />
          {formatDuration(service.durationMinutes)}
        </span>
        {service.deliveryMode !== 1 && (
          <span className="inline-flex items-center gap-1.5 text-ink-muted">
            <Video className="size-3.5" aria-hidden />
            {service.deliveryMode === 2 ? 'Online' : 'In person or online'}
          </span>
        )}
      </p>
    </div>
  )
}
