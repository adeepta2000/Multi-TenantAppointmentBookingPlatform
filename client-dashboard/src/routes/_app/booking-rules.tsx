import { useState } from 'react'
import { createFileRoute, useNavigate } from '@tanstack/react-router'
import { useQuery } from '@tanstack/react-query'
import { Button } from '@/components/ui/button'
import { Card, PageHeader } from '@/components/ui/card'
import { ConfirmDialog } from '@/components/ui/dialog'
import { CheckField, Field, Input, MoneyInput, NumberInput, Segmented, Select } from '@/components/ui/form'
import { locationApi } from '@/lib/api/endpoints'
import { AnyStaffStrategy, FeeType, SlotMode, type LocationView, type PolicyView } from '@/lib/api/types'
import { requirePermission } from '@/lib/auth/guards'
import { Permission } from '@/lib/auth/permissions'
import { locationsQuery, policyQuery } from '@/lib/queries'
import { GRANULARITIES, policyInWords, toPolicyDraft, toPolicyRules, validatePolicy } from '@/features/locations/policy-draft'
import { SaveBar, UnsavedGuard, useDraft } from '@/features/setup/draft'
import { Loaded, Section } from '@/features/setup/parts'
import { SetupArea } from '@/features/setup/setup-area'
import { useBusiness, useSave } from '@/features/setup/use-business'

/** Screen 43: when customers may book, and what cancelling costs (FR-4.3, FR-4.4, FR-6.2). */
export const Route = createFileRoute('/_app/booking-rules')({
  beforeLoad: () => requirePermission(Permission.SettingsManage),
  validateSearch: (search: Record<string, unknown>): { location?: string } => (typeof search.location === 'string' ? { location: search.location } : {}),
  component: () => (
    <SetupArea>
      <RulesPage />
    </SetupArea>
  ),
})

function RulesPage() {
  const { tenantId } = useBusiness()
  const search = Route.useSearch()
  const locations = useQuery(locationsQuery(tenantId))
  return (
    <>
      <PageHeader title="Booking rules" subtitle="When customers can book online, and what happens when they cancel." />
      <Loaded queries={[locations]} what="your booking rules">
        {() => <Scope locations={locations.data!} location={locations.data!.find((l) => l.id === search.location) ?? null} />}
      </Loaded>
    </>
  )
}

function Scope({ locations, location }: { locations: LocationView[]; location: LocationView | null }) {
  const { tenantId } = useBusiness()
  const policy = useQuery(policyQuery(tenantId, location?.id ?? null))
  const [dirty, setDirty] = useState(false)
  const navigate = useNavigate({ from: Route.fullPath })

  return (
    <div className="max-w-4xl">
      {(locations.length > 1 || location) && (
        <Field label="Rules for" hint={dirty ? 'Save or discard your changes to switch.' : undefined} className="mb-5 w-72">
          {(a11y) => (
            <Select {...a11y} value={location?.id ?? ''} disabled={dirty} onChange={(e) => void navigate({ search: e.target.value ? { location: e.target.value } : {}, replace: true })}>
              <option value="">The whole business</option>
              {locations.map((l) => (
                <option key={l.id} value={l.id}>
                  {l.name}
                </option>
              ))}
            </Select>
          )}
        </Field>
      )}
      <Loaded queries={[policy]} what="these rules">
        {() => <Rules key={`${location?.id}-${policy.data!.isBusinessDefault}`} policy={policy.data!} location={location} onDirty={setDirty} />}
      </Loaded>
    </div>
  )
}

function Rules({ policy, location, onDirty }: { policy: PolicyView; location: LocationView | null; onDirty: (dirty: boolean) => void }) {
  const inherited = location !== null && policy.isBusinessDefault
  const [overriding, setOverriding] = useState(false)
  if (inherited && !overriding) {
    return (
      <Card className="p-6">
        <p className="text-14 text-ink">{location.name} follows the rules of the whole business.</p>
        <Summary policy={policy} />
        <Button variant="secondary" className="mt-5" onClick={() => setOverriding(true)}>
          Give {location.name} its own rules
        </Button>
      </Card>
    )
  }
  return <RulesForm policy={policy} location={location} isNew={inherited} onDirty={onDirty} onCancel={() => setOverriding(false)} />
}

