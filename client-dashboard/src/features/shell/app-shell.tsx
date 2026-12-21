import { useEffect, useState } from 'react'
import { Outlet, useRouterState } from '@tanstack/react-router'
import { X } from 'lucide-react'
import { useSession } from '@/lib/auth/session'
import { ImpersonationBanner } from './impersonation-banner'
import { Sidebar } from './sidebar'
import { TopBar } from './top-bar'

/** The dashboard frame: 240px grape sidebar, sticky top bar, content on the canvas with 32px padding. */
export function AppShell() {
  const [menuOpen, setMenuOpen] = useState(false)
  const pathname = useRouterState({ select: (s) => s.location.pathname })
  const ready = useSession((s) => s.status === 'authenticated' && s.user !== null && s.tenant !== null)

  useEffect(() => setMenuOpen(false), [pathname])

  // The session can end while a page is open (sign-out here or in another tab, an expired refresh).
  // The store clears first and the router redirects a moment later: render nothing in between rather
  // than a shell with no user.
  if (!ready) return null

  return (
    <div className="min-h-dvh bg-canvas">
      <a href="#main" className="sr-only focus:not-sr-only focus:fixed focus:top-2 focus:left-2 focus:z-50 focus:rounded-control focus:bg-surface focus:px-4 focus:py-2 focus:shadow-card">
        Skip to content
      </a>

      <div className="fixed inset-y-0 left-0 z-30 hidden lg:block">
        <Sidebar />
      </div>

      {menuOpen && (
        <div className="fixed inset-0 z-40 lg:hidden" role="dialog" aria-modal="true" aria-label="Menu">
          <div className="absolute inset-0 bg-ink/50" onClick={() => setMenuOpen(false)} aria-hidden />
          <div className="absolute inset-y-0 left-0 shadow-hero">
            <Sidebar onNavigate={() => setMenuOpen(false)} />
            <button
              type="button"
              onClick={() => setMenuOpen(false)}
              className="absolute top-4 -right-12 grid size-10 place-items-center rounded-pill bg-surface text-ink shadow-card"
              aria-label="Close menu"
            >
              <X className="size-5" aria-hidden />
            </button>
          </div>
        </div>
      )}

      <div className="lg:pl-[var(--sidebar-width)]">
        <ImpersonationBanner />
        <TopBar onOpenMenu={() => setMenuOpen(true)} />
        <main id="main" tabIndex={-1} className="p-4 outline-none sm:p-8">
          <Outlet />
        </main>
      </div>
    </div>
  )
}
