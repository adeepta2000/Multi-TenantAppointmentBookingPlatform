import type { ReactNode } from 'react'
import { Link, type LinkProps } from '@tanstack/react-router'
import type { UseQueryResult } from '@tanstack/react-query'
import { ArrowDown, ArrowUp, type LucideIcon } from 'lucide-react'
import { Card, CardTitle } from '@/components/ui/card'
import { Alert, Spinner } from '@/components/ui/feedback'
import { cn } from '@/lib/cn'

/** Pills that switch between the screens of one area. */
export function SubNav({ label, items }: { label: string; items: { label: string; link: LinkProps; exact?: boolean }[] }) {
  return (
    <nav aria-label={label} className="mb-5 inline-flex gap-1 rounded-pill bg-violet-soft p-1">
      {items.map((item) => (
        <Link
          key={item.label}
          {...item.link}
          activeOptions={{ exact: item.exact, includeSearch: false }}
          className="rounded-pill px-4 py-1.5 text-13 font-semibold text-violet-soft-ink hover:bg-surface/60"
          activeProps={{ className: '!bg-surface !text-ink shadow-card', 'aria-current': 'page' }}
        >
          {item.label}
        </Link>
      ))}
    </nav>
  )
}

/** A titled card. `aside` sits on the right of the title. */
export function Section({ title, hint, aside, children, className }: { title: string; hint?: ReactNode; aside?: ReactNode; children: ReactNode; className?: string }) {
  return (
    <Card className={cn('p-6', className)}>
      <div className="mb-4 flex items-start justify-between gap-4">
        <div>
          <CardTitle>{title}</CardTitle>
          {hint && <p className="mt-0.5 text-13 text-ink-muted">{hint}</p>}
        </div>
        {aside}
      </div>
      {children}
    </Card>
  )
}

/** Waits for every query, then renders. One failure is one message, not a half-drawn page. */
export function Loaded({ queries, what, children }: { queries: Pick<UseQueryResult, 'isPending' | 'isError'>[]; what: string; children: () => ReactNode }) {
  if (queries.some((q) => q.isError)) return <Alert tone="error">{`We couldn't load ${what}. Refresh the page to try again.`}</Alert>
  if (queries.some((q) => q.isPending)) return <Spinner label={`Loading ${what}`} />
  return <>{children()}</>
}

export function Empty({ icon: Icon, title, children }: { icon: LucideIcon; title: string; children?: ReactNode }) {
  return (
    <div className="flex flex-col items-center px-6 py-10 text-center">
      <span className="grid size-12 place-items-center rounded-control bg-violet-soft text-violet-soft-ink">
        <Icon className="size-5" aria-hidden />
      </span>
      <p className="mt-3 font-display text-16 font-semibold text-ink">{title}</p>
      {children && <div className="mt-1 max-w-md text-13 text-ink-muted">{children}</div>}
    </div>
  )
}

/** Moves a row up or down in its list. */
export function MoveButtons({ name, onUp, onDown, busy }: { name: string; onUp?: () => void; onDown?: () => void; busy?: boolean }) {
  const button = 'grid size-7 place-items-center rounded-control text-ink-muted hover:bg-violet-soft hover:text-ink disabled:opacity-30 disabled:hover:bg-transparent'
  return (
    <span className="inline-flex">
      <button type="button" className={button} onClick={onUp} disabled={!onUp || busy} aria-label={`Move ${name} up`}>
        <ArrowUp className="size-4" aria-hidden />
      </button>
      <button type="button" className={button} onClick={onDown} disabled={!onDown || busy} aria-label={`Move ${name} down`}>
        <ArrowDown className="size-4" aria-hidden />
      </button>
    </span>
  )
}

/** A quiet text button for the actions of a row. */
export function RowAction({ onClick, children, disabled, label }: { onClick: () => void; children: ReactNode; disabled?: boolean; label?: string }) {
  return (
    <button type="button" onClick={onClick} disabled={disabled} aria-label={label} className="rounded-control px-2 py-1 text-13 font-semibold text-primary-solid hover:bg-violet-soft disabled:opacity-50">
      {children}
    </button>
  )
}
