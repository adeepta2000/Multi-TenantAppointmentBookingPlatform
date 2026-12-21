import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { useSession } from '@/lib/auth/session'
import { api, ApiError, onSessionEnded, refreshSession } from './client'

const tokens = (access: string) => ({
  tokenType: 'Bearer',
  accessToken: access,
  accessTokenExpiresAtUtc: new Date(Date.now() + 900_000).toISOString(),
  expiresIn: 900,
  refreshToken: '',
  refreshTokenExpiresAtUtc: new Date(Date.now() + 7 * 86_400_000).toISOString(),
})

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

describe('api client', () => {
  let fetchMock: ReturnType<typeof vi.fn>

  beforeEach(() => {
    fetchMock = vi.fn()
    vi.stubGlobal('fetch', fetchMock)
    useSession.setState({ status: 'authenticated', accessToken: 'old', accessTokenExpiresAt: Date.now() + 600_000, user: null, tenant: null })
  })

  afterEach(() => vi.unstubAllGlobals())

  it('sends the in-memory access token as a Bearer header', async () => {
    fetchMock.mockResolvedValueOnce(json(200, { ok: true }))
    await api('/me')
    const [, init] = fetchMock.mock.calls[0]!
    expect((init.headers as Record<string, string>).Authorization).toBe('Bearer old')
  })

  it('refreshes once on a 401 and retries the request with the new token', async () => {
    fetchMock
      .mockResolvedValueOnce(json(401, { title: 'Unauthorized' }))
      .mockResolvedValueOnce(json(200, tokens('new')))
      .mockResolvedValueOnce(json(200, { id: 'u1' }))

    await expect(api('/me')).resolves.toEqual({ id: 'u1' })

    const [refreshUrl, refreshInit] = fetchMock.mock.calls[1]!
    expect(refreshUrl).toBe('/api/auth/refresh')
    expect(refreshInit.credentials).toBe('include') // the httpOnly cookie carries the refresh token
    expect((refreshInit.headers as Record<string, string>)['X-Slotly-Session']).toBe('cookie')
    expect((fetchMock.mock.calls[2]![1].headers as Record<string, string>).Authorization).toBe('Bearer new')
  })

  it('shares one refresh between concurrent callers (refresh tokens rotate; a second refresh would be a reuse)', async () => {
    let resolve!: (r: Response) => void
    fetchMock.mockReturnValueOnce(new Promise<Response>((r) => (resolve = r)))

    const a = refreshSession()
    const b = refreshSession()
    resolve(json(200, tokens('new')))

    await expect(Promise.all([a, b])).resolves.toEqual([true, true])
    expect(fetchMock).toHaveBeenCalledTimes(1)
  })

  it('refreshes before sending when the token is about to expire', async () => {
    useSession.setState({ accessTokenExpiresAt: Date.now() + 5_000 })
    fetchMock.mockResolvedValueOnce(json(200, tokens('fresh'))).mockResolvedValueOnce(json(200, {}))

    await api('/me')

    expect(fetchMock.mock.calls[0]![0]).toBe('/api/auth/refresh')
    expect((fetchMock.mock.calls[1]![1].headers as Record<string, string>).Authorization).toBe('Bearer fresh')
  })

  it('ends the session when the refresh fails', async () => {
    const ended = vi.fn()
    const off = onSessionEnded(ended)
    fetchMock.mockResolvedValueOnce(json(401, {})).mockResolvedValueOnce(json(401, {}))

    await expect(api('/me')).rejects.toBeInstanceOf(ApiError)

    expect(ended).toHaveBeenCalledOnce()
    expect(useSession.getState().status).toBe('anonymous')
    expect(useSession.getState().accessToken).toBeNull()
    off()
  })

  it('turns ProblemDetails into an ApiError that names the constraint', async () => {
    fetchMock.mockResolvedValueOnce(json(409, { title: 'Conflict', detail: 'That address is taken.', code: 'slug.taken' }))

    const error = await api('/tenant/slug', { method: 'PUT', body: {} }).catch((e: unknown) => e)

    expect(error).toBeInstanceOf(ApiError)
    expect((error as ApiError).code).toBe('slug.taken')
    expect((error as ApiError).userMessage).toBe('That address is taken.')
  })

  it('does not attach a token or refresh for anonymous calls', async () => {
    fetchMock.mockResolvedValueOnce(json(401, { title: 'Unauthorized' }))

    await expect(api('/auth/tenants/x/login', { method: 'POST', body: {}, auth: false })).rejects.toBeInstanceOf(ApiError)

    expect(fetchMock).toHaveBeenCalledTimes(1)
    expect((fetchMock.mock.calls[0]![1].headers as Record<string, string>).Authorization).toBeUndefined()
  })
})
