import { contrastRatio, hexToOklch, isHexColor, oklchToHex, type Oklch } from './color'

/**
 * ONE ACCENT COLOUR IN, A WHOLE ACCESSIBLE PALETTE OUT (docs/spec.md §2.8, §4.3).
 *
 * The guarantee: NO TENANT CAN CONFIGURE THEMSELVES INTO AN INACCESSIBLE BOOKING PAGE. Every text pair
 * this returns measures at least 4.5:1, whatever colour goes in. The contrast is measured on the exact
 * hex values that reach the browser. That is also why the page gets hex and not CSS `oklch(from ...)`:
 * a browser maps out-of-range colours in its own way, so what it painted would not be what we measured,
 * and phones without relative colour syntax would show no brand at all.
 */

export const MIN_CONTRAST = 4.5
export const DEFAULT_ACCENT = '#6D28D9'

export const WHITE = '#FFFFFF'
export const NEAR_BLACK = '#18181B'

/** Fixed for every tenant (§4.3). Only the accent belongs to the tenant. */
export const FIXED_TOKENS = {
  paper: '#FAF8FF',
  surface: '#FFFFFF',
  ink: '#1E1036',
  inkMuted: '#61597A',
  rule: '#ECE6FA',
} as const

export interface AccentTheme {
  /** The tenant's colour, as given. See `readableAccent` for the one narrow exception. */
  accent: string
  accentHover: string
  accentSubtle: string
  /** Text on `accent` and on `accentHover`. */
  accentFg: string
  /** Text on `accentSubtle`. */
  accentSubtleFg: string
  /** The accent as text, icons and focus rings on paper or surface: darkened until it can be read. */
  accentText: string
  /** Outline of a filled button. Equal to `accent` unless the fill would vanish against a white card. */
  accentEdge: string
}

const HOVER_STEP = 0.08
const SUBTLE_LIFT = 0.35
const SUBTLE_CHROMA = 0.3
/** Lighter than this and a tint is indistinguishable from the white card it sits on. */
const SUBTLE_MAX_LIGHTNESS = 0.96
/** Below this ratio a filled button has no visible edge on a white card. */
const VISIBLE_EDGE = 1.5
const LIGHTNESS_STEP = 0.002

const passes = (fg: string, bg: string) => contrastRatio(fg, bg) >= MIN_CONTRAST

/** White or near-black, whichever measures the higher contrast. Same rule as the API's AccentColor. */
export function pickForeground(background: string): string {
  return contrastRatio(WHITE, background) >= contrastRatio(NEAR_BLACK, background) ? WHITE : NEAR_BLACK
}

/** The same colour with its lightness moved the least that satisfies `ok`, within the given directions. */
function nudgeLightness(from: Oklch, directions: readonly (1 | -1)[], ok: (hex: string) => boolean): string | null {
  for (let delta = LIGHTNESS_STEP; delta <= 1; delta += LIGHTNESS_STEP) {
    for (const direction of directions) {
      const l = from.l + direction * delta
      if (l < 0 || l > 1) continue
      const hex = oklchToHex({ ...from, l })
      if (ok(hex)) return hex
    }
  }
  return null
}

/**
 * For a thin band of mid-tones (relative luminance of about 0.183 to 0.216) NEITHER white nor #18181B
 * reaches 4.5:1, so "the accent as given" and "at least 4.5:1" cannot both hold. The API refuses those
 * colours when the tenant saves one. If one arrives anyway (an older row, an import), the guarantee
 * wins: the lightness moves by the smallest step that makes the button readable, too little to notice.
 */
function readableAccent(hex: string): string {
  if (passes(pickForeground(hex), hex)) return hex
  return nudgeLightness(hexToOklch(hex), [-1, 1], (h) => passes(pickForeground(h), h)) ?? DEFAULT_ACCENT
}

export function deriveAccentTheme(accentHex: unknown): AccentTheme {
  // Anything that is not a plain #RRGGBB is replaced, which also keeps tenant data out of our CSS.
  const accent = readableAccent(isHexColor(accentHex) ? accentHex.toUpperCase() : DEFAULT_ACCENT)
  const base = hexToOklch(accent)
  const accentFg = pickForeground(accent)

  // Hover is l − 0.08. Under dark text, darkening a mid-tone can drop the label below 4.5:1; there the
  // step goes the other way, so hovering never makes a button harder to read.
  const darker = oklchToHex({ ...base, l: base.l - HOVER_STEP })
  const accentHover = passes(accentFg, darker) ? darker : oklchToHex({ ...base, l: base.l + HOVER_STEP })

  const accentSubtle = oklchToHex({
    ...base,
    l: Math.min(SUBTLE_MAX_LIGHTNESS, base.l + SUBTLE_LIFT),
    c: base.c * SUBTLE_CHROMA,
  })
  // Pure black is the backstop: any background that white cannot be read on, black can.
  const accentSubtleFg = [FIXED_TOKENS.ink, WHITE].find((fg) => passes(fg, accentSubtle)) ?? '#000000'

  // Paper is slightly darker than the white surface, so passing on paper passes on both.
  const accentText = passes(accent, FIXED_TOKENS.paper)
    ? accent
    : (nudgeLightness(base, [-1], (h) => passes(h, FIXED_TOKENS.paper)) ?? FIXED_TOKENS.ink)

  const accentEdge = contrastRatio(accent, FIXED_TOKENS.surface) >= VISIBLE_EDGE ? accent : accentText

  return { accent, accentHover, accentSubtle, accentFg, accentSubtleFg, accentText, accentEdge }
}
