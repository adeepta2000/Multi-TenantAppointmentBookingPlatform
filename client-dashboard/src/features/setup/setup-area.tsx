import type { ReactNode } from 'react'
import { MonitorSmartphone } from 'lucide-react'
import { useQuery } from '@tanstack/react-query'
import { Card } from '@/components/ui/card'
import { Alert, Spinner } from '@/components/ui/feedback'
import { useSession } from '@/lib/auth/session'
import { settingsQuery } from '@/lib/queries'

/**
 * Every setup screen sits in here. Setup is desktop work (§4.7): below 900px it says so instead of squeezing
 * a seven-column grid onto a phone. The switch is CSS only, so the page stays mounted and narrowing the
 * window for a moment never throws away what was being edited.
 */
export function SetupArea({ children }: { children: ReactNode }) {
  const tenantId = useSession((s) => s.tenant!.id)
  const settings = useQuery(settingsQuery(tenantId)) // useBusiness() reads this from the cache

  return (
    <>
      <Card className="flex flex-col items-center px-6 py-14 text-center min-[900px]:hidden">
        <span className="grid size-14 place-items-center rounded-control bg-violet-soft text-violet-soft-ink">
          <MonitorSmartphone className="size-6" aria-hidden />
        </span>
        <h1 className="mt-4 font-display text-20 font-semibold text-ink">Setup needs a bigger screen</h1>
        <p className="mt-2 max-w-sm text-14 text-ink-muted">
          Services, schedules and booking rules are set up on a computer. Open Slotly on a laptop or desktop, or make this window at least 900 pixels wide.
        </p>
      </Card>

      <div className="hidden min-[900px]:block">
        {settings.isPending ? (
          <Spinner label="Loading your settings" />
        ) : settings.isError ? (
          <Alert tone="error">We couldn't load your business settings. Refresh the page to try again.</Alert>
        ) : (
          children
        )}
      </div>
    </>
  )
}
