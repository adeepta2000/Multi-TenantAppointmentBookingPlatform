import { useState, type FormEvent } from 'react'
import { createFileRoute, Link } from '@tanstack/react-router'
import { MailCheck } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { Field, Input } from '@/components/ui/form'
import { Alert, NotWiredYet } from '@/components/ui/feedback'
import { ApiError } from '@/lib/api/client'
import { authApi } from '@/lib/api/endpoints'
import { requireAnonymous } from '@/lib/auth/guards'
import { lastBusiness } from '@/lib/auth/session'
import { AuthHeading } from '@/features/auth/auth-heading'
import { BusinessField } from '@/features/auth/business-field'

export const Route = createFileRoute('/_auth/forgot-password')({
  validateSearch: (search: Record<string, unknown>): { business?: string } => ({
    business: typeof search.business === 'string' ? search.business : undefined,
  }),
  beforeLoad: () => requireAnonymous(),
  component: ForgotPasswordPage,
})

function ForgotPasswordPage() {
  const search = Route.useSearch()
  const [business, setBusiness] = useState(search.business || lastBusiness())
  const [email, setEmail] = useState('')
  const [state, setState] = useState<'idle' | 'busy' | 'sent' | 'unavailable'>('idle')
  const [error, setError] = useState<string | null>(null)

  async function submit(e: FormEvent) {
    e.preventDefault()
    setError(null)
    setState('busy')
    try {
      await authApi.forgotPassword(business, email.trim())
      setState('sent')
    } catch (err) {
      if (err instanceof ApiError && err.status === 404) {
        // The reset endpoint is not in the API yet (see authApi.forgotPassword).
        setState('unavailable')
        return
      }
      setError(err instanceof ApiError ? err.userMessage : 'Something went wrong. Please try again.')
      setState('idle')
    }
  }

  if (state === 'sent') {
    return (
      <>
        <MailCheck className="mb-4 size-10 text-primary-solid" aria-hidden />
        {/* The same answer whether or not the account exists: never confirm an email is registered. */}
        <AuthHeading title="Check your email">
          If {email} has an account at {business}, we've sent a link to reset its password. The link works for one hour.
        </AuthHeading>
        <Link to="/login" search={{ business }} className="font-semibold text-primary-solid hover:underline">
          Back to sign in
        </Link>
      </>
    )
  }

  return (
    <>
      <AuthHeading title="Reset your password">We'll email you a link to choose a new one.</AuthHeading>
      <form onSubmit={submit} className="flex flex-col gap-5">
        {error && <Alert tone="error">{error}</Alert>}
        {state === 'unavailable' && (
          <Alert tone="info" title="Password reset by email isn't switched on yet">
            Ask the owner of your business to send you a new invitation from the Team page.
          </Alert>
        )}
        <BusinessField value={business} onChange={setBusiness} />
        <Field label="Email">
          {(a11y) => (
            <Input {...a11y} type="email" name="email" autoComplete="username" required value={email} onChange={(e) => setEmail(e.target.value)} />
          )}
        </Field>
        <Button type="submit" size="lg" loading={state === 'busy'}>
          Send reset link
        </Button>
        <NotWiredYet phase={8}>POST /api/auth/tenants/&#123;slug&#125;/password/forgot is not in the API yet; reset emails need notifications.</NotWiredYet>
      </form>
      <p className="mt-8 text-center text-14 text-ink-muted">
        Remembered it?{' '}
        <Link to="/login" search={{ business }} className="font-semibold text-primary-solid hover:underline">
          Sign in
        </Link>
      </p>
    </>
  )
}
