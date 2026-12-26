/**
 * Colour maths for per-tenant theming: sRGB hex, OKLCH, and WCAG 2.1 contrast.
 *
 * WHY OKLCH AND NOT HSL (docs/spec.md §2.8)
 * HSL lightness is not what the eye sees: hsl(60 100% 50%) yellow and hsl(240 100% 50%) blue share
 * "50%" and look nothing alike. In OKLCH, l is perceptual, so one rule such as "8 points darker on
 * hover" gives the same visible step for every hue a tenant can pick.
 */

export interface Oklch {
  /** Perceptual lightness, 0 to 1. */
  l: number
  /** Chroma, 0 (grey) to about 0.32 at the edge of sRGB. */
  c: number
  /** Hue in radians. */
  h: number
}

type Triple = [number, number, number]

const HEX = /^#[0-9a-f]{6}$/i

export function isHexColor(value: unknown): value is string {
  return typeof value === 'string' && HEX.test(value)
}

function hexToLinear(hex: string): Triple {
  return [1, 3, 5].map((i) => {
    const v = parseInt(hex.slice(i, i + 2), 16) / 255
    return v <= 0.04045 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4
  }) as Triple
}

function linearToHex(rgb: Triple): string {
  return `#${rgb
    .map((v) => {
      const clamped = Math.min(1, Math.max(0, v))
      const s = clamped <= 0.0031308 ? clamped * 12.92 : 1.055 * clamped ** (1 / 2.4) - 0.055
      return Math.round(s * 255)
        .toString(16)
        .padStart(2, '0')
    })
    .join('')}`.toUpperCase()
}

// Björn Ottosson's OKLab matrices, https://bottosson.github.io/posts/oklab/
export function hexToOklch(hex: string): Oklch {
  const [r, g, b] = hexToLinear(hex)
  const l = Math.cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b)
  const m = Math.cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b)
  const s = Math.cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b)
  const a = 1.9779984951 * l - 2.428592205 * m + 0.4505937099 * s
  const bb = 0.0259040371 * l + 0.7827717662 * m - 0.808675766 * s
  return { l: 0.2104542553 * l + 0.793617785 * m - 0.0040720468 * s, c: Math.hypot(a, bb), h: Math.atan2(bb, a) }
}

function oklchToLinear({ l, c, h }: Oklch): Triple {
  const a = c * Math.cos(h)
  const b = c * Math.sin(h)
  const l3 = (l + 0.3963377774 * a + 0.2158037573 * b) ** 3
  const m3 = (l - 0.1055613458 * a - 0.0638541728 * b) ** 3
  const s3 = (l - 0.0894841775 * a - 1.291485548 * b) ** 3
  return [
    4.0767416621 * l3 - 3.3077115913 * m3 + 0.2309699292 * s3,
    -1.2684380046 * l3 + 2.6097574011 * m3 - 0.3413193965 * s3,
    -0.0041960863 * l3 - 0.7034186147 * m3 + 1.707614701 * s3,
  ]
}

const inGamut = (rgb: Triple) => rgb.every((v) => v >= -0.0001 && v <= 1.0001)

/**
 * OKLCH to a hex colour. A colour outside sRGB (a vivid hue made much lighter or darker) gives up chroma
 * and keeps its lightness and hue: clipping the channels instead would shift the hue and, worse, the
 * lightness that the contrast maths depends on.
 */
export function oklchToHex(color: Oklch): string {
  const l = Math.min(1, Math.max(0, color.l))
  const direct = oklchToLinear({ ...color, l })
  if (inGamut(direct)) return linearToHex(direct)

  let low = 0
  let high = color.c
  for (let i = 0; i < 24; i++) {
    const mid = (low + high) / 2
    if (inGamut(oklchToLinear({ l, c: mid, h: color.h }))) low = mid
    else high = mid
  }
  return linearToHex(oklchToLinear({ l, c: low, h: color.h }))
}

/** WCAG 2.1 relative luminance. */
export function relativeLuminance(hex: string): number {
  const [r, g, b] = hexToLinear(hex)
  return 0.2126 * r + 0.7152 * g + 0.0722 * b
}

/** WCAG 2.1 contrast ratio, 1 to 21. */
export function contrastRatio(a: string, b: string): number {
  const la = relativeLuminance(a)
  const lb = relativeLuminance(b)
  return (Math.max(la, lb) + 0.05) / (Math.min(la, lb) + 0.05)
}
