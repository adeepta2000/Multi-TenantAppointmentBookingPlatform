import { queryOptions } from '@tanstack/react-query'
import { teamApi, tenantApi } from './api/endpoints'

// Query keys are scoped by tenant id, so a sign-out and a sign-in to another business can never show
// the first business's cached data (the cache is also cleared on sign-out).

export const bookingPageQuery = (tenantId: string) =>
  queryOptions({ queryKey: ['tenant', tenantId, 'booking-page'], queryFn: tenantApi.bookingPage })

export const settingsQuery = (tenantId: string) =>
  queryOptions({ queryKey: ['tenant', tenantId, 'settings'], queryFn: tenantApi.settings })

export const rolesQuery = (tenantId: string) =>
  queryOptions({ queryKey: ['tenant', tenantId, 'roles'], queryFn: teamApi.roles, staleTime: 5 * 60_000 })
