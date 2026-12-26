import type { Metadata } from 'next'

export const metadata: Metadata = { title: 'Page not found', robots: { index: false } }

/** Says nothing about whether a business exists: an unknown address and a wrong path look the same. */
export default function NotFound() {
  return (
    <main className="mx-auto grid min-h-dvh max-w-md content-center px-6 text-center font-body text-body">
      <h1 className="font-heading text-h1 font-semibold">We can’t find that page</h1>
      <p className="mt-3 text-ink-muted">Check the address for a typo, or ask the business for their booking link.</p>
    </main>
  )
}
