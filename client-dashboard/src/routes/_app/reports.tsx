import { createFileRoute } from '@tanstack/react-router'
import { BarChart3 } from 'lucide-react'
import { requirePermission } from '@/lib/auth/guards'
import { Permission } from '@/lib/auth/permissions'
import { ComingSoon } from '@/features/shell/coming-soon'

export const Route = createFileRoute('/_app/reports')({
  beforeLoad: () => requirePermission(Permission.ReportsView),
  component: () => (
    <ComingSoon title="Reports" subtitle="Bookings, revenue, no-shows and busy hours." icon={BarChart3} phase={13}>
      See how the business is doing: bookings and revenue over time, no-show rates and your busiest hours.
    </ComingSoon>
  ),
})
