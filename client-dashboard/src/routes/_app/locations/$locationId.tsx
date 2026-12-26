import { useState } from 'react'
import { createFileRoute, Link } from '@tanstack/react-router'
import { useQuery } from '@tanstack/react-query'
import { ArrowLeft, Plus } from 'lucide-react'
import { NotFound } from '@/components/not-found'
import { Button } from '@/components/ui/button'
import { Chip, PageHeader } from '@/components/ui/card'
import { ConfirmDialog, FormDialog } from '@/components/ui/dialog'
import { Alert } from '@/components/ui/feedback'
import { CheckField, Field, Input } from '@/components/ui/form'
import { TimeZoneSelect } from '@/components/ui/time-zone-select'
import { locationApi } from '@/lib/api/endpoints'
import type { HolidayView, LocationView } from '@/lib/api/types'
import { todayIn } from '@/lib/format'
import { locationsQuery } from '@/lib/queries'
import { HoursRows, invalidHours } from '@/features/locations/hours-rows'
import { toHoursRows } from '@/features/onboarding/api'
import { errorText, SaveBar, UnsavedGuard, useDraft } from '@/features/setup/draft'
import { Loaded, RowAction, Section } from '@/features/setup/parts'
import { useBusiness, useSave } from '@/features/setup/use-business'

/** Screens 40 and 41: one location, its opening hours and its holidays. */
export const Route = createFileRoute('/_app/locations/$locationId')({ component: LocationPage })

function LocationPage() {
  const { locationId } = Route.useParams()
  const { tenantId } = useBusiness()
  const locations = useQuery(locationsQuery(tenantId))
  return (
    <Loaded queries={[locations]} what="this location">
      {() => {
        const location = locations.data!.find((l) => l.id === locationId)
        return location ? <Editor key={location.id} location={location} /> : <NotFound />
      }}
    </Loaded>
  )
}

const detailsOf = (l: LocationView) => ({
  name: l.name,
  timeZoneId: l.timeZoneId,
  addressLine1: l.addressLine1 ?? '',
  addressLine2: l.addressLine2 ?? '',
  city: l.city ?? '',
  phone: l.phone ?? '',
})

function Editor({ location }: { location: LocationView }) {
  const { settings } = useBusiness()
  const form = useDraft({ details: detailsOf(location), hours: toHoursRows(location.hours, settings.weekStartsOn) })
  const { draft, saved } = form
  const details = (changes: Partial<typeof draft.details>) => form.patch({ details: { ...draft.details, ...changes } })
  const [closing, setClosing] = useState(false)

  const save = useSave(async () => {
    if (JSON.stringify(draft.details) !== JSON.stringify(saved.details)) await locationApi.update(location.id, draft.details)
    if (JSON.stringify(draft.hours) !== JSON.stringify(saved.hours)) {
      await locationApi.setHours(
        location.id,
        draft.hours.map((h) => ({ day: h.day, isClosed: !h.isOpen, open: h.isOpen ? h.open : null, close: h.isOpen ? h.close : null })),
      )
    }
  })
  const setActive = useSave((active: boolean) => locationApi.setActive(location.id, active))
  const valid = draft.details.name.trim() !== '' && invalidHours(draft.hours).length === 0

  function copyFirst() {
    const first = draft.hours.find((h) => h.isOpen)
    if (first) form.patch({ hours: draft.hours.map((h) => (h.isOpen ? { ...h, open: first.open, close: first.close } : h)) })
  }

  return (
    <div className="max-w-4xl">
      <UnsavedGuard when={form.dirty && !save.isPending} />
      <Link to="/locations" className="mb-2 inline-flex items-center gap-1 text-13 font-semibold text-primary-solid hover:underline">
        <ArrowLeft className="size-4" aria-hidden /> Locations
      </Link>
      <PageHeader
        title={location.name}
        actions={
          <>
            {!location.isActive && <Chip tone="pink">Closed</Chip>}
            <Button variant="secondary" loading={setActive.isPending} onClick={() => (location.isActive ? setClosing(true) : setActive.mutate(true))}>
              {location.isActive ? 'Close location' : 'Reopen location'}
            </Button>
          </>
        }
      />
      {setActive.error && (
        <Alert tone="error" className="mb-5">
          {errorText(setActive.error)}
        </Alert>
      )}

      <div className="flex flex-col gap-5">
        <Section title="Details">
          <div className="grid grid-cols-2 gap-4">
            <Field label="Name" error={draft.details.name.trim() ? null : 'The location needs a name.'}>
              {(a11y) => <Input {...a11y} value={draft.details.name} maxLength={150} onChange={(e) => details({ name: e.target.value })} />}
            </Field>
            <Field label="Phone">{(a11y) => <Input {...a11y} type="tel" value={draft.details.phone} maxLength={32} onChange={(e) => details({ phone: e.target.value })} />}</Field>
            <Field label="Address">{(a11y) => <Input {...a11y} value={draft.details.addressLine1} maxLength={200} onChange={(e) => details({ addressLine1: e.target.value })} />}</Field>
            <Field label="Address, second line">
              {(a11y) => <Input {...a11y} value={draft.details.addressLine2} maxLength={200} onChange={(e) => details({ addressLine2: e.target.value })} />}
            </Field>
            <Field label="City">{(a11y) => <Input {...a11y} value={draft.details.city} maxLength={100} onChange={(e) => details({ city: e.target.value })} />}</Field>
            <Field label="Time zone" hint="Hours and schedules here follow this zone, including daylight-saving changes.">
              {(a11y) => <TimeZoneSelect {...a11y} value={draft.details.timeZoneId} onChange={(e) => details({ timeZoneId: e.target.value })} />}
            </Field>
          </div>
        </Section>

        <Section
          title="Opening hours"
          hint="Local time, and they stay put when the clocks change. Customers can only book when the location is open and someone is working."
          aside={
            <Button variant="secondary" size="sm" onClick={copyFirst}>
              Same hours every open day
            </Button>
          }
        >
          <HoursRows rows={draft.hours} onChange={(hours) => form.patch({ hours })} timeFormat={settings.timeFormat} />
        </Section>

        <Holidays location={location} />

        <Section title="Booking rules" hint="Lead time, cancellation and fees can differ here.">
          <Link to="/booking-rules" search={{ location: location.id }} className="text-14 font-semibold text-primary-solid hover:underline">
            Rules for {location.name}
          </Link>
        </Section>
      </div>

      <SaveBar dirty={form.dirty} saving={save.isPending} justSaved={save.isSuccess} error={save.error} disabled={!valid} onSave={() => save.mutate(undefined, { onSuccess: () => form.commit(draft) })} onDiscard={form.discard} />

      {closing && (
        <ConfirmDialog title={`Close ${location.name}?`} confirmLabel="Close location" onClose={() => setClosing(false)} onConfirm={() => setActive.mutateAsync(false)}>
          Customers can't book here any more. Its hours, holidays and past bookings stay, and bookings already made are not cancelled. You can reopen it at any time.
        </ConfirmDialog>
      )}
    </div>
  )
}

