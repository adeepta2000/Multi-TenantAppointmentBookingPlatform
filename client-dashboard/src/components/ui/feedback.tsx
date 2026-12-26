import type { ReactNode } from 'react'
import { AlertCircle, AlertTriangle, CheckCircle2, Info, Loader2 } from 'lucide-react'
import { cn } from '@/lib/cn'

type Tone = 'error' | 'warning' | 'success' | 'info'

/** An inline message. Errors and warnings are announced at once (role="alert"); the rest politely. */
export function Alert({ tone = 'info', title, children, className }: { tone?: Tone; title?: string; children?: ReactNode; className?: string }) {
  const styles: Record<Tone, string> = {
    // The no-show red on a pink tint, the lime pair, the violet pair: all text pairs ≥ 4.5:1.
    error: 'bg-pink-soft text-status-noshow',
    warning: 'bg-pink-soft text-pink-soft-ink',
    success: 'bg-accent-soft text-accent-soft-ink',
    info: 'bg-violet-soft text-violet-soft-ink',
  }
  const Icon = tone === 'error' ? AlertCircle : tone === 'warning' ? AlertTriangle : tone === 'success' ? CheckCircle2 : Info
  return (
    <div role={tone === 'error' || tone === 'warning' ? 'alert' : 'status'} className={cn('flex gap-3 rounded-control px-4 py-3 text-14', styles[tone], className)}>
      <Icon className="mt-0.5 size-4 shrink-0" aria-hidden />
      <div>
        {title && <p className="font-semibold">{title}</p>}
        {children && <div className={cn(title && 'mt-0.5')}>{children}</div>}
      </div>
    </div>
  )
}

export function Spinner({ label = 'Loading' }: { label?: string }) {
  return (
    <span role="status" className="inline-flex items-center gap-2 text-14 text-ink-muted">
      <Loader2 className="size-4 animate-spin" aria-hidden />
      {label}
    </span>
  )
}

export function FullPageSpinner() {
  return (
    <div className="grid min-h-dvh place-items-center bg-canvas">
      <Spinner label="Loading Slotly" />
    </div>
  )
}

/**
 * Marks UI whose endpoint is not built yet, in development builds only. Keeps the stubs honest: a
 * developer always sees which parts of a screen do not save yet, and production never shows it.
 */
export function NotWiredYet({ phase, children }: { phase: number; children: ReactNode }) {
  if (!import.meta.env.DEV) return null
  return (
    <p className="mt-3 rounded-control border border-dashed border-primary-solid px-3 py-2 text-12 text-violet-soft-ink">
      <strong>Dev note · phase {phase}:</strong> {children}
    </p>
  )
}
