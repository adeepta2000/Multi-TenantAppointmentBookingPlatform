import { useEffect, useRef } from 'react'
import { Link, useNavigate } from '@tanstack/react-router'
import { Menu, Plus, Search } from 'lucide-react'
import { Chip } from '@/components/ui/card'
import { useCan, useSession } from '@/lib/auth/session'
import { Permission } from '@/lib/auth/permissions'
import { TenantStatus } from '@/lib/api/types'

export function TopBar({ onOpenMenu }: { onOpenMenu: () => void }) {
  const tenant = useSession((s) => s.tenant)
  const canBook = useCan(Permission.BookingsManage)
  const canSearch = useCan(Permission.CustomersViewAll, Permission.CustomersViewOwn)
  const search = useRef<HTMLInputElement>(null)
  const navigate = useNavigate()

  // "/" focuses customer search (§4.6 keyboard map), unless the user is already typing somewhere.
  useEffect(() => {
    function onKey(e: KeyboardEvent) {
      const target = e.target as HTMLElement | null
      const typing = target && (target.tagName === 'INPUT' || target.tagName === 'TEXTAREA' || target.tagName === 'SELECT' || target.isContentEditable)
      if (e.key === '/' && !typing && !e.metaKey && !e.ctrlKey) {
        e.preventDefault()
        search.current?.focus()
      }
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [])

  const trialDays = tenant?.status === TenantStatus.Trial && tenant.trialEndsAtUtc ? daysUntil(tenant.trialEndsAtUtc) : null

  return (
    <header className="sticky top-0 z-20 flex h-16 items-center gap-3 border-b border-rule bg-canvas/90 px-4 backdrop-blur sm:px-8">
      <button type="button" onClick={onOpenMenu} className="grid size-10 place-items-center rounded-control text-ink hover:bg-violet-soft lg:hidden" aria-label="Open menu">
        <Menu className="size-5" aria-hidden />
      </button>

      {canSearch && (
        <form
          role="search"
          className="relative w-full max-w-md"
          onSubmit={(e) => {
            e.preventDefault()
            void navigate({ to: '/customers' })
          }}
        >
          <Search className="pointer-events-none absolute top-1/2 left-3.5 size-4 -translate-y-1/2 text-ink-muted" aria-hidden />
          <input
            ref={search}
            type="search"
            inputMode="search"
            placeholder="Search customers by phone or name"
            aria-label="Search customers"
            className="h-10 w-full rounded-control border border-rule bg-surface pr-10 pl-10 text-14 text-ink placeholder:text-ink-muted focus:border-primary-solid focus:outline-none focus:ring-3 focus:ring-violet-soft"
          />
          <kbd className="pointer-events-none absolute top-1/2 right-3 hidden -translate-y-1/2 rounded-pill border border-rule px-1.5 font-mono text-11 text-ink-muted sm:block">/</kbd>
        </form>
      )}

      <div className="ml-auto flex items-center gap-3">
        {trialDays !== null && (
          <Link to="/billing" className="hidden sm:block">
            <Chip tone="lime">
              <span data-numeric>{trialDays === 0 ? 'Trial ends today' : `Trial · ${trialDays} ${trialDays === 1 ? 'day' : 'days'} left`}</span>
            </Chip>
          </Link>
        )}
        {canBook && (
          <Link
            to="/calendar"
            className="inline-flex h-10 items-center gap-2 rounded-control bg-primary px-4 text-14 font-semibold shadow-button hover:brightness-110"
          >
            <Plus className="size-4" aria-hidden />
            <span className="hidden sm:inline">New booking</span>
          </Link>
        )}
      </div>
    </header>
  )
}

function daysUntil(iso: string): number {
  return Math.max(0, Math.ceil((new Date(iso).getTime() - Date.now()) / 86_400_000))
}
