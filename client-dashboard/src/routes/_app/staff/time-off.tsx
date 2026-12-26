import { useState } from 'react'
import { createFileRoute, useNavigate } from '@tanstack/react-router'
import { useQuery } from '@tanstack/react-query'
import { CalendarOff, Plus } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { Chip, PageHeader } from '@/components/ui/card'
import { ConfirmDialog, FormDialog } from '@/components/ui/dialog'
import { Alert } from '@/components/ui/feedback'
import { CheckField, Field, Input, Select } from '@/components/ui/form'
import { staffApi } from '@/lib/api/endpoints'
import { TimeOffStatus, type StaffView, type TimeOffView } from '@/lib/api/types'
import { plural } from '@/lib/format'
import { futureBookingsQuery, staffQuery, timeOffQuery, timeOffSettingsQuery } from '@/lib/queries'
import { errorText } from '@/features/setup/draft'
import { Empty, Loaded, RowAction, Section } from '@/features/setup/parts'
import { useBusiness, useSave } from '@/features/setup/use-business'
import { bookingsDuring } from '@/features/staff/affected'
import { BookingList } from '@/features/staff/booking-list'
import { StaffNav } from '@/features/staff/staff-nav'

/** Screen 38: requests to decide, who is away, and whether requests need a decision at all (FR-3.8). */
export const Route = createFileRoute('/_app/staff/time-off')({
  validateSearch: (search: Record<string, unknown>): { person?: string } => (typeof search.person === 'string' ? { person: search.person } : {}),
  component: TimeOffPage,
})

function TimeOffPage() {
  const { tenantId, today } = useBusiness()
  const { person } = Route.useSearch()
  const navigate = useNavigate({ from: Route.fullPath })
  const staff = useQuery(staffQuery(tenantId))
  const timeOff = useQuery(timeOffQuery(tenantId))
  const settings = useQuery(timeOffSettingsQuery(tenantId))
  const [adding, setAdding] = useState(false)
  const [deciding, setDeciding] = useState<{ item: TimeOffView; approve: boolean } | null>(null)
  const [removing, setRemoving] = useState<TimeOffView | null>(null)
  const [showPast, setShowPast] = useState(false)

  const saveSettings = useSave((requiresApproval: boolean) => staffApi.saveTimeOffSettings({ requiresApproval }))
  const remove = useSave((id: string) => staffApi.removeTimeOff(id))
  const range = useRangeText()
  const nameOf = (id: string) => staff.data?.find((s) => s.id === id)?.displayName ?? 'Someone'

  return (
    <>
      <PageHeader
        title="Time off"
        subtitle="Approved time off takes someone off the calendar. A request doesn't, until you approve it."
        actions={
          <Button onClick={() => setAdding(true)} disabled={!staff.data?.some((s) => s.isActive)}>
            <Plus className="size-4" aria-hidden /> Add time off
          </Button>
        }
      />
      <StaffNav />
      <Loaded queries={[staff, timeOff, settings]} what="time off">
        {() => {
          const mine = timeOff.data!.filter((t) => !person || t.staffId === person)
          const waiting = mine.filter((t) => t.status === TimeOffStatus.Requested)
          const decided = mine.filter((t) => t.status !== TimeOffStatus.Requested)
          const past = decided.filter((t) => t.endDate < today)
          const shown = showPast ? decided : decided.filter((t) => t.endDate >= today)
          return (
            <div className="flex max-w-4xl flex-col gap-5">
              <Field label="Show" className="w-64">
                {(a11y) => (
                  <Select {...a11y} value={person ?? ''} onChange={(e) => void navigate({ search: e.target.value ? { person: e.target.value } : {}, replace: true })}>
                    <option value="">Everyone</option>
                    {staff.data!.map((s) => (
                      <option key={s.id} value={s.id}>
                        {s.displayName}
                      </option>
                    ))}
                  </Select>
                )}
              </Field>

              {waiting.length > 0 && (
                <Section title="Waiting for you" hint="These people can still be booked on these days.">
                  <ul className="divide-y divide-rule">
                    {waiting.map((t) => (
                      <Row key={t.id} item={t} name={nameOf(t.staffId)} range={range(t)}>
                        <Button size="sm" variant="ghost" onClick={() => setDeciding({ item: t, approve: false })}>
                          Reject
                        </Button>
                        <Button size="sm" onClick={() => setDeciding({ item: t, approve: true })}>
                          Approve
                        </Button>
                      </Row>
                    ))}
                  </ul>
                </Section>
              )}

              <Section title="Coming up" aside={past.length > 0 && <CheckField label="Show past" checked={showPast} onChange={(e) => setShowPast(e.target.checked)} />}>
                {shown.length === 0 ? (
                  <Empty icon={CalendarOff} title="Nobody is away" />
                ) : (
                  <ul className="divide-y divide-rule">
                    {shown.map((t) => (
                      <Row key={t.id} item={t} name={nameOf(t.staffId)} range={range(t)}>
                        {t.status === TimeOffStatus.Rejected && <Chip tone="pink">Rejected</Chip>}
                        <RowAction label={`Remove time off for ${nameOf(t.staffId)}`} onClick={() => setRemoving(t)}>
                          Remove
                        </RowAction>
                      </Row>
                    ))}
                  </ul>
                )}
              </Section>

              <Section title="Requests from staff">
                <CheckField
                  label="Requests wait for approval"
                  hint="Off = time off that staff enter for themselves counts at once. Requests already waiting still need a decision."
                  checked={settings.data!.requiresApproval}
                  disabled={saveSettings.isPending}
                  onChange={(e) => saveSettings.mutate(e.target.checked)}
                />
                {saveSettings.error && (
                  <Alert tone="error" className="mt-3">
                    {errorText(saveSettings.error)}
                  </Alert>
                )}
              </Section>

              {adding && <AddDialog staff={staff.data!.filter((s) => s.isActive)} person={person} today={today} onClose={() => setAdding(false)} />}
              {deciding && <DecideDialog {...deciding} name={nameOf(deciding.item.staffId)} range={range(deciding.item)} onClose={() => setDeciding(null)} />}
              {removing && (
                <ConfirmDialog title="Remove this time off?" confirmLabel="Remove time off" onClose={() => setRemoving(null)} onConfirm={() => remove.mutateAsync(removing.id)}>
                  {removing.status === TimeOffStatus.Approved
                    ? `${nameOf(removing.staffId)} can be booked again: ${range(removing)}.`
                    : `This only clears the record. ${nameOf(removing.staffId)} was not off: ${range(removing)}.`}
                </ConfirmDialog>
              )}
            </div>
          )
        }}
      </Loaded>
    </>
  )
}

