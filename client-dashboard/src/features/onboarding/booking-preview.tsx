import { useState, type CSSProperties } from 'react'
import { Clock, Lock, MapPin, Monitor, Smartphone } from 'lucide-react'
import '@fontsource-variable/instrument-sans/wght.css'
import '@fontsource-variable/public-sans/wght.css'
import { cn } from '@/lib/cn'
import { BookingPageStyle, TimeFormat, type BookingPage, type BookingPageService, type DayOfWeek } from '@/lib/api/types'
import type { OnboardingDrafts } from './store'

/**
 * STEP 5's PREVIEW: the tenant's own booking page, branded and populated with their real data.
 *
 * The public booking page (Next.js, /client-booking) arrives in phase 5. Until then this renders the
 * landing screen (screen 1) here, from the same GET /api/public/booking-page the real page will use,
 * with the same per-tenant theming (§2.8: OKLCH ramp from one accent, foreground chosen by measured
 * contrast) and the tenant's style preset (§4.3).
 *
 * PHASE 5: set VITE_BOOKING_PAGE_LIVE=true and this shows the real page in an iframe instead; then
 * delete the replica below. The props stay the same, so step 5 does not change.
 */
const LIVE = import.meta.env.VITE_BOOKING_PAGE_LIVE === 'true'

