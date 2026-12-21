import { createFileRoute } from '@tanstack/react-router'
import { requireAuth } from '@/lib/auth/guards'
import { AppShell } from '@/features/shell/app-shell'

/** Every dashboard page: signed in, inside the shell. Each child route adds its own permission guard. */
export const Route = createFileRoute('/_app')({
  beforeLoad: ({ location }) => requireAuth(location),
  component: AppShell,
})
