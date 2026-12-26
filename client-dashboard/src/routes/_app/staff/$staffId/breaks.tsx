import { useState } from 'react'
import { createFileRoute } from '@tanstack/react-router'
import { useQuery } from '@tanstack/react-query'
import { Coffee, Plus } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { ConfirmDialog, FormDialog } from '@/components/ui/dialog'
import { Field, Input, Segmented } from '@/components/ui/form'
import { staffApi } from '@/lib/api/endpoints'
import type { DayOfWeek } from '@/lib/api/types'
import { DAY_NAMES, joinNames } from '@/lib/format'
import { breaksQuery } from '@/lib/queries'
import { Empty, Loaded, RowAction, Section } from '@/features/setup/parts'
import { useBusiness, useSave } from '@/features/setup/use-business'
import { groupBreaks, type BreakGroup } from '@/features/staff/breaks'
import { useStaffMember } from '@/features/staff/use-staff-member'

/** Screen 39: lunch, prayer and one-off breaks (FR-3.7). */
export const Route = createFileRoute('/_app/staff/$staffId/breaks')({ component: BreaksPage })

function BreaksPage() {
  const { tenantId, days, time, date, today } = useBusiness()
  const staff = useStaffMember()
  const breaks = useQuery(breaksQuery(tenantId, staff.id))
  const [adding, setAdding] = useState(false)
  const [removing, setRemoving] = useState<BreakGroup | null>(null)
  const remove = useSave((ids: string[]) => Promise.all(ids.map((id) => staffApi.removeBreak(staff.id, id))))

  const when = (g: BreakGroup) => (g.date ? date(g.date, { weekday: true }) : g.days.length === 7 ? 'Every day' : joinNames(g.days.map((d) => DAY_NAMES[d])))

  const list = (groups: BreakGroup[]) => (
    <ul className="divide-y divide-rule">
      {groups.map((g) => (
        <li key={g.ids[0]} className="flex items-center gap-4 py-3">
          <div className="min-w-0 flex-1">
            <p className="truncate text-14 font-semibold text-ink">{g.name}</p>
            <p className="text-12 text-ink-muted">{when(g)}</p>
          </div>
          <span className="num text-14 text-ink">
            {time(g.start)} to {time(g.end)}
          </span>
          <RowAction label={`Remove ${g.name}`} onClick={() => setRemoving(g)}>
            Remove
          </RowAction>
        </li>
      ))}
    </ul>
  )

  return (
    <Loaded queries={[breaks]} what="the breaks">
      {() => {
        const groups = groupBreaks(breaks.data!, days)
        const weekly = groups.filter((g) => !g.date)
        const once = groups.filter((g) => g.date && g.date >= today)
        return (
          <div className="flex max-w-3xl flex-col gap-5">
            <Section
              title="Every week"
              hint="Customers can't book over a break."
              aside={
                <Button onClick={() => setAdding(true)}>
                  <Plus className="size-4" aria-hidden /> Add break
                </Button>
              }
            >
              {weekly.length === 0 ? (
                <Empty icon={Coffee} title="No regular breaks">
                  Add lunch or prayer time so nobody books over it.
                </Empty>
              ) : (
                list(weekly)
              )}
            </Section>
            {once.length > 0 && <Section title="One-off">{list(once)}</Section>}
            {adding && <AddDialog staffId={staff.id} days={days} today={today} onClose={() => setAdding(false)} />}
            {removing && (
              <ConfirmDialog title={`Remove ${removing.name}?`} confirmLabel="Remove break" onClose={() => setRemoving(null)} onConfirm={() => remove.mutateAsync(removing.ids)}>
                {when(removing)}, {time(removing.start)} to {time(removing.end)} becomes bookable again.
              </ConfirmDialog>
            )}
          </div>
        )
      }}
    </Loaded>
  )
}

function AddDialog({ staffId, days, today, onClose }: { staffId: string; days: DayOfWeek[]; today: string; onClose: () => void }) {
  const [name, setName] = useState('Lunch')
  const [start, setStart] = useState('13:00')
  const [end, setEnd] = useState('14:00')
  const [kind, setKind] = useState<'weekly' | 'once'>('weekly')
  const [on, setOn] = useState<DayOfWeek[]>([...days])
  const [date, setDate] = useState(today)
  const add = useSave(() => staffApi.addBreak(staffId, { name, start, end, ...(kind === 'weekly' ? { days: on } : { date }) }))

  const badTimes = !(start && end && end > start)
  return (
    <FormDialog title="Add break" submitLabel="Add break" disabled={!name.trim() || badTimes || (kind === 'weekly' ? on.length === 0 : !date)} onSubmit={() => add.mutateAsync(undefined)} onClose={onClose}>
      <Field label="Name">{(a11y) => <Input {...a11y} autoFocus value={name} maxLength={100} onChange={(e) => setName(e.target.value)} />}</Field>
      <div className="grid grid-cols-2 gap-4">
        <Field label="From">{(a11y) => <Input {...a11y} type="time" value={start} onChange={(e) => setStart(e.target.value)} />}</Field>
        <Field label="Until" error={badTimes ? 'Must be after the start.' : null}>
          {(a11y) => <Input {...a11y} type="time" value={end} onChange={(e) => setEnd(e.target.value)} />}
        </Field>
      </div>
      <Segmented
        label="When"
        value={kind}
        onChange={setKind}
        options={[
          { value: 'weekly', label: 'Every week' },
          { value: 'once', label: 'Once' },
        ]}
      />
      {kind === 'weekly' ? (
        <fieldset>
          <legend className="mb-1.5 text-13 font-semibold text-ink">Days</legend>
          <div className="flex flex-wrap gap-1.5">
            {days.map((d) => (
              <label
                key={d}
                className="cursor-pointer rounded-pill bg-violet-soft px-3 py-1.5 text-13 font-semibold text-violet-soft-ink has-checked:bg-primary-solid has-checked:text-white has-focus-visible:outline-2 has-focus-visible:outline-offset-2 has-focus-visible:outline-primary-solid"
              >
                <input type="checkbox" className="sr-only" aria-label={DAY_NAMES[d]} checked={on.includes(d)} onChange={(e) => setOn(e.target.checked ? [...on, d] : on.filter((x) => x !== d))} />
                {DAY_NAMES[d].slice(0, 3)}
              </label>
            ))}
          </div>
        </fieldset>
      ) : (
        <Field label="Date">{(a11y) => <Input {...a11y} type="date" min={today} value={date} onChange={(e) => setDate(e.target.value)} />}</Field>
      )}
    </FormDialog>
  )
}
