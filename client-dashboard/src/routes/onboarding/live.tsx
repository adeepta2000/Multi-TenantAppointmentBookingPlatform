import { useState } from 'react'
import { createFileRoute, useNavigate } from '@tanstack/react-router'
import { useQuery } from '@tanstack/react-query'
import { CheckCircle2, Circle, ExternalLink, PartyPopper, Send } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { CopyField } from '@/components/ui/copy-field'
import { Alert, NotWiredYet, Spinner } from '@/components/ui/feedback'
import { cn } from '@/lib/cn'
import { useSession } from '@/lib/auth/session'
import { bookingPageQuery } from '@/lib/queries'
import { NotAvailableYet, sendTestBooking } from '@/features/onboarding/api'
import { BookingPreview } from '@/features/onboarding/booking-preview'
import { bookingPageUrl } from '@/features/onboarding/booking-url'
import { requireOnboardingAccess } from '@/features/onboarding/guard'
import { useOnboarding } from '@/features/onboarding/store'
import { ProgressBar } from '@/features/onboarding/wizard'
import { useTenantLogoSrc } from '@/features/shell/tenant-logo'

/**
 * Step 5 (screen 16): YOUR BOOKING PAGE IS LIVE.
 *
 * This step is the whole onboarding. An owner who sees their own branded, working booking page inside
 * five minutes converts; one who lands in an empty dashboard churns. So it shows the real page (their
 * name, colour, services, hours and team), the real address to copy, and a way to book it themselves.
 */
export const Route = createFileRoute('/onboarding/live')({
  beforeLoad: ({ location }) => requireOnboardingAccess(location),
  component: LiveStep,
})

