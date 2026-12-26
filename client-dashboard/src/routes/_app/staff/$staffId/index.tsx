import { useState } from 'react'
import { createFileRoute } from '@tanstack/react-router'
import { useQuery } from '@tanstack/react-query'
import { Button } from '@/components/ui/button'
import { ConfirmDialog, Dialog } from '@/components/ui/dialog'
import { Alert, Spinner } from '@/components/ui/feedback'
import { CheckField, Field, Input, Select, Textarea } from '@/components/ui/form'
import { staffApi } from '@/lib/api/endpoints'
import type { CategoryView, LocationView, ServiceView, StaffView } from '@/lib/api/types'
import { formatMinutes, plural } from '@/lib/format'
import { categoriesQuery, futureBookingsQuery, locationsQuery, servicesQuery } from '@/lib/queries'
import { SaveBar, UnsavedGuard, useDraft } from '@/features/setup/draft'
import { Loaded, Section } from '@/features/setup/parts'
import { useBusiness, useSave } from '@/features/setup/use-business'
import { BookingList } from '@/features/staff/booking-list'
import { termLines, toStaffDraft, toStaffRequest, toTerms, validateStaff, type StaffDraft, type TermsDraft } from '@/features/staff/staff-draft'
import { useStaffMember } from '@/features/staff/use-staff-member'

/** Screen 36: who they are and what they do, on their own terms where those differ (FR-3.5). */
export const Route = createFileRoute('/_app/staff/$staffId/')({ component: DetailPage })

function DetailPage() {
  const { tenantId } = useBusiness()
  const staff = useStaffMember()
  const services = useQuery(servicesQuery(tenantId))
  const categories = useQuery(categoriesQuery(tenantId))
  const locations = useQuery(locationsQuery(tenantId))
  return (
    <Loaded queries={[services, categories, locations]} what="this person">
      {() => <Detail staff={staff} services={services.data!} categories={categories.data!} locations={locations.data!} />}
    </Loaded>
  )
}

function Detail({ staff, services, categories, locations }: { staff: StaffView; services: ServiceView[]; categories: CategoryView[]; locations: LocationView[] }) {
  const form = useDraft(toStaffDraft(staff))
  const { draft, saved, patch } = form
  const [showErrors, setShowErrors] = useState(false)
  const [deactivating, setDeactivating] = useState(false)
  const errors = validateStaff(draft)
  const error = (key: string) => (showErrors ? (errors[key] ?? null) : null)

  const save = useSave(async () => {
    let result = staff
    if (JSON.stringify(toStaffRequest(draft)) !== JSON.stringify(toStaffRequest(saved))) result = await staffApi.update(staff.id, toStaffRequest(draft))
    if (JSON.stringify(draft.services) !== JSON.stringify(saved.services)) result = await staffApi.setServices(staff.id, toTerms(draft.services))
    return result
  })
  const activate = useSave(() => staffApi.activate(staff.id))

  async function submit() {
    setShowErrors(true)
    if (Object.keys(errors).length > 0) return
    const result = await save.mutateAsync(undefined).catch(() => null)
    if (!result) return
    form.commit(toStaffDraft(result))
    setShowErrors(false)
  }

  return (
    <div className="max-w-4xl">
      <UnsavedGuard when={form.dirty && !save.isPending} />
      <div className="flex flex-col gap-5">
        {staff.isActive && staff.services.length === 0 && (
          <Alert tone="info">Nobody can book {staff.displayName} yet. Choose at least one service below, then set their hours under Weekly schedule.</Alert>
        )}

        <Section title="Details">
          <div className="grid grid-cols-2 gap-4">
            <Field label="First name" error={error('firstName')}>
              {(a11y) => <Input {...a11y} value={draft.firstName} maxLength={100} onChange={(e) => patch({ firstName: e.target.value })} />}
            </Field>
            <Field label="Last name">{(a11y) => <Input {...a11y} value={draft.lastName} maxLength={100} onChange={(e) => patch({ lastName: e.target.value })} />}</Field>
            <Field label="Name customers see" hint="Empty = their first name.">
              {(a11y) => <Input {...a11y} value={draft.displayName} maxLength={120} onChange={(e) => patch({ displayName: e.target.value })} />}
            </Field>
            <Field label="Main location">
              {(a11y) => (
                <Select {...a11y} value={draft.primaryLocationId} onChange={(e) => patch({ primaryLocationId: e.target.value })}>
                  <option value="">None</option>
                  {locations
                    .filter((l) => l.isActive || l.id === draft.primaryLocationId)
                    .map((l) => (
                      <option key={l.id} value={l.id}>
                        {l.name}
                      </option>
                    ))}
                </Select>
              )}
            </Field>
            <Field label="Email">{(a11y) => <Input {...a11y} type="email" value={draft.email} onChange={(e) => patch({ email: e.target.value })} />}</Field>
            <Field label="Phone">{(a11y) => <Input {...a11y} type="tel" value={draft.phone} maxLength={32} onChange={(e) => patch({ phone: e.target.value })} />}</Field>
            <Field label="Bio" hint="Shown on the booking page." className="col-span-2">
              {(a11y) => <Textarea {...a11y} value={draft.bio} maxLength={2000} onChange={(e) => patch({ bio: e.target.value })} />}
            </Field>
            <CheckField
              className="col-span-2"
              label="Customers can choose them online"
              hint="Off = only you and your team can book them."
              checked={draft.isBookableOnline}
              onChange={(e) => patch({ isBookableOnline: e.target.checked })}
            />
          </div>
        </Section>

        <Section title="Services" hint="Tick what they do. Leave time and price empty to use the service's own, or fill in theirs: a senior stylist may take longer and charge more.">
          <ServiceTerms draft={draft} services={services} categories={categories} error={error} onChange={(next) => patch({ services: next })} />
        </Section>

        <Section
          title={staff.isActive ? 'Leaving the team?' : 'Not on the calendar'}
          hint={staff.isActive ? 'Deactivating takes them off the calendar and the booking page. Their history stays.' : 'Their history is still here. Activate them to take bookings again.'}
          aside={
            staff.isActive ? (
              <Button variant="secondary" onClick={() => setDeactivating(true)}>
                Deactivate
              </Button>
            ) : (
              <Button variant="secondary" loading={activate.isPending} onClick={() => activate.mutate(undefined)}>
                Activate
              </Button>
            )
          }
        >
          {activate.isError && <Alert tone="error">Activating failed. Please try again.</Alert>}
        </Section>
      </div>

      <SaveBar dirty={form.dirty} saving={save.isPending} justSaved={save.isSuccess} error={save.error} onSave={() => void submit()} onDiscard={form.discard} />
      {deactivating && <DeactivateDialog staff={staff} onClose={() => setDeactivating(false)} />}
    </div>
  )
}

