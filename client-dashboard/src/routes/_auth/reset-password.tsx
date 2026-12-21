import { useState, type FormEvent } from 'react'
import { createFileRoute, Link } from '@tanstack/react-router'
import { Button } from '@/components/ui/button'
import { Field, PasswordInput } from '@/components/ui/form'
import { Alert, NotWiredYet } from '@/components/ui/feedback'
import { ApiError } from '@/lib/api/client'
import { authApi } from '@/lib/api/endpoints'
import { requireAnonymous } from '@/lib/auth/guards'
import { AuthHeading } from '@/features/auth/auth-heading'
import { PASSWORD_MIN, passwordProblem } from '@/features/auth/password-rules'

export const Route = createFileRoute('/_auth/reset-password')({
  validateSearch: (search: Record<string, unknown>): { token?: string } => ({
    token: typeof search.token === 'string' ? search.token : undefined,
  }),
  beforeLoad: () => requireAnonymous(),
  component: ResetPasswordPage,
})

function ResetPasswordPage() {
  const { token } = Route.useSearch()
  const [password, setPassword] = useState('')
  const [confirm, setConfirm] = useState('')
  const [touched, setTouched] = useState(false)
  const [state, setState] = useState<'idle' | 'busy' | 'done'>('idle')
  const [error, setError] = useState<string | null>(null)

  const problem = passwordProblem(password)
  const mismatch = confirm.length > 0 && confirm !== password

  async function submit(e: FormEvent) {
    e.preventDefault()
    setTouched(true)
    if (!token || problem || mismatch) return
    setError(null)
    setState('busy')
    try {
      await authApi.resetPassword(token, password)
      setState('done')
    } catch (err) {
      setError(
        err instanceof ApiError && (err.status === 401 || err.status === 404)
          ? 'This reset link has expired or has already been used. Ask for a new one.'
          : err instanceof ApiError
            ? err.userMessage
            : 'Something went wrong. Please try again.',
      )
      setState('idle')
    }
  }

  if (!token) {
    return (
      <>
        <AuthHeading title="This link is incomplete">Open the link from your email again, or ask for a new one.</AuthHeading>
        <Link to="/forgot-password" search={{}} className="font-semibold text-primary-solid hover:underline">
          Ask for a new link
        </Link>
      </>
    )
  }

  if (state === 'done') {
    return (
      <>
        <AuthHeading title="Password changed">You've been signed out of every device. Sign in with your new password.</AuthHeading>
        <Link to="/login" search={{}} className="font-semibold text-primary-solid hover:underline">
          Sign in
        </Link>
      </>
    )
  }

  return (
    <>
      <AuthHeading title="Choose a new password">At least {PASSWORD_MIN} characters. A short phrase works well.</AuthHeading>
      <form onSubmit={submit} className="flex flex-col gap-5">
        {error && (
          <Alert tone="error">
            {error}{' '}
            <Link to="/forgot-password" search={{}} className="font-semibold underline">
              Ask for a new link
            </Link>
          </Alert>
        )}
        <Field label="New password" error={touched ? problem : null}>
          {(a11y) => (
            <PasswordInput {...a11y} name="new-password" autoComplete="new-password" required value={password} onChange={(e) => setPassword(e.target.value)} />
          )}
        </Field>
        <Field label="Confirm new password" error={mismatch ? "The passwords don't match." : null}>
          {(a11y) => (
            <PasswordInput {...a11y} name="confirm-password" autoComplete="new-password" required value={confirm} onChange={(e) => setConfirm(e.target.value)} />
          )}
        </Field>
        <Button type="submit" size="lg" loading={state === 'busy'}>
          Change password
        </Button>
        <NotWiredYet phase={8}>POST /api/auth/password/reset is not in the API yet.</NotWiredYet>
      </form>
    </>
  )
}
