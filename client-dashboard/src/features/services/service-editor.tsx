import { useState } from 'react'
import { useNavigate } from '@tanstack/react-router'
import { useQuery } from '@tanstack/react-query'
import { Plus, Trash2 } from 'lucide-react'
import { DurationBar } from '@/components/duration-bar'
import { Button } from '@/components/ui/button'
import { Chip, PageHeader } from '@/components/ui/card'
import { ConfirmDialog } from '@/components/ui/dialog'
import { Alert } from '@/components/ui/feedback'
import { CheckField, Field, Input, MoneyInput, NumberInput, Segmented, Select, Textarea } from '@/components/ui/form'
import { cn } from '@/lib/cn'
import { catalogApi } from '@/lib/api/endpoints'
import { DeliveryMode, DepositType, type CategoryView, type LocationView, type ResourceTypeView, type ServiceView } from '@/lib/api/types'
import { formatMinutes } from '@/lib/format'
import { categoriesQuery, locationsQuery, resourceTypesQuery } from '@/lib/queries'
import { SaveBar, UnsavedGuard, useDraft } from '@/features/setup/draft'
import { Loaded, RowAction, Section } from '@/features/setup/parts'
import { useBusiness, useSave } from '@/features/setup/use-business'
import { minutesOf, newServiceDraft, parseNumber, saveService, SERVICE_TINTS, toServiceDraft, validateService, type VariantDraft } from './service-draft'

/** Screen 33. `service` null = a new one. */
export function ServiceEditor({ service, serviceCount }: { service: ServiceView | null; serviceCount: number }) {
  const { tenantId } = useBusiness()
  const categories = useQuery(categoriesQuery(tenantId))
  const locations = useQuery(locationsQuery(tenantId))
  const types = useQuery(resourceTypesQuery(tenantId))
  return (
    <Loaded queries={[categories, locations, types]} what="this service">
      {() => <Form service={service} serviceCount={serviceCount} categories={categories.data!} locations={locations.data!} types={types.data!} />}
    </Loaded>
  )
}

