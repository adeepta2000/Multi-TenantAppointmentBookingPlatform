interface Ordered {
  id: string
  displayOrder: number
}

/**
 * Swaps two items and returns the rows whose display order must be saved. Stored orders may repeat or have
 * gaps, so the whole list is renumbered by position and only what really changes is written.
 */
export function swapOrder<T extends Ordered>(items: readonly T[], id: string, otherId: string): { id: string; displayOrder: number }[] {
  const next = [...items]
  const a = next.findIndex((i) => i.id === id)
  const b = next.findIndex((i) => i.id === otherId)
  if (a < 0 || b < 0) return []
  ;[next[a], next[b]] = [next[b]!, next[a]!]
  return next.flatMap((item, i) => (item.displayOrder === i ? [] : [{ id: item.id, displayOrder: i }]))
}
