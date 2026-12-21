import { createFileRoute } from '@tanstack/react-router'
import { UserRoundCog } from 'lucide-react'
import { requirePermission } from '@/lib/auth/guards'
import { Permission } from '@/lib/auth/permissions'
import { ComingSoon } from '@/features/shell/coming-soon'

export const Route = createFileRoute('/_app/staff')({
  beforeLoad: () => requirePermission(Permission.StaffManage),
  component: () => (
    <ComingSoon title="Staff" subtitle="Who works when, and what they can do." icon={UserRoundCog} phase={3}>
      Weekly schedules you paint by dragging, breaks, time off, and which services each person performs.
    </ComingSoon>
  ),
})
