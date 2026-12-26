import type { ReactNode } from 'react'
import { initials } from './format'
import type { BookingPage } from './types'

/**
 * The accent band. Text uses --accent-fg, which is measured against both ends of this gradient.
 * No opacity on the text: a faded foreground would quietly undo the contrast guarantee.
 */
export function Hero({ page, children }: { page: BookingPage; children?: ReactNode }) {
  return (
    <header className="bg-accent bg-linear-135 from-accent to-accent-hover text-accent-fg">
      <div className="mx-auto max-w-5xl px-4 pt-8 pb-16 sm:px-6 sm:pt-12 sm:pb-20">
        <div className="flex items-center gap-4">
          {page.logoUrl ? (
            <img
              src={page.logoUrl}
              alt=""
              width={72}
              height={72}
              fetchPriority="high"
              className="size-18 shrink-0 rounded-control bg-surface object-contain p-2"
            />
          ) : (
            <div aria-hidden className="grid size-18 shrink-0 place-items-center rounded-control bg-accent-fg font-heading text-section font-bold text-accent">
              {initials(page.businessName)}
            </div>
          )}
          <div className="min-w-0">
            <h1 className="font-heading text-h1 font-bold text-balance wrap-break-word">{page.businessName}</h1>
            {children}
          </div>
        </div>
      </div>
    </header>
  )
}
