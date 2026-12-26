import { useState } from 'react'
import { createFileRoute, useNavigate } from '@tanstack/react-router'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Copy } from 'lucide-react'
import { Field } from '@/components/ui/form'
import { Alert, NotWiredYet, Spinner } from '@/components/ui/feedback'
import { TimeZoneSelect } from '@/components/ui/time-zone-select'
import { HoursRows, invalidHours } from '@/features/locations/hours-rows'
import { ApiError } from '@/lib/api/client'
import { tenantApi } from '@/lib/api/endpoints'
import type { TimeFormat } from '@/lib/api/types'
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
      timeFormat={settings.data.timeFormat}
    />
  )
}

function HoursForm({
  tenantId,
  locationId,
  initialZone,
  initialRows,
  timeFormat,
}: {
  tenantId: string
  locationId: string | null
  initialZone: string
  initialRows: HoursRow[]
  timeFormat: TimeFormat
}) {
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const setTenant = useSession((s) => s.setTenant)
  const { mark, saveDraft } = useOnboarding()
  const [zone, setZone] = useState(initialZone)
  const [rows, setRows] = useState(initialRows)
  const [submitting, setSubmitting] = useState(false)
  const [error, setError] = useState<string | null>(null)


  function copyFirstToAll() {
    const first = rows.find((r) => r.isOpen)
    if (!first) return
    setRows((rs) => rs.map((r) => (r.isOpen ? { ...r, open: first.open, close: first.close } : r)))
  }

  async function submit() {
    if (invalidHours(rows).length > 0) {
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
            <TimeZoneSelect {...a11y} value={zone} onChange={(e) => setZone(e.target.value)} />
          )}
        </Field>

        <fieldset>
          <div className="mb-2 flex items-center justify-between">
            <legend className="text-13 font-semibold text-ink">Opening hours</legend>
            <button type="button" onClick={copyFirstToAll} className="inline-flex items-center gap-1.5 text-13 font-semibold text-primary-solid hover:underline">
              <Copy className="size-3.5" aria-hidden /> Same hours every open day
            </button>
          </div>
          <HoursRows rows={rows} onChange={setRows} timeFormat={timeFormat} />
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