/** Saved one by one, apart from the form above: a holiday is an entry, not a setting. */
function Holidays({ location }: { location: LocationView }) {
  const { date, time } = useBusiness()
  const today = todayIn(location.timeZoneId)
  const [adding, setAdding] = useState(false)
  const [removing, setRemoving] = useState<HolidayView | null>(null)
  const remove = useSave((id: string) => locationApi.removeHoliday(location.id, id))
  const coming = location.holidays.filter((h) => h.date >= today)

  return (
    <Section
      title="Holidays and closures"
      hint="Only this location closes."
      aside={
        <Button variant="secondary" size="sm" onClick={() => setAdding(true)}>
          <Plus className="size-4" aria-hidden /> Add closure
        </Button>
      }
    >
      {coming.length === 0 ? (
        <p className="text-13 text-ink-muted">No closures coming up.</p>
      ) : (
        <ul className="divide-y divide-rule">
          {coming.map((h) => (
            <li key={h.id} className="flex items-center gap-4 py-2.5">
              <span className="num w-36 text-14 font-semibold text-ink">{date(h.date, { weekday: true })}</span>
              <span className="min-w-0 flex-1 truncate text-14 text-ink">{h.name}</span>
              <span className="num text-13 text-ink-muted">{h.isFullDay ? 'All day' : `Closed ${time(h.startTime!)} to ${time(h.endTime!)}`}</span>
              <RowAction label={`Remove ${h.name}`} onClick={() => setRemoving(h)}>
                Remove
              </RowAction>
            </li>
          ))}
        </ul>
      )}
      {adding && <HolidayDialog location={location} today={today} onClose={() => setAdding(false)} />}
      {removing && (
        <ConfirmDialog title={`Remove ${removing.name}?`} confirmLabel="Remove closure" onClose={() => setRemoving(null)} onConfirm={() => remove.mutateAsync(removing.id)}>
          {location.name} opens as usual on {date(removing.date, { weekday: true })}, and customers can book it.
        </ConfirmDialog>
      )}
    </Section>
  )
}

function HolidayDialog({ location, today, onClose }: { location: LocationView; today: string; onClose: () => void }) {
  const [name, setName] = useState('')
  const [date, setDate] = useState('')
  const [allDay, setAllDay] = useState(true)
  const [startTime, setStartTime] = useState('13:00')
  const [endTime, setEndTime] = useState('17:00')
  const add = useSave(() => locationApi.addHoliday(location.id, { name, date, ...(allDay ? {} : { startTime, endTime }) }))
  const badTimes = !allDay && !(startTime && endTime && endTime > startTime)
  return (
    <FormDialog title={`Close ${location.name} for a day`} submitLabel="Add closure" disabled={!name.trim() || !date || badTimes} onSubmit={() => add.mutateAsync(undefined)} onClose={onClose}>
      <Field label="Name">{(a11y) => <Input {...a11y} autoFocus placeholder="Victory Day" value={name} maxLength={100} onChange={(e) => setName(e.target.value)} />}</Field>
      <Field label="Date">{(a11y) => <Input {...a11y} type="date" min={today} value={date} onChange={(e) => setDate(e.target.value)} />}</Field>
      <CheckField label="Closed all day" checked={allDay} onChange={(e) => setAllDay(e.target.checked)} />
      {!allDay && (
        <div className="grid grid-cols-2 gap-4">
          <Field label="Closed from">{(a11y) => <Input {...a11y} type="time" value={startTime} onChange={(e) => setStartTime(e.target.value)} />}</Field>
          <Field label="Until" error={badTimes ? 'Must be after the start.' : null}>
            {(a11y) => <Input {...a11y} type="time" value={endTime} onChange={(e) => setEndTime(e.target.value)} />}
          </Field>
        </div>
      )}
    </FormDialog>
  )
}
