import { createFileRoute } from '@tanstack/react-router'
import { CalendarDays } from 'lucide-react'
import { requirePermission } from '@/lib/auth/guards'
import { Permission } from '@/lib/auth/permissions'
import { ComingSoon } from '@/features/shell/coming-soon'

export const Route = createFileRoute('/_app/calendar')({
  beforeLoad: () => requirePermission(Permission.CalendarViewAll, Permission.CalendarViewOwn),
  component: () => (
    <ComingSoon title="Calendar" subtitle="Day, week and month, with staff as columns." icon={CalendarDays} phase={6}>
      Drag to reschedule, drag an edge to resize, buffers shown as hatched strips, and a live now line.
    </ComingSoon>
  ),
})
