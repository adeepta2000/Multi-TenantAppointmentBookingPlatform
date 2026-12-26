import { useRef, useState, type PointerEvent } from 'react'
import { cn } from '@/lib/cn'
import type { DayOfWeek } from '@/lib/api/types'
import { DAY_NAMES, formatMinutes } from '@/lib/format'
import { addRange, DAY_END, removeRange, SNAP, snap, toMinutes, totalMinutes, toTime, type Range, type Week } from './week'

const HOUR_PX = 40

/** Something drawn behind the working hours: a break, or hours at another location. */
export interface Overlay extends Range {
  day: DayOfWeek
  label: string
}

type Drag =
  | { kind: 'paint' | 'erase'; day: DayOfWeek; toDay: DayOfWeek; anchor: number; at: number; moved: boolean }
  | { kind: 'resize'; day: DayOfWeek; index: number; edge: 'start' | 'end'; at: number }

/**
 * Seven columns to paint on (§4.5). Drag across empty time to add hours, over one day or several; drag
 * across existing hours to cut them out; drag an edge to move it. The day headings are buttons that open
 * the same day as typed times, which is the keyboard and precision route.
 */
export function WeekGrid({
  week,
  days,
  opening,
  overlays,
  selected,
  time,
  onChange,
  onSelect,
}: {
  week: Week
  days: DayOfWeek[]
  /** When the location is open; the rest of each column is shaded. */
  opening: Week
  overlays: Overlay[]
  selected: DayOfWeek
  time: (time: string) => string
  onChange: (week: Week) => void
  onSelect: (day: DayOfWeek) => void
}) {
  const body = useRef<HTMLDivElement>(null)
  const [drag, setDrag] = useState<Drag | null>(null)

  // Six in the morning to eleven at night, stretched to whatever is already outside that.
  const all = [...Object.values(week), ...Object.values(opening)].flat()
  const firstHour = Math.floor(Math.min(6 * 60, ...all.map((r) => r.start)) / 60)
  const lastHour = Math.ceil(Math.max(23 * 60, ...all.map((r) => r.end)) / 60)
  const hours = Array.from({ length: lastHour - firstHour }, (_, i) => firstHour + i)
  const top = (minutes: number) => ((minutes - firstHour * 60) / 60) * HOUR_PX
  const place = (r: Range) => ({ top: top(r.start), height: top(r.end) - top(r.start) })

  function locate(e: PointerEvent): { day: DayOfWeek; minutes: number } {
    const box = body.current!.getBoundingClientRect()
    const column = Math.min(6, Math.max(0, Math.floor(((e.clientX - box.left) / box.width) * 7)))
    return { day: days[column]!, minutes: firstHour * 60 + ((e.clientY - box.top) / HOUR_PX) * 60 }
  }

  function start(e: PointerEvent) {
    if (e.button !== 0) return
    const { day, minutes } = locate(e)
    const anchor = Math.max(0, Math.floor(minutes / SNAP) * SNAP)
    const handle = (e.target as HTMLElement).closest<HTMLElement>('[data-edge]')
    e.currentTarget.setPointerCapture(e.pointerId)
    e.preventDefault()
    onSelect(day)
    if (handle) {
      const index = Number(handle.dataset.index)
      const edge = handle.dataset.edge as 'start' | 'end'
      setDrag({ kind: 'resize', day, index, edge, at: week[day][index]![edge] })
    } else {
      const inside = week[day].some((r) => minutes >= r.start && minutes < r.end)
      setDrag({ kind: inside ? 'erase' : 'paint', day, toDay: day, anchor, at: anchor + SNAP, moved: false })
    }
  }

  function move(e: PointerEvent) {
    if (!drag) return
    const { day, minutes } = locate(e)
    if (drag.kind === 'resize') {
      setDrag({ ...drag, at: snap(minutes) })
      return
    }
    // The cell the drag began in always counts, whichever way it goes.
    const at = minutes < drag.anchor ? Math.max(firstHour * 60, Math.floor(minutes / SNAP) * SNAP) : Math.max(drag.anchor + SNAP, snap(minutes))
    setDrag({ ...drag, toDay: day, at, moved: drag.moved || at !== drag.at || day !== drag.day })
  }

  function preview(d: Drag): Week {
    if (d.kind === 'resize') {
      const current = week[d.day][d.index]!
      const resized =
        d.edge === 'start' ? { start: Math.min(d.at, current.end - SNAP), end: current.end } : { start: current.start, end: Math.max(d.at, current.start + SNAP) }
      return { ...week, [d.day]: addRange(week[d.day].filter((_, i) => i !== d.index), resized) }
    }
    if (!d.moved) return week // a click only selects the day
    const range = { start: Math.min(d.anchor, d.at), end: Math.min(DAY_END, Math.max(d.anchor + SNAP, d.at)) }
    const [a, b] = [days.indexOf(d.day), days.indexOf(d.toDay)].sort((x, y) => x - y) as [number, number]
    const next = { ...week }
    for (const day of days.slice(a, b + 1)) next[day] = d.kind === 'paint' ? addRange(next[day], range) : removeRange(next[day], range)
    return next
  }

  function finish() {
    if (drag) onChange(preview(drag))
    setDrag(null)
  }

  const shown = drag ? preview(drag) : week
  /** "10 AM", not "10:00 AM": the columns are narrow. */
  const short = (minutes: number) => time(toTime(minutes)).replace(':00 ', ' ')

  return (
    <div className="select-none">
      <div className="grid grid-cols-[52px_repeat(7,minmax(0,1fr))]">
        <div />
        {days.map((day) => {
          const total = totalMinutes(shown[day])
          return (
            <button
              key={day}
              type="button"
              aria-pressed={selected === day}
              onClick={() => onSelect(day)}
              className={cn('mx-0.5 mb-2 rounded-control px-1 py-1.5 text-center', selected === day ? 'bg-violet-soft' : 'hover:bg-canvas')}
            >
              <span className="block text-13 font-semibold text-ink">
                {DAY_NAMES[day].slice(0, 3)}
                <span className="sr-only">{DAY_NAMES[day].slice(3)}</span>
              </span>
              <span className="num block text-11 text-ink-muted">{total === 0 ? 'Off' : formatMinutes(total)}</span>
            </button>
          )
        })}
      </div>

      <div className="grid grid-cols-[52px_minmax(0,1fr)]">
        <div className="relative" aria-hidden>
          {hours.map((h, i) => (
            <span key={h} className="num absolute right-2 -translate-y-1/2 text-11 whitespace-nowrap text-ink-muted" style={{ top: i * HOUR_PX }}>
              {time(toTime(h * 60)).replace(':00 ', ' ')}
            </span>
          ))}
        </div>

        <div
          ref={body}
          data-week-grid
          onPointerDown={start}
          onPointerMove={move}
          onPointerUp={finish}
          onPointerCancel={() => setDrag(null)}
          className="relative grid cursor-crosshair touch-none grid-cols-7 overflow-hidden rounded-control border border-rule bg-canvas"
          style={{ height: hours.length * HOUR_PX }}
        >
          {days.map((day) => (
            <div key={day} className="relative border-l border-rule first:border-l-0">
              {opening[day].map((r) => (
                <div key={r.start} className="absolute inset-x-0 bg-surface" style={place(r)} />
              ))}
              {shown[day].map((r, i) => (
                <div
                  key={i}
                  className="absolute inset-x-1 overflow-hidden rounded-control bg-service-2 px-1 py-1 text-11 font-semibold whitespace-nowrap text-service-2-ink"
                  style={place(r)}
                >
                  <span className="num block leading-tight">{short(r.start)}</span>
                  {r.end - r.start >= 60 && <span className="num block leading-tight">{short(r.end)}</span>}
                  <span data-edge="start" data-index={i} className="absolute inset-x-0 top-0 z-10 h-2 cursor-ns-resize" />
                  <span data-edge="end" data-index={i} className="absolute inset-x-0 bottom-0 z-10 h-2 cursor-ns-resize" />
                </div>
              ))}
              {overlays
                .filter((o) => o.day === day)
                .map((o, i) => (
                  <div
                    key={i}
                    title={`${o.label}, ${time(toTime(o.start))} to ${time(toTime(o.end))}`}
                    className="hatched pointer-events-none absolute inset-x-1 overflow-hidden border-y border-rule px-1.5 text-11 text-ink-muted"
                    style={place(o)}
                  >
                    <span className="block truncate">{o.label}</span>
                  </div>
                ))}
            </div>
          ))}
          {hours.slice(1).map((h, i) => (
            <div key={h} aria-hidden className="pointer-events-none absolute inset-x-0 border-t border-rule/70" style={{ top: (i + 1) * HOUR_PX }} />
          ))}
        </div>
      </div>
    </div>
  )
}

export const overlay = (day: DayOfWeek, label: string, start: string, end: string): Overlay => ({ day, label, start: toMinutes(start), end: toMinutes(end) })
