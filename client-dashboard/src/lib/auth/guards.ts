import { redirect } from '@tanstack/react-router'
import type { Permission } from './permissions'
import { can, useSession } from './session'

// Route guards, used from a route's beforeLoad. They decide what the UI shows; the API enforces the
// same permissions on every endpoint regardless.

/** Signed-in users only; everyone else goes to sign-in and comes back afterwards. */
export function requireAuth(location: { href: string }): void {
  if (useSession.getState().status !== 'authenticated') {
    throw redirect({ to: '/login', search: { redirect: location.href } })
  }
}

/** Signed-out users only (sign-in, password reset): a signed-in user goes to the dashboard. */
export function requireAnonymous(): void {
  if (useSession.getState().status === 'authenticated') {
    throw redirect({ to: '/' })
  }
}

/** At least one of the permissions, or the "no access" page. Call after requireAuth. */
export function requirePermission(...anyOf: Permission[]): void {
  if (!can(...anyOf)) {
    throw redirect({ to: '/no-access' })
  }
}

/** Only a redirect target inside this app: never an absolute URL (no open redirect after sign-in). */
export function safeRedirect(target: string | undefined): string {
  if (!target || !target.startsWith('/') || target.startsWith('//') || target.startsWith('/\\')) return '/'
  return target
}