function Form({
  service,
  serviceCount,
  categories,
  locations,
  types,
}: {
  service: ServiceView | null
  serviceCount: number
  categories: CategoryView[]
  locations: LocationView[]
  types: ResourceTypeView[]
}) {
  const navigate = useNavigate()
  const { settings, symbol, money } = useBusiness()
  const form = useDraft(service ? toServiceDraft(service) : newServiceDraft(locations.filter((l) => l.isActive).map((l) => l.id), serviceCount))
  const { draft, patch } = form
  const [current, setCurrent] = useState(service)
  const [showErrors, setShowErrors] = useState(false)
  const [confirmingOff, setConfirmingOff] = useState(false)

  const errors = validateService(draft)
  const error = (key: string) => (showErrors ? (errors[key] ?? null) : null)

  const save = useSave(() => saveService(draft, current, serviceCount, setCurrent))
  const setActive = useSave((active: boolean) => catalogApi.setServiceActive(current!.id, active))

  async function submit() {
    setShowErrors(true)
    if (Object.keys(errors).length > 0) return
    const saved = await save.mutateAsync(undefined).catch(() => null) // shown by the save bar
    if (!saved) return
    form.commit(toServiceDraft(saved))
    setShowErrors(false)
    if (!service) await navigate({ to: '/services/$serviceId', params: { serviceId: saved.id }, replace: true, ignoreBlocker: true })
  }

  const before = minutesOf(draft.bufferBefore)
  const after = minutesOf(draft.bufferAfter)
  const options = draft.variants.filter((v) => v.isActive)
  const price = parseNumber(draft.price) ?? 0
  const deposit = parseNumber(draft.depositValue) ?? 0
  const depositDue = draft.depositType === DepositType.Percentage ? Math.round(price * deposit) / 100 : deposit

  const setVariant = (index: number, changes: Partial<VariantDraft>) =>
    patch({ variants: draft.variants.map((v, i) => (i === index ? { ...v, ...changes } : v)) })

  const activeCategories = categories.filter((c) => c.isActive || c.id === draft.categoryId)
  const offeredTypes = types.filter((t) => t.isActive || draft.resources.some((r) => r.resourceTypeId === t.id))

  return (
    <>
      <UnsavedGuard when={form.dirty && !save.isPending} />
      <PageHeader
        title={service ? service.name : 'New service'}
        subtitle={service ? 'Changes apply to future bookings. Existing bookings keep the time and price they were made with.' : 'What customers can book, how long it takes and what it costs.'}
        actions={
          current && (
            <>
              {!current.isActive && <Chip tone="pink">Not offered</Chip>}
              <Button variant="secondary" loading={setActive.isPending} onClick={() => (current.isActive ? setConfirmingOff(true) : setActive.mutate(true, { onSuccess: setCurrent }))}>
                {current.isActive ? 'Stop offering' : 'Offer again'}
              </Button>
            </>
          )
        }
      />

      <form
        noValidate
        className="flex max-w-4xl flex-col gap-5"
        onSubmit={(e) => {
          e.preventDefault()
          void submit()
        }}
      >
        <Section title="Basics">
          <div className="grid grid-cols-2 gap-4">
            <Field label="Service name" error={error('name')}>
              {(a11y) => <Input {...a11y} value={draft.name} maxLength={150} onChange={(e) => patch({ name: e.target.value })} />}
            </Field>
            <Field label="Category">
              {(a11y) => (
                <Select {...a11y} value={draft.categoryId} onChange={(e) => patch({ categoryId: e.target.value })}>
                  <option value="">No category</option>
                  {activeCategories.map((c) => (
                    <option key={c.id} value={c.id}>
                      {c.name}
                    </option>
                  ))}
                </Select>
              )}
            </Field>
            <Field label="Description" hint="Shown to customers under the name." className="col-span-2">
              {(a11y) => <Textarea {...a11y} value={draft.description} maxLength={1000} onChange={(e) => patch({ description: e.target.value })} />}
            </Field>
          </div>
          <ColorPicker value={draft.colorHex} original={service?.colorHex} onChange={(colorHex) => patch({ colorHex })} />
        </Section>

        <Section title="Time" hint="Buffers are your time around the appointment. Customers don't see them, but nobody can book them either.">
          <div className="grid grid-cols-3 gap-4">
            <Field label="Duration" error={error('duration')} hint={options.length > 0 ? 'Each option below has its own.' : 'What the customer books.'}>
              {(a11y) => <NumberInput {...a11y} unit="minutes" min={5} max={720} step={5} value={draft.duration} onChange={(e) => patch({ duration: e.target.value })} />}
            </Field>
            <Field label="Buffer before" error={error('bufferBefore')} hint="To set up.">
              {(a11y) => <NumberInput {...a11y} unit="minutes" min={0} max={240} step={5} value={draft.bufferBefore} onChange={(e) => patch({ bufferBefore: e.target.value })} />}
            </Field>
            <Field label="Buffer after" error={error('bufferAfter')} hint="To clean up or travel.">
              {(a11y) => <NumberInput {...a11y} unit="minutes" min={0} max={240} step={5} value={draft.bufferAfter} onChange={(e) => patch({ bufferAfter: e.target.value })} />}
            </Field>
          </div>
          <div className="mt-4 flex flex-col gap-3">
            {options.length === 0 ? (
              <DurationBar before={before} duration={minutesOf(draft.duration)} after={after} timeFormat={settings.timeFormat} />
            ) : (
              options.map((v, i) => (
                <DurationBar key={v.id ?? i} name={v.name || 'Unnamed option'} before={before} duration={minutesOf(v.duration)} after={after} timeFormat={settings.timeFormat} />
              ))
            )}
          </div>
        </Section>

        <Section
          title="Options"
          hint="For one service in several lengths, such as short and long. The customer picks one, and its time and price replace the service's own."
          aside={
            <Button
              variant="secondary"
              size="sm"
              onClick={() => patch({ variants: [...draft.variants, { id: null, name: '', duration: draft.duration, price: draft.price, isActive: true }] })}
            >
              <Plus className="size-4" aria-hidden /> Add option
            </Button>
          }
        >
          {draft.variants.length === 0 ? (
            <p className="text-13 text-ink-muted">No options: everyone books the same length at the same price.</p>
          ) : (
            <ul className="flex flex-col gap-3">
              {draft.variants.map((v, i) => (
                <li key={v.id ?? `new-${i}`} className={cn('grid grid-cols-[minmax(0,1fr)_150px_150px_96px] items-start gap-3', !v.isActive && 'opacity-70')}>
                  <Field label="Name" error={error(`variant.${i}.name`)}>
                    {(a11y) => <Input {...a11y} value={v.name} maxLength={100} placeholder="Long" onChange={(e) => setVariant(i, { name: e.target.value })} />}
                  </Field>
                  <Field label="Duration" error={error(`variant.${i}.duration`)}>
                    {(a11y) => <NumberInput {...a11y} unit="minutes" min={5} max={720} step={5} value={v.duration} onChange={(e) => setVariant(i, { duration: e.target.value })} />}
                  </Field>
                  <Field label="Price" error={error(`variant.${i}.price`)}>
                    {(a11y) => <MoneyInput {...a11y} symbol={symbol} value={v.price} onChange={(e) => setVariant(i, { price: e.target.value })} />}
                  </Field>
                  <div className="pt-7">
                    {v.id ? (
                      <RowAction onClick={() => setVariant(i, { isActive: !v.isActive })} label={`${v.isActive ? 'Stop offering' : 'Offer'} ${v.name}`}>
                        {v.isActive ? 'Turn off' : 'Turn on'}
                      </RowAction>
                    ) : (
                      <button
                        type="button"
                        aria-label={`Remove option ${v.name || i + 1}`}
                        onClick={() => patch({ variants: draft.variants.filter((_, j) => j !== i) })}
                        className="grid size-8 place-items-center rounded-control text-ink-muted hover:bg-violet-soft hover:text-ink"
                      >
                        <Trash2 className="size-4" aria-hidden />
                      </button>
                    )}
                  </div>
                </li>
              ))}
            </ul>
          )}
        </Section>

        <Section title="Price and deposit">
          <div className="grid grid-cols-2 gap-x-4 gap-y-5">
            <Field label="Price" error={error('price')} hint={options.length > 0 ? 'Each option above has its own.' : price === 0 ? 'Shown as free.' : undefined}>
              {(a11y) => <MoneyInput {...a11y} symbol={symbol} value={draft.price} onChange={(e) => patch({ price: e.target.value })} />}
            </Field>
            <div />
            <Segmented
              label="Deposit when booking"
              value={draft.depositType}
              onChange={(depositType) => patch({ depositType })}
              options={[
                { value: DepositType.None, label: 'None' },
                { value: DepositType.Fixed, label: 'Fixed amount' },
                { value: DepositType.Percentage, label: 'Percentage' },
              ]}
            />
            {draft.depositType !== DepositType.None && (
              <Field
                label={draft.depositType === DepositType.Fixed ? 'Deposit amount' : 'Deposit percentage'}
                error={error('deposit')}
                hint={
                  options.length === 0 && !errors.deposit && !errors.price
                    ? `The customer pays ${money(depositDue)} to book and ${money(price - depositDue)} at the visit.`
                    : 'Paid when booking; the rest at the visit.'
                }
              >
                {(a11y) =>
                  draft.depositType === DepositType.Fixed ? (
                    <MoneyInput {...a11y} symbol={symbol} value={draft.depositValue} onChange={(e) => patch({ depositValue: e.target.value })} />
                  ) : (
                    <NumberInput {...a11y} unit="%" min={1} max={100} value={draft.depositValue} onChange={(e) => patch({ depositValue: e.target.value })} />
                  )
                }
              </Field>
            )}
          </div>
        </Section>

        <Section title="Who and where">
          <div className="grid grid-cols-2 gap-x-4 gap-y-5">
            <Segmented
              label="Capacity"
              value={draft.isGroup ? 'group' : 'one'}
              onChange={(v) => patch({ isGroup: v === 'group' })}
              options={[
                { value: 'one', label: 'One customer' },
                { value: 'group', label: 'Group' },
              ]}
            />
            {draft.isGroup ? (
              <Field label="Places in each group" error={error('capacity')} hint="Customers can book until every place is taken.">
                {(a11y) => <NumberInput {...a11y} unit="places" min={2} max={500} value={draft.capacity} onChange={(e) => patch({ capacity: e.target.value })} />}
              </Field>
            ) : (
              <div />
            )}
            <Segmented
              label="How it happens"
              value={draft.deliveryMode}
              onChange={(deliveryMode) => patch({ deliveryMode })}
              options={[
                { value: DeliveryMode.InPerson, label: 'In person' },
                { value: DeliveryMode.Online, label: 'Online' },
                { value: DeliveryMode.Either, label: 'Either' },
              ]}
            />
            <CheckField
              className="self-end pb-1"
              label="Customers can book this themselves"
              hint="Off = by phone or at the desk only. It won't show on your booking page."
              checked={draft.isBookableOnline}
              onChange={(e) => patch({ isBookableOnline: e.target.checked })}
            />
          </div>

          {locations.length > 1 && (
            <fieldset className="mt-5">
              <legend className="mb-2 text-13 font-semibold text-ink">Offered at</legend>
              <div className="flex flex-wrap gap-x-6 gap-y-2">
                {locations.map((l) => (
                  <CheckField
                    key={l.id}
                    label={l.isActive ? l.name : `${l.name} (closed)`}
                    checked={draft.locationIds.includes(l.id)}
                    onChange={(e) => patch({ locationIds: (e.target.checked ? [...draft.locationIds, l.id] : draft.locationIds.filter((id) => id !== l.id)).sort() })}
                  />
                ))}
              </div>
            </fieldset>
          )}
          {draft.locationIds.length === 0 && locations.length > 0 && (
            <Alert tone="warning" className="mt-4">
              This service isn't offered at any location, so nobody can book it.
            </Alert>
          )}
        </Section>

        <Section title="Resources" hint="Rooms, chairs or machines each booking takes for its whole block. Two bookings can't share the same one.">
          {offeredTypes.length === 0 ? (
            <p className="text-13 text-ink-muted">You have no resources yet. Add them under Services, Resources if a room or machine limits how many bookings you can take.</p>
          ) : (
            <ul className="flex flex-col gap-2">
              {offeredTypes.map((t) => {
                const index = draft.resources.findIndex((r) => r.resourceTypeId === t.id)
                const row = draft.resources[index]
                return (
                  <li key={t.id} className="flex min-h-10 items-center gap-4">
                    <CheckField
                      className="w-64"
                      label={t.name}
                      checked={!!row}
                      onChange={(e) =>
                        patch({ resources: e.target.checked ? [...draft.resources, { resourceTypeId: t.id, quantity: '1' }] : draft.resources.filter((r) => r.resourceTypeId !== t.id) })
                      }
                    />
                    {row && (
                      <NumberInput
                        aria-label={`How many of ${t.name}`}
                        aria-invalid={!!error(`resource.${index}`) || undefined}
                        unit="needed"
                        min={1}
                        max={20}
                        className="w-36"
                        value={row.quantity}
                        onChange={(e) => patch({ resources: draft.resources.map((r) => (r === row ? { ...r, quantity: e.target.value } : r)) })}
                      />
                    )}
                    {error(`resource.${index}`) && <span className="text-12 font-medium text-status-noshow">{error(`resource.${index}`)}</span>}
                  </li>
                )
              })}
            </ul>
          )}
        </Section>

        {showErrors && Object.keys(errors).length > 0 && <Alert tone="error">Some fields need your attention before this can be saved.</Alert>}
        <button type="submit" className="hidden" aria-hidden tabIndex={-1} />
      </form>

      <SaveBar
        className="max-w-4xl"
        dirty={form.dirty || !service}
        saving={save.isPending}
        justSaved={save.isSuccess}
        error={save.error}
        label={service ? 'Save changes' : draft.variants.length > 0 ? 'Add service' : `Add service · ${formatMinutes(before + minutesOf(draft.duration) + after)} block`}
        onSave={() => void submit()}
        onDiscard={service ? form.discard : () => void navigate({ to: '/services', ignoreBlocker: true })}
      />

      {confirmingOff && current && (
        <ConfirmDialog title={`Stop offering ${current.name}?`} confirmLabel="Stop offering" onClose={() => setConfirmingOff(false)} onConfirm={async () => setCurrent(await setActive.mutateAsync(false))}>
          It disappears from your booking page and can't be booked any more. Bookings already made stay as they are. You can offer it again at any time.
        </ConfirmDialog>
      )}
    </>
  )
}

function ColorPicker({ value, original, onChange }: { value: string; original?: string; onChange: (hex: string) => void }) {
  // A service may already carry a colour from outside the four tints (the starter kits do): keep it on offer.
  const known = SERVICE_TINTS.some((t) => t.hex === original)
  const choices = original && !known ? [{ hex: original, name: 'Current' }, ...SERVICE_TINTS] : SERVICE_TINTS
  return (
    <fieldset className="mt-4">
      <legend className="mb-1.5 text-13 font-semibold text-ink">Calendar colour</legend>
      <div className="flex gap-2">
        {choices.map((c) => (
          <label
            key={c.hex}
            title={c.name}
            style={{ backgroundColor: c.hex }}
            className="size-8 cursor-pointer rounded-pill has-checked:ring-2 has-checked:ring-primary-solid has-checked:ring-offset-2 has-focus-visible:outline-2 has-focus-visible:outline-offset-4 has-focus-visible:outline-primary-solid"
          >
            <input type="radio" name="service-colour" className="sr-only" aria-label={c.name} checked={value === c.hex} onChange={() => onChange(c.hex)} />
          </label>
        ))}
      </div>
    </fieldset>
  )
}
