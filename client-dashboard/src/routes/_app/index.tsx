import { createFileRoute, Link, redirect } from '@tanstack/react-router'
import { useQuery } from '@tanstack/react-query'
import { ArrowRight, CalendarClock, ExternalLink, Globe } from 'lucide-react'
import { Card, CardTitle, Chip, PageHeader } from '@/components/ui/card'
import { CopyField } from '@/components/ui/copy-field'
import { can, useCan, useSession } from '@/lib/auth/session'
import { Permission } from '@/lib/auth/permissions'
import { bookingPageQuery } from '@/lib/queries'
import { visibleNavigation } from '@/features/shell/navigation'
import { nextStep, useOnboarding } from '@/features/onboarding/store'
import { bookingPageUrl } from '@/features/onboarding/booking-url'

export const Route = createFileRoute('/_app/')({
  beforeLoad: () => {
    if (can(Permission.CalendarViewAll, Permission.CalendarViewOwn)) return
    // A role without a calendar (billing only, say) lands on the first page it can open.
    const first = visibleNavigation(useSession.getState().user?.permissions ?? [])[0]?.items[0]
    throw redirect({ to: first?.to ?? '/no-access' })
  },
  component: TodayPage,
})

function TodayPage() {
  const user = useSession((s) => s.user)!
  const tenant = useSession((s) => s.tenant)!
  const canSetUp = useCan(Permission.SettingsManage)
  const progress = useOnboarding((s) => s.byTenant[tenant.id])
  const { data: page } = useQuery(bookingPageQuery(tenant.id))

  const zone = tenant.timeZoneId ?? undefined
  const now = new Date()
  const hour = Number(new Intl.DateTimeFormat('en-GB', { hour: 'numeric', hourCycle: 'h23', timeZone: zone }).format(now))
  const greeting = hour < 12 ? 'Good morning' : hour < 17 ? 'Good afternoon' : 'Good evening'
  const firstName = user.name?.split(' ')[0]
  const today = new Intl.DateTimeFormat(undefined, { weekday: 'long', day: 'numeric', month: 'long', timeZone: zone }).format(now)
  const url = tenant.slug ? bookingPageUrl(tenant.slug) : null

  return (
    <>
      <PageHeader title={firstName ? `${greeting}, ${firstName}` : greeting} subtitle={today} />

      <div className="grid gap-5 xl:grid-cols-[minmax(0,1fr)_380px]">
        <Card className="flex flex-col items-center justify-center px-8 py-16 text-center">
          <span className="grid size-14 place-items-center rounded-control bg-accent-soft text-accent-soft-ink">
            <CalendarClock className="size-6" aria-hidden />
          </span>
          <p className="mt-4 font-display text-18 font-semibold text-ink">Your day at a glance</p>
          <p className="mt-1 max-w-md text-14 text-ink-muted">
            Arrivals, who's in the chair now, what's next and the gaps you could fill will show here once the calendar is built.
          </p>
        </Card>

        <div className="flex flex-col gap-5">
          {canSetUp && !progress?.finished && (
            <Card className="bg-primary p-6 shadow-hero">
              <p className="font-display text-18 font-semibold">Finish setting up</p>
              <p className="mt-1 text-14 text-white/90">A few minutes more and your booking page shows your real hours, services and team.</p>
              <Link
                to={nextStep(progress ?? { steps: {}, finished: false }).path}
                className="mt-4 inline-flex h-10 items-center gap-2 rounded-control bg-surface px-4 text-14 font-semibold text-primary-solid"
              >
                Continue setup <ArrowRight className="size-4" aria-hidden />
              </Link>
            </Card>
          )}

          {url && (
            <Card className="p-6">
              <div className="flex items-center justify-between gap-3">
                <CardTitle>Your booking page</CardTitle>
                {page && (
                  <Chip tone={page.isAcceptingBookings ? 'lime' : 'pink'}>{page.isAcceptingBookings ? 'Live' : 'Not taking bookings'}</Chip>
                )}
              </div>
              <p className="mt-1 text-14 text-ink-muted">Share it anywhere: Instagram bio, Google profile, WhatsApp.</p>
              <CopyField className="mt-4" value={url} label="Booking page address" />
              <div className="mt-3 flex gap-4">
                <a href={url} target="_blank" rel="noreferrer" className="inline-flex items-center gap-1.5 text-13 font-semibold text-primary-solid hover:underline">
                  <ExternalLink className="size-4" aria-hidden /> Open
                </a>
                {canSetUp && (
                  <Link to="/onboarding/live" className="inline-flex items-center gap-1.5 text-13 font-semibold text-primary-solid hover:underline">
                    <Globe className="size-4" aria-hidden /> Preview
                  </Link>
                )}
              </div>
            </Card>
          )}
        </div>
      </div>
    </>
  )
}