function LiveStep() {
  const navigate = useNavigate()
  const tenant = useSession((s) => s.tenant!)
  const page = useQuery({ ...bookingPageQuery(tenant.id), refetchOnMount: 'always' })
  const progress = useOnboarding((s) => s.byTenant[tenant.id])
  const { mark, finish } = useOnboarding()
  const logoSrc = useTenantLogoSrc(tenant.id, tenant.logoUrl)
  const [testState, setTestState] = useState<'idle' | 'sending' | 'sent' | 'unavailable' | 'failed'>('idle')

  if (page.isPending || !tenant.slug) {
    return (
      <div className="grid place-items-center py-24">
        <Spinner label="Opening your booking page" />
      </div>
    )
  }
  if (page.isError) return <Alert tone="error">We couldn't load your booking page. Refresh to try again.</Alert>

  const url = bookingPageUrl(tenant.slug)
  const data = page.data
  const live = data.isAcceptingBookings

  async function testBooking() {
    setTestState('sending')
    try {
      await sendTestBooking()
      setTestState('sent')
    } catch (err) {
      setTestState(err instanceof NotAvailableYet ? 'unavailable' : 'failed')
    }
  }

  function done() {
    mark(tenant.id, 'live', 'done')
    finish(tenant.id)
    void navigate({ to: '/' })
  }

  const steps = progress?.steps ?? {}
  const staffCount = data.staff.length + (progress?.drafts?.staff?.length ?? 0)
  const checklist = [
    { label: 'Business created', done: true },
    { label: steps.hours === 'done' ? 'Opening hours set' : 'Opening hours (typical for your business)', done: steps.hours === 'done' },
    { label: `${data.services.length} ${data.services.length === 1 ? 'service' : 'services'} on your page`, done: data.services.length > 0 },
    { label: staffCount > 1 ? `${staffCount} people taking bookings` : 'You take the bookings', done: staffCount > 0 },
    { label: live ? 'Taking bookings now' : 'Not taking bookings yet', done: live },
  ]

  return (
    <div className="mx-auto w-full max-w-6xl">
      <ProgressBar current="live" />

      <div className="mt-8 grid items-start gap-8 lg:grid-cols-[minmax(0,1fr)_minmax(0,1.1fr)]">
        <div className="flex flex-col gap-5">
          <Card className="p-6 sm:p-8">
            {live ? (
              <>
                <span className="inline-flex items-center gap-2 rounded-pill bg-accent-soft px-3 py-1 text-12 font-semibold text-accent-soft-ink">
                  <span className="size-2 animate-pulse rounded-pill bg-now-line" aria-hidden /> Live
                </span>
                <h1 className="mt-4 flex items-center gap-3 font-display text-30 font-bold text-ink">
                  Your booking page is live
                  <PartyPopper className="size-7 shrink-0 text-primary-solid" aria-hidden />
                </h1>
                <p className="mt-2 text-16 text-ink-muted">Customers can book {data.businessName} right now. Share this link anywhere they find you.</p>
              </>
            ) : (
              <>
                <h1 className="font-display text-30 font-bold text-ink">Your booking page is almost ready</h1>
                <p className="mt-2 text-16 text-ink-muted">
                  It's at the address below, but it isn't taking bookings yet: it needs at least one service that someone with working hours can
                  perform.
                </p>
              </>
            )}

            <CopyField className="mt-6" value={url} label="Your booking page address" />

            <div className="mt-4 flex flex-wrap gap-3">
              <Button onClick={testBooking} loading={testState === 'sending'} disabled={!live}>
                <Send className="size-4" aria-hidden /> Send yourself a test booking
              </Button>
              <a
                href={url}
                target="_blank"
                rel="noreferrer"
                className="inline-flex h-10 items-center gap-2 rounded-control bg-surface px-4 text-14 font-semibold text-ink shadow-card hover:bg-violet-soft"
              >
                <ExternalLink className="size-4" aria-hidden /> Open in a new tab
              </a>
            </div>

            <div aria-live="polite">
              {testState === 'sent' && (
                <Alert tone="success" className="mt-4">
                  Booked. Check your email and phone for the confirmation your customers will get.
                </Alert>
              )}
              {testState === 'unavailable' && (
                <Alert tone="info" className="mt-4" title="Test bookings switch on with the booking flow">
                  This will book a real slot on your page and send you the confirmation, exactly as a customer gets it.
                </Alert>
              )}
              {testState === 'failed' && (
                <Alert tone="error" className="mt-4">
                  The test booking didn't go through. Try again in a moment.
                </Alert>
              )}
            </div>
            <NotWiredYet phase={5}>
              The preview renders booking screen 1 here from GET /api/public/booking-page. Phase 5 swaps it for the real Next.js page
              (VITE_BOOKING_PAGE_LIVE=true) and wires the test booking.
            </NotWiredYet>
          </Card>

          <Card className="p-6">
            <h2 className="font-display text-18 font-semibold text-ink">Go-live checklist</h2>
            <ul className="mt-4 flex flex-col gap-3">
              {checklist.map((item) => (
                <li key={item.label} className="flex items-center gap-3 text-14">
                  {item.done ? (
                    <CheckCircle2 className="size-5 shrink-0 text-status-completed" aria-hidden />
                  ) : (
                    <Circle className="size-5 shrink-0 text-ink-muted" aria-hidden />
                  )}
                  <span className={cn(item.done ? 'text-ink' : 'text-ink-muted')}>
                    {item.label}
                    <span className="sr-only">{item.done ? ' (done)' : ' (not done)'}</span>
                  </span>
                </li>
              ))}
            </ul>
          </Card>

          <Button size="lg" onClick={done} className="self-start">
            Go to my dashboard
          </Button>
        </div>

        <div className="lg:sticky lg:top-6">
          <BookingPreview page={data} url={url} drafts={progress?.drafts} logoSrc={logoSrc} />
          <p className="mt-3 text-center text-12 text-ink-muted">This is what your customers see. Change your colour and logo any time from Booking page.</p>
        </div>
      </div>
    </div>
  )
}
