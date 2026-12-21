// Wire types for the Slotly API. They mirror the C# records; enums travel as numbers (TINYINT in the
// database, no string-enum converter in the API). Ids are public ULIDs, never internal keys.

export const BusinessType = { Salon: 1, Clinic: 2, Tutor: 3, Consultant: 4, Other: 5 } as const
export type BusinessType = (typeof BusinessType)[keyof typeof BusinessType]

export const TenantStatus = { Trial: 1, Active: 2, PastDue: 3, Suspended: 4, Cancelled: 5, Deleted: 6 } as const
export type TenantStatus = (typeof TenantStatus)[keyof typeof TenantStatus]

export const BookingPageStyle = { Clean: 1, Warm: 2, Clinical: 3 } as const
export type BookingPageStyle = (typeof BookingPageStyle)[keyof typeof BookingPageStyle]

export const TimeFormat = { TwelveHour: 1, TwentyFourHour: 2 } as const
export type TimeFormat = (typeof TimeFormat)[keyof typeof TimeFormat]

export const DateFormat = { DayMonthYear: 1, MonthDayYear: 2, YearMonthDay: 3 } as const
export type DateFormat = (typeof DateFormat)[keyof typeof DateFormat]

export const DeliveryMode = { InPerson: 1, Online: 2, Either: 3 } as const
export type DeliveryMode = (typeof DeliveryMode)[keyof typeof DeliveryMode]

/** .NET DayOfWeek: Sunday = 0 … Saturday = 6. */
export type DayOfWeek = 0 | 1 | 2 | 3 | 4 | 5 | 6

export interface TokenResponse {
  tokenType: 'Bearer'
  accessToken: string
  accessTokenExpiresAtUtc: string
  expiresIn: number
  /** Empty in cookie mode: the refresh token is in the httpOnly cookie, out of reach of script. */
  refreshToken: string
  refreshTokenExpiresAtUtc: string
}

export interface MeResponse {
  id: string
  tenantId: string
  email: string | null
  name: string | null
  roles: string[]
  permissions: string[]
  staffScope: { calendar: ScopeKind; bookings: ScopeKind; customers: ScopeKind }
  impersonation: { sessionId: string; impersonatedBy: string; expiresAtUtc: string } | null
}
export type ScopeKind = 'all' | 'own' | 'none'

export interface SignupRequest {
  businessName: string
  email: string
  phone: string
  businessType: BusinessType
  password: string
  timeZoneId: string
  slug?: string
  ownerFirstName?: string
  ownerLastName?: string
}

export interface SignupResponse {
  tenantId: string
  slug: string
  bookingPageUrl: string
  ownerUserId: string
  trialEndsAtUtc: string
  serviceCount: number
  session: TokenResponse
}

export interface SlugAvailability {
  slug: string
  available: boolean
  reason: string | null
}

export interface TenantSettings {
  timeZoneId: string
  currencyCode: string
  locale: string
  weekStartsOn: DayOfWeek
  timeFormat: TimeFormat
  dateFormat: DateFormat
  slug: string
  slugChangeable: boolean
  slugChangeableUntilUtc: string
  status: TenantStatus
  trialEndsAtUtc: string | null
  cancelledAtUtc: string | null
  deletionAvailableFromUtc: string | null
}

export interface BookingPageHours {
  day: DayOfWeek
  open: string | null
  close: string | null
  isClosed: boolean
}

export interface BookingPageLocation {
  id: string
  name: string
  timeZoneId: string
  phone: string | null
  hours: BookingPageHours[]
}

export interface BookingPageService {
  id: string
  category: string | null
  name: string
  description: string | null
  durationMinutes: number
  bufferBeforeMinutes: number
  bufferAfterMinutes: number
  price: number
  deliveryMode: DeliveryMode
}

export interface BookingPageStaff {
  id: string
  displayName: string
  serviceIds: string[]
}

/** GET /api/public/booking-page: the shopfront exactly as customers will see it. */
export interface BookingPage {
  id: string
  businessName: string
  accentColorHex: string
  timeZoneId: string
  style: BookingPageStyle
  accentForegroundHex: string
  logoUrl: string | null
  faviconUrl: string | null
  showPoweredBy: boolean
  currencyCode: string
  locale: string
  timeFormat: TimeFormat
  dateFormat: DateFormat
  weekStartsOn: DayOfWeek
  isAcceptingBookings: boolean
  closedMessage: string | null
  locations: BookingPageLocation[]
  services: BookingPageService[]
  staff: BookingPageStaff[]
  policy: {
    minLeadTimeMinutes: number
    maxHorizonDays: number
    freeCancellationHours: number
    allowOnlineReschedule: boolean
  } | null
}

export interface RoleView {
  id: string
  name: string
  description: string | null
  isSystem: boolean
  permissions: string[]
}

export interface InvitationIssued {
  id: string
  email: string
  roleId: string
  expiresAtUtc: string
  /** Shown once. Until invitation email lands (phase 8) the inviter shares the link themselves. */
  token: string
}
