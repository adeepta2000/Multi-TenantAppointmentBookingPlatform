import { Link } from '@tanstack/react-router'

export function NotFound() {
  return (
    <div className="grid min-h-[60dvh] place-items-center p-8 text-center">
      <div>
        <p className="font-display text-30 font-bold text-ink">Page not found</p>
        <p className="mt-2 text-14 text-ink-muted">This page doesn't exist, or it has moved.</p>
        <Link to="/" className="mt-6 inline-block font-semibold text-primary-solid hover:underline">
          Back to today
        </Link>
      </div>
    </div>
  )
}
