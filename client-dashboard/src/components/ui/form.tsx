import { forwardRef, useId, useState, type InputHTMLAttributes, type ReactNode, type SelectHTMLAttributes } from 'react'
import { Eye, EyeOff } from 'lucide-react'
import { cn } from '@/lib/cn'

const control =
  'h-10 w-full rounded-control bg-surface px-3.5 text-14 text-ink placeholder:text-ink-muted ' +
  'border border-rule transition-colors hover:border-primary-solid/50 ' +
  'focus:border-primary-solid focus:outline-none focus:ring-3 focus:ring-violet-soft ' +
  'aria-[invalid=true]:border-status-noshow disabled:cursor-not-allowed disabled:bg-canvas'

/** Label, hint and error wired to the control by id, so screen readers read all three. */
export function Field({
  label,
  hint,
  error,
  children,
  className,
}: {
  label: ReactNode
  hint?: ReactNode
  error?: string | null
  children: (props: { id: string; 'aria-describedby'?: string; 'aria-invalid'?: boolean }) => ReactNode
  className?: string
}) {
  const id = useId()
  const hintId = hint ? `${id}-hint` : undefined
  const errorId = error ? `${id}-error` : undefined
  const describedBy = [hintId, errorId].filter(Boolean).join(' ') || undefined

  return (
    <div className={cn('flex flex-col gap-1.5', className)}>
      <label htmlFor={id} className="text-13 font-semibold text-ink">
        {label}
      </label>
      {children({ id, 'aria-describedby': describedBy, 'aria-invalid': error ? true : undefined })}
      {hint && !error && (
        <p id={hintId} className="text-12 text-ink-muted">
          {hint}
        </p>
      )}
      {error && (
        <p id={errorId} className="text-12 font-medium text-status-noshow">
          {error}
        </p>
      )}
    </div>
  )
}

export const Input = forwardRef<HTMLInputElement, InputHTMLAttributes<HTMLInputElement>>(function Input({ className, ...rest }, ref) {
  return <input ref={ref} className={cn(control, className)} {...rest} />
})

export const Select = forwardRef<HTMLSelectElement, SelectHTMLAttributes<HTMLSelectElement>>(function Select({ className, ...rest }, ref) {
  return <select ref={ref} className={cn(control, 'appearance-auto pr-2', className)} {...rest} />
})

export const PasswordInput = forwardRef<HTMLInputElement, InputHTMLAttributes<HTMLInputElement>>(function PasswordInput(
  { className, ...rest },
  ref,
) {
  const [visible, setVisible] = useState(false)
  return (
    <div className="relative">
      <Input ref={ref} type={visible ? 'text' : 'password'} className={cn('pr-11', className)} {...rest} />
      <button
        type="button"
        onClick={() => setVisible((v) => !v)}
        className="absolute inset-y-0 right-0 grid w-10 place-items-center rounded-control text-ink-muted hover:text-ink"
        aria-label={visible ? 'Hide password' : 'Show password'}
        aria-pressed={visible}
      >
        {visible ? <EyeOff className="size-4" aria-hidden /> : <Eye className="size-4" aria-hidden />}
      </button>
    </div>
  )
})

/** A number input with a unit, e.g. "45 minutes". Tabular figures so values line up. */
export const NumberInput = forwardRef<HTMLInputElement, InputHTMLAttributes<HTMLInputElement> & { unit?: string }>(function NumberInput(
  { unit, className, ...rest },
  ref,
) {
  return (
    <div className="relative">
      <Input ref={ref} type="number" inputMode="numeric" className={cn('num', unit && 'pr-20', className)} {...rest} />
      {unit && <span className="pointer-events-none absolute inset-y-0 right-3.5 flex items-center text-13 text-ink-muted">{unit}</span>}
    </div>
  )
})
