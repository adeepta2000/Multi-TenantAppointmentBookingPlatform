import { api, SESSION_MODE_HEADERS } from './client'
import type {
  AffectedBooking,
  BookingPage,
  BreakView,
  CategoryView,
  ChangeScheduleRequest,
  CustomFieldView,
  HolidayView,
  InvitationIssued,
  LocationView,
  MeResponse,
  OpeningHours,
  PolicyRules,
  PolicyView,
  ResourceTypeView,
  ResourceView,
  RoleView,
  SaveCustomFieldRequest,
  SaveLocationRequest,
  SaveServiceRequest,
  SaveStaffRequest,
  ServiceView,
  SignupRequest,
  SignupResponse,
  SlugAvailability,
  StaffServiceTerms,
  StaffView,
  TenantSettings,
  TimeOffSettings,
  TimeOffStatus,
  TimeOffView,
  TokenResponse,
  WorkingBlock,
  WorkingBlockView,
} from './types'

// Every endpoint the dashboard calls, in one place. All of these exist in the API today unless the
// comment says NOT YET IN THE API.

export const authApi = {
  login: (slug: string, email: string, password: string) =>
    api<TokenResponse>(`/auth/tenants/${encodeURIComponent(slug)}/login`, {
      method: 'POST',
      body: { email, password },
      headers: SESSION_MODE_HEADERS,
      auth: false,
    }),

  acceptInvitation: (body: { token: string; firstName: string; lastName: string; password: string }) =>
    api<{ userId: string }>('/auth/invitations/accept', { method: 'POST', body, auth: false }),

  // NOT YET IN THE API. Phase 2 has no password-reset flow; it needs reset tokens (tenant-prefixed and
  // hashed, like invitation tokens) and email delivery (phase 8). The contract the screens are built to:
  //   POST /api/auth/tenants/{slug}/password/forgot  { email }            -> 202, always (no enumeration)
  //   POST /api/auth/password/reset                   { token, password } -> 204, or 401 for a bad token
  forgotPassword: (slug: string, email: string) =>
    api<void>(`/auth/tenants/${encodeURIComponent(slug)}/password/forgot`, {
      method: 'POST',
      body: { email },
      auth: false,
    }),

  resetPassword: (token: string, password: string) =>
    api<void>('/auth/password/reset', { method: 'POST', body: { token, password }, auth: false }),
}

export const signupApi = {
  create: (body: SignupRequest) =>
    api<SignupResponse>('/signup', { method: 'POST', body, headers: SESSION_MODE_HEADERS, auth: false }),

  slugAvailability: (slug: string, signal?: AbortSignal) =>
    api<SlugAvailability>(`/signup/slug-availability?slug=${encodeURIComponent(slug)}`, { auth: false, signal }),
}

export const meApi = {
  get: () => api<MeResponse>('/me'),
  endImpersonation: () => api<void>('/me/impersonation/end', { method: 'POST' }),
}

export const tenantApi = {
  settings: () => api<TenantSettings>('/tenant/settings'),
  updateSettings: (body: Partial<Pick<TenantSettings, 'timeZoneId' | 'currencyCode' | 'locale' | 'weekStartsOn' | 'timeFormat' | 'dateFormat'>>) =>
    api<TenantSettings>('/tenant/settings', { method: 'PUT', body }),

  /**
   * The shopfront as the public will see it. Anonymous on the booking host; from the dashboard the
   * tenant is resolved from the JWT's tenant claim, so this is always the signed-in user's own business.
   */
  bookingPage: () => api<BookingPage>('/public/booking-page'),

  /** Branding images are served by tenant-resolved routes, so the dashboard fetches them with its token. */
  asset: (url: string) => api<Response>(url.replace(/^\/api/, ''), { raw: true }),
}

export const teamApi = {
  roles: () => api<RoleView[]>('/roles'),
  invite: (email: string, roleId?: string) =>
    api<InvitationIssued>('/invitations', { method: 'POST', body: { email, roleId } }),
}

// ---- Setup (screens 32-44) --------------------------------------------------------------------------
// On update the API keeps every omitted field; an empty string clears an optional one.

const post = <T>(path: string, body: unknown = {}) => api<T>(path, { method: 'POST', body })
const put = <T>(path: string, body: unknown) => api<T>(path, { method: 'PUT', body })
const remove = (path: string) => api<void>(path, { method: 'DELETE' })

