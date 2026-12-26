'use client'

export default function ErrorPage({ reset }: { error: Error; reset: () => void }) {
  return (
    <main className="mx-auto grid min-h-dvh max-w-md content-center justify-items-center px-6 text-center font-body text-body">
      <h1 className="font-heading text-h1 font-semibold">Online booking is briefly unavailable</h1>
      <p className="mt-3 text-ink-muted">Please try again in a moment, or contact the business directly.</p>
      <button type="button" onClick={reset} className="mt-6 h-11 px-5 font-semibold text-accent-text underline">
        Try again
      </button>
    </main>
  )
}
