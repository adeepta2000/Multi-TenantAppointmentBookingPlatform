import type { LucideIcon } from 'lucide-react'
import { Card } from '@/components/ui/card'
import { PageHeader } from '@/components/ui/card'

/**
 * A page whose feature is built in a later phase. It says what will be here; it never fakes data.
 * The route, its permission guard and its lazy chunk already exist, so building the feature means
 * replacing this component and nothing else.
 */
export function ComingSoon({ title, subtitle, icon: Icon, phase, children }: { title: string; subtitle: string; icon: LucideIcon; phase: number; children?: React.ReactNode }) {
  return (
    <>
      <PageHeader title={title} subtitle={subtitle} />
      <Card className="flex flex-col items-center px-8 py-16 text-center">
        <span className="grid size-14 place-items-center rounded-control bg-violet-soft text-violet-soft-ink">
          <Icon className="size-6" aria-hidden />
        </span>
        <p className="mt-4 font-display text-18 font-semibold text-ink">Coming soon</p>
        <p className="mt-1 max-w-md text-14 text-ink-muted">{children}</p>
        {import.meta.env.DEV && <p className="mt-4 text-12 text-ink-muted">Build phase {phase}</p>}
      </Card>
    </>
  )
}
