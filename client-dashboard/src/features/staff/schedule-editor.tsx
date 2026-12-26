import { useMemo, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Copy } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { Alert } from '@/components/ui/feedback'
import { CheckField, Field, Input, Select } from '@/components/ui/form'
import { staffApi } from '@/lib/api/endpoints'
import type { AffectedBooking, BreakView, ChangeScheduleRequest, DayOfWeek, LocationView, StaffView, WorkingBlockView } from '@/lib/api/types'
import { DAY_NAMES, dayOfWeek, formatMinutes, joinNames, todayIn } from '@/lib/format'
import { useDebounced } from '@/lib/use-debounced'
import { SaveBar, UnsavedGuard } from '@/features/setup/draft'
import { useBusiness, useSave } from '@/features/setup/use-business'
import { localTimes, outsideHoursSummary } from './affected'
import { BookingList } from './booking-list'
import { DayTimes } from './day-times'
import { overlay, WeekGrid } from './week-grid'
import { copyDay, emptyWeek, MONDAY, otherWeekdays, plannedChanges, removeRange, toBlocks, toMinutes, totalMinutes, toTime, weekOn, type Week } from './week'

/** Screen 37, §4.5: the weekly schedule of one person at one location, from a date on. */
export function ScheduleEditor({
  staff,
  blocks,
  breaks,
  locations,
}: {
  staff: StaffView
  /** Every block, past and planned. */
  blocks: WorkingBlockView[]
  breaks: BreakView[]
  /** The locations to choose from: at least one. */
  locations: LocationView[]
}) {
  const { tenantId, days, time, date } = useBusiness()
  const [locationId, setLocationId] = useState((locations.find((l) => l.id === staff.primaryLocationId) ?? locations[0]!).id)
  const location = locations.find((l) => l.id === locationId)!
  const today = todayIn(location.timeZoneId)

  const [from, setFrom] = useState(today)
  const [temporary, setTemporary] = useState(false)
  const [to, setTo] = useState('')
  const [edits, setEdits] = useState<Week | null>(null)
  const [selected, setSelected] = useState<DayOfWeek>(MONDAY)
  const [acknowledged, setAcknowledged] = useState<string[]>([])
  const [savedFrom, setSavedFrom] = useState<string | null>(null)
  const review = useRef<HTMLDivElement>(null)

  const inForce = useMemo(() => weekOn(blocks, locationId, from), [blocks, locationId, from])
  const week = edits ?? inForce
  const dirty = edits !== null && JSON.stringify(edits) !== JSON.stringify(inForce)

  const dateError = !from || from < today ? `Choose ${date(today)} or later: past calendars stay as they were.` : null
  const untilError = temporary && (!to || to < from) ? 'Choose the last day of the change.' : null
  const datesOk = !dateError && !untilError
  const effectiveTo = temporary ? to : null

  // ---- Bookings outside the new hours ----------------------------------------------------------------
  // Asked again whenever the pattern or its dates settle. The save itself is checked by the API too, so a
  // booking made in between is refused with a fresh list rather than stranded.
  const request = useMemo<ChangeScheduleRequest>(
    () => ({ locationId, effectiveFrom: from, effectiveTo, blocks: toBlocks(week) }),
    [locationId, from, effectiveTo, week],
  )
  const settled = useDebounced(request)
  const check = useQuery({
    queryKey: ['tenant', tenantId, 'staff', staff.id, 'schedule-check', settled],
    queryFn: ({ signal }) => staffApi.checkSchedule(staff.id, settled, signal),
    enabled: dirty && datesOk && settled === request,
    staleTime: 0,
    gcTime: 0,
  })
  const checking = dirty && datesOk && (settled !== request || check.isFetching)
  const outside: AffectedBooking[] = dirty && datesOk && settled === request ? (check.data ?? []) : []
  const reviewed = outside.every((b) => acknowledged.includes(b.id))
  const summary = outside.length > 0 ? outsideHoursSummary(outside, from, days, date) : null

  const save = useSave(() => staffApi.changeSchedule(staff.id, { ...request, acknowledgedBookingIds: outside.map((b) => b.id) }))

  function change(next: Week) {
    setEdits(next)
    setSavedFrom(null)
    save.reset()
  }

  async function submit() {
    if (await save.mutateAsync(undefined).then(() => true, () => false)) {
      setEdits(null)
      setAcknowledged([])
      setSavedFrom(from)
    }
  }

  // ---- What else is on the calendar ------------------------------------------------------------------
  const opening = useMemo(() => {
    const open = emptyWeek()
    for (const h of location.hours) if (!h.isClosed && h.open && h.close) open[h.day] = [{ start: toMinutes(h.open), end: toMinutes(h.close) }]
    return open
  }, [location])
  const elsewhere = locations
    .filter((l) => l.id !== locationId)
    .flatMap((l) => {
      const there = weekOn(blocks, l.id, from)
      return days.flatMap((d) => there[d].map((r) => ({ ...r, day: d, label: `At ${l.name}` })))
    })
  const overlays = [...elsewhere, ...breaks.flatMap((b) => (b.day === null ? [] : [overlay(b.day, b.name, b.start, b.end)]))]
  const unbookable = days.filter((d) => opening[d].reduce((left, o) => removeRange(left, o), week[d]).length > 0)
  const planned = plannedChanges(blocks, locationId, from, effectiveTo)

  function whyOutside(b: AffectedBooking): string {
    const t = localTimes(b)
    const hours = week[dayOfWeek(t.date)]
    if (hours.length === 0) return 'Not working that day'
    if (hours.some((r) => r.start <= toMinutes(t.start) && r.end >= toMinutes(t.end))) return "Fits, but its buffer doesn't"
    return `New hours ${joinNames(hours.map((r) => `${time(toTime(r.start))} to ${time(toTime(r.end))}`))}`
  }

  return (
    <>
      <UnsavedGuard when={dirty && !save.isPending} />

      <Card className="p-6">
        <div className="flex flex-wrap items-start gap-4">
          <Field label="Applies from" error={dateError} hint={`Dates before ${from ? date(from) : 'this'} keep the hours they had.`} className="w-56">
            {(a11y) => <Input {...a11y} type="date" min={today} value={from} onChange={(e) => setFrom(e.target.value)} />}
          </Field>
          {locations.length > 1 && (
            <Field label="Location" hint={dirty ? 'Save or discard your changes to switch.' : 'Hours are set per location.'} className="w-56">
              {(a11y) => (
                <Select {...a11y} value={locationId} disabled={dirty} onChange={(e) => setLocationId(e.target.value)}>
                  {locations.map((l) => (
                    <option key={l.id} value={l.id}>
                      {l.name}
                    </option>
                  ))}
                </Select>
              )}
            </Field>
          )}
          <CheckField
            className="w-64 pt-7"
            label="Only until a date"
            hint="For Ramadan or exam season. The usual hours come back afterwards."
            checked={temporary}
            onChange={(e) => setTemporary(e.target.checked)}
          />
          {temporary && (
            <Field label="Last day" error={untilError} className="w-44">
              {(a11y) => <Input {...a11y} type="date" min={from} value={to} onChange={(e) => setTo(e.target.value)} />}
            </Field>
          )}
        </div>
        {planned.length > 0 && (
          <Alert tone="info" className="mt-4">
            These hours already change on {joinNames(planned.map((d) => date(d)))}. {planned.length === 1 ? 'That change' : 'Those changes'} will be replaced if you save new hours here.{' '}
            <button type="button" className="font-semibold underline" onClick={() => setFrom(planned[0]!)}>
              Edit from {date(planned[0]!)} instead
            </button>
          </Alert>
        )}
      </Card>

      <Card className="mt-5 p-6">
        <div className="mb-4 flex flex-wrap items-center justify-between gap-3">
          <p className="text-13 text-ink-muted">
            Drag on empty time to add hours, across existing hours to remove them, or on an edge to adjust. <span className="num font-semibold text-ink">{formatMinutes(totalMinutes(Object.values(week).flat()))}</span> a week.
          </p>
          <Button variant="secondary" size="sm" disabled={week[MONDAY].length === 0} onClick={() => change(copyDay(week, MONDAY, otherWeekdays(opening)))}>
            <Copy className="size-4" aria-hidden /> Copy Monday to all weekdays
          </Button>
        </div>
        <div className="grid gap-6 min-[1200px]:grid-cols-[minmax(0,1fr)_340px]">
          <WeekGrid week={week} days={days} opening={opening} overlays={overlays} selected={selected} time={time} onChange={change} onSelect={setSelected} />
          <div>
            <DayTimes day={selected} ranges={week[selected]} opening={opening[selected]} onChange={(ranges) => change({ ...week, [selected]: ranges })} />
            <ul className="mt-6 flex flex-col gap-1.5 text-12 text-ink-muted">
              <Key className="bg-service-2">Working</Key>
              <Key className="border border-rule bg-canvas">{location.name} is closed</Key>
              {overlays.length > 0 && <Key className="hatched border border-rule">{elsewhere.length > 0 ? 'Break, or at another location' : 'Break'}</Key>}
            </ul>
            {unbookable.length > 0 && (
              <p className="mt-4 text-12 text-ink-muted">
                Some hours on {joinNames(unbookable.map((d) => DAY_NAMES[d]))} are outside {location.name}'s opening hours, so customers can't book them.
              </p>
            )}
          </div>
        </div>
      </Card>

      {summary && (
        <div ref={review} tabIndex={-1} className="mt-5 rounded-card bg-pink-soft p-6 outline-none">
          <h2 className="font-display text-18 font-semibold text-pink-soft-ink">{summary}</h2>
          <p className="mt-1 mb-4 text-13 text-pink-soft-ink">
            Saving won't move or cancel {outside.length === 1 ? 'it: it stays' : 'them: they stay'} booked with {staff.displayName} until you change {outside.length === 1 ? 'it' : 'them'}.
          </p>
          <BookingList bookings={outside} why={whyOutside} />
          <CheckField
            className="mt-4"
            label={outside.length === 1 ? "I've reviewed this booking. Save the new hours anyway." : `I've reviewed these ${outside.length} bookings. Save the new hours anyway.`}
            checked={reviewed}
            onChange={(e) => setAcknowledged(e.target.checked ? outside.map((b) => b.id) : [])}
          />
        </div>
      )}

      {dirty ? (
        <SaveBar
          dirty
          saving={save.isPending}
          error={save.error}
          disabled={!datesOk || checking || !reviewed}
          label={from ? `Save from ${date(from)}` : 'Save'}
          onSave={() => void submit()}
          onDiscard={() => {
            setEdits(null)
            save.reset()
          }}
          notice={
            summary ? (
              <Alert tone="warning">
                {summary}{' '}
                <button
                  type="button"
                  className="font-semibold underline"
                  onClick={() => {
                    review.current?.scrollIntoView({ block: 'center' })
                    review.current?.focus({ preventScroll: true })
                  }}
                >
                  Review {outside.length === 1 ? 'it' : 'them'}.
                </button>
              </Alert>
            ) : checking ? (
              <p role="status" className="text-13 text-ink-muted">
                Checking for bookings outside these hours…
              </p>
            ) : check.isError && datesOk ? (
              <Alert tone="warning">We couldn't check for bookings outside these hours. They are checked again when you save.</Alert>
            ) : datesOk && check.isSuccess ? (
              <p role="status" className="text-13 text-ink-muted">
                No bookings fall outside these hours.
              </p>
            ) : null
          }
        />
      ) : (
        savedFrom && (
          <Alert tone="success" className="mt-5">
            Saved. {staff.displayName}'s new hours apply from {date(savedFrom)}.
          </Alert>
        )
      )}
    </>
  )
}

function Key({ className, children }: { className: string; children: React.ReactNode }) {
  return (
    <li className="flex items-center gap-2">
      <span aria-hidden className={`size-4 rounded-pill ${className}`} />
      {children}
    </li>
  )
}
