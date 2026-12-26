import { forwardRef, type ButtonHTMLAttributes } from 'react'
import { Loader2 } from 'lucide-react'
import { cn } from '@/lib/cn'

type Variant = 'primary' | 'secondary' | 'ghost' | 'danger' | 'onDark'
type Size = 'md' | 'lg' | 'sm'

const variants: Record<Variant, string> = {
  // Violet gradient, white text: 7.1:1 (§4.2).
  primary: 'bg-primary shadow-button hover:brightness-110 active:brightness-95',
  secondary: 'bg-surface text-ink shadow-card hover:bg-violet-soft',
  ghost: 'text-primary-solid hover:bg-violet-soft',
  // White on the no-show red: 6.5:1. For the button that carries out a destructive action.
  danger: 'bg-status-noshow text-white hover:brightness-110',
  onDark: 'text-sidebar-text hover:bg-white/10 hover:text-sidebar-ink',
}

const sizes: Record<Size, string> = {
  sm: 'h-8 px-3 text-13',
  md: 'h-10 px-4 text-14',
  lg: 'h-12 px-6 text-16',
}

export interface ButtonProps extends ButtonHTMLAttributes<HTMLButtonElement> {
  variant?: Variant
  size?: Size
  loading?: boolean
}

export const Button = forwardRef<HTMLButtonElement, ButtonProps>(function Button(
  { variant = 'primary', size = 'md', loading = false, disabled, className, children, type = 'button', ...rest },
  ref,
) {
  return (
    <button
      ref={ref}
      type={type}
      disabled={disabled || loading}
      aria-busy={loading || undefined}
      className={cn(
        'inline-flex items-center justify-center gap-2 rounded-control font-semibold whitespace-nowrap',
        'transition-[filter,background-color,box-shadow] duration-150 disabled:cursor-not-allowed disabled:opacity-60',
        variants[variant],
        sizes[size],
        className,
      )}
      {...rest}
    >
      {loading && <Loader2 className="size-4 animate-spin" aria-hidden />}
      {children}
    </button>
  )
})
