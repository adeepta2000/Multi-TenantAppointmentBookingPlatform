import type { BookingPageStyle } from '@/booking/types'

/**
 * THE THREE STYLE PRESETS (docs/spec.md §4.3). They differ in TYPE, RADIUS and DENSITY, never in colour,
 * so any tenant's accent works in all three. Three is deliberate: one looks generic, and ten is a
 * maintenance burden nobody uses.
 */
export interface StylePreset {
  name: 'clean' | 'warm' | 'clinical'
  /** `cards`: every service floats on its own card. `table`: one ruled panel, for the clinical look. */
  serviceList: 'cards' | 'table'
  vars: Record<`--preset-${string}`, string>
}

// '... Fallback' faces are Arial scaled to each font's metrics (fonts.css), so the swap moves nothing.
const stack = (family: string) => `'${family}','${family} Fallback','Noto Sans Bengali',system-ui,sans-serif`

const CLEAN: StylePreset = {
  name: 'clean',
  serviceList: 'cards',
  vars: {
    '--preset-font-heading': stack('Outfit'),
    '--preset-font-body': stack('Inter'),
    '--preset-radius-card': '20px',
    '--preset-radius-control': '14px',
    '--preset-text-h1': '1.875rem',
    '--preset-text-section': '1.125rem',
    '--preset-text-title': '1rem',
    '--preset-text-body': '0.875rem',
    '--preset-pad': '16px',
    '--preset-gap': '12px',
    '--preset-section': '28px',
    '--preset-control': '44px',
  },
}

const WARM: StylePreset = {
  name: 'warm',
  serviceList: 'cards',
  vars: {
    '--preset-font-heading': stack('Instrument Sans'),
    '--preset-font-body': stack('Instrument Sans'),
    '--preset-radius-card': '16px',
    '--preset-radius-control': '16px',
    '--preset-text-h1': '2.25rem',
    '--preset-text-section': '1.375rem',
    '--preset-text-title': '1.1875rem',
    '--preset-text-body': '1rem',
    '--preset-pad': '22px',
    '--preset-gap': '16px',
    '--preset-section': '40px',
    '--preset-control': '48px',
  },
}

const CLINICAL: StylePreset = {
  name: 'clinical',
  serviceList: 'table',
  vars: {
    '--preset-font-heading': stack('Public Sans'),
    '--preset-font-body': stack('Public Sans'),
    '--preset-radius-card': '4px',
    '--preset-radius-control': '4px',
    '--preset-text-h1': '1.5rem',
    '--preset-text-section': '1rem',
    '--preset-text-title': '0.9375rem',
    '--preset-text-body': '0.8125rem',
    '--preset-pad': '12px',
    '--preset-gap': '8px',
    '--preset-section': '20px',
    '--preset-control': '44px', // compact, but never below a 44px touch target
  },
}

const PRESETS: Record<BookingPageStyle, StylePreset> = { 1: CLEAN, 2: WARM, 3: CLINICAL }

export function presetFor(style: BookingPageStyle): StylePreset {
  return PRESETS[style] ?? CLEAN
}
