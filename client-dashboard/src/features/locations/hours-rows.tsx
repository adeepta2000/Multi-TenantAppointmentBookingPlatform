import { Input } from '@/components/ui/form'
import { cn } from '@/lib/cn'
import { TimeFormat, type DayOfWeek } from '@/lib/api/types'
import { DAY_NAMES } from '@/lib/format'
import type { HoursRow } from '@/features/onboarding/api'

export function invalidHours(rows: readonly HoursRow[]): DayOfWeek[] {
  return rows.filter((r) => r.isOpen && !(r.open && r.close && r.close > r.open)).map((r) => r.day)
}

/** The week's opening hours, one row per day, in local wall-clock time (BR-05). */
export function HoursRows({ rows, onChange, timeFormat }: { rows: HoursRow[]; onChange: (rows: HoursRow[]) => void; timeFormat: TimeFormat }) {
  const invalid = invalidHours(rows)
  const lang = timeFormat === TimeFormat.TwentyFourHour ? 'en-GB' : undefined
  const update = (day: DayOfWeek, patch: Partial<HoursRow>) => onChange(rows.map((r) => (r.day === day ? { ...r, ...patch } : r)))

  return (
    <ul className="divide-y divide-rule rounded-control border border-rule">
      {rows.map((r) => {
        const dayName = DAY_NAMES[r.day]
        const bad = invalid.includes(r.day)
        return (
          <li key={r.day} className="flex h-14 items-center gap-3 px-4">
            <label className="flex w-36 cursor-pointer items-center gap-3">
              <input type="checkbox" checked={r.isOpen} onChange={(e) => update(r.day, { isOpen: e.target.checked })} className="size-4.5 accent-primary-solid" />
              <span className={cn('text-14 font-medium', r.isOpen ? 'text-ink' : 'text-ink-muted')}>{dayName}</span>
            </label>
            {r.isOpen ? (
              <div className="flex items-center gap-2">
                <Input
                  type="time"
                  lang={lang}
                  step={900}
                  value={r.open}
                  onChange={(e) => update(r.day, { open: e.target.value })}
                  aria-label={`${dayName} opens at`}
                  aria-invalid={bad || undefined}
                  className="h-9 w-32"
                />
                <span className="text-13 text-ink-muted">to</span>
                <Input
                  type="time"
                  lang={lang}
                  step={900}
                  value={r.close}
                  onChange={(e) => update(r.day, { close: e.target.value })}
                  aria-label={`${dayName} closes at`}
                  aria-invalid={bad || undefined}
                  className="h-9 w-32"
                />
                {bad && <span className="text-12 font-medium text-status-noshow">Closing must be after opening.</span>}
              </div>
            ) : (
              <span className="text-14 text-ink-muted">Closed</span>
            )}
          </li>
        )
      })}
    </ul>
  )
}
