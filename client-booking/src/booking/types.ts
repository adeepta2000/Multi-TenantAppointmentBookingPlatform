/** GET /api/public/booking-page. Mirrors BookingPageResponse in the API, which sends enums as numbers. */

/** 1 Clean, 2 Warm, 3 Clinical. */
export type BookingPageStyle = 1 | 2 | 3
export const TimeFormat = { TwelveHour: 1, TwentyFourHour: 2 } as const
export type TimeFormat = 1 | 2
/** 1 in person, 2 online, 3 either. */
export type DeliveryMode = 1 | 2 | 3
/** .NET DayOfWeek: Sunday = 0 to Saturday = 6. */
export type DayOfWeek = 0 | 1 | 2 | 3 | 4 | 5 | 6

export interface OpeningHours {
  day: DayOfWeek
  /** Local wall-clock time, "HH:mm". */
  open: string | null
  close: string | null
  isClosed: boolean
}

export interface BookingLocation {
  id: string
  name: string
  timeZoneId: string
  phone: string | null
  hours: OpeningHours[]
}

export interface BookingService {
  id: string
  category: string | null
  name: string
  description: string | null
  durationMinutes: number
  price: number
  deliveryMode: DeliveryMode
}

export interface BookingPage {
  id: string
  businessName: string
  accentColorHex: string
  timeZoneId: string
  style: BookingPageStyle
  logoUrl: string | null
  faviconUrl: string | null
  showPoweredBy: boolean
  currencyCode: string
  locale: string
  timeFormat: TimeFormat
  weekStartsOn: DayOfWeek
  isAcceptingBookings: boolean
  closedMessage: string | null
  locations: BookingLocation[]
  services: BookingService[]
  staff: { id: string; displayName: string; serviceIds: string[] }[]
  policy: { freeCancellationHours: number } | null
}
