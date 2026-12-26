import { useSession } from '@/lib/auth/session'
import type { TokenResponse } from './types'

/**
 * The one way the dashboard talks to the API.
 *
 * - Sends the in-memory access token as a Bearer header.
 * - Refreshes BEFORE a request when the token is about to expire, and once more on a 401, then retries
 *   the request a single time.
 * - Refresh is single-flight within a tab (one promise shared by every waiting request) and serialised
 *   across tabs with the Web Locks API. Refresh tokens rotate and a reused one revokes the whole family,
 *   so two tabs refreshing at once with the same cookie would sign the user out everywhere.
 * - Every failure becomes an ApiError carrying the ProblemDetails `code` the API names (BR-12 style
 *   errors name the constraint, so the UI can too).
 */

export const API_BASE = import.meta.env.VITE_API_BASE ?? '/api'

/** Asks the API to put the refresh token in the httpOnly cookie instead of the body. */
export const SESSION_MODE_HEADERS = { 'X-Slotly-Session': 'cookie' } as const

/** Refresh this long before expiry, so a request never leaves with a token that dies in flight. */
const EXPIRY_SKEW_MS = 30_000

export class ApiError extends Error {
  readonly status: number
  readonly code: string | null
  readonly title: string
  readonly detail: string | null
  readonly errors: Record<string, string[]> | null
  readonly correlationId: string | null
  /** The whole ProblemDetails body: some problems carry data, such as the bookings that stand in the way (BR-14). */
  readonly problem: Readonly<Record<string, unknown>>

  constructor(init: {
    status: number
    title: string
    detail?: string | null
    code?: string | null
    errors?: Record<string, string[]> | null
    correlationId?: string | null
    problem?: Record<string, unknown>
  }) {
    super(init.detail ?? init.title)
    this.name = 'ApiError'
    this.status = init.status
    this.title = init.title
    this.detail = init.detail ?? null
    this.code = init.code ?? null
    this.errors = init.errors ?? null
    this.correlationId = init.correlationId ?? null
    this.problem = init.problem ?? {}
  }

  /** The message to show a person: the API's detail when it gave one. */
  get userMessage(): string {
    if (this.status === 0) return "We couldn't reach Slotly. Check your connection and try again."
    if (this.status >= 500) return 'Something went wrong on our side. Please try again in a moment.'
    if (this.status === 429) return 'Too many attempts. Please wait a minute and try again.'
    return this.detail ?? this.title
  }
}

export interface RequestOptions {
  method?: 'GET' | 'POST' | 'PUT' | 'PATCH' | 'DELETE'
  body?: unknown
  signal?: AbortSignal
  headers?: Record<string, string>
  /** Attach the access token and refresh on 401. Default true. */
  auth?: boolean
  /** Include cookies (the refresh cookie lives under /api/auth). Default: only for /auth and /signup. */
  credentials?: RequestCredentials
  /** Return the raw Response (for blobs). */
  raw?: boolean
}

export async function api<T>(path: string, options: RequestOptions = {}): Promise<T> {
  const auth = options.auth ?? true

  if (auth && tokenIsStale()) {
    await refreshSession()
  }

  let response = await send(path, options, auth)

  if (response.status === 401 && auth) {
    if (await refreshSession()) {
      response = await send(path, options, auth)
    }

    if (response.status === 401) {
      sessionExpired()
    }
  }

  if (!response.ok) {
    throw await toApiError(response)
  }

  if (options.raw) {
    return response as unknown as T
  }

  if (response.status === 204 || response.headers.get('content-length') === '0') {
    return undefined as T
  }

  return (await response.json()) as T
}

async function send(path: string, options: RequestOptions, auth: boolean): Promise<Response> {
  const headers: Record<string, string> = { Accept: 'application/json', ...options.headers }
  if (options.body !== undefined) {
    headers['Content-Type'] = 'application/json'
  }

  const token = useSession.getState().accessToken
  if (auth && token) {
    headers.Authorization = `Bearer ${token}`
  }

  try {
    return await fetch(`${API_BASE}${path}`, {
      method: options.method ?? 'GET',
      headers,
      body: options.body === undefined ? undefined : JSON.stringify(options.body),
      signal: options.signal,
      credentials: options.credentials ?? (path.startsWith('/auth') || path.startsWith('/signup') ? 'include' : 'same-origin'),
    })
  } catch (error) {
    if (error instanceof DOMException && error.name === 'AbortError') throw error
    throw new ApiError({ status: 0, title: 'Network error' })
  }
}

