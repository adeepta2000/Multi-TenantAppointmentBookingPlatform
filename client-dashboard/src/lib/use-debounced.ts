import { useEffect, useState } from 'react'

/** The value once it has stopped changing for `delay` ms. Compare with === to know whether it has settled. */
export function useDebounced<T>(value: T, delay = 350): T {
  const [settled, setSettled] = useState(value)
  useEffect(() => {
    const timer = window.setTimeout(() => setSettled(value), delay)
    return () => window.clearTimeout(timer)
  }, [value, delay])
  return settled
}
