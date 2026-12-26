import type { LucideIcon } from 'lucide-react'
import {
  BarChart3,
  CalendarDays,
  ClipboardCheck,
  CreditCard,
  Globe,
  LayoutDashboard,
  MapPin,
  Scissors,
  Settings,
  UserRoundCog,
  Users,
  UsersRound,
} from 'lucide-react'
import { hasAny, Permission } from '@/lib/auth/permissions'

export interface NavItem {
  to: string
  label: string
  icon: LucideIcon
  /** Shown when the user holds ANY of these. Each route's beforeLoad enforces the same list. */
  anyOf: Permission[]
}

export interface NavSection {
  label: string
  items: NavItem[]
}

const calendar = [Permission.CalendarViewAll, Permission.CalendarViewOwn]
const customers = [Permission.CustomersViewAll, Permission.CustomersViewOwn]

/** The sidebar. Keep in step with the route guards under src/routes/_app. */
export const NAVIGATION: NavSection[] = [
  {
    label: 'Run the day',
    items: [
      { to: '/', label: 'Today', icon: LayoutDashboard, anyOf: calendar },
      { to: '/calendar', label: 'Calendar', icon: CalendarDays, anyOf: calendar },
      { to: '/customers', label: 'Customers', icon: Users, anyOf: customers },
    ],
  },
  {
    label: 'Set up',
    items: [
      { to: '/services', label: 'Services', icon: Scissors, anyOf: [Permission.ServicesManage] },
      { to: '/staff', label: 'Staff', icon: UserRoundCog, anyOf: [Permission.StaffManage] },
      { to: '/locations', label: 'Locations', icon: MapPin, anyOf: [Permission.SettingsManage] },
      { to: '/booking-rules', label: 'Booking rules', icon: ClipboardCheck, anyOf: [Permission.SettingsManage] },
      { to: '/booking-page', label: 'Booking page', icon: Globe, anyOf: [Permission.SettingsManage] },
    ],
  },
  {
    label: 'Business',
    items: [
      { to: '/reports', label: 'Reports', icon: BarChart3, anyOf: [Permission.ReportsView] },
      { to: '/team', label: 'Team', icon: UsersRound, anyOf: [Permission.UsersView] },
      { to: '/billing', label: 'Plan & billing', icon: CreditCard, anyOf: [Permission.BillingManage] },
      { to: '/settings', label: 'Settings', icon: Settings, anyOf: [Permission.SettingsManage] },
    ],
  },
]

/** Only the sections and items this user may see; empty sections disappear. */
export function visibleNavigation(permissions: readonly string[]): NavSection[] {
  return NAVIGATION.map((section) => ({ ...section, items: section.items.filter((i) => hasAny(permissions, i.anyOf)) })).filter(
    (s) => s.items.length > 0,
  )
}
