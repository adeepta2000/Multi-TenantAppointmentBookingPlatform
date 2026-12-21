import type { FormEvent, ReactNode } from 'react'
import { Link, useNavigate } from '@tanstack/react-router'
import { ArrowLeft, Check } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { cn } from '@/lib/cn'
import { useSession } from '@/lib/auth/session'
import { STEPS, useOnboarding, type StepId } from './store'

/** Five labelled segments. The current step is announced; finished ones carry a check. */
export function ProgressBar({ current }: { current: StepId }) {
  const index = STEPS.findIndex((s) => s.id === current)
  const tenantId = useSession((s) => s.tenant?.id)
  const progress = useOnboarding((s) => (tenantId ? s.byTenant[tenantId] : undefined))

  return (
    <nav aria-label="Setup progress" className="w-full">
      <p className="mb-3 text-13 font-semibold text-ink-muted" data-numeric>
        Step {index + 1} of {STEPS.length}
      </p>
      <ol className="grid grid-cols-5 gap-2">
        {STEPS.map((step, i) => {
          const done = i < index || (i === 0 && !!tenantId) || progress?.steps[step.id] === 'done'
          const isCurrent = i === index
          return (
            <li key={step.id} aria-current={isCurrent ? 'step' : undefined}>
              <div className={cn('h-2 rounded-pill', i <= index ? 'bg-primary' : 'bg-rule')} />
              <p className={cn('mt-2 hidden items-center gap-1 text-12 sm:flex', isCurrent ? 'font-semibold text-ink' : 'text-ink-muted')}>
                {done && !isCurrent && <Check className="size-3.5 text-accent-soft-ink" aria-hidden />}
                {step.title}
                {done && !isCurrent && <span className="sr-only">(done)</span>}
              </p>
            </li>
          )
        })}
      </ol>
    </nav>
  )
}

/**
 * One wizard step: title, body, and a footer with Back, Skip and Continue. Every step but the first can
 * be skipped (§4.5): skipping moves on and keeps the starter values provisioning already created.
 */
export function WizardStep({
  step,
  title,
  subtitle,
  children,
  onSubmit,
  submitLabel = 'Continue',
  submitting = false,
  wide = false,
  hideFooter = false,
  allowSkip = true,
}: {
  step: StepId
  title: ReactNode
  subtitle?: ReactNode
  children: ReactNode
  onSubmit: () => void | Promise<void>
  submitLabel?: string
  submitting?: boolean
  wide?: boolean
  hideFooter?: boolean
  allowSkip?: boolean
}) {
  const index = STEPS.findIndex((s) => s.id === step)
  const previous = index > 1 ? STEPS[index - 1] : undefined // never back into signup once signed up
  const next = STEPS[index + 1]
  const skippable = index > 0 && allowSkip
  const navigate = useNavigate()
  const tenantId = useSession((s) => s.tenant?.id)
  const mark = useOnboarding((s) => s.mark)
  const finish = useOnboarding((s) => s.finish)

  function skip() {
    if (tenantId) mark(tenantId, step, 'skipped')
    if (next) {
      void navigate({ to: next.path })
    } else {
      if (tenantId) finish(tenantId)
      void navigate({ to: '/' })
    }
  }

  function submit(e: FormEvent) {
    e.preventDefault()
    void onSubmit()
  }

  return (
    <div className={cn('mx-auto w-full', wide ? 'max-w-6xl' : 'max-w-2xl')}>
      <ProgressBar current={step} />
      <form onSubmit={submit} className="mt-8" noValidate>
        <Card className="p-6 sm:p-10">
          <h1 className="font-display text-28 font-semibold text-ink">{title}</h1>
          {subtitle && <p className="mt-2 text-16 text-ink-muted">{subtitle}</p>}
          <div className="mt-8">{children}</div>
        </Card>

        {!hideFooter && (
          <div className="mt-6 flex items-center gap-3">
            {previous && (
              <Link to={previous.path} className="inline-flex h-10 items-center gap-1.5 rounded-control px-3 text-14 font-semibold text-ink-muted hover:bg-violet-soft hover:text-ink">
                <ArrowLeft className="size-4" aria-hidden /> Back
              </Link>
            )}
            <div className="ml-auto flex items-center gap-3">
              {skippable && (
                <Button variant="ghost" onClick={skip} disabled={submitting}>
                  Skip for now
                </Button>
              )}
              <Button type="submit" size="lg" loading={submitting}>
                {submitLabel}
              </Button>
            </div>
          </div>
        )}
      </form>
    </div>
  )
}
