/**
 * The duration visualiser (§4.5): the real block a booking takes, service plus buffers. Buffers are the
 * most misunderstood idea in booking software; one line of picture answers "why can't I book at 10:45?"
 */
export function DurationBar({ before, duration, after }: { before: number; duration: number; after: number }) {
  const total = Math.max(1, before + duration + after)
  const pct = (m: number) => `${(m / total) * 100}%`

  return (
    <figure className="rounded-control bg-canvas p-4">
      <figcaption className="text-13 text-ink-muted">
        Each booking blocks <strong className="num text-ink">{before + duration + after} minutes</strong> of the calendar
      </figcaption>
      <div className="mt-3 flex h-10 overflow-hidden rounded-control text-12 font-semibold" aria-hidden>
        {before > 0 && (
          <div style={{ width: pct(before) }} className="hatched flex items-center justify-center text-ink-muted">
            <span className="num truncate px-1">{before}</span>
          </div>
        )}
        <div style={{ width: pct(duration) }} className="flex items-center justify-center bg-service-2 text-service-2-ink">
          <span className="num truncate px-2">{duration} min service</span>
        </div>
        {after > 0 && (
          <div style={{ width: pct(after) }} className="hatched flex items-center justify-center text-ink-muted">
            <span className="num truncate px-1">{after} buf</span>
          </div>
        )}
      </div>
      <p className="sr-only">
        {before} minutes before, {duration} minutes of service, {after} minutes after.
      </p>
    </figure>
  )
}
