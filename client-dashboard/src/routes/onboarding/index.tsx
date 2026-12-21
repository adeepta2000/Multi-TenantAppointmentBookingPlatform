import { createFileRoute, redirect } from '@tanstack/react-router'
import { useSession } from '@/lib/auth/session'
import { nextStep, progressFor, STEPS } from '@/features/onboarding/store'

/** /onboarding resumes where the owner left off; a visitor starts at signup. */
export const Route = createFileRoute('/onboarding/')({
  beforeLoad: () => {
    const { status, tenant } = useSession.getState()
    if (status !== 'authenticated') throw redirect({ to: STEPS[0].path })
    throw redirect({ to: nextStep(progressFor(tenant?.id)).path })
  },
})
