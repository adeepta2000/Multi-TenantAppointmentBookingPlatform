/**
 * Which tenant does this host belong to? (docs/spec.md §2.2: custom domain, then subdomain.)
 *
 * This only decides the SHAPE of the host. The API owns the lookup and is asked with this exact host, so
 * a tenant is never chosen from anything else a visitor can send: not a path, a query or a header.
 * The rules mirror TenantHostClassifier in the API.
 */
export interface HostRules {
  rootDomain: string
  platformHosts: string[]
  /** Development only: {slug}.{localRoot} stands in for {slug}.{rootDomain}. */
  localRootDomain?: string
}

const LABEL = /^[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?$/
const SLUG = /^[a-z0-9](?:[a-z0-9-]{1,58})[a-z0-9]$/
const IPV4 = /^\d+(?:\.\d+){3}$/

export function hostRules(env: Record<string, string | undefined> = process.env): HostRules {
  return {
    rootDomain: (env.BOOKING_ROOT_DOMAIN || 'slotly.app').toLowerCase(),
    platformHosts: (env.BOOKING_PLATFORM_HOSTS ?? '').split(',').map((h) => h.trim().toLowerCase()).filter(Boolean),
    localRootDomain: env.BOOKING_LOCAL_ROOT_DOMAIN?.trim().toLowerCase() || undefined,
  }
}

/** The canonical host the API knows this tenant by, or null when no tenant can own the host. */
export function tenantHost(rawHost: string | null | undefined, rules: HostRules): string | null {
  const host = (rawHost ?? '').trim().toLowerCase().replace(/:\d+$/, '').replace(/\.$/, '')
  if (!host || host === rules.rootDomain || rules.platformHosts.includes(host)) return null

  const slugUnder = (root: string) => {
    const slug = host.slice(0, -root.length - 1)
    return SLUG.test(slug) && !slug.includes('--') ? `${slug}.${rules.rootDomain}` : null
  }
  if (host.endsWith(`.${rules.rootDomain}`)) return slugUnder(rules.rootDomain)
  if (rules.localRootDomain) {
    if (host === rules.localRootDomain) return null
    if (host.endsWith(`.${rules.localRootDomain}`)) return slugUnder(rules.localRootDomain)
  }

  // Anything else that is a real domain name is a candidate custom domain. The API has the final say:
  // only a domain the tenant has verified resolves.
  const labels = host.split('.')
  const isDomain = host.length <= 253 && labels.length >= 2 && !IPV4.test(host) && labels.every((l) => LABEL.test(l))
  return isDomain ? host : null
}
