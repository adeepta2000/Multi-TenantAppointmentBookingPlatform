import { createFileRoute, Link, Outlet, useRouterState } from '@tanstack/react-router'
import { SlotlyWordmark } from '@/components/ui/logo'
import { useSession } from '@/lib/auth/session'

/**
 * Onboarding (screens 12-16): five steps from "who are you" to "your booking page is live". Step 1 is
 * signup and is public; steps 2-5 need the signed-in owner (each guards itself).
 */
export const Route = createFileRoute('/onboarding')({
  component: OnboardingLayout,
})

function OnboardingLayout() {
  const signedIn = useSession((s) => s.status === 'authenticated' && s.tenant !== null)
  const pathname = useRouterState({ select: (s) => s.location.pathname })
  // Steps 2-5 read the signed-in tenant; if the session ends mid-step, render nothing until the
  // guard's redirect to sign-in lands. Step 1 (signup) is for visitors.
  const canRender = signedIn || pathname === '/onboarding/business'
  return (
    <div className="min-h-dvh bg-canvas">
      <header className="flex items-center justify-between px-6 py-5 sm:px-10">
        <SlotlyWordmark />
        {signedIn ? (
          <Link to="/" className="text-14 font-semibold text-ink-muted hover:text-ink">
            Save and go to dashboard
          </Link>
        ) : (
          <Link to="/login" search={{}} className="text-14 text-ink-muted">
            Already on Slotly? <span className="font-semibold text-primary-solid">Sign in</span>
          </Link>
        )}
      </header>
      <main className="px-4 pt-4 pb-16 sm:px-10">
        {canRender && <Outlet />}
      </main>
    </div>
  )
}
