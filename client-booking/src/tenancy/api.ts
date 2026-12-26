import 'server-only'
import http from 'node:http'
import https from 'node:https'

/**
 * Calls the API as the tenant's own host.
 *
 * node:http and not fetch, on purpose: the API resolves the tenant from the Host header, and Node's fetch
 * silently ignores a Host you give it and sends the address it is connecting to. Every request would then
 * arrive as "localhost" and resolve to no tenant.
 */
export interface ApiResponse {
  status: number
  headers: http.IncomingHttpHeaders
  body: Buffer
}

const TIMEOUT_MS = 8_000

export function apiGet(host: string, path: string): Promise<ApiResponse> {
  const url = new URL(path, process.env.SLOTLY_API_URL || 'http://localhost:5087')
  const client = url.protocol === 'https:' ? https : http

  return new Promise((resolve, reject) => {
    const request = client.get(
      url,
      // TLS still verifies the API's own certificate; only the HTTP Host names the tenant.
      { headers: { host, accept: '*/*' }, servername: url.hostname, signal: AbortSignal.timeout(TIMEOUT_MS) },
      (response) => {
        const chunks: Buffer[] = []
        response.on('data', (chunk: Buffer) => chunks.push(chunk))
        response.on('error', reject)
        response.on('end', () => resolve({ status: response.statusCode ?? 0, headers: response.headers, body: Buffer.concat(chunks) }))
      },
    )
    request.on('error', reject)
  })
}
