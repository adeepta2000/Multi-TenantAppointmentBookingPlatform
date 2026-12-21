import { useEffect, useState } from 'react'
import { createFileRoute, redirect, useNavigate } from '@tanstack/react-router'
import { CheckCircle2, Loader2, XCircle } from 'lucide-react'
import { Field, Input, PasswordInput } from '@/components/ui/form'
import { Alert } from '@/components/ui/feedback'
import { cn } from '@/lib/cn'
import { ApiError } from '@/lib/api/client'
import { signupApi } from '@/lib/api/endpoints'
import type { BusinessType, SlugAvailability } from '@/lib/api/types'
import { startSession } from '@/lib/auth/bootstrap'
import { useSession } from '@/lib/auth/session'
import { PASSWORD_MIN, passwordProblem } from '@/features/auth/password-rules'
import { BUSINESS_TYPES } from '@/features/onboarding/business-types'
import { BOOKING_ROOT_DOMAIN, cleanSlugInput, suggestSlug } from '@/features/onboarding/booking-url'
import { useOnboarding } from '@/features/onboarding/store'
import { WizardStep } from '@/features/onboarding/wizard'

/** Step 1 (screen 12): business name and type. This IS signup, so it is the one step with no skip. */
export const Route = createFileRoute('/onboarding/business')({
  beforeLoad: () => {
    if (useSession.getState().status === 'authenticated') throw redirect({ to: '/onboarding/hours' })
  },
  component: BusinessStep,
})

type Errors = Partial<Record<'businessName' | 'businessType' | 'slug' | 'firstName' | 'email' | 'phone' | 'password', string>>

/** The API names the constraint in `code`; map it to the field it belongs to. */
function fieldFor(code: string | null): keyof Errors | null {
  if (!code) return null
  if (code.startsWith('slug') || code.includes('.slug')) return 'slug'
  if (code.includes('business_name')) return 'businessName'
  if (code.includes('business_type')) return 'businessType'
  if (code.includes('email')) return 'email'
  if (code.includes('phone')) return 'phone'
  if (code.startsWith('password')) return 'password'
  return null
}

