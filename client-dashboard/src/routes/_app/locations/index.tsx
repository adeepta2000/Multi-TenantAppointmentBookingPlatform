import { useState } from 'react'
import { createFileRoute, Link, useNavigate } from '@tanstack/react-router'
import { useQuery } from '@tanstack/react-query'
import { MapPin, Plus } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { Card, Chip, PageHeader } from '@/components/ui/card'
import { FormDialog } from '@/components/ui/dialog'
import { Field, Input } from '@/components/ui/form'
import { TimeZoneSelect } from '@/components/ui/time-zone-select'
import { locationApi } from '@/lib/api/endpoints'
import type { LocationView } from '@/lib/api/types'
import { DAY_NAMES, dayOfWeek, plural, todayIn } from '@/lib/format'
import { locationsQuery } from '@/lib/queries'
import { Empty, Loaded } from '@/features/setup/parts'
import { useBusiness, useSave } from '@/features/setup/use-business'

/** Screen 40. */
export const Route = createFileRoute('/_app/locations/')({ component: LocationsPage })

function LocationsPage() {
  const { tenantId, settings } = useBusiness()
  const locations = useQuery(locationsQuery(tenantId))
  const [adding, setAdding] = useState(false)
  return (
    <>
      <PageHeader
        title="Locations"
        subtitle="Where customers come, with each place's own hours, holidays and time zone."
        actions={
          <Button onClick={() => setAdding(true)}>
            <Plus className="size-4" aria-hidden /> Add location
          </Button>
        }
      />
      <Loaded queries={[locations]} what="your locations">
        {() =>
          locations.data!.length === 0 ? (
            <Card>
              <Empty icon={MapPin} title="No locations yet" />
            </Card>
          ) : (
            <ul className="grid grid-cols-2 gap-5">
              {locations.data!.map((l) => (
                <li key={l.id}>
                  <Link to="/locations/$locationId" params={{ locationId: l.id }} className="block h-full rounded-card bg-surface p-6 shadow-card hover:shadow-hero">
                    <div className="flex items-start justify-between gap-3">
                      <h2 className="font-display text-18 font-semibold text-ink">{l.name}</h2>
                      {!l.isActive && <Chip tone="pink">Closed</Chip>}
                    </div>
                    <p className="mt-1 text-13 text-ink-muted">{[l.addressLine1, l.addressLine2, l.city].filter(Boolean).join(', ') || 'No address yet'}</p>
                    <Today location={l} />
                    <p className="mt-1 text-12 text-ink-muted">
                      {[l.phone, l.timeZoneId.replaceAll('_', ' '), upcoming(l) > 0 && plural(upcoming(l), 'holiday')].filter(Boolean).join(' · ')}
                    </p>
                  </Link>
                </li>
              ))}
            </ul>
          )
        }
      </Loaded>
      {adding && <AddDialog timeZoneId={settings.timeZoneId} onClose={() => setAdding(false)} />}
    </>
  )
}

const upcoming = (l: LocationView) => l.holidays.filter((h) => h.date >= todayIn(l.timeZoneId)).length

function Today({ location: l }: { location: LocationView }) {
  const { time } = useBusiness()
  const today = todayIn(l.timeZoneId)
  const hours = l.hours.find((h) => h.day === dayOfWeek(today))
  const holiday = l.holidays.find((h) => h.date === today && h.isFullDay)
  const text = holiday
    ? `closed for ${holiday.name}`
    : hours && !hours.isClosed && hours.open && hours.close
      ? `${time(hours.open)} to ${time(hours.close)}`
      : l.hours.every((h) => h.isClosed)
        ? 'no opening hours set yet'
        : 'closed'
  return (
    <p className="num mt-4 text-14 text-ink">
      {DAY_NAMES[dayOfWeek(today)]}: {text}
    </p>
  )
}

function AddDialog({ timeZoneId, onClose }: { timeZoneId: string; onClose: () => void }) {
  const navigate = useNavigate()
  const [name, setName] = useState('')
  const [zone, setZone] = useState(timeZoneId)
  const create = useSave(() => locationApi.create({ name, timeZoneId: zone }))
  return (
    <FormDialog
      title="Add location"
      submitLabel="Add and set hours"
      disabled={!name.trim()}
      onClose={onClose}
      onSubmit={async () => {
        const created = await create.mutateAsync(undefined)
        await navigate({ to: '/locations/$locationId', params: { locationId: created.id } })
      }}
    >
      <Field label="Name" hint="How customers know it, such as the neighbourhood.">
        {(a11y) => <Input {...a11y} autoFocus value={name} maxLength={150} onChange={(e) => setName(e.target.value)} />}
      </Field>
      <Field label="Time zone">{(a11y) => <TimeZoneSelect {...a11y} value={zone} onChange={(e) => setZone(e.target.value)} />}</Field>
      <p className="text-13 text-ink-muted">It starts closed every day, until you set its hours.</p>
    </FormDialog>
  )
}