function useRangeText() {
  const { date, time } = useBusiness()
  return (t: Pick<TimeOffView, 'startDate' | 'endDate' | 'startTime' | 'endTime'>) => {
    const oneDay = t.startDate === t.endDate
    const from = date(t.startDate, { weekday: true })
    const to = date(t.endDate, { weekday: true })
    if (!t.startTime || !t.endTime) return oneDay ? `${from}, all day` : `${from} to ${to}`
    return oneDay ? `${from}, ${time(t.startTime)} to ${time(t.endTime)}` : `${from} ${time(t.startTime)} to ${to} ${time(t.endTime)}`
  }
}

function Row({ item, name, range, children }: { item: TimeOffView; name: string; range: string; children: React.ReactNode }) {
  return (
    <li className="flex items-center gap-3 py-3">
      <div className="min-w-0 flex-1">
        <p className="text-14 font-semibold text-ink">{name}</p>
        <p className="num text-13 text-ink">{range}</p>
        {(item.reason || item.notes) && <p className="truncate text-12 text-ink-muted">{[item.reason, item.notes && `Note: ${item.notes}`].filter(Boolean).join(' · ')}</p>}
      </div>
      {children}
    </li>
  )
}

/** Time off blocks new bookings but never moves existing ones, so they are listed before it is saved. */
function BookingsInTheWay({ staffId, off }: { staffId: string; off: Parameters<typeof bookingsDuring>[1] }) {
  const { tenantId } = useBusiness()
  const bookings = useQuery(futureBookingsQuery(tenantId, staffId))
  if (bookings.isError) return <Alert tone="warning">We couldn't check for bookings in this time.</Alert>
  const inTheWay = bookings.data ? bookingsDuring(bookings.data, off) : []
  if (inTheWay.length === 0) return null
  return (
    <div className="rounded-control bg-pink-soft p-4">
      <p role="alert" className="mb-3 text-13 text-pink-soft-ink">
        <strong className="font-semibold">{plural(inTheWay.length, 'booking')} in this time.</strong> {inTheWay.length === 1 ? 'It stays booked until you move or cancel it.' : 'They stay booked until you move or cancel them.'}
      </p>
      <BookingList bookings={inTheWay} />
    </div>
  )
}

