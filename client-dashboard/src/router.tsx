import { createRouter } from '@tanstack/react-router'
import { onSessionEnded } from './lib/api/client'
import { queryClient } from './lib/query-client'
import { FullPageSpinner } from './components/ui/feedback'
import { NotFound } from './components/not-found'
import { routeTree } from './routeTree.gen'

export const router = createRouter({
  routeTree,
  context: { queryClient },
  defaultPreload: 'intent',
  // Route data is cached by TanStack Query, so the router itself should not cache loader results.
  defaultPreloadStaleTime: 0,
  defaultPendingComponent: FullPageSpinner,
  defaultNotFoundComponent: NotFound,
  scrollRestoration: true,
})

declare module '@tanstack/react-router' {
  interface Register {
    router: typeof router
  }
}

// When the session ends (expired refresh, sign-out in another tab): drop all cached tenant data and go
// to sign-in, coming back to the same page afterwards.
onSessionEnded(() => {
  queryClient.clear()
  const here = router.state.location.href
  void router.navigate({ to: '/login', search: { redirect: here.startsWith('/login') ? undefined : here } })
})
