import type { ReactNode } from 'react'
import type { AffectedBooking } from '@/lib/api/types'
import { useBusiness } from '@/features/setup/use-business'
import { localTimes } from './affected'

/** Every booking a change would affect, never a shortened list. `why` explains each one. */
export function BookingList({ bookings, why }: { bookings: readonly AffectedBooking[]; why?: (b: AffectedBooking) => ReactNode }) {
  const { date, time } = useBusiness()
  return (
    <ul className="max-h-72 divide-y divide-rule overflow-y-auto rounded-control bg-surface text-ink" tabIndex={0} aria-label="Affected bookings">
      {bookings.map((b) => {
        const t = localTimes(b)
        return (
          <li key={b.id} className="flex flex-wrap items-baseline gap-x-4 gap-y-0.5 px-4 py-2.5 text-13">
            <span className="num w-28 font-semibold">{date(t.date, { weekday: true })}</span>
            <span className="num w-40">
              {time(t.start)} to {time(t.end)}
            </span>
            <span className="min-w-28 flex-1">{b.serviceName}</span>
            {why && <span className="num text-ink-muted">{why(b)}</span>}
            <span className="font-mono text-12 text-ink-muted">{b.reference}</span>
          </li>
        )
      })}
    </ul>
  )
}
