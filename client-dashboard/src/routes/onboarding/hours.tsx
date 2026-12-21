import { useMemo, useState } from 'react'
import { createFileRoute, useNavigate } from '@tanstack/react-router'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Copy } from 'lucide-react'
import { Field, Input, Select } from '@/components/ui/form'
import { Alert, NotWiredYet, Spinner } from '@/components/ui/feedback'
import { cn } from '@/lib/cn'
import { ApiError } from '@/lib/api/client'
import { tenantApi } from '@/lib/api/endpoints'
import type { DayOfWeek } from '@/lib/api/types'
import { useSession } from '@/lib/auth/session'
import { bookingPageQuery, settingsQuery } from '@/lib/queries'
import { saveBusinessHours, toHoursRows, type HoursRow } from '@/features/onboarding/api'
import { requireOnboardingAccess } from '@/features/onboarding/guard'
import { useOnboarding } from '@/features/onboarding/store'
import { WizardStep } from '@/features/onboarding/wizard'

/**
 * Step 2 (screens 13 and 15): time zone and business hours, prefilled from the business type.
 * Provisioning already created hours from the StarterKit for the type, so the prefill is the real
 * starting data read back from the API, not a guess.
 */
export const Route = createFileRoute('/onboarding/hours')({
  beforeLoad: ({ location }) => requireOnboardingAccess(location),
  component: HoursStep,
})

function HoursStep() {
  const tenantId = useSession((s) => s.tenant!.id)
  const page = useQuery(bookingPageQuery(tenantId))
  const settings = useQuery(settingsQuery(tenantId))

  if (page.isPending || settings.isPending) {
    return (
      <div className="grid place-items-center py-24">
        <Spinner label="Loading your hours" />
      </div>
    )
  }
  if (page.isError || settings.isError) {
    return <Alert tone="error">We couldn't load your business details. Refresh the page to try again.</Alert>
  }

  const draft = useOnboarding.getState().byTenant[tenantId]?.drafts?.hours
  const location = page.data.locations[0]
  return (
    <HoursForm
      tenantId={tenantId}
      locationId={location?.id ?? null}
      initialZone={settings.data.timeZoneId}
      initialRows={draft ?? toHoursRows(location?.hours ?? [], settings.data.weekStartsOn)}
      timeFormat24={settings.data.timeFormat === 2}
    />
  )
}

