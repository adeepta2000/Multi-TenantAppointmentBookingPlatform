import { useState, type FormEvent } from 'react'
import { createFileRoute, Link } from '@tanstack/react-router'
import { PartyPopper } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { Field, Input, PasswordInput } from '@/components/ui/form'
import { Alert } from '@/components/ui/feedback'
import { ApiError } from '@/lib/api/client'
import { authApi } from '@/lib/api/endpoints'
import { requireAnonymous } from '@/lib/auth/guards'
import { rememberBusiness } from '@/lib/auth/session'
import { AuthHeading } from '@/features/auth/auth-heading'
import { PASSWORD_MIN, passwordProblem } from '@/features/auth/password-rules'

export const Route = createFileRoute('/_auth/accept-invitation')({
  validateSearch: (search: Record<string, unknown>): { token?: string; business?: string } => ({
    token: typeof search.token === 'string' ? search.token : undefined,
    business: typeof search.business === 'string' ? search.business : undefined,
  }),
  beforeLoad: () => requireAnonymous(),
  component: AcceptInvitationPage,
})

function AcceptInvitationPage() {
  const { token, business } = Route.useSearch()
  const [firstName, setFirstName] = useState('')
  const [lastName, setLastName] = useState('')
  const [password, setPassword] = useState('')
  const [touched, setTouched] = useState(false)
  const [state, setState] = useState<'idle' | 'busy' | 'done'>('idle')
  const [error, setError] = useState<string | null>(null)
  const problem = passwordProblem(password)

  async function submit(e: FormEvent) {
    e.preventDefault()
    setTouched(true)
    if (!token || problem || !firstName.trim()) return
    setError(null)
    setState('busy')
    try {
      await authApi.acceptInvitation({ token, firstName: firstName.trim(), lastName: lastName.trim(), password })
      if (business) rememberBusiness(business)
      setState('done')
    } catch (err) {
      setError(
        err instanceof ApiError && err.status === 401
          ? 'This invitation has expired, has already been used, or was withdrawn. Ask for a new one.'
          : err instanceof ApiError
            ? err.userMessage
            : 'Something went wrong. Please try again.',
      )
      setState('idle')
    }
  }

  if (!token) {
    return <AuthHeading title="This invitation link is incomplete">Open the link you were sent again, or ask for a new invitation.</AuthHeading>
  }

  if (state === 'done') {
    return (
      <>
        <PartyPopper className="mb-4 size-10 text-primary-solid" aria-hidden />
        <AuthHeading title="You're in">Your account is ready. Sign in with the email you were invited at and your new password.</AuthHeading>
        <Link to="/login" search={{ business }} className="font-semibold text-primary-solid hover:underline">
          Sign in
        </Link>
      </>
    )
  }

  return (
    <>
      <AuthHeading title="Join your team on Slotly">Set up your account to see your schedule and bookings.</AuthHeading>
      <form onSubmit={submit} className="flex flex-col gap-5">
        {error && <Alert tone="error">{error}</Alert>}
        <div className="grid grid-cols-2 gap-3">
          <Field label="First name" error={touched && !firstName.trim() ? 'Enter your first name.' : null}>
            {(a11y) => <Input {...a11y} name="given-name" autoComplete="given-name" required value={firstName} onChange={(e) => setFirstName(e.target.value)} />}
          </Field>
          <Field label="Last name">
            {(a11y) => <Input {...a11y} name="family-name" autoComplete="family-name" value={lastName} onChange={(e) => setLastName(e.target.value)} />}
          </Field>
        </div>
        <Field label="Password" hint={`At least ${PASSWORD_MIN} characters.`} error={touched ? problem : null}>
          {(a11y) => (
            <PasswordInput {...a11y} name="new-password" autoComplete="new-password" required value={password} onChange={(e) => setPassword(e.target.value)} />
          )}
        </Field>
        <Button type="submit" size="lg" loading={state === 'busy'}>
          Create my account
        </Button>
      </form>
    </>
  )
}
