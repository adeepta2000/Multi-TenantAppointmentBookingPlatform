import { cn } from '@/lib/cn'

/** The Slotly mark: the violet gradient logo tile (§4.2 "--primary … logo tile") with a lime slot. */
export function SlotlyMark({ className }: { className?: string }) {
  return (
    <span className={cn('grid size-9 place-items-center rounded-control bg-primary shadow-button', className)} aria-hidden>
      <svg viewBox="0 0 32 32" className="size-6">
        <rect x="8" y="9" width="16" height="15" rx="3" fill="none" stroke="#fff" strokeWidth="2.2" />
        <path d="M8 14h16" stroke="#fff" strokeWidth="2.2" />
        <circle cx="20" cy="19" r="2.2" fill="#A3E635" />
      </svg>
    </span>
  )
}

export function SlotlyWordmark({ onDark = false }: { onDark?: boolean }) {
  return (
    <span className="inline-flex items-center gap-2.5">
      <SlotlyMark />
      <span className={cn('font-display text-20 font-bold tracking-tight', onDark ? 'text-sidebar-ink' : 'text-ink')}>Slotly</span>
    </span>
  )
}
