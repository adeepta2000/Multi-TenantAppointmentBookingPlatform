import type { ReactNode } from 'react'

export function AuthHeading({ title, children }: { title: string; children?: ReactNode }) {
  return (
    <div className="mb-8">
      <h1 className="font-display text-28 font-semibold text-ink">{title}</h1>
      {children && <p className="mt-2 text-14 text-ink-muted">{children}</p>}
    </div>
  )
}