function ServiceTerms({
  draft,
  services,
  categories,
  error,
  onChange,
}: {
  draft: StaffDraft
  services: ServiceView[]
  categories: CategoryView[]
  error: (key: string) => string | null
  onChange: (services: StaffDraft['services']) => void
}) {
  const { symbol } = useBusiness()
  const active = services.filter((s) => s.isActive)
  const inactive = services.filter((s) => !s.isActive && draft.services[s.id]).length
  const groups = [...categories.map((c) => ({ id: c.id, name: c.name })), { id: null, name: 'No category' }]
    .map((g) => ({ ...g, items: active.filter((s) => s.categoryId === g.id) }))
    .filter((g) => g.items.length > 0)

  function setTerms(serviceId: string, variantId: string | null, changes: Partial<TermsDraft>) {
    const current = draft.services[serviceId]!
    const next = variantId
      ? { ...current, variants: { ...current.variants, [variantId]: { ...(current.variants[variantId] ?? { duration: '', price: '' }), ...changes } } }
      : { ...current, ...changes }
    onChange({ ...draft.services, [serviceId]: next })
  }

  function toggle(serviceId: string, on: boolean) {
    const { [serviceId]: _, ...rest } = draft.services
    onChange(on ? { ...rest, [serviceId]: { duration: '', price: '', variants: {} } } : rest)
  }

  if (active.length === 0) return <p className="text-13 text-ink-muted">You have no services yet. Add them under Services first.</p>

  return (
    <div className="flex flex-col gap-5">
      {groups.map((g) => (
        <fieldset key={g.id ?? 'none'}>
          <legend className="mb-1 text-13 font-semibold text-ink-muted">{g.name}</legend>
          <ul className="divide-y divide-rule">
            {g.items.map((s) => {
              const own = draft.services[s.id]
              const lines = termLines(s)
              return (
                <li key={s.id} className="grid grid-cols-[minmax(0,1fr)_minmax(0,1.6fr)] items-start gap-4 py-2.5">
                  <CheckField className="pt-2" label={s.name} checked={!!own} onChange={(e) => toggle(s.id, e.target.checked)} />
                  {own ? (
                    <div className="flex flex-col gap-2">
                      {lines.map((line) => {
                        const terms = line.variantId ? own.variants[line.variantId] : own
                        const label = lines.length > 1 || line.variantId ? `${s.name}, ${line.name}` : s.name
                        const problem = error(`${line.key}.duration`) ?? error(`${line.key}.price`)
                        return (
                          <div key={line.key}>
                            <div className="flex items-center gap-2">
                              {line.variantId && <span className="w-20 shrink-0 truncate text-13 text-ink-muted">{line.name}</span>}
                              <div className="relative flex-1">
                                <Input
                                  type="number"
                                  inputMode="numeric"
                                  min={5}
                                  max={720}
                                  step={5}
                                  aria-label={`Minutes for ${label}`}
                                  aria-invalid={!!error(`${line.key}.duration`) || undefined}
                                  placeholder={String(line.durationMinutes)}
                                  value={terms?.duration ?? ''}
                                  onChange={(e) => setTerms(s.id, line.variantId, { duration: e.target.value })}
                                  className="num pr-12"
                                />
                                <span className="pointer-events-none absolute inset-y-0 right-3.5 flex items-center text-13 text-ink-muted">min</span>
                              </div>
                              <div className="relative flex-1">
                                <span className="pointer-events-none absolute inset-y-0 left-3.5 flex items-center text-13 text-ink-muted">{symbol}</span>
                                <Input
                                  type="number"
                                  inputMode="decimal"
                                  min={0}
                                  step="0.01"
                                  aria-label={`Price for ${label}`}
                                  aria-invalid={!!error(`${line.key}.price`) || undefined}
                                  placeholder={String(line.price)}
                                  value={terms?.price ?? ''}
                                  onChange={(e) => setTerms(s.id, line.variantId, { price: e.target.value })}
                                  className={symbol.length > 1 ? 'num pl-14' : 'num pl-9'}
                                />
                              </div>
                            </div>
                            {problem && <p className="mt-1 text-12 font-medium text-status-noshow">{problem}</p>}
                          </div>
                        )
                      })}
                    </div>
                  ) : (
                    <p className="num pt-2 text-13 text-ink-muted">{lines.map((l) => (l.variantId ? `${l.name} ${formatMinutes(l.durationMinutes)}` : formatMinutes(l.durationMinutes))).join(', ')}</p>
                  )}
                </li>
              )
            })}
          </ul>
        </fieldset>
      ))}
      {inactive > 0 && <p className="text-12 text-ink-muted">Also set up for {plural(inactive, 'service')} you don't offer at the moment. That is kept.</p>}
    </div>
  )
}

/** BR-14: every future booking is listed, and nobody leaves the calendar while one is still on them. */
function DeactivateDialog({ staff, onClose }: { staff: StaffView; onClose: () => void }) {
  const { tenantId } = useBusiness()
  const bookings = useQuery(futureBookingsQuery(tenantId, staff.id))
  const deactivate = useSave(() => staffApi.deactivate(staff.id))
  const title = `Deactivate ${staff.displayName}?`

  if (bookings.isPending || bookings.isError || bookings.data.length > 0) {
    return (
      <Dialog title={title} onClose={onClose}>
        {bookings.isPending ? (
          <Spinner label="Checking for future bookings" />
        ) : bookings.isError ? (
          <Alert tone="error">We couldn't check for future bookings, so nothing was changed. Close this and try again.</Alert>
        ) : (
          <>
            <Alert tone="warning" className="mb-4">
              {staff.displayName} still has {plural(bookings.data.length, 'future booking')}. Move each one to someone else or cancel it first.
            </Alert>
            <div className="rounded-control border border-rule">
              <BookingList bookings={bookings.data} />
            </div>
          </>
        )}
        <div className="mt-6 flex justify-end">
          <Button variant="secondary" onClick={onClose}>
            Close
          </Button>
        </div>
      </Dialog>
    )
  }

  return (
    <ConfirmDialog title={title} confirmLabel="Deactivate" onClose={onClose} onConfirm={() => deactivate.mutateAsync(undefined)}>
      They have no future bookings. They disappear from the calendar and the booking page; past bookings and their schedule stay. You can activate them again at any time.
    </ConfirmDialog>
  )
}
