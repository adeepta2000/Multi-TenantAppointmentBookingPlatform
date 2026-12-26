import { forwardRef, useId, useState, type InputHTMLAttributes, type ReactNode, type SelectHTMLAttributes, type TextareaHTMLAttributes } from 'react'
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

export const Textarea = forwardRef<HTMLTextAreaElement, TextareaHTMLAttributes<HTMLTextAreaElement>>(function Textarea({ className, ...rest }, ref) {
  return <textarea ref={ref} rows={3} className={cn(control, 'h-auto py-2.5', className)} {...rest} />
})

/** An amount of money, with the business's currency symbol in front. */
export const MoneyInput = forwardRef<HTMLInputElement, InputHTMLAttributes<HTMLInputElement> & { symbol: string }>(function MoneyInput(
  { symbol, className, ...rest },
  ref,
) {
  return (
    <div className="relative">
      <span className="pointer-events-none absolute inset-y-0 left-3.5 flex items-center text-14 text-ink-muted">{symbol}</span>
      <Input ref={ref} type="number" inputMode="decimal" min={0} step="0.01" className={cn('num', symbol.length > 1 ? 'pl-14' : 'pl-9', className)} {...rest} />
    </div>
  )
})

/** A checkbox with its label and what it means underneath. */
export function CheckField({ label, hint, className, ...rest }: Omit<InputHTMLAttributes<HTMLInputElement>, 'type'> & { label: ReactNode; hint?: ReactNode }) {
  const id = useId()
  return (
    <div className={cn('flex gap-3', className)}>
      <input id={id} type="checkbox" aria-describedby={hint ? `${id}-hint` : undefined} className="mt-0.5 size-4.5 shrink-0 accent-primary-solid" {...rest} />
      <div>
        <label htmlFor={id} className="cursor-pointer text-14 font-medium text-ink">
          {label}
        </label>
        {hint && (
          <p id={`${id}-hint`} className="text-12 text-ink-muted">
            {hint}
          </p>
        )}
      </div>
    </div>
  )
}

/** A few exclusive choices side by side: native radio buttons, so arrow keys work, drawn as pills (§4.2). */
export function Segmented<T extends string | number>({
  label,
  value,
  options,
  onChange,
}: {
  label: string
  value: T
  options: readonly { value: T; label: string }[]
  onChange: (value: T) => void
}) {
  const name = useId()
  return (
    <fieldset>
      <legend className="mb-1.5 text-13 font-semibold text-ink">{label}</legend>
      <div className="inline-flex flex-wrap gap-1 rounded-pill bg-violet-soft p-1">
        {options.map((o) => (
          <label
            key={o.value}
            className="cursor-pointer rounded-pill px-3.5 py-1.5 text-13 font-semibold text-violet-soft-ink has-checked:bg-surface has-checked:text-ink has-checked:shadow-card has-focus-visible:outline-2 has-focus-visible:outline-offset-2 has-focus-visible:outline-primary-solid"
          >
            <input type="radio" name={name} checked={o.value === value} onChange={() => onChange(o.value)} className="sr-only" />
            {o.label}
          </label>
        ))}
      </div>
    </fieldset>
  )
}
