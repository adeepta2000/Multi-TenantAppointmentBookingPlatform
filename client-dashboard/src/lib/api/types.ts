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

// ---- Setup: scheduling configuration -----------------------------------------------------------------
// Times are "HH:mm", LOCAL wall-clock time at the location with no offset (BR-05). Dates are "yyyy-MM-dd".

export const DepositType = { None: 1, Fixed: 2, Percentage: 3 } as const
export type DepositType = (typeof DepositType)[keyof typeof DepositType]

export const FeeType = { None: 1, Fixed: 2, Percentage: 3 } as const
export type FeeType = (typeof FeeType)[keyof typeof FeeType]

export const SlotMode = { Grid: 1, BackToBack: 2 } as const
export type SlotMode = (typeof SlotMode)[keyof typeof SlotMode]

export const AnyStaffStrategy = { LeastBusy: 1, RoundRobin: 2, Preferred: 3 } as const
export type AnyStaffStrategy = (typeof AnyStaffStrategy)[keyof typeof AnyStaffStrategy]

export const CustomFieldType = { Text: 1, Number: 2, Date: 3, Select: 4, Checkbox: 5 } as const
export type CustomFieldType = (typeof CustomFieldType)[keyof typeof CustomFieldType]

export const TimeOffStatus = { Requested: 1, Approved: 2, Rejected: 3 } as const
export type TimeOffStatus = (typeof TimeOffStatus)[keyof typeof TimeOffStatus]

export interface CategoryView {
  id: string
  name: string
  displayOrder: number
  isActive: boolean
}

export interface VariantView {
  id: string
  name: string
  durationMinutes: number
  price: number
  displayOrder: number
  isActive: boolean
}

export interface SaveServiceRequest {
  name?: string
  /** Empty string = no category. */
  categoryId?: string
  description?: string
  durationMinutes?: number
  bufferBeforeMinutes?: number
  bufferAfterMinutes?: number
  price?: number
  depositType?: DepositType
  depositValue?: number
  capacity?: number
  colorHex?: string
  deliveryMode?: DeliveryMode
  isBookableOnline?: boolean
  displayOrder?: number
  locationIds?: string[]
}

export interface ServiceView {
  id: string
  categoryId: string | null
  name: string
  description: string | null
  durationMinutes: number
  bufferBeforeMinutes: number
  bufferAfterMinutes: number
  /** Buffers included: what a booking really takes out of the day (BR-02). */
  totalBlockMinutes: number
  price: number
  depositType: DepositType
  depositValue: number
  capacity: number
  colorHex: string
  deliveryMode: DeliveryMode
  isBookableOnline: boolean
  isActive: boolean
  displayOrder: number
  locationIds: string[]
  variants: VariantView[]
  resourceTypes: { resourceTypeId: string; name: string; quantity: number }[]
}

export interface CustomFieldView {
  id: string
  /** Null = asked for every service. */
  serviceId: string | null
  label: string
  fieldType: CustomFieldType
  options: string[]
  isRequired: boolean
  displayOrder: number
}

export interface SaveCustomFieldRequest {
  /** Read on create only. */
  serviceId?: string
  label?: string
  fieldType?: CustomFieldType
  options?: string[]
  isRequired?: boolean
  displayOrder?: number
}

export interface ResourceTypeView {
  id: string
  name: string
  isActive: boolean
}

export interface ResourceView {
  id: string
  name: string
  resourceTypeId: string
  locationId: string
  isActive: boolean
}

export interface OpeningHours {
  day: DayOfWeek
  open: string | null
  close: string | null
  isClosed: boolean
}

export interface HolidayView {
  id: string
  date: string
  name: string
  isFullDay: boolean
  startTime: string | null
  endTime: string | null
}

export interface LocationView {
  id: string
  name: string
  timeZoneId: string
  addressLine1: string | null
  addressLine2: string | null
  city: string | null
  phone: string | null
  isActive: boolean
  displayOrder: number
  hours: OpeningHours[]
  holidays: HolidayView[]
}

export interface SaveLocationRequest {
  name?: string
  timeZoneId?: string
  addressLine1?: string
  addressLine2?: string
  city?: string
  phone?: string
}

export interface PolicyRules {
  minLeadTimeMinutes: number
  maxHorizonDays: number
  /** Empty string = no cutoff. */
  sameDayCutoffTime: string
  slotGranularityMinutes: number
  slotMode: SlotMode
  freeCancellationHours: number
  lateCancellationFeeType: FeeType
  lateCancellationFeeValue: number
  noShowFeeValue: number
  allowOnlineReschedule: boolean
  anyStaffStrategy: AnyStaffStrategy
}

export interface PolicyView extends Omit<PolicyRules, 'sameDayCutoffTime'> {
  /** True when these are the business-wide rules, including at a location with none of its own. */
  isBusinessDefault: boolean
  sameDayCutoffTime: string | null
}

export interface SaveStaffRequest {
  firstName?: string
  lastName?: string
  displayName?: string
  email?: string
  phone?: string
  bio?: string
  primaryLocationId?: string
  isBookableOnline?: boolean
  displayOrder?: number
}

/** One service a person performs. Null = the service's own duration or price (FR-3.5). */
export interface StaffServiceTerms {
  serviceId: string
  durationMinutes: number | null
  price: number | null
  variants: { variantId: string; durationMinutes: number | null; price: number | null }[]
}

export interface StaffView {
  id: string
  firstName: string
  lastName: string
  displayName: string
  email: string | null
  phone: string | null
  bio: string | null
  primaryLocationId: string | null
  isBookableOnline: boolean
  isActive: boolean
  hasLogin: boolean
  displayOrder: number
  services: StaffServiceTerms[]
}

export interface WorkingBlock {
  day: DayOfWeek
  start: string
  end: string
}

export interface WorkingBlockView extends WorkingBlock {
  locationId: string
  effectiveFrom: string
  /** The last day it applies, inclusive. Null = open-ended. */
  effectiveTo: string | null
}

export interface ChangeScheduleRequest {
  locationId: string
  effectiveFrom: string
  /** Given = a temporary change; the pattern it interrupts resumes afterwards. */
  effectiveTo: string | null
  /** The whole weekly pattern at this location. Empty = does not work there. */
  blocks: WorkingBlock[]
}

/** A booking that a change to its staff member would leave behind. Holds no customer details. */
export interface AffectedBooking {
  id: string
  reference: string
  serviceName: string
  locationId: string
  startUtc: string
  endUtc: string
  /** With the buffers: what the booking really takes out of the day (BR-02). */
  occupiedStartUtc: string
  occupiedEndUtc: string
  /** Wall-clock start at the location, for display. */
  startLocal: string
  timeZoneId: string
}

export interface BreakView {
  id: string
  name: string
  start: string
  end: string
  isRecurring: boolean
  day: DayOfWeek | null
  date: string | null
}

export interface TimeOffView {
  id: string
  staffId: string
  startDate: string
  /** The last day off, inclusive. */
  endDate: string
  startTime: string | null
  endTime: string | null
  isAllDay: boolean
  status: TimeOffStatus
  reason: string | null
  notes: string | null
}

export interface TimeOffSettings {
  requiresApproval: boolean
}
