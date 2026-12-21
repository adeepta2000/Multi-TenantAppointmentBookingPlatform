import { createRootRouteWithContext, Outlet } from '@tanstack/react-router'
import type { QueryClient } from '@tanstack/react-query'
import { bootstrapSession } from '@/lib/auth/bootstrap'

export interface RouterContext {
  queryClient: QueryClient
}

export const Route = createRootRouteWithContext<RouterContext>()({
  // Every route waits for the session to be restored from the refresh cookie (once per page load), so
  // guards always see the real signed-in state, never a flash of the sign-in page.
  beforeLoad: () => bootstrapSession(),
  component: () => <Outlet />,
})