function BusinessStep() {
  const navigate = useNavigate()
  const mark = useOnboarding((s) => s.mark)

  const [businessName, setBusinessName] = useState('')
  const [businessType, setBusinessType] = useState<BusinessType | null>(null)
  const [slug, setSlug] = useState('')
  const [slugEdited, setSlugEdited] = useState(false)
  const [firstName, setFirstName] = useState('')
  const [lastName, setLastName] = useState('')
  const [email, setEmail] = useState('')
  const [phone, setPhone] = useState('')
  const [password, setPassword] = useState('')
  const [errors, setErrors] = useState<Errors>({})
  const [formError, setFormError] = useState<string | null>(null)
  const [submitting, setSubmitting] = useState(false)

  // The time zone comes from the browser (the API's SignupRequest expects it); step 2 can change it.
  const timeZoneId = Intl.DateTimeFormat().resolvedOptions().timeZone

  const shownSlug = slugEdited ? slug : suggestSlug(businessName)
  const availability = useSlugAvailability(shownSlug)

  function validate(): Errors {
    const e: Errors = {}
    if (!businessName.trim()) e.businessName = 'Enter the name customers know you by.'
    if (businessType === null) e.businessType = 'Choose the kind of business, so we can set up the right services.'
    if (slugEdited && shownSlug.length < 3) e.slug = 'Use at least 3 letters or numbers.'
    if (slugEdited && availability.state === 'taken') e.slug = availability.reason ?? 'That address is taken.'
    if (!firstName.trim()) e.firstName = 'Enter your first name.'
    if (!/^\S+@\S+\.\S+$/.test(email.trim())) e.email = 'Enter a valid email address.'
    if (phone.replace(/\D/g, '').length < 6) e.phone = 'Enter a mobile number customers and Slotly can reach you on.'
    const p = passwordProblem(password)
    if (p) e.password = p
    return e
  }

  async function submit() {
    const e = validate()
    setErrors(e)
    setFormError(null)
    if (Object.keys(e).length > 0) {
      document.querySelector<HTMLElement>('[aria-invalid="true"]')?.focus()
      return
    }

    setSubmitting(true)
    try {
      const result = await signupApi.create({
        businessName: businessName.trim(),
        businessType: businessType!,
        email: email.trim(),
        phone: phone.trim(),
        password,
        timeZoneId,
        // Unedited, the API picks the address (and resolves a collision itself).
        slug: slugEdited ? shownSlug : undefined,
        ownerFirstName: firstName.trim(),
        ownerLastName: lastName.trim() || undefined,
      })
      await startSession(result.session, result.slug)
      mark(result.tenantId, 'business', 'done')
      await navigate({ to: '/onboarding/hours' })
    } catch (err) {
      if (err instanceof ApiError) {
        const field = fieldFor(err.code)
        if (field) setErrors({ [field]: err.detail ?? err.title })
        else setFormError(err.userMessage)
      } else {
        setFormError('Something went wrong. Please try again.')
      }
    } finally {
      setSubmitting(false)
    }
  }

  return (
    <WizardStep
      step="business"
      title="Let's set up your booking page"
      subtitle="Tell us about your business. We'll start you with services, hours and a page that fit it, and you can change anything later."
      onSubmit={submit}
      submitLabel="Create my booking page"
      submitting={submitting}
    >
      <div className="flex flex-col gap-6">
        {formError && <Alert tone="error">{formError}</Alert>}

        <Field label="Business name" error={errors.businessName}>
          {(a11y) => (
            <Input {...a11y} autoComplete="organization" value={businessName} onChange={(e) => setBusinessName(e.target.value)} placeholder="Nadia's Salon" autoFocus />
          )}
        </Field>

        <fieldset aria-describedby={errors.businessType ? 'type-error' : undefined}>
          <legend className="text-13 font-semibold text-ink">What kind of business is it?</legend>
          <div className="mt-2 grid gap-3 sm:grid-cols-2" role="radiogroup">
            {BUSINESS_TYPES.map((t) => {
              const selected = businessType === t.value
              return (
                <label
                  key={t.value}
                  className={cn(
                    'flex cursor-pointer gap-3 rounded-control border-2 p-4 transition-colors',
                    selected ? 'border-primary-solid bg-violet-soft' : 'border-rule bg-surface hover:border-primary-solid/40',
                  )}
                >
                  <input
                    type="radio"
                    name="businessType"
                    className="sr-only"
                    checked={selected}
                    onChange={() => setBusinessType(t.value)}
                    aria-invalid={errors.businessType ? true : undefined}
                  />
                  <span className={cn('grid size-10 shrink-0 place-items-center rounded-control', selected ? 'bg-primary' : 'bg-violet-soft text-violet-soft-ink')}>
                    <t.icon className="size-5" aria-hidden />
                  </span>
                  <span className="min-w-0">
                    <span className="block text-14 font-semibold text-ink">{t.label}</span>
                    <span className="block text-12 text-ink-muted">{t.examples}</span>
                  </span>
                </label>
              )
            })}
          </div>
          {errors.businessType ? (
            <p id="type-error" className="mt-1.5 text-12 font-medium text-status-noshow">
              {errors.businessType}
            </p>
          ) : businessType !== null ? (
            <p className="mt-2 text-13 text-ink-muted" aria-live="polite">
              We'll start you with{' '}
              <span className="font-semibold text-ink">{BUSINESS_TYPES.find((t) => t.value === businessType)!.starts.join(', ')}</span>. Edit them in a minute.
            </p>
          ) : null}
        </fieldset>

        <Field
          label="Booking page address"
          error={errors.slug}
          hint={<SlugStatus slug={shownSlug} state={availability} edited={slugEdited} />}
        >
          {(a11y) => (
            <div className="relative">
              <Input
                {...a11y}
                value={shownSlug}
                onChange={(e) => {
                  setSlugEdited(true)
                  setSlug(cleanSlugInput(e.target.value))
                }}
                autoCapitalize="none"
                spellCheck={false}
                placeholder="your-business"
                className="pr-28"
              />
              <span className="pointer-events-none absolute inset-y-0 right-3.5 flex items-center text-13 text-ink-muted">.{BOOKING_ROOT_DOMAIN}</span>
            </div>
          )}
        </Field>

        <div className="h-px bg-rule" />

        <div className="grid gap-4 sm:grid-cols-2">
          <Field label="Your first name" error={errors.firstName}>
            {(a11y) => <Input {...a11y} autoComplete="given-name" value={firstName} onChange={(e) => setFirstName(e.target.value)} />}
          </Field>
          <Field label="Last name">
            {(a11y) => <Input {...a11y} autoComplete="family-name" value={lastName} onChange={(e) => setLastName(e.target.value)} />}
          </Field>
          <Field label="Email" error={errors.email}>
            {(a11y) => <Input {...a11y} type="email" autoComplete="email" value={email} onChange={(e) => setEmail(e.target.value)} />}
          </Field>
          <Field label="Mobile number" error={errors.phone}>
            {(a11y) => <Input {...a11y} type="tel" autoComplete="tel" value={phone} onChange={(e) => setPhone(e.target.value)} placeholder="+880 1711 000000" />}
          </Field>
        </div>

        <Field label="Password" hint={`At least ${PASSWORD_MIN} characters. A short phrase works well.`} error={errors.password}>
          {(a11y) => <PasswordInput {...a11y} autoComplete="new-password" value={password} onChange={(e) => setPassword(e.target.value)} />}
        </Field>

        <p className="text-12 text-ink-muted">
          Time zone: <span className="font-semibold text-ink">{timeZoneId}</span> (from your device; you can change it next). 14-day free trial, no card needed.
        </p>
      </div>
    </WizardStep>
  )
}

