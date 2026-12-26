'use client'

import { useEffect, useState } from 'react'

/**
 * "Open today" is worked out in the browser: the page is cached, so HTML rendered last night must not
 * claim last night's hours this morning. The day is the BUSINESS's day, not the visitor's.
 */
export function OpenToday({ hoursByDay, timeZone }: { hoursByDay: string[]; timeZone: string }) {
  const [today, setToday] = useState<string | null>(null)

  useEffect(() => {
    const short = new Intl.DateTimeFormat('en-US', { weekday: 'short', timeZone }).format(new Date())
    setToday(hoursByDay[['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'].indexOf(short)] ?? null)
  }, [hoursByDay, timeZone])

  // Same single line before and after, so nothing moves.
  if (today === null) return <span>Opening hours</span>
  return today === 'Closed' ? (
    <span>Closed today</span>
  ) : (
    <span>
      Open today <strong className="num font-semibold">{today}</strong>
    </span>
  )
}