function AddDialog({ staff, person, today, onClose }: { staff: StaffView[]; person?: string; today: string; onClose: () => void }) {
  const [staffId, setStaffId] = useState(staff.some((s) => s.id === person) ? person! : staff[0]!.id)
  const [startDate, setStartDate] = useState(today)
  const [endDate, setEndDate] = useState(today)
  const [allDay, setAllDay] = useState(true)
  const [startTime, setStartTime] = useState('09:00')
  const [endTime, setEndTime] = useState('13:00')
  const [reason, setReason] = useState('')
  const add = useSave(() => staffApi.addTimeOff(staffId, { startDate, endDate, ...(allDay ? {} : { startTime, endTime }), reason }))

  const ordered = !!startDate && !!endDate && (allDay ? endDate >= startDate : `${endDate}T${endTime}` > `${startDate}T${startTime}` && !!startTime && !!endTime)
  return (
    <FormDialog title="Add time off" submitLabel="Add time off" disabled={!ordered} onSubmit={() => add.mutateAsync(undefined)} onClose={onClose}>
      <Field label="Who">
        {(a11y) => (
          <Select {...a11y} value={staffId} onChange={(e) => setStaffId(e.target.value)}>
            {staff.map((s) => (
              <option key={s.id} value={s.id}>
                {s.displayName}
              </option>
            ))}
          </Select>
        )}
      </Field>
      <div className="grid grid-cols-2 gap-4">
        <Field label="First day">
          {(a11y) => (
            <Input
              {...a11y}
              type="date"
              value={startDate}
              onChange={(e) => {
                setStartDate(e.target.value)
                if (endDate < e.target.value) setEndDate(e.target.value)
              }}
            />
          )}
        </Field>
        <Field label="Last day">{(a11y) => <Input {...a11y} type="date" min={startDate} value={endDate} onChange={(e) => setEndDate(e.target.value)} />}</Field>
      </div>
      <CheckField label="All day" checked={allDay} onChange={(e) => setAllDay(e.target.checked)} />
      {!allDay && (
        <div className="grid grid-cols-2 gap-4">
          <Field label="From">{(a11y) => <Input {...a11y} type="time" value={startTime} onChange={(e) => setStartTime(e.target.value)} />}</Field>
          <Field label="Until" error={ordered ? null : 'Must be after the start.'}>
            {(a11y) => <Input {...a11y} type="time" value={endTime} onChange={(e) => setEndTime(e.target.value)} />}
          </Field>
        </div>
      )}
      <Field label="Reason" hint="Only they and people who manage staff see this.">
        {(a11y) => <Input {...a11y} value={reason} maxLength={300} onChange={(e) => setReason(e.target.value)} />}
      </Field>
      {ordered && <BookingsInTheWay staffId={staffId} off={{ startDate, endDate, startTime: allDay ? null : startTime, endTime: allDay ? null : endTime }} />}
    </FormDialog>
  )
}

function DecideDialog({ item, approve, name, range, onClose }: { item: TimeOffView; approve: boolean; name: string; range: string; onClose: () => void }) {
  const [notes, setNotes] = useState('')
  const decide = useSave(() => staffApi.decideTimeOff(item.id, approve, notes.trim() || undefined))
  return (
    <FormDialog title={approve ? `Approve time off for ${name}?` : `Reject time off for ${name}?`} submitLabel={approve ? 'Approve' : 'Reject'} onSubmit={() => decide.mutateAsync(undefined)} onClose={onClose}>
      <p className="num text-14 text-ink">
        {range}
        {item.reason && <span className="block text-13 text-ink-muted">{item.reason}</span>}
      </p>
      <Field label="Note" hint={`${name} can read this.`}>
        {(a11y) => <Input {...a11y} value={notes} maxLength={1000} onChange={(e) => setNotes(e.target.value)} />}
      </Field>
      {approve && <BookingsInTheWay staffId={item.staffId} off={item} />}
    </FormDialog>
  )
}