export const catalogApi = {
  services: () => api<ServiceView[]>('/services'),
  createService: (body: SaveServiceRequest) => post<ServiceView>('/services', body),
  updateService: (id: string, body: SaveServiceRequest) => put<ServiceView>(`/services/${id}`, body),
  setServiceActive: (id: string, active: boolean) => post<ServiceView>(`/services/${id}/${active ? 'activate' : 'deactivate'}`),
  addVariant: (id: string, body: { name: string; durationMinutes: number; price: number; displayOrder: number }) =>
    post<ServiceView>(`/services/${id}/variants`, body),
  updateVariant: (id: string, variantId: string, body: { name: string; durationMinutes: number; price: number; displayOrder: number; isActive: boolean }) =>
    put<ServiceView>(`/services/${id}/variants/${variantId}`, body),
  setResourceTypes: (id: string, resourceTypes: { resourceTypeId: string; quantity: number }[]) =>
    put<ServiceView>(`/services/${id}/resource-types`, { resourceTypes }),

  categories: () => api<CategoryView[]>('/service-categories'),
  createCategory: (body: { name: string; displayOrder: number }) => post<CategoryView>('/service-categories', body),
  updateCategory: (id: string, body: { name?: string; displayOrder?: number; isActive?: boolean }) => put<CategoryView>(`/service-categories/${id}`, body),

  customFields: () => api<CustomFieldView[]>('/custom-fields'),
  createCustomField: (body: SaveCustomFieldRequest) => post<CustomFieldView>('/custom-fields', body),
  updateCustomField: (id: string, body: SaveCustomFieldRequest) => put<CustomFieldView>(`/custom-fields/${id}`, body),
  removeCustomField: (id: string) => remove(`/custom-fields/${id}`),

  resourceTypes: () => api<ResourceTypeView[]>('/resource-types'),
  createResourceType: (name: string) => post<ResourceTypeView>('/resource-types', { name }),
  updateResourceType: (id: string, body: { name?: string; isActive?: boolean }) => put<ResourceTypeView>(`/resource-types/${id}`, body),
  resources: () => api<ResourceView[]>('/resources'),
  createResource: (body: { name: string; resourceTypeId: string; locationId: string }) => post<ResourceView>('/resources', body),
  updateResource: (id: string, body: { name?: string; isActive?: boolean }) => put<ResourceView>(`/resources/${id}`, body),
}

export const locationApi = {
  list: () => api<LocationView[]>('/locations'),
  create: (body: SaveLocationRequest) => post<LocationView>('/locations', body),
  update: (id: string, body: SaveLocationRequest) => put<LocationView>(`/locations/${id}`, body),
  setActive: (id: string, active: boolean) => post<LocationView>(`/locations/${id}/${active ? 'activate' : 'deactivate'}`),
  setHours: (id: string, hours: OpeningHours[]) => put<LocationView>(`/locations/${id}/hours`, { hours }),
  addHoliday: (id: string, body: { date: string; name: string; startTime?: string; endTime?: string }) => post<HolidayView>(`/locations/${id}/holidays`, body),
  removeHoliday: (id: string, holidayId: string) => remove(`/locations/${id}/holidays/${holidayId}`),

  /** With no location: the business-wide rules. With one: the rules in force there, its own or the business's. */
  policy: (locationId: string | null) => api<PolicyView>(locationId ? `/locations/${locationId}/booking-policy` : '/booking-policy'),
  savePolicy: (locationId: string | null, body: PolicyRules) => put<PolicyView>(locationId ? `/locations/${locationId}/booking-policy` : '/booking-policy', body),
  removePolicy: (locationId: string) => remove(`/locations/${locationId}/booking-policy`),
}

export const staffApi = {
  list: () => api<StaffView[]>('/staff'),
  create: (body: SaveStaffRequest) => post<StaffView>('/staff', body),
  update: (id: string, body: SaveStaffRequest) => put<StaffView>(`/staff/${id}`, body),
  /** Replaces the whole list of services this person performs. */
  setServices: (id: string, services: StaffServiceTerms[]) => put<StaffView>(`/staff/${id}/services`, { services }),
  futureBookings: (id: string) => api<AffectedBooking[]>(`/staff/${id}/future-bookings`),
  /** 409 `staff.future_bookings` while bookings stand in the way, with every one of them (BR-14). */
  deactivate: (id: string) => post<void>(`/staff/${id}/deactivate`),
  activate: (id: string) => post<StaffView>(`/staff/${id}/activate`),

  schedule: (id: string) => api<WorkingBlockView[]>(`/staff/${id}/schedule`),
  /** The bookings a schedule change would leave outside the new hours. Changes nothing. */
  checkSchedule: (id: string, body: ChangeScheduleRequest, signal?: AbortSignal) =>
    api<AffectedBooking[]>(`/staff/${id}/schedule/check`, { method: 'POST', body, signal }),
  /** 409 `schedule.bookings_outside` when a booking outside the new hours is not in `acknowledgedBookingIds`. */
  changeSchedule: (id: string, body: ChangeScheduleRequest & { acknowledgedBookingIds: string[] }) => put<WorkingBlockView[]>(`/staff/${id}/schedule`, body),

  breaks: (id: string) => api<BreakView[]>(`/staff/${id}/breaks`),
  addBreak: (id: string, body: { name: string } & Pick<WorkingBlock, 'start' | 'end'> & ({ days: number[] } | { date: string })) =>
    post<BreakView[]>(`/staff/${id}/breaks`, body),
  removeBreak: (id: string, breakId: string) => remove(`/staff/${id}/breaks/${breakId}`),

  timeOff: (status?: TimeOffStatus) => api<TimeOffView[]>(status ? `/time-off?status=${status}` : '/time-off'),
  addTimeOff: (id: string, body: { startDate: string; endDate?: string; startTime?: string; endTime?: string; reason?: string }) =>
    post<TimeOffView>(`/staff/${id}/time-off`, body),
  decideTimeOff: (id: string, approve: boolean, notes?: string) => post<TimeOffView>(`/time-off/${id}/${approve ? 'approve' : 'reject'}`, { notes }),
  removeTimeOff: (id: string) => remove(`/time-off/${id}`),
  timeOffSettings: () => api<TimeOffSettings>('/time-off/settings'),
  saveTimeOffSettings: (body: TimeOffSettings) => put<TimeOffSettings>('/time-off/settings', body),
}
