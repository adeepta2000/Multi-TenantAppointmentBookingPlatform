import { createFileRoute, Link } from '@tanstack/react-router'
import { Lock } from 'lucide-react'
import { Card } from '@/components/ui/card'

export const Route = createFileRoute('/_app/no-access')({
  component: NoAccess,
})

function NoAccess() {
  return (
    <Card className="mx-auto mt-8 flex max-w-lg flex-col items-center px-8 py-14 text-center">
      <span className="grid size-14 place-items-center rounded-control bg-violet-soft text-violet-soft-ink">
        <Lock className="size-6" aria-hidden />
      </span>
      <h1 className="mt-4 font-display text-20 font-semibold text-ink">Your role can't open this page</h1>
      <p className="mt-2 text-14 text-ink-muted">Ask the owner of your business to change your role if you need it.</p>
      <Link to="/" className="mt-6 font-semibold text-primary-solid hover:underline">
        Back to today
      </Link>
    </Card>
  )
}
