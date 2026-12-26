import { queryOptions } from '@tanstack/react-query'
import { catalogApi, locationApi, staffApi, teamApi, tenantApi } from './api/endpoints'

// Query keys are scoped by tenant id, so a sign-out and a sign-in to another business can never show
// the first business's cached data (the cache is also cleared on sign-out).

export const bookingPageQuery = (tenantId: string) =>
  queryOptions({ queryKey: ['tenant', tenantId, 'booking-page'], queryFn: tenantApi.bookingPage })

export const settingsQuery = (tenantId: string) =>
  queryOptions({ queryKey: ['tenant', tenantId, 'settings'], queryFn: tenantApi.settings })

export const rolesQuery = (tenantId: string) =>
  queryOptions({ queryKey: ['tenant', tenantId, 'roles'], queryFn: teamApi.roles, staleTime: 5 * 60_000 })

// ---- Setup ------------------------------------------------------------------------------------------

export const servicesQuery = (tenantId: string) =>
  queryOptions({ queryKey: ['tenant', tenantId, 'services'], queryFn: catalogApi.services })

export const categoriesQuery = (tenantId: string) =>
  queryOptions({ queryKey: ['tenant', tenantId, 'categories'], queryFn: catalogApi.categories })

export const customFieldsQuery = (tenantId: string) =>
  queryOptions({ queryKey: ['tenant', tenantId, 'custom-fields'], queryFn: catalogApi.customFields })

export const resourceTypesQuery = (tenantId: string) =>
  queryOptions({ queryKey: ['tenant', tenantId, 'resource-types'], queryFn: catalogApi.resourceTypes })

export const resourcesQuery = (tenantId: string) =>
  queryOptions({ queryKey: ['tenant', tenantId, 'resources'], queryFn: catalogApi.resources })

export const locationsQuery = (tenantId: string) =>
  queryOptions({ queryKey: ['tenant', tenantId, 'locations'], queryFn: locationApi.list })

export const policyQuery = (tenantId: string, locationId: string | null) =>
  queryOptions({ queryKey: ['tenant', tenantId, 'policy', locationId], queryFn: () => locationApi.policy(locationId) })

export const staffQuery = (tenantId: string) =>
  queryOptions({ queryKey: ['tenant', tenantId, 'staff'], queryFn: staffApi.list })

export const scheduleQuery = (tenantId: string, staffId: string) =>
  queryOptions({ queryKey: ['tenant', tenantId, 'staff', staffId, 'schedule'], queryFn: () => staffApi.schedule(staffId) })

export const breaksQuery = (tenantId: string, staffId: string) =>
  queryOptions({ queryKey: ['tenant', tenantId, 'staff', staffId, 'breaks'], queryFn: () => staffApi.breaks(staffId) })

// Never served from cache: a warning about bookings that is thirty seconds old can miss one.
export const futureBookingsQuery = (tenantId: string, staffId: string) =>
  queryOptions({ queryKey: ['tenant', tenantId, 'staff', staffId, 'future-bookings'], queryFn: () => staffApi.futureBookings(staffId), staleTime: 0 })

export const timeOffQuery = (tenantId: string) =>
  queryOptions({ queryKey: ['tenant', tenantId, 'time-off'], queryFn: () => staffApi.timeOff() })

export const timeOffSettingsQuery = (tenantId: string) =>
  queryOptions({ queryKey: ['tenant', tenantId, 'time-off-settings'], queryFn: staffApi.timeOffSettings })
