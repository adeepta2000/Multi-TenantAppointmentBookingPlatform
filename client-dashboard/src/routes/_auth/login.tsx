import { useState, type FormEvent } from 'react'
import { createFileRoute, Link, useRouter } from '@tanstack/react-router'
import { Button } from '@/components/ui/button'
import { Field, Input, PasswordInput } from '@/components/ui/form'
import { Alert } from '@/components/ui/feedback'
import { ApiError } from '@/lib/api/client'
import { authApi } from '@/lib/api/endpoints'
import { startSession } from '@/lib/auth/bootstrap'
import { requireAnonymous, safeRedirect } from '@/lib/auth/guards'
import { lastBusiness } from '@/lib/auth/session'
import { AuthHeading } from '@/features/auth/auth-heading'
import { BusinessField } from '@/features/auth/business-field'

export const Route = createFileRoute('/_auth/login')({
  validateSearch: (search: Record<string, unknown>): { redirect?: string; business?: string } => ({
    redirect: typeof search.redirect === 'string' ? search.redirect : undefined,
    business: typeof search.business === 'string' ? search.business : undefined,
  }),
  beforeLoad: () => requireAnonymous(),
  component: LoginPage,
})

function LoginPage() {
  const search = Route.useSearch()
  const router = useRouter()
  const [business, setBusiness] = useState(search.business ?? lastBusiness())
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)

  async function submit(e: FormEvent) {
    e.preventDefault()
    setError(null)
    setBusy(true)
    try {
      const tokens = await authApi.login(business, email.trim(), password)
      await startSession(tokens, business)
      router.history.push(safeRedirect(search.redirect))
    } catch (err) {
      // The API answers an unknown business, an unknown email and a wrong password the same way, and
      // so does this screen: it never says which one was wrong.
      setError(
        err instanceof ApiError && err.status === 401
          ? "That business address, email and password don't match an account. Check them and try again."
          : err instanceof ApiError
            ? err.userMessage
            : 'Sign-in failed. Please try again.',
      )
    } finally {
      setBusy(false)
    }
  }

  return (
    <>
      <AuthHeading title="Sign in">Welcome back. Sign in to your business's dashboard.</AuthHeading>
      <form onSubmit={submit} className="flex flex-col gap-5" noValidate={false}>
        {error && <Alert tone="error">{error}</Alert>}
        <BusinessField value={business} onChange={setBusiness} />
        <Field label="Email">
          {(a11y) => (
            <Input {...a11y} type="email" name="email" autoComplete="username" required value={email} onChange={(e) => setEmail(e.target.value)} />
          )}
        </Field>
        <Field label="Password">
          {(a11y) => (
            <PasswordInput
              {...a11y}
              name="password"
              autoComplete="current-password"
              required
              value={password}
              onChange={(e) => setPassword(e.target.value)}
            />
          )}
        </Field>
        <div className="-mt-2 flex justify-end">
          <Link to="/forgot-password" search={{ business }} className="text-13 font-semibold text-primary-solid hover:underline">
            Forgot password?
          </Link>
        </div>
        <Button type="submit" size="lg" loading={busy}>
          Sign in
        </Button>
      </form>
      <p className="mt-8 text-center text-14 text-ink-muted">
        New to Slotly?{' '}
        <Link to="/onboarding/business" className="font-semibold text-primary-solid hover:underline">
          Create your booking page
        </Link>
      </p>
    </>
  )
}
