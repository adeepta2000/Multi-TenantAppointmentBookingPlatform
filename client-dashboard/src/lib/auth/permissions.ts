// The permission catalog, mirroring Slotly.Domain.Identity.Permissions. The API is the authority: these
// keys only decide what the UI shows. Hiding a link is a courtesy, never a security control; every
// endpoint enforces its own permission server-side.

export const Permission = {
  CalendarViewAll: 'calendar.view.all',
  CalendarViewOwn: 'calendar.view.own',
  BookingsViewAll: 'bookings.view.all',
  BookingsViewOwn: 'bookings.view.own',
  BookingsManage: 'bookings.manage',
  CustomersViewAll: 'customers.view.all',
  CustomersViewOwn: 'customers.view.own',
  CustomersManage: 'customers.manage',
  StaffManage: 'staff.manage',
  ServicesManage: 'services.manage',
  SettingsManage: 'settings.manage',
  ReportsView: 'reports.view',
  BillingManage: 'billing.manage',
  UsersView: 'users.view',
  UsersManage: 'users.manage',
  RolesManage: 'roles.manage',
} as const

export type Permission = (typeof Permission)[keyof typeof Permission]

/** True when the holder has at least one of the permissions. An empty list means "any signed-in user". */
export function hasAny(held: readonly string[], anyOf: readonly Permission[]): boolean {
  return anyOf.length === 0 || anyOf.some((p) => held.includes(p))
}
