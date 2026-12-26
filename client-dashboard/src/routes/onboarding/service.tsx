import { useState } from 'react'
import { createFileRoute, useNavigate } from '@tanstack/react-router'
import { useQuery } from '@tanstack/react-query'
import { Field, Input, MoneyInput, NumberInput } from '@/components/ui/form'
import { DurationBar } from '@/components/duration-bar'
import { Alert, NotWiredYet, Spinner } from '@/components/ui/feedback'
import { useSession } from '@/lib/auth/session'
import { currencySymbol } from '@/lib/format'
import { bookingPageQuery } from '@/lib/queries'
import { saveService, toServiceDraft, type ServiceDraft } from '@/features/onboarding/api'
import { requireOnboardingAccess } from '@/features/onboarding/guard'
import { useOnboarding } from '@/features/onboarding/store'
import { WizardStep } from '@/features/onboarding/wizard'

/** Step 3 (screen 14): the first service, prefilled from the starter kit and editable. */
export const Route = createFileRoute('/onboarding/service')({
  beforeLoad: ({ location }) => requireOnboardingAccess(location),
  component: ServiceStep,
})

function ServiceStep() {
  const tenantId = useSession((s) => s.tenant!.id)
  const page = useQuery(bookingPageQuery(tenantId))

  if (page.isPending) {
    return (
      <div className="grid place-items-center py-24">
        <Spinner label="Loading your services" />
      </div>
    )
  }
  if (page.isError) return <Alert tone="error">We couldn't load your services. Refresh the page to try again.</Alert>

  const first = page.data.services[0]
  const saved = useOnboarding.getState().byTenant[tenantId]?.drafts?.service
  const initial: ServiceDraft = saved?.draft ?? (first ? toServiceDraft(first) : { name: '', durationMinutes: 30, bufferBeforeMinutes: 0, bufferAfterMinutes: 0, price: 0 })

  return (
    <ServiceForm
      tenantId={tenantId}
      serviceId={first?.id ?? null}
      others={page.data.services.slice(1).map((s) => s.name)}
      initial={initial}
      currency={page.data.currencyCode}
      locale={page.data.locale}
    />
  )
}

function ServiceForm({
  tenantId,
  serviceId,
  others,
  initial,
  currency,
  locale,
}: {
  tenantId: string
  serviceId: string | null
  others: string[]
  initial: ServiceDraft
  currency: string
  locale: string
}) {
  const navigate = useNavigate()
  const { mark, saveDraft } = useOnboarding()
  const [draft, setDraft] = useState(initial)
  const [touched, setTouched] = useState(false)
  const [submitting, setSubmitting] = useState(false)

  const set = <K extends keyof ServiceDraft>(key: K, value: ServiceDraft[K]) => setDraft((d) => ({ ...d, [key]: value }))
  const minutes = (v: string) => Math.max(0, Math.min(1440, Math.round(Number(v) || 0)))

  const errors = {
    name: draft.name.trim() ? null : 'Give the service a name customers will recognise.',
    duration: draft.durationMinutes >= 5 ? null : 'A service lasts at least 5 minutes.',
    price: draft.price >= 0 ? null : 'The price cannot be negative.',
  }
  const hasErrors = Object.values(errors).some(Boolean)
  const symbol = currencySymbol(currency, locale)

  async function submit() {
    setTouched(true)
    if (hasErrors) return
    setSubmitting(true)
    try {
      if (serviceId) {
        await saveService(serviceId, draft) // PHASE 3: stub
        saveDraft(tenantId, { service: { id: serviceId, draft } })
      }
      mark(tenantId, 'service', 'done')
      await navigate({ to: '/onboarding/staff' })
    } finally {
      setSubmitting(false)
    }
  }

  return (
    <WizardStep
      step="service"
      title="Your first service"
      subtitle="This is what customers will see first. Adjust the name, time and price to match what you really offer."
      onSubmit={submit}
      submitting={submitting}
    >
      <div className="flex flex-col gap-6">
        <Field label="Service name" error={touched ? errors.name : null}>
          {(a11y) => <Input {...a11y} value={draft.name} onChange={(e) => set('name', e.target.value)} maxLength={200} />}
        </Field>

        <div className="grid gap-4 sm:grid-cols-2">
          <Field label="Duration" error={touched ? errors.duration : null}>
            {(a11y) => (
              <NumberInput {...a11y} unit="minutes" min={5} max={1440} step={5} value={draft.durationMinutes} onChange={(e) => set('durationMinutes', minutes(e.target.value))} />
            )}
          </Field>
          <Field label="Price" error={touched ? errors.price : null} hint={draft.price === 0 ? 'Shown as free.' : undefined}>
            {(a11y) => (
              <MoneyInput {...a11y} symbol={symbol} value={draft.price} onChange={(e) => set('price', Math.max(0, Number(e.target.value) || 0))} />
            )}
          </Field>
          <Field label="Buffer before" hint="Setup time before each booking.">
            {(a11y) => (
              <NumberInput {...a11y} unit="minutes" min={0} max={240} step={5} value={draft.bufferBeforeMinutes} onChange={(e) => set('bufferBeforeMinutes', minutes(e.target.value))} />
            )}
          </Field>
          <Field label="Buffer after" hint="Clean-up or travel time after each booking.">
            {(a11y) => (
              <NumberInput {...a11y} unit="minutes" min={0} max={240} step={5} value={draft.bufferAfterMinutes} onChange={(e) => set('bufferAfterMinutes', minutes(e.target.value))} />
            )}
          </Field>
        </div>

        <DurationBar before={draft.bufferBeforeMinutes} duration={draft.durationMinutes} after={draft.bufferAfterMinutes} />

        {others.length > 0 && (
          <p className="text-13 text-ink-muted">
            Also on your page: <span className="text-ink">{others.join(', ')}</span>. You can edit or remove them from Services.
          </p>
        )}

        <NotWiredYet phase={3}>Service changes are kept as a draft for the preview; saving needs PUT /api/services/&#123;id&#125;.</NotWiredYet>
      </div>
    </WizardStep>
  )
}
