/** IANA zones from the browser, grouped by region. Never fixed offsets or Windows names (BR-06). */
export function groupedTimeZones(current: string): [string, string[]][] {
  let all: string[]
  try {
    all = Intl.supportedValuesOf('timeZone')
  } catch {
    all = []
  }
  if (!all.includes(current)) all = [current, ...all]
  const groups = new Map<string, string[]>()
  for (const z of all) {
    const region = z.includes('/') ? z.split('/')[0]! : 'Other'
    groups.set(region, [...(groups.get(region) ?? []), z])
  }
  return [...groups.entries()].sort(([a], [b]) => a.localeCompare(b))
}
