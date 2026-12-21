import { acceptTokens, refreshSession } from '@/lib/api/client'
import { meApi, tenantApi } from '@/lib/api/endpoints'
import type { TokenResponse } from '@/lib/api/types'
import { rememberBusiness, useSession } from './session'

/**
 * Restores a session on first load: the refresh cookie (if any) buys a new access token, then the user
 * and tenant context are loaded. Runs once per page load; every route waits for it.
 */
let booting: Promise<void> | null = null

export function bootstrapSession(): Promise<void> {
  booting ??= (async () => {
    if (await refreshSession()) {
      try {
        await loadSessionContext()
        return
      } catch {
        // Fall through to anonymous.
      }
    }
    useSession.getState().clear()
  })()
  return booting
}

/** After sign-in or signup: take the tokens, then load who the user is and which business this is. */
export async function startSession(tokens: TokenResponse, slug?: string): Promise<void> {
  acceptTokens(tokens)
  if (slug) rememberBusiness(slug)
  await loadSessionContext()
}

/**
 * Loads the user (/me: roles, permissions, FR-9.6 staff scope, impersonation) and the tenant context.
 * The shopfront lookup is best-effort: the shell can render without a business name for a moment.
 */
export async function loadSessionContext(): Promise<void> {
  const me = await meApi.get()
  const store = useSession.getState()
  store.setUser(me)
  store.setTenant({ id: me.tenantId })

  const [settings, page] = await Promise.allSettled([tenantApi.settings(), tenantApi.bookingPage()])

  if (settings.status === 'fulfilled') {
    rememberBusiness(settings.value.slug)
    store.setTenant({
      id: me.tenantId,
      slug: settings.value.slug,
      timeZoneId: settings.value.timeZoneId,
      trialEndsAtUtc: settings.value.trialEndsAtUtc,
      status: settings.value.status,
    })
  }

  if (page.status === 'fulfilled') {
    store.setTenant({
      id: me.tenantId,
      businessName: page.value.businessName,
      accentColorHex: page.value.accentColorHex,
      logoUrl: page.value.logoUrl,
    })
  }

  store.signedIn()
}
