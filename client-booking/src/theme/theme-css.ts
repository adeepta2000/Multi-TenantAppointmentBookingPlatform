import { FIXED_TOKENS, type AccentTheme } from './accent'
import type { StylePreset } from './presets'

/**
 * The tenant's whole theme as one `:root` rule, written into the initial HTML by the server. Hence no
 * flash of unstyled brand, no per-tenant stylesheet and no rebuild when a tenant changes colour.
 * Every value is ours (derived hex, preset constants); no tenant text ever reaches this string.
 */
export function themeCss(accent: AccentTheme, preset: StylePreset): string {
  const vars: Record<string, string> = {
    '--accent': accent.accent,
    '--accent-hover': accent.accentHover,
    '--accent-subtle': accent.accentSubtle,
    '--accent-fg': accent.accentFg,
    '--accent-subtle-fg': accent.accentSubtleFg,
    '--accent-text': accent.accentText,
    '--accent-edge': accent.accentEdge,
    '--paper': FIXED_TOKENS.paper,
    '--surface': FIXED_TOKENS.surface,
    '--ink': FIXED_TOKENS.ink,
    '--ink-muted': FIXED_TOKENS.inkMuted,
    '--rule': FIXED_TOKENS.rule,
    ...preset.vars,
  }
  return `:root{${Object.entries(vars)
    .map(([name, value]) => `${name}:${value}`)
    .join(';')}}`
}
