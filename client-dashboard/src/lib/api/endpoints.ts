import { api, SESSION_MODE_HEADERS } from './client'
import type {
  BookingPage,
  InvitationIssued,
  MeResponse,
  RoleView,
  SignupRequest,
  SignupResponse,
  SlugAvailability,
  TenantSettings,
  TokenResponse,
} from './types'

// Every endpoint the dashboard calls, in one place. All of these exist in the API today unless the
// comment says NOT YET IN THE API.

export const authApi = {
  login: (slug: string, email: string, password: string) =>
    api<TokenResponse>(`/auth/tenants/${encodeURIComponent(slug)}/login`, {
      method: 'POST',
      body: { email, password },
      headers: SESSION_MODE_HEADERS,
      auth: false,
    }),

  acceptInvitation: (body: { token: string; firstName: string; lastName: string; password: string }) =>
    api<{ userId: string }>('/auth/invitations/accept', { method: 'POST', body, auth: false }),

  // NOT YET IN THE API. Phase 2 has no password-reset flow; it needs reset tokens (tenant-prefixed and
  // hashed, like invitation tokens) and email delivery (phase 8). The contract the screens are built to:
  //   POST /api/auth/tenants/{slug}/password/forgot  { email }            -> 202, always (no enumeration)
  //   POST /api/auth/password/reset                   { token, password } -> 204, or 401 for a bad token
  forgotPassword: (slug: string, email: string) =>
    api<void>(`/auth/tenants/${encodeURIComponent(slug)}/password/forgot`, {
      method: 'POST',
      body: { email },
      auth: false,
    }),

  resetPassword: (token: string, password: string) =>
    api<void>('/auth/password/reset', { method: 'POST', body: { token, password }, auth: false }),
}

export const signupApi = {
  create: (body: SignupRequest) =>
    api<SignupResponse>('/signup', { method: 'POST', body, headers: SESSION_MODE_HEADERS, auth: false }),

  slugAvailability: (slug: string, signal?: AbortSignal) =>
    api<SlugAvailability>(`/signup/slug-availability?slug=${encodeURIComponent(slug)}`, { auth: false, signal }),
}

export const meApi = {
  get: () => api<MeResponse>('/me'),
  endImpersonation: () => api<void>('/me/impersonation/end', { method: 'POST' }),
}

export const tenantApi = {
  settings: () => api<TenantSettings>('/tenant/settings'),
  updateSettings: (body: Partial<Pick<TenantSettings, 'timeZoneId' | 'currencyCode' | 'locale' | 'weekStartsOn' | 'timeFormat' | 'dateFormat'>>) =>
    api<TenantSettings>('/tenant/settings', { method: 'PUT', body }),

  /**
   * The shopfront as the public will see it. Anonymous on the booking host; from the dashboard the
   * tenant is resolved from the JWT's tenant claim, so this is always the signed-in user's own business.
   */
  bookingPage: () => api<BookingPage>('/public/booking-page'),

  /** Branding images are served by tenant-resolved routes, so the dashboard fetches them with its token. */
  asset: (url: string) => api<Response>(url.replace(/^\/api/, ''), { raw: true }),
}

export const teamApi = {
  roles: () => api<RoleView[]>('/roles'),
  invite: (email: string, roleId?: string) =>
    api<InvitationIssued>('/invitations', { method: 'POST', body: { email, roleId } }),
}