async function toApiError(response: Response): Promise<ApiError> {
  let problem: Record<string, unknown> = {}
  try {
    problem = (await response.json()) as Record<string, unknown>
  } catch {
    // Not a ProblemDetails body (a proxy error page, say).
  }

  return new ApiError({
    status: response.status,
    title: typeof problem.title === 'string' ? problem.title : response.statusText || 'Request failed',
    detail: typeof problem.detail === 'string' ? problem.detail : null,
    code: typeof problem.code === 'string' ? problem.code : null,
    errors: (problem.errors as Record<string, string[]> | undefined) ?? null,
    correlationId: typeof problem.correlationId === 'string' ? problem.correlationId : null,
    problem,
  })
}

function tokenIsStale(): boolean {
  const { accessToken, accessTokenExpiresAt } = useSession.getState()
  return accessToken !== null && Date.now() > accessTokenExpiresAt - EXPIRY_SKEW_MS
}

// ---------------------------------------------------------------------------------------------------
// Refresh
// ---------------------------------------------------------------------------------------------------

let inFlight: Promise<boolean> | null = null

/** Gets a new access token from the refresh cookie. Resolves false when there is no live session. */
export function refreshSession(): Promise<boolean> {
  inFlight ??= withCrossTabLock(rotate).finally(() => {
    inFlight = null
  })
  return inFlight
}

async function rotate(): Promise<boolean> {
  let response: Response
  try {
    response = await fetch(`${API_BASE}/auth/refresh`, {
      method: 'POST',
      credentials: 'include',
      headers: { 'Content-Type': 'application/json', ...SESSION_MODE_HEADERS },
      body: '{}',
    })
  } catch {
    // Offline: keep the current state, let the request fail as a network error.
    return false
  }

  if (!response.ok) {
    return false
  }

  acceptTokens((await response.json()) as TokenResponse)
  return true
}

export function acceptTokens(tokens: TokenResponse): void {
  useSession.getState().setAccessToken(tokens.accessToken, tokens.expiresIn)
}

async function withCrossTabLock<T>(work: () => Promise<T>): Promise<T> {
  if (typeof navigator !== 'undefined' && navigator.locks?.request) {
    return navigator.locks.request('slotly:refresh', work)
  }
  return work()
}

// ---------------------------------------------------------------------------------------------------
// Session end, shared across tabs
// ---------------------------------------------------------------------------------------------------

type SessionMessage = { type: 'signed-out' }

const channel = typeof BroadcastChannel !== 'undefined' ? new BroadcastChannel('slotly:session') : null
const expiredListeners = new Set<() => void>()

channel?.addEventListener('message', (event: MessageEvent<SessionMessage>) => {
  if (event.data?.type === 'signed-out') {
    endLocally()
  }
})

/** Called by the router to send the user to sign-in when the session ends. */
export function onSessionEnded(listener: () => void): () => void {
  expiredListeners.add(listener)
  return () => expiredListeners.delete(listener)
}

function endLocally(): void {
  if (useSession.getState().status !== 'authenticated') return
  useSession.getState().clear()
  expiredListeners.forEach((l) => l())
}

function sessionExpired(): void {
  endLocally()
}

/** Signs out here and in every other tab. */
export async function signOutEverywhere(): Promise<void> {
  try {
    await fetch(`${API_BASE}/auth/logout`, {
      method: 'POST',
      credentials: 'include',
      headers: { 'Content-Type': 'application/json', ...SESSION_MODE_HEADERS },
      body: '{}',
    })
  } finally {
    channel?.postMessage({ type: 'signed-out' } satisfies SessionMessage)
    endLocally()
  }
}
