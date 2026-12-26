import { useState } from 'react'
import { createFileRoute, Link, useNavigate } from '@tanstack/react-router'
import { useQuery } from '@tanstack/react-query'
import { Plus, UserRoundPlus } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { Card, Chip, PageHeader } from '@/components/ui/card'
import { FormDialog } from '@/components/ui/dialog'
import { Alert } from '@/components/ui/feedback'
import { CheckField, Field, Input, Select } from '@/components/ui/form'
import { staffApi } from '@/lib/api/endpoints'
import type { LocationView } from '@/lib/api/types'
import { plural } from '@/lib/format'
import { locationsQuery, staffQuery } from '@/lib/queries'
import { errorText } from '@/features/setup/draft'
import { swapOrder } from '@/features/setup/order'
import { Empty, Loaded, MoveButtons } from '@/features/setup/parts'
import { useBusiness, useSave } from '@/features/setup/use-business'
import { StaffNav } from '@/features/staff/staff-nav'

/** Screen 35. */
export const Route = createFileRoute('/_app/staff/')({ component: StaffPage })

function StaffPage() {
  const { tenantId } = useBusiness()
  const staff = useQuery(staffQuery(tenantId))
  const locations = useQuery(locationsQuery(tenantId))
  const [adding, setAdding] = useState(false)
  const [showInactive, setShowInactive] = useState(false)
  const reorder = useSave((rows: { id: string; displayOrder: number }[]) => Promise.all(rows.map((r) => staffApi.update(r.id, { displayOrder: r.displayOrder }))))

  const all = staff.data ?? []
  const inactive = all.filter((s) => !s.isActive).length
  const shown = all.filter((s) => s.isActive || showInactive)

  return (
    <>
      <PageHeader
        title="Staff"
        subtitle="The people customers can book. They don't need an account to be bookable."
        actions={
          <Button onClick={() => setAdding(true)}>
            <Plus className="size-4" aria-hidden /> Add person
          </Button>
        }
      />
      <div className="flex items-center justify-between">
        <StaffNav />
        {inactive > 0 && <CheckField className="mb-5" label={`Show ${inactive} inactive`} checked={showInactive} onChange={(e) => setShowInactive(e.target.checked)} />}
      </div>
      {reorder.error && (
        <Alert tone="error" className="mb-5">
          {errorText(reorder.error)}
        </Alert>
      )}
      <Loaded queries={[staff, locations]} what="your staff">
        {() => (
          <Card>
            {shown.length === 0 ? (
              <Empty icon={UserRoundPlus} title="Nobody to book yet">
                Add the first person, then choose what they do and when they work.
              </Empty>
            ) : (
              <ul className="divide-y divide-rule">
                {shown.map((s, i) => (
                  <li key={s.id} className="flex items-center gap-4 px-6 py-3">
                    <span aria-hidden className="grid size-10 shrink-0 place-items-center rounded-pill bg-violet-soft text-14 font-semibold text-violet-soft-ink">
                      {s.displayName.slice(0, 1).toUpperCase()}
                    </span>
                    <div className="min-w-0 flex-1">
                      <Link to="/staff/$staffId" params={{ staffId: s.id }} className="text-14 font-semibold text-ink hover:underline">
                        {s.displayName}
                      </Link>
                      <p className="truncate text-12 text-ink-muted">
                        {[
                          s.services.length === 0 ? 'No services yet, so not bookable' : plural(s.services.length, 'service'),
                          locations.data!.length > 1 && locations.data!.find((l) => l.id === s.primaryLocationId)?.name,
                          s.phone,
                          s.hasLogin && 'Has a login',
                        ]
                          .filter(Boolean)
                          .join(' · ')}
                      </p>
                    </div>
                    {!s.isActive ? <Chip tone="pink">Inactive</Chip> : !s.isBookableOnline && <Chip>Phone only</Chip>}
                    <Link to="/staff/$staffId/schedule" params={{ staffId: s.id }} className="rounded-control px-2 py-1 text-13 font-semibold text-primary-solid hover:bg-violet-soft">
                      Schedule
                    </Link>
                    <MoveButtons
                      name={s.displayName}
                      busy={reorder.isPending}
                      onUp={i > 0 ? () => reorder.mutate(swapOrder(all, s.id, shown[i - 1]!.id)) : undefined}
                      onDown={i < shown.length - 1 ? () => reorder.mutate(swapOrder(all, s.id, shown[i + 1]!.id)) : undefined}
                    />
                  </li>
                ))}
              </ul>
            )}
          </Card>
        )}
      </Loaded>
      {adding && locations.data && <AddDialog locations={locations.data.filter((l) => l.isActive)} nextOrder={all.length} onClose={() => setAdding(false)} />}
    </>
  )
}

function AddDialog({ locations, nextOrder, onClose }: { locations: LocationView[]; nextOrder: number; onClose: () => void }) {
  const navigate = useNavigate()
  const [firstName, setFirstName] = useState('')
  const [lastName, setLastName] = useState('')
  const [primaryLocationId, setPrimaryLocationId] = useState(locations[0]?.id ?? '')
  const create = useSave(() => staffApi.create({ firstName, lastName, primaryLocationId, displayOrder: nextOrder }))

  return (
    <FormDialog
      title="Add person"
      submitLabel="Add and continue"
      disabled={!firstName.trim()}
      onClose={onClose}
      onSubmit={async () => {
        const created = await create.mutateAsync(undefined)
        await navigate({ to: '/staff/$staffId', params: { staffId: created.id } })
      }}
    >
      <div className="grid grid-cols-2 gap-4">
        <Field label="First name">{(a11y) => <Input {...a11y} autoFocus value={firstName} maxLength={100} onChange={(e) => setFirstName(e.target.value)} />}</Field>
        <Field label="Last name">{(a11y) => <Input {...a11y} value={lastName} maxLength={100} onChange={(e) => setLastName(e.target.value)} />}</Field>
      </div>
      {locations.length > 1 && (
        <Field label="Main location">
          {(a11y) => (
            <Select {...a11y} value={primaryLocationId} onChange={(e) => setPrimaryLocationId(e.target.value)}>
              {locations.map((l) => (
                <option key={l.id} value={l.id}>
                  {l.name}
                </option>
              ))}
            </Select>
          )}
        </Field>
      )}
      <p className="text-13 text-ink-muted">Next you choose their services and working hours. Customers can book them once both are set.</p>
    </FormDialog>
  )
}
