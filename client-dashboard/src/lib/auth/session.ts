import { create } from 'zustand'
import type { MeResponse } from '@/lib/api/types'
import { hasAny, type Permission } from './permissions'

/**
 * The current user, their permissions and the tenant they are signed in to.
 *
 * WHERE THE SECRETS LIVE
 * - The access token (15 minutes) is kept here, in memory only: never localStorage, never sessionStorage.
 *   A reload loses it, and the app gets a new one from the refresh cookie on boot.
 * - The refresh token (7 days) is in an httpOnly, SameSite=Strict cookie scoped to /api/auth. Script
 *   cannot read it, so an XSS bug cannot steal a long-lived session.
 * Only the last business address (slug) is remembered across visits, to prefill the sign-in form.
 */

export type SessionStatus = 'booting' | 'anonymous' | 'authenticated'

/** The tenant context the shell shows and every tenant-scoped query runs under. */
export interface TenantContext {
  id: string
  slug: string | null
  businessName: string | null
  accentColorHex: string | null
  logoUrl: string | null
  timeZoneId: string | null
  trialEndsAtUtc: string | null
  status: number | null
}

interface SessionState {
  status: SessionStatus
  accessToken: string | null
  /** Epoch ms at which the access token expires. */
  accessTokenExpiresAt: number
  user: MeResponse | null
  tenant: TenantContext | null

  setAccessToken(token: string, expiresInSeconds: number): void
  setUser(user: MeResponse): void
  setTenant(tenant: Partial<TenantContext> & { id: string }): void
  signedIn(): void
  clear(): void
}

export const useSession = create<SessionState>()((set) => ({
  status: 'booting',
  accessToken: null,
  accessTokenExpiresAt: 0,
  user: null,
  tenant: null,

  setAccessToken: (token, expiresInSeconds) =>
    set({ accessToken: token, accessTokenExpiresAt: Date.now() + expiresInSeconds * 1000 }),

  setUser: (user) => set({ user }),

  setTenant: (tenant) =>
    set((s) => ({
      tenant: {
        ...(s.tenant?.id === tenant.id ? s.tenant : emptyTenant(tenant.id)),
        ...tenant,
      },
    })),

  signedIn: () => set({ status: 'authenticated' }),

  clear: () => set({ status: 'anonymous', accessToken: null, accessTokenExpiresAt: 0, user: null, tenant: null }),
}))

function emptyTenant(id: string): TenantContext {
  return {
    id,
    slug: null,
    businessName: null,
    accentColorHex: null,
    logoUrl: null,
    timeZoneId: null,
    trialEndsAtUtc: null,
    status: null,
  }
}

/** Permission check for the UI. Outside React, read useSession.getState() and call hasAny directly. */
export function useCan(...anyOf: Permission[]): boolean {
  return useSession((s) => hasAny(s.user?.permissions ?? [], anyOf))
}

export function can(...anyOf: Permission[]): boolean {
  return hasAny(useSession.getState().user?.permissions ?? [], anyOf)
}

// ---------------------------------------------------------------------------------------------------
// The remembered business address (not a secret).
// ---------------------------------------------------------------------------------------------------

const LAST_SLUG_KEY = 'slotly:last-business'

export function rememberBusiness(slug: string): void {
  try {
    localStorage.setItem(LAST_SLUG_KEY, slug)
  } catch {
    // Private mode or storage full: prefill is a nicety.
  }
}

export function lastBusiness(): string {
  try {
    return localStorage.getItem(LAST_SLUG_KEY) ?? ''
  } catch {
    return ''
  }
}