export function BookingPreview({ page, url, drafts, logoSrc }: { page: BookingPage; url: string; drafts?: OnboardingDrafts; logoSrc?: string | null }) {
  const [device, setDevice] = useState<'phone' | 'desktop'>('phone')
  const host = url.replace(/^https?:\/\//, '')

  return (
    <div className="flex flex-col items-center">
      <div className="mb-4 inline-flex rounded-pill bg-surface p-1 shadow-card" role="radiogroup" aria-label="Preview size">
        {(['phone', 'desktop'] as const).map((d) => (
          <button
            key={d}
            type="button"
            role="radio"
            aria-checked={device === d}
            onClick={() => setDevice(d)}
            className={cn(
              'inline-flex h-8 items-center gap-1.5 rounded-pill px-3 text-13 font-semibold',
              device === d ? 'bg-violet-soft text-violet-soft-ink' : 'text-ink-muted hover:text-ink',
            )}
          >
            {d === 'phone' ? <Smartphone className="size-4" aria-hidden /> : <Monitor className="size-4" aria-hidden />}
            {d === 'phone' ? 'Phone' : 'Desktop'}
          </button>
        ))}
      </div>

      <div
        className={cn(
          'w-full overflow-hidden border border-rule bg-surface shadow-hero transition-[max-width] duration-300',
          device === 'phone' ? 'max-w-[390px] rounded-card' : 'max-w-full rounded-control',
        )}
      >
        {/* Browser chrome with the real address. */}
        <div className="flex items-center gap-2 border-b border-rule bg-canvas px-3 py-2.5">
          <span className="flex gap-1.5" aria-hidden>
            <span className="size-2.5 rounded-pill bg-rule" />
            <span className="size-2.5 rounded-pill bg-rule" />
            <span className="size-2.5 rounded-pill bg-rule" />
          </span>
          <span className="mx-auto inline-flex min-w-0 items-center gap-1.5 rounded-pill bg-surface px-3 py-1 text-12 text-ink-muted">
            <Lock className="size-3 shrink-0" aria-hidden />
            <span className="truncate">{host}</span>
          </span>
        </div>

        <div className={cn('overflow-y-auto', device === 'phone' ? 'h-[640px]' : 'h-[560px]')}>
          {LIVE ? (
            <iframe src={url} title={`${page.businessName} booking page`} className="size-full border-0" />
          ) : (
            <BookingLanding page={withDrafts(page, drafts)} compact={device === 'phone'} logoSrc={logoSrc ?? null} />
          )}
        </div>
      </div>
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------
// The replica of booking screen 1. Delete in phase 5.
// ---------------------------------------------------------------------------------------------------

const PRESETS: Record<BookingPageStyle, { heading: string; body: string; card: number; control: number; gap: string; bodySize: string }> = {
  [BookingPageStyle.Clean]: { heading: "'Outfit Variable', sans-serif", body: "'Inter Variable', sans-serif", card: 20, control: 14, gap: 'gap-3', bodySize: 'text-14' },
  [BookingPageStyle.Warm]: { heading: "'Instrument Sans Variable', sans-serif", body: "'Instrument Sans Variable', sans-serif", card: 16, control: 16, gap: 'gap-4', bodySize: 'text-16' },
  [BookingPageStyle.Clinical]: { heading: "'Public Sans Variable', sans-serif", body: "'Public Sans Variable', sans-serif", card: 4, control: 4, gap: 'gap-2', bodySize: 'text-13' },
}

/**
 * The tenant's colour, derived at render in OKLCH (§2.8, §4.3). The foreground comes from the API,
 * which measured it against the accent (≥ 4.5:1), so no tenant can configure an unreadable button.
 */
function accentVars(page: BookingPage): CSSProperties {
  const hex = page.accentColorHex
  return {
    '--accent': hex,
    '--accent-hover': `oklch(from ${hex} calc(l - 0.08) c h)`,
    '--accent-subtle': `oklch(from ${hex} calc(l + 0.35) calc(c * 0.3) h)`,
    '--accent-fg': page.accentForegroundHex,
  } as CSSProperties
}

function BookingLanding({ page, compact, logoSrc }: { page: BookingPage; compact: boolean; logoSrc: string | null }) {
  const preset = PRESETS[page.style] ?? PRESETS[BookingPageStyle.Clean]
  const location = page.locations[0]
  const today = todaysHours(page, location?.timeZoneId ?? page.timeZoneId)
  const fgIsLight = isLight(page.accentForegroundHex)
  // The measured foreground is guaranteed against the accent itself. A darker gradient end only helps
  // light text; under dark text the hero stays the solid accent so contrast never drops.
  const hero = fgIsLight ? 'linear-gradient(135deg, var(--accent), var(--accent-hover))' : 'var(--accent)'
  const categories = groupBy(page.services, (s) => s.category ?? 'Services')

  return (
    <div style={{ ...accentVars(page), fontFamily: preset.body }} className={cn('min-h-full bg-canvas text-ink', preset.bodySize)}>
      <div style={{ background: hero, color: 'var(--accent-fg)' }} className={cn('px-5 pb-16', compact ? 'pt-8' : 'pt-12')}>
        <div className={cn('mx-auto', compact ? '' : 'max-w-2xl')}>
          {logoSrc ? (
            <img src={logoSrc} alt="" className="size-14 bg-surface object-contain p-1.5" style={{ borderRadius: preset.control }} />
          ) : (
            <div
              className="grid size-14 place-items-center text-20 font-bold"
              style={{ borderRadius: preset.control, background: 'var(--accent-fg)', color: 'var(--accent)', fontFamily: preset.heading }}
              aria-hidden
            >
              {initials(page.businessName)}
            </div>
          )}
          <h2 className="mt-4 text-28 font-bold" style={{ fontFamily: preset.heading }}>
            {page.businessName}
          </h2>
          {location && (
            <p className="mt-1 flex items-center gap-1.5 text-13">
              <MapPin className="size-3.5" aria-hidden /> {location.name}
            </p>
          )}
        </div>
      </div>

      <div className={cn('-mt-10 px-4 pb-8', compact ? '' : 'mx-auto max-w-2xl')}>
        <div className="bg-surface p-4 shadow-card" style={{ borderRadius: preset.card }}>
          <p className="flex items-center gap-2 text-13">
            <Clock className="size-4 text-ink-muted" aria-hidden />
            {today ? (
              <span>
                Open today <span className="num font-semibold">{today}</span>
              </span>
            ) : (
              <span className="text-ink-muted">Closed today</span>
            )}
          </p>
          {page.policy && (
            <p className="mt-1.5 text-12 text-ink-muted">
              Free cancellation up to <span className="num">{page.policy.freeCancellationHours}</span> hours before.
            </p>
          )}
        </div>

        {!page.isAcceptingBookings ? (
          <div className="mt-4 bg-surface p-5 text-center shadow-card" style={{ borderRadius: preset.card }}>
            <p className="text-14 text-ink-muted">{page.closedMessage}</p>
          </div>
        ) : (
          [...categories.entries()].map(([category, services]) => (
            <section key={category} className="mt-6">
              <h3 className="mb-2 px-1 text-12 font-semibold tracking-wide text-ink-muted uppercase">{category}</h3>
              <ul className={cn('flex flex-col', preset.gap)}>
                {services.map((s) => (
                  <li key={s.id} className="flex items-center gap-3 bg-surface p-4 shadow-card" style={{ borderRadius: preset.card }}>
                    <div className="min-w-0 flex-1">
                      <p className="truncate font-semibold" style={{ fontFamily: preset.heading }}>
                        {s.name}
                      </p>
                      <p className="num mt-0.5 text-12 text-ink-muted">
                        {formatDuration(s.durationMinutes)} · {formatPrice(s.price, page.currencyCode, page.locale)}
                      </p>
                    </div>
                    <span
                      className="inline-flex h-9 items-center px-4 text-13 font-semibold"
                      style={{ borderRadius: preset.control, background: 'var(--accent)', color: 'var(--accent-fg)' }}
                    >
                      Book
                    </span>
                  </li>
                ))}
              </ul>
            </section>
          ))
        )}

        {page.isAcceptingBookings && page.staff.length > 1 && (
          <section className="mt-6">
            <h3 className="mb-2 px-1 text-12 font-semibold tracking-wide text-ink-muted uppercase">Our team</h3>
            <div className="flex flex-wrap gap-2">
              {page.staff.map((m) => (
                <span key={m.id} className="rounded-pill px-3 py-1 text-13 font-medium text-ink" style={{ background: 'var(--accent-subtle)' }}>
                  {m.displayName}
                </span>
              ))}
            </div>
          </section>
        )}

        {page.showPoweredBy && <p className="mt-10 text-center text-11 text-ink-muted">Bookings by Slotly</p>}
      </div>
    </div>
  )
}

/** PHASE 3: overlays the owner's unsaved onboarding choices (see OnboardingDrafts). */
function withDrafts(page: BookingPage, drafts: OnboardingDrafts | undefined): BookingPage {
  if (!drafts) return page
  let services: BookingPageService[] = page.services
  if (drafts.service) {
    const { id, draft } = drafts.service
    services = services.map((s) => (s.id === id ? { ...s, ...draft } : s))
  }
  const locations =
    drafts.hours && page.locations[0]
      ? [
          {
            ...page.locations[0],
            hours: drafts.hours.map((h) => ({ day: h.day, open: h.isOpen ? h.open : null, close: h.isOpen ? h.close : null, isClosed: !h.isOpen })),
          },
          ...page.locations.slice(1),
        ]
      : page.locations
  const staff = drafts.staff?.length
    ? [...page.staff, ...drafts.staff.map((name, i) => ({ id: `draft-${i}`, displayName: name, serviceIds: services.map((s) => s.id) }))]
    : page.staff
  return { ...page, services, locations, staff }
}

function todaysHours(page: BookingPage, zone: string): string | null {
  const weekday = new Intl.DateTimeFormat('en-US', { weekday: 'short', timeZone: zone }).format(new Date())
  const day = Math.max(0, ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'].indexOf(weekday)) as DayOfWeek
  const h = page.locations[0]?.hours.find((x) => x.day === day)
  if (!h || h.isClosed || !h.open || !h.close) return null
  return `${formatTime(h.open, page.timeFormat)} – ${formatTime(h.close, page.timeFormat)}`
}

/** "HH:mm" wall-clock time, shown in the business's chosen 12- or 24-hour format. */
function formatTime(hhmm: string, format: TimeFormat): string {
  const [h = 0, m = 0] = hhmm.split(':').map(Number)
  if (format === TimeFormat.TwentyFourHour) return `${String(h).padStart(2, '0')}:${String(m).padStart(2, '0')}`
  const suffix = h < 12 ? 'am' : 'pm'
  const h12 = h % 12 === 0 ? 12 : h % 12
  return m === 0 ? `${h12}${suffix}` : `${h12}:${String(m).padStart(2, '0')}${suffix}`
}

function formatDuration(minutes: number): string {
  if (minutes < 60) return `${minutes} min`
  const h = Math.floor(minutes / 60)
  const m = minutes % 60
  return m ? `${h} h ${m} min` : `${h} h`
}

function formatPrice(price: number, currency: string, locale: string): string {
  if (price === 0) return 'Free'
  try {
    return new Intl.NumberFormat(locale, { style: 'currency', currency, maximumFractionDigits: price % 1 === 0 ? 0 : 2 }).format(price)
  } catch {
    return `${currency} ${price}`
  }
}

function groupBy<T>(items: T[], key: (t: T) => string): Map<string, T[]> {
  const map = new Map<string, T[]>()
  for (const item of items) map.set(key(item), [...(map.get(key(item)) ?? []), item])
  return map
}

function initials(name: string): string {
  const parts = name.trim().split(/\s+/)
  return ((parts[0]?.[0] ?? '') + (parts[1]?.[0] ?? '')).toUpperCase()
}

function isLight(hex: string): boolean {
  const v = hex.replace('#', '')
  const [r, g, b] = [0, 2, 4].map((i) => parseInt(v.slice(i, i + 2), 16) / 255) as [number, number, number]
  return 0.2126 * r + 0.7152 * g + 0.0722 * b > 0.5
}
