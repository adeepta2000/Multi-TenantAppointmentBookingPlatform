import { formatTime } from '@/lib/format'
import { TimeFormat } from '@/lib/api/types'

const EXAMPLE_START = 10 * 60 // 10:00

/** What a booking at 10:00 really takes out of the day, as local "HH:mm" times. */
export function blockTimes(before: number, duration: number, after: number) {
  const at = (minutes: number) => {
    const m = (((EXAMPLE_START + minutes) % 1440) + 1440) % 1440
    return `${String(Math.floor(m / 60)).padStart(2, '0')}:${String(m % 60).padStart(2, '0')}`
  }
  return { blockedFrom: at(-before), start: at(0), end: at(duration), blockedUntil: at(duration + after), total: before + duration + after }
}

/**
 * The duration visualiser (§4.5): the real block a booking takes, as one bar. Buffers are the most
 * misunderstood idea in booking software, so the bar carries clock times and the sentence below it
 * answers the support question itself: "why can't I book at 10:45?"
 */
export function DurationBar({
  before,
  duration,
  after,
  name,
  timeFormat = TimeFormat.TwelveHour,
}: {
  before: number
  duration: number
  after: number
  /** Which option of the service this is, when it has several. */
  name?: string
  timeFormat?: TimeFormat
}) {
  const block = blockTimes(before, duration, after)
  const say = (time: string) => formatTime(time, timeFormat)
  const tick = (time: string) => say(time).replace(/ [AP]M$/, '')

  const segments = [
    { key: 'before', minutes: before, from: block.blockedFrom, label: `${before} buf` },
    { key: 'service', minutes: duration, from: block.start, label: `${duration} min service` },
    { key: 'after', minutes: after, from: block.end, label: `${after} buf` },
  ].filter((s) => s.minutes > 0)

  return (
    <figure className="rounded-control bg-canvas p-4">
      <figcaption className="text-14 text-ink">
        {name && <span className="text-ink-muted">{name} · </span>}
        Total block: <strong className="num font-semibold">{block.total} minutes</strong>
      </figcaption>

      {/* To scale, except that a very short part stays wide enough to read. */}
      <div aria-hidden className="mt-3 grid" style={{ gridTemplateColumns: segments.map((s) => `minmax(76px, ${s.minutes}fr)`).join(' ') }}>
        {segments.map((s, i) => (
          <div
            key={s.key}
            data-segment={s.key}
            className={[
              'num flex h-11 items-center justify-center truncate px-2 text-13 font-semibold',
              s.key === 'service' ? 'bg-service-2 text-service-2-ink' : 'hatched border-y border-rule text-ink-muted',
              i === 0 && 'rounded-l-control',
              i === segments.length - 1 && 'rounded-r-control',
            ]
              .filter(Boolean)
              .join(' ')}
          >
            {s.label}
          </div>
        ))}
        {segments.map((s, i) => (
          <div key={`${s.key}-tick`} className="num flex justify-between border-l border-ink-muted pt-1.5 pl-1 text-12 text-ink-muted last:border-r last:pr-1">
            <span>{tick(s.from)}</span>
            {i === segments.length - 1 && <span>{tick(block.blockedUntil)}</span>}
          </div>
        ))}
      </div>

      <p className="num mt-3 text-13 text-ink-muted">
        {before + after === 0 ? (
          <>
            No buffers: after a {say(block.start)} booking, the next can start at {say(block.end)}.
          </>
        ) : (
          <>
            A {say(block.start)} booking ends at {say(block.end)}, and the calendar stays blocked from {say(block.blockedFrom)} to {say(block.blockedUntil)}.
            {after > 0 && <> That's why nobody can book at {say(block.end)}.</>}
          </>
        )}
      </p>
    </figure>
  )
}