// ---------------------------------------------------------------------------------------------------

type Availability = { state: 'idle' | 'checking' | 'error' } | { state: 'available' } | { state: 'taken'; reason: string | null }

/** Checks the address as the owner types, debounced, cancelling stale requests. */
function useSlugAvailability(slug: string): Availability & { reason?: string | null } {
  const [result, setResult] = useState<Availability>({ state: 'idle' })

  useEffect(() => {
    if (slug.length < 3) {
      setResult({ state: 'idle' })
      return
    }
    setResult({ state: 'checking' })
    const controller = new AbortController()
    const timer = window.setTimeout(async () => {
      try {
        const r: SlugAvailability = await signupApi.slugAvailability(slug, controller.signal)
        setResult(r.available ? { state: 'available' } : { state: 'taken', reason: r.reason })
      } catch (err) {
        if (!(err instanceof DOMException && err.name === 'AbortError')) setResult({ state: 'error' })
      }
    }, 350)
    return () => {
      controller.abort()
      window.clearTimeout(timer)
    }
  }, [slug])

  return result
}

function SlugStatus({ slug, state, edited }: { slug: string; state: Availability; edited: boolean }) {
  if (!slug) return <>Customers book at this address. You can change it in the first 7 days.</>
  return (
    <span className="inline-flex items-center gap-1.5" aria-live="polite">
      {state.state === 'checking' && <Loader2 className="size-3.5 animate-spin" aria-hidden />}
      {state.state === 'available' && <CheckCircle2 className="size-3.5 text-status-completed" aria-hidden />}
      {state.state === 'taken' && <XCircle className="size-3.5 text-status-noshow" aria-hidden />}
      <span>
        {state.state === 'available' && (
          <>
            <span className="font-semibold text-ink">{slug}.{BOOKING_ROOT_DOMAIN}</span> is free.
          </>
        )}
        {state.state === 'taken' &&
          (edited ? (state.reason ?? 'That address is taken. Try another.') : "That one's taken, so we'll pick a close variant. Or type your own.")}
        {state.state === 'checking' && 'Checking…'}
        {(state.state === 'idle' || state.state === 'error') && 'Customers book at this address. You can change it in the first 7 days.'}
      </span>
    </span>
  )
}
