import { QueryClient } from '@tanstack/react-query'
import { ApiError } from './api/client'

/**
 * Server state lives in TanStack Query, client state in the session store. Long sessions are the norm
 * (a receptionist keeps the dashboard open all day), so data refetches on focus and reconnect, and
 * errors that retrying cannot fix (4xx) are not retried.
 */
export const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      staleTime: 30_000,
      refetchOnWindowFocus: true,
      retry: (failureCount, error) => {
        if (error instanceof ApiError && error.status >= 400 && error.status < 500) return false
        return failureCount < 2
      },
    },
    mutations: { retry: false },
  },
})
