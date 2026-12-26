import { Link } from '@tanstack/react-router'
import { useQuery } from '@tanstack/react-query'
import { ChevronsUpDown, LogOut, MapPin, Sparkles } from 'lucide-react'
import { signOutEverywhere } from '@/lib/api/client'
import { bookingPageQuery } from '@/lib/queries'
import { useCan, useSession } from '@/lib/auth/session'
import { Permission } from '@/lib/auth/permissions'
import { cn } from '@/lib/cn'
import { nextStep, STEPS, useOnboarding } from '@/features/onboarding/store'
import { visibleNavigation } from './navigation'
import { TenantLogo } from './tenant-logo'

const ROOT = import.meta.env.VITE_BOOKING_ROOT_DOMAIN ?? 'slotly.app'

export function Sidebar({ onNavigate }: { onNavigate?: () => void }) {
  const user = useSession((s) => s.user)!
  const tenant = useSession((s) => s.tenant)!
  const sections = visibleNavigation(user.permissions)
  const { data: page } = useQuery(bookingPageQuery(tenant.id))
  const location = page?.locations[0]
  const businessName = tenant.businessName ?? page?.businessName ?? 'Your business'

  return (
    <nav aria-label="Main" className="flex h-full w-sidebar flex-col bg-sidebar text-sidebar-text">
      {/* Tenant branding in the corner: the business's own logo and name. */}
      <div className="flex items-center gap-3 px-5 pt-6 pb-5">
        <TenantLogo tenantId={tenant.id} logoUrl={tenant.logoUrl} name={businessName} />
        <div className="min-w-0">
          <p className="truncate font-display text-16 font-semibold text-sidebar-ink">{businessName}</p>
          {tenant.slug && <p className="truncate text-12 text-sidebar-text">{`${tenant.slug}.${ROOT}`}</p>}
        </div>
      </div>

      {/* Location switcher. Multi-location arrives with locations (phase 3); one location today. */}
      <div className="px-4 pb-4">
        <button
          type="button"
          disabled
          className="flex h-10 w-full items-center gap-2 rounded-control bg-white/10 px-3 text-left text-13 text-sidebar-ink disabled:cursor-default"
          aria-label={`Location: ${location?.name ?? 'Main location'}`}
        >
          <MapPin className="size-4 shrink-0 text-sidebar-text" aria-hidden />
          <span className="min-w-0 flex-1 truncate">{location?.name ?? 'Main location'}</span>
          <ChevronsUpDown className="size-4 shrink-0 text-sidebar-text" aria-hidden />
        </button>
      </div>

      <div className="flex-1 overflow-y-auto px-3 [scrollbar-color:var(--color-sidebar-text)_transparent] [scrollbar-width:thin]">
        {sections.map((section) => (
          <div key={section.label} className="mb-5">
            <p className="px-3 pb-1.5 text-11 font-semibold tracking-wider text-sidebar-text uppercase">{section.label}</p>
            <ul className="flex flex-col gap-0.5">
              {section.items.map((item) => (
                <li key={item.to}>
                  <Link
                    to={item.to}
                    onClick={onNavigate}
                    activeOptions={{ exact: item.to === '/' }}
                    className="flex h-10 items-center gap-3 rounded-control px-3 text-14 font-medium text-sidebar-text transition-colors hover:bg-white/10 hover:text-sidebar-ink"
                    // Lime marks "you are here" (#A3E635 with #1A2E05 text, 9.7:1).
                    activeProps={{ className: '!bg-nav-active !text-nav-active-ink font-semibold', 'aria-current': 'page' }}
                  >
                    <item.icon className="size-4.5 shrink-0" aria-hidden />
                    {item.label}
                  </Link>
                </li>
              ))}
            </ul>
          </div>
        ))}
      </div>

      <SetupCard tenantId={tenant.id} />

      <div className="flex items-center gap-3 border-t border-white/10 px-5 py-4">
        <span aria-hidden className="grid size-9 shrink-0 place-items-center rounded-pill bg-primary text-13 font-semibold">
          {(user.name ?? user.email ?? '?').slice(0, 1).toUpperCase()}
        </span>
        <div className="min-w-0 flex-1">
          <p className="truncate text-13 font-semibold text-sidebar-ink">{user.name ?? user.email}</p>
          <p className="truncate text-12 text-sidebar-text">{user.roles.join(', ') || 'Team member'}</p>
        </div>
        <button
          type="button"
          onClick={() => void signOutEverywhere()}
          className="grid size-9 place-items-center rounded-control text-sidebar-text hover:bg-white/10 hover:text-sidebar-ink"
          aria-label="Sign out"
          title="Sign out"
        >
          <LogOut className="size-4" aria-hidden />
        </button>
      </div>
      <p className="px-5 pb-4 text-11 text-sidebar-text">
        Powered by <span className="font-display font-semibold text-sidebar-ink">Slotly</span>
      </p>
    </nav>
  )
}

/** Until onboarding is finished, the owner gets a way back into it from every page. */
function SetupCard({ tenantId }: { tenantId: string }) {
  const progress = useOnboarding((s) => s.byTenant[tenantId])
  const canSetUp = useCan(Permission.SettingsManage)
  if (!canSetUp || progress?.finished) return null

  const done = Object.keys(progress?.steps ?? {}).length + 1 // step 1, the business, exists already
  const next = nextStep(progress ?? { steps: {}, finished: false })

  return (
    <div className="mx-4 mb-4 rounded-control bg-white/10 p-3">
      <p className="flex items-center gap-1.5 text-13 font-semibold text-sidebar-ink">
        <Sparkles className="size-4 text-nav-active" aria-hidden />
        Finish setting up
      </p>
      <div className="mt-2 h-1.5 overflow-hidden rounded-pill bg-white/15" role="progressbar" aria-valuemin={0} aria-valuemax={STEPS.length} aria-valuenow={done} aria-label="Setup progress">
        <div className={cn('h-full rounded-pill bg-nav-active')} style={{ width: `${(done / STEPS.length) * 100}%` }} />
      </div>
      <Link to={next.path} className="mt-2 inline-block text-12 font-semibold text-nav-active hover:underline">
        Next: {next.title} →
      </Link>
    </div>
  )
}