function HoursForm({
  tenantId,
  locationId,
  initialZone,
  initialRows,
  timeFormat24,
}: {
  tenantId: string
  locationId: string | null
  initialZone: string
  initialRows: HoursRow[]
  timeFormat24: boolean
}) {
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const setTenant = useSession((s) => s.setTenant)
  const { mark, saveDraft } = useOnboarding()
  const [zone, setZone] = useState(initialZone)
  const [rows, setRows] = useState(initialRows)
  const [submitting, setSubmitting] = useState(false)
  const [error, setError] = useState<string | null>(null)

  const zones = useMemo(() => groupedTimeZones(initialZone), [initialZone])
  const invalid = rows.filter((r) => r.isOpen && r.close <= r.open).map((r) => r.day)

  function update(day: DayOfWeek, patch: Partial<HoursRow>) {
    setRows((rs) => rs.map((r) => (r.day === day ? { ...r, ...patch } : r)))
  }

  function copyFirstToAll() {
    const first = rows.find((r) => r.isOpen)
    if (!first) return
    setRows((rs) => rs.map((r) => (r.isOpen ? { ...r, open: first.open, close: first.close } : r)))
  }

  async function submit() {
    if (invalid.length > 0) {
      setError('Closing time must be after opening time.')
      return
    }
    setError(null)
    setSubmitting(true)
    try {
      if (zone !== initialZone) {
        // Real: the tenant's IANA zone (BR-06). Validated by the API against the IANA database.
        const updated = await tenantApi.updateSettings({ timeZoneId: zone })
        queryClient.setQueryData(settingsQuery(tenantId).queryKey, updated)
        setTenant({ id: tenantId, timeZoneId: updated.timeZoneId })
      }
      if (locationId) await saveBusinessHours(locationId, rows) // PHASE 3: stub
      saveDraft(tenantId, { hours: rows })
      mark(tenantId, 'hours', 'done')
      await navigate({ to: '/onboarding/service' })
    } catch (err) {
      setError(err instanceof ApiError ? err.userMessage : 'Saving failed. Please try again.')
    } finally {
      setSubmitting(false)
    }
  }

  return (
    <WizardStep
      step="hours"
      title="When are you open?"
      subtitle="We've filled in typical hours for your kind of business. Customers can only book inside them."
      onSubmit={submit}
      submitting={submitting}
    >
      <div className="flex flex-col gap-6">
        {error && <Alert tone="error">{error}</Alert>}

        <Field label="Time zone" hint="Bookings and reminders follow this zone, including daylight-saving changes.">
          {(a11y) => (
            <Select {...a11y} value={zone} onChange={(e) => setZone(e.target.value)}>
              {zones.map(([region, list]) => (
                <optgroup key={region} label={region}>
                  {list.map((z) => (
                    <option key={z} value={z}>
                      {z.replaceAll('_', ' ')}
                    </option>
                  ))}
                </optgroup>
              ))}
            </Select>
          )}
        </Field>

        <fieldset>
          <div className="mb-2 flex items-center justify-between">
            <legend className="text-13 font-semibold text-ink">Opening hours</legend>
            <button type="button" onClick={copyFirstToAll} className="inline-flex items-center gap-1.5 text-13 font-semibold text-primary-solid hover:underline">
              <Copy className="size-3.5" aria-hidden /> Same hours every open day
            </button>
          </div>
          <ul className="divide-y divide-rule rounded-control border border-rule">
            {rows.map((r) => {
              const dayName = DAY_NAMES[r.day]
              const bad = invalid.includes(r.day)
              return (
                <li key={r.day} className="flex h-14 items-center gap-3 px-4">
                  <label className="flex w-36 cursor-pointer items-center gap-3">
                    <input
                      type="checkbox"
                      checked={r.isOpen}
                      onChange={(e) => update(r.day, { isOpen: e.target.checked })}
                      className="size-4.5 accent-primary-solid"
                    />
                    <span className={cn('text-14 font-medium', r.isOpen ? 'text-ink' : 'text-ink-muted')}>{dayName}</span>
                  </label>
                  {r.isOpen ? (
                    <div className="flex items-center gap-2">
                      <Input
                        type="time"
                        step={900}
                        value={r.open}
                        onChange={(e) => update(r.day, { open: e.target.value })}
                        aria-label={`${dayName} opens at`}
                        aria-invalid={bad || undefined}
                        className="h-9 w-32"
                        lang={timeFormat24 ? 'en-GB' : undefined}
                      />
                      <span className="text-13 text-ink-muted">to</span>
                      <Input
                        type="time"
                        step={900}
                        value={r.close}
                        onChange={(e) => update(r.day, { close: e.target.value })}
                        aria-label={`${dayName} closes at`}
                        aria-invalid={bad || undefined}
                        className="h-9 w-32"
                        lang={timeFormat24 ? 'en-GB' : undefined}
                      />
                    </div>
                  ) : (
                    <span className="text-14 text-ink-muted">Closed</span>
                  )}
                </li>
              )
            })}
          </ul>
          <p className="mt-2 text-12 text-ink-muted">Times are local to your business and stay put when the clocks change.</p>
        </fieldset>

        <NotWiredYet phase={3}>
          The time zone saves for real (PUT /api/tenant/settings). Hours are kept as a draft and shown in the step 5 preview; saving them
          needs the location hours endpoint.
        </NotWiredYet>
      </div>
    </WizardStep>
  )
}

const DAY_NAMES: Record<DayOfWeek, string> = {
  0: 'Sunday',
  1: 'Monday',
  2: 'Tuesday',
  3: 'Wednesday',
  4: 'Thursday',
  5: 'Friday',
  6: 'Saturday',
}

/** IANA zones from the browser, grouped by region. Never fixed offsets or Windows names (BR-06). */
function groupedTimeZones(current: string): [string, string[]][] {
  let all: string[]
  try {
    all = Intl.supportedValuesOf('timeZone')
  } catch {
    all = []
  }
  if (!all.includes(current)) all = [current, ...all]
  const groups = new Map<string, string[]>()
  for (const z of all) {
    const region = z.includes('/') ? z.split('/')[0]! : 'Other'
    groups.set(region, [...(groups.get(region) ?? []), z])
  }
  return [...groups.entries()].sort(([a], [b]) => a.localeCompare(b))
}
