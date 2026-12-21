import { useState } from 'react'
import { ShieldAlert } from 'lucide-react'
import { meApi } from '@/lib/api/endpoints'
import { signOutEverywhere } from '@/lib/api/client'
import { useSession } from '@/lib/auth/session'

/**
 * BR-18: platform impersonation is always visible. The banner cannot be dismissed, shows when the
 * session expires, and ends it in one click.
 */
export function ImpersonationBanner() {
  const impersonation = useSession((s) => s.user?.impersonation)
  const business = useSession((s) => s.tenant?.businessName)
  const [ending, setEnding] = useState(false)
  if (!impersonation) return null

  const until = new Date(impersonation.expiresAtUtc).toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' })

  return (
    <div role="status" className="flex flex-wrap items-center gap-3 bg-pink-soft px-4 py-2 text-13 text-pink-soft-ink sm:px-8">
      <ShieldAlert className="size-4 shrink-0" aria-hidden />
      <p className="flex-1">
        <strong>Platform support session.</strong> You are viewing {business ?? 'this business'} as its staff. Destructive actions are
        blocked and everything is audit-logged. Ends at <time>{until}</time>.
      </p>
      <button
        type="button"
        disabled={ending}
        onClick={async () => {
          setEnding(true)
          try {
            await meApi.endImpersonation()
          } finally {
            await signOutEverywhere()
          }
        }}
        className="rounded-pill bg-surface px-3 py-1 font-semibold text-pink-soft-ink shadow-card hover:brightness-95"
      >
        End session
      </button>
    </div>
  )
}
