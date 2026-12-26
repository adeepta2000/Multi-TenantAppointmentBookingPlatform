import { useEffect, useState } from 'react'
import { Plus, Trash2 } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/form'
import type { DayOfWeek } from '@/lib/api/types'
import { DAY_NAMES } from '@/lib/format'
import { addRange, DAY_END, normalise, toMinutes, toTime, type Range } from './week'

/** One day of the grid as typed times: exact, and usable without a mouse. */
export function DayTimes({ day, ranges, opening, onChange }: { day: DayOfWeek; ranges: Range[]; opening: Range[]; onChange: (ranges: Range[]) => void }) {
  const last = ranges.at(-1)
  const next: Range | null = !last ? (opening[0] ?? { start: 9 * 60, end: 17 * 60 }) : last.end + 60 < DAY_END ? { start: last.end + 60, end: Math.min(DAY_END, last.end + 4 * 60) } : null

  return (
    <section aria-label={`${DAY_NAMES[day]} hours`}>
      <h3 className="text-14 font-semibold text-ink">{DAY_NAMES[day]}</h3>
      {ranges.length === 0 && <p className="mt-1 text-13 text-ink-muted">Not working.</p>}
      <ul className="mt-2 flex flex-col gap-2">
        {ranges.map((r, i) => (
          <RangeRow
            key={`${day}-${i}`}
            day={day}
            range={r}
            onChange={(changed) => onChange(normalise(ranges.map((x, j) => (j === i ? changed : x))))}
            onRemove={() => onChange(ranges.filter((_, j) => j !== i))}
          />
        ))}
      </ul>
      <div className="mt-3 flex gap-2">
        <Button size="sm" variant="secondary" disabled={!next} onClick={() => next && onChange(addRange(ranges, next))}>
          <Plus className="size-4" aria-hidden /> Add hours
        </Button>
        {ranges.length > 0 && (
          <Button size="sm" variant="ghost" onClick={() => onChange([])}>
            Clear day
          </Button>
        )}
      </div>
    </section>
  )
}

/** Commits when the field is left or Enter is pressed: half-typed times must not jump around the grid. */
function RangeRow({ day, range, onChange, onRemove }: { day: DayOfWeek; range: Range; onChange: (r: Range) => void; onRemove: () => void }) {
  const [start, setStart] = useState(toTime(range.start))
  const [end, setEnd] = useState(toTime(range.end))
  useEffect(() => {
    setStart(toTime(range.start))
    setEnd(toTime(range.end))
  }, [range.start, range.end])

  const valid = !!start && !!end && end > start
  function commit() {
    if (valid && (start !== toTime(range.start) || end !== toTime(range.end))) onChange({ start: toMinutes(start), end: toMinutes(end) })
  }
  const field = {
    type: 'time',
    className: 'h-9 w-30 px-2.5',
    'aria-invalid': !valid || undefined,
    onBlur: commit,
    onKeyDown: (e: React.KeyboardEvent) => {
      if (e.key === 'Enter') commit()
    },
  }

  return (
    <li>
      <div className="flex items-center gap-1.5">
        <Input {...field} value={start} onChange={(e) => setStart(e.target.value)} aria-label={`${DAY_NAMES[day]} from`} />
        <span className="text-13 text-ink-muted">to</span>
        <Input {...field} value={end} onChange={(e) => setEnd(e.target.value)} aria-label={`${DAY_NAMES[day]} until`} />
        <button type="button" onClick={onRemove} aria-label={`Remove ${DAY_NAMES[day]} ${start} to ${end}`} className="grid size-8 shrink-0 place-items-center rounded-control text-ink-muted hover:bg-violet-soft hover:text-ink">
          <Trash2 className="size-4" aria-hidden />
        </button>
      </div>
      {!valid && <p className="mt-1 text-12 font-medium text-status-noshow">The end must be after the start.</p>}
    </li>
  )
}