function Summary({ policy }: { policy: Parameters<typeof policyInWords>[0] | PolicyView }) {
  const { money, time } = useBusiness()
  return (
    <ul className="num mt-3 flex list-disc flex-col gap-1 pl-5 text-13 text-ink-muted">
      {policyInWords({ ...policy, sameDayCutoffTime: policy.sameDayCutoffTime ?? '' }, money, time).map((line) => (
        <li key={line}>{line}</li>
      ))}
    </ul>
  )
}

function RulesForm({ policy, location, isNew, onDirty, onCancel }: { policy: PolicyView; location: LocationView | null; isNew: boolean; onDirty: (dirty: boolean) => void; onCancel: () => void }) {
  const { symbol } = useBusiness()
  const form = useDraft(toPolicyDraft(policy))
  const { draft } = form
  const [resetting, setResetting] = useState(false)
  const errors = validatePolicy(draft)
  const valid = Object.keys(errors).length === 0

  const save = useSave(() => locationApi.savePolicy(location?.id ?? null, toPolicyRules(draft)))
  const reset = useSave(() => locationApi.removePolicy(location!.id))

  function patch(changes: Partial<typeof draft>) {
    form.patch(changes)
    onDirty(JSON.stringify({ ...draft, ...changes }) !== JSON.stringify(form.saved))
  }

  return (
    <>
      <UnsavedGuard when={form.dirty && !save.isPending} />
      <div className="flex flex-col gap-5">
        {location && !isNew && (
          <Card className="flex items-center justify-between gap-4 p-6">
            <p className="text-14 text-ink">{location.name} has its own rules. Changes to the business's rules don't reach it.</p>
            <Button variant="secondary" onClick={() => setResetting(true)}>
              Use the business's rules
            </Button>
          </Card>
        )}

        <Section title="When customers can book">
          <div className="grid grid-cols-2 gap-x-6 gap-y-5">
            <div className="flex items-start gap-2">
              <Field label="Shortest notice" error={errors.lead} hint="Your team can still book sooner." className="flex-1">
                {(a11y) => <Input {...a11y} type="number" min={0} className="num" value={draft.lead} onChange={(e) => patch({ lead: e.target.value })} />}
              </Field>
              <Select aria-label="Unit of the shortest notice" className="mt-6 !w-28" value={draft.leadUnit} onChange={(e) => patch({ leadUnit: e.target.value as typeof draft.leadUnit })}>
                <option value="minutes">minutes</option>
                <option value="hours">hours</option>
              </Select>
            </div>
            <Field label="How far ahead" error={errors.horizon} hint="Nothing later than this is offered online.">
              {(a11y) => <NumberInput {...a11y} unit="days" min={1} max={730} value={draft.horizon} onChange={(e) => patch({ horizon: e.target.value })} />}
            </Field>
            <CheckField
              label="Close same-day bookings at a set time"
              hint="After it, customers can only book from tomorrow."
              checked={draft.hasCutoff}
              onChange={(e) => patch({ hasCutoff: e.target.checked })}
            />
            {draft.hasCutoff ? (
              <Field label="Same-day bookings close at" error={errors.cutoff}>
                {(a11y) => <Input {...a11y} type="time" value={draft.cutoff} onChange={(e) => patch({ cutoff: e.target.value })} />}
              </Field>
            ) : (
              <div />
            )}
          </div>
        </Section>

        <Section title="Times on offer">
          <div className="grid grid-cols-2 gap-x-6 gap-y-5">
            <Segmented
              label="Start times"
              value={draft.slotMode}
              onChange={(slotMode) => patch({ slotMode })}
              options={[
                { value: SlotMode.Grid, label: 'At fixed times' },
                { value: SlotMode.BackToBack, label: 'Back to back' },
              ]}
            />
            <Field label="Every" hint={draft.slotMode === SlotMode.Grid ? 'Such as 9:00, 9:15, 9:30.' : 'New times start where the last booking ends; this applies when the day is empty.'}>
              {(a11y) => (
                <Select {...a11y} value={draft.granularity} onChange={(e) => patch({ granularity: Number(e.target.value) })}>
                  {GRANULARITIES.map((m) => (
                    <option key={m} value={m}>
                      {m} minutes
                    </option>
                  ))}
                </Select>
              )}
            </Field>
            <Field label="When a customer picks “anyone”" className="col-span-2">
              {(a11y) => (
                <Select {...a11y} value={draft.anyStaffStrategy} onChange={(e) => patch({ anyStaffStrategy: Number(e.target.value) as AnyStaffStrategy })}>
                  <option value={AnyStaffStrategy.LeastBusy}>Give it to whoever has the least booked that day</option>
                  <option value={AnyStaffStrategy.RoundRobin}>Take turns</option>
                  <option value={AnyStaffStrategy.Preferred}>Preferred staff first</option>
                </Select>
              )}
            </Field>
          </div>
        </Section>

        <Section title="Cancelling and moving" hint="Bookings already made keep the rules they were made under.">
          <div className="grid grid-cols-2 gap-x-6 gap-y-5">
            <Segmented
              label="Fee for cancelling late"
              value={draft.lateFeeType}
              onChange={(lateFeeType) => patch({ lateFeeType })}
              options={[
                { value: FeeType.None, label: 'None' },
                { value: FeeType.Fixed, label: 'Fixed amount' },
                { value: FeeType.Percentage, label: 'Percentage' },
              ]}
            />
            {draft.lateFeeType === FeeType.None ? (
              <div />
            ) : (
              <Field label="Late fee" error={errors.lateFee}>
                {(a11y) =>
                  draft.lateFeeType === FeeType.Fixed ? (
                    <MoneyInput {...a11y} symbol={symbol} value={draft.lateFee} onChange={(e) => patch({ lateFee: e.target.value })} />
                  ) : (
                    <NumberInput {...a11y} unit="%" min={1} max={100} value={draft.lateFee} onChange={(e) => patch({ lateFee: e.target.value })} />
                  )
                }
              </Field>
            )}
            <Field label="Free to cancel until" error={errors.freeHours} hint="Deposits are refunded up to this point.">
              {(a11y) => <NumberInput {...a11y} unit="hours before" className="!pr-28" min={0} max={720} value={draft.freeHours} onChange={(e) => patch({ freeHours: e.target.value })} />}
            </Field>
            <Field label="Fee for not turning up" error={errors.noShowFee} hint="0 = none.">
              {(a11y) => <MoneyInput {...a11y} symbol={symbol} value={draft.noShowFee} onChange={(e) => patch({ noShowFee: e.target.value })} />}
            </Field>
            <CheckField
              className="col-span-2"
              label="Customers can move their booking online"
              hint="Off = they have to contact you."
              checked={draft.allowOnlineReschedule}
              onChange={(e) => patch({ allowOnlineReschedule: e.target.checked })}
            />
          </div>
        </Section>

        <Section title="In plain words">
          {valid ? <Summary policy={toPolicyRules(draft)} /> : <p className="text-13 text-ink-muted">Fix the marked fields to see the rules in words.</p>}
        </Section>
      </div>

      <SaveBar
        dirty={form.dirty || isNew}
        saving={save.isPending}
        justSaved={save.isSuccess}
        error={save.error}
        disabled={!valid}
        label={location ? `Save for ${location.name}` : 'Save changes'}
        onSave={() =>
          save.mutate(undefined, {
            onSuccess: () => {
              form.commit(draft)
              onDirty(false)
            },
          })
        }
        onDiscard={() => {
          form.discard()
          onDirty(false)
          if (isNew) onCancel()
        }}
      />

      {resetting && location && (
        <ConfirmDialog
          title={`Use the business's rules at ${location.name}?`}
          confirmLabel="Use the business's rules"
          onClose={() => setResetting(false)}
          onConfirm={async () => {
            await reset.mutateAsync(undefined)
            onDirty(false)
          }}
        >
          {location.name}'s own rules are deleted. New bookings there follow the business's rules from now on.
        </ConfirmDialog>
      )}
    </>
  )
}
