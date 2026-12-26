import { describe, expect, it } from 'vitest'
import { DEFAULT_ACCENT, deriveAccentTheme, FIXED_TOKENS, MIN_CONTRAST, NEAR_BLACK, pickForeground, WHITE } from './accent'
import { contrastRatio, hexToOklch, oklchToHex } from './color'

/** Ten accents chosen to be difficult: extremes of lightness, neon chroma, and mid-tones near the limit. */
const ACCENTS = [
  ['neon yellow', '#FFFF00'],
  ['near-black', '#0A0A0A'],
  ['pure white', '#FFFFFF'],
  ['neon green', '#39FF14'],
  ['hot pink', '#FF1493'],
  ['pure blue', '#0000FF'],
  ['orange', '#F97316'],
  ['clinic teal', '#0F766E'],
  ['pale lavender', '#E9D5FF'],
  ['Slotly violet', '#6D28D9'],
] as const

function expectReadable(fg: string, bg: string, what: string) {
  const ratio = contrastRatio(fg, bg)
  expect(ratio, `${what}: ${fg} on ${bg} is ${ratio.toFixed(2)}:1`).toBeGreaterThanOrEqual(MIN_CONTRAST)
}

function expectEveryPairReadable(input: string) {
  const t = deriveAccentTheme(input)
  expectReadable(t.accentFg, t.accent, `${input} button`)
  expectReadable(t.accentFg, t.accentHover, `${input} hovered button`)
  expectReadable(t.accentSubtleFg, t.accentSubtle, `${input} chip`)
  expectReadable(t.accentText, FIXED_TOKENS.paper, `${input} link on paper`)
  expectReadable(t.accentText, FIXED_TOKENS.surface, `${input} link on surface`)
  return t
}

/** sRGB interpolation, which is how the browser paints the hero gradient from accent to hover. */
function mix(a: string, b: string, t: number): string {
  const channel = (i: number) => Math.round(parseInt(a.slice(i, i + 2), 16) * (1 - t) + parseInt(b.slice(i, i + 2), 16) * t)
  return `#${[1, 3, 5].map((i) => channel(i).toString(16).padStart(2, '0')).join('')}`
}

describe('contrast maths', () => {
  it('matches the WCAG reference values', () => {
    expect(contrastRatio('#000000', '#FFFFFF')).toBeCloseTo(21, 5)
    expect(contrastRatio('#777777', '#FFFFFF')).toBeCloseTo(4.48, 2)
    expect(contrastRatio('#6D28D9', '#FFFFFF')).toBeCloseTo(7.1, 1) // the figure in spec §4.2
  })

  it('round-trips hex through OKLCH unchanged', () => {
    for (const [, hex] of ACCENTS) expect(oklchToHex(hexToOklch(hex))).toBe(hex)
  })
})

describe('--accent-fg', () => {
  it.each(ACCENTS)('is at least 4.5:1 on %s (%s)', (_, hex) => {
    const { accent, accentFg } = deriveAccentTheme(hex)
    expect(accent).toBe(hex) // the tenant's colour, untouched
    expect([WHITE, NEAR_BLACK]).toContain(accentFg)
    expectReadable(accentFg, accent, 'accent-fg')
  })

  it('puts dark text on neon yellow and white text on near-black', () => {
    expect(deriveAccentTheme('#FFFF00').accentFg).toBe(NEAR_BLACK)
    expect(deriveAccentTheme('#0A0A0A').accentFg).toBe(WHITE)
  })
})

describe('no tenant can configure an inaccessible page', () => {
  it.each(ACCENTS)('every derived text pair is readable for %s (%s)', (_, hex) => {
    expectEveryPairReadable(hex)
  })

  it('holds for a sweep of the whole sRGB cube, including along the hero gradient', () => {
    const steps = Array.from({ length: 16 }, (_, i) => (i * 17).toString(16).padStart(2, '0'))
    const failures: string[] = []
    for (const r of steps)
      for (const g of steps)
        for (const b of steps) {
          const input = `#${r}${g}${b}`
          const t = deriveAccentTheme(input)
          const pairs: [string, string][] = [
            [t.accentFg, t.accentHover],
            [t.accentSubtleFg, t.accentSubtle],
            [t.accentText, FIXED_TOKENS.paper],
            [t.accentText, FIXED_TOKENS.surface],
            ...[0, 0.25, 0.5, 0.75].map((p): [string, string] => [t.accentFg, mix(t.accent, t.accentHover, p)]),
          ]
          for (const [fg, bg] of pairs) if (contrastRatio(fg, bg) < MIN_CONTRAST) failures.push(`${input}: ${fg} on ${bg}`)
        }
    expect(failures).toEqual([])
  })

  it('nudges a mid-tone that neither foreground can be read on, too little to notice', () => {
    const stuck = '#7A7A7A' // white 4.29:1, #18181B 4.13:1
    expect(contrastRatio(pickForeground(stuck), stuck)).toBeLessThan(MIN_CONTRAST)
    const { accent } = expectEveryPairReadable(stuck)
    expect(Math.abs(hexToOklch(accent).l - hexToOklch(stuck).l)).toBeLessThan(0.03)
  })
})

describe('the ramp', () => {
  it('follows the spec formulas: hover l − 0.08, subtle l + 0.35 with chroma × 0.3', () => {
    const base = hexToOklch('#6D28D9')
    const { accentHover, accentSubtle } = deriveAccentTheme('#6D28D9')
    expect(hexToOklch(accentHover).l).toBeCloseTo(base.l - 0.08, 2)
    expect(hexToOklch(accentSubtle).l).toBeCloseTo(base.l + 0.35, 2)
    expect(hexToOklch(accentSubtle).c).toBeCloseTo(base.c * 0.3, 2)
  })

  it('keeps a bright accent’s tint visible instead of clipping it to white', () => {
    expect(deriveAccentTheme('#FFFF00').accentSubtle).not.toBe('#FFFFFF')
  })

  it('outlines a button whose fill would vanish on a white card', () => {
    const yellow = deriveAccentTheme('#FFFF00')
    expect(yellow.accentEdge).toBe(yellow.accentText)
    expect(deriveAccentTheme('#6D28D9').accentEdge).toBe('#6D28D9')
  })

  it.each([undefined, null, 'red', '#FFF', '#6D28D9;}body{display:none'])('falls back to the default for %s', (input) => {
    expect(deriveAccentTheme(input).accent).toBe(DEFAULT_ACCENT)
  })
})
