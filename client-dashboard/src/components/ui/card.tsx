import type { HTMLAttributes, ReactNode } from 'react'
import { cn } from '@/lib/cn'

export function Card({ className, ...rest }: HTMLAttributes<HTMLDivElement>) {
  return <div className={cn('rounded-card bg-surface shadow-card', className)} {...rest} />
}

export function CardTitle({ children, className }: { children: ReactNode; className?: string }) {
  return <h2 className={cn('font-display text-18 font-semibold text-ink', className)}>{children}</h2>
}

/** One header row per page: an Outfit title, a muted subtitle, actions on the right (§4.2 layout). */
export function PageHeader({ title, subtitle, actions }: { title: string; subtitle?: ReactNode; actions?: ReactNode }) {
  return (
    <header className="mb-6 flex flex-wrap items-end justify-between gap-4">
      <div>
        <h1 className="font-display text-28 font-semibold text-ink">{title}</h1>
        {subtitle && <p className="mt-1 text-14 text-ink-muted">{subtitle}</p>}
      </div>
      {actions && <div className="flex items-center gap-2">{actions}</div>}
    </header>
  )
}

/** Pill chip. Tones are the §4.2 tint pairs, all measured at AA. */
export function Chip({ tone = 'violet', children, className }: { tone?: 'lime' | 'violet' | 'pink'; children: ReactNode; className?: string }) {
  const tones = {
    lime: 'bg-accent-soft text-accent-soft-ink',
    violet: 'bg-violet-soft text-violet-soft-ink',
    pink: 'bg-pink-soft text-pink-soft-ink',
  }
  return (
    <span className={cn('inline-flex items-center gap-1 rounded-pill px-2.5 py-0.5 text-12 font-semibold', tones[tone], className)}>
      {children}
    </span>
  )
}
