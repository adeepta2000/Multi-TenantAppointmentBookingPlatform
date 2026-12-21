import { useEffect, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { tenantApi } from '@/lib/api/endpoints'
import { cn } from '@/lib/cn'

/**
 * The tenant's own logo, in the dashboard's corner. Branding images are served from tenant-resolved
 * routes, so they are fetched with the access token and shown from a blob URL; a business without a
 * logo gets its initials.
 */
/** A blob URL for the tenant's logo, or null while loading or when there is none. */
export function useTenantLogoSrc(tenantId: string, logoUrl: string | null): string | null {
  const { data: blob } = useQuery({
    queryKey: ['tenant', tenantId, 'logo', logoUrl],
    queryFn: async () => (await tenantApi.asset(logoUrl!)).blob(),
    enabled: !!logoUrl,
    staleTime: Infinity,
  })

  const [src, setSrc] = useState<string | null>(null)
  useEffect(() => {
    if (!blob) return
    const url = URL.createObjectURL(blob)
    setSrc(url)
    return () => URL.revokeObjectURL(url)
  }, [blob])

  return src
}

export function TenantLogo({ tenantId, logoUrl, name, className }: { tenantId: string; logoUrl: string | null; name: string; className?: string }) {
  const src = useTenantLogoSrc(tenantId, logoUrl)

  if (src) {
    return <img src={src} alt="" className={cn('size-10 rounded-control bg-surface object-contain p-1', className)} />
  }

  return (
    <span aria-hidden className={cn('grid size-10 place-items-center rounded-control bg-violet-soft font-display text-16 font-bold text-violet-soft-ink', className)}>
      {initials(name)}
    </span>
  )
}

function initials(name: string): string {
  const parts = name.trim().split(/\s+/).filter(Boolean)
  return ((parts[0]?.[0] ?? '') + (parts[1]?.[0] ?? '')).toUpperCase() || 'S'
}
