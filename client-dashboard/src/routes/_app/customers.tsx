import { createFileRoute } from '@tanstack/react-router'
import { Users } from 'lucide-react'
import { requirePermission } from '@/lib/auth/guards'
import { Permission } from '@/lib/auth/permissions'
import { ComingSoon } from '@/features/shell/coming-soon'

export const Route = createFileRoute('/_app/customers')({
  beforeLoad: () => requirePermission(Permission.CustomersViewAll, Permission.CustomersViewOwn),
  component: () => (
    <ComingSoon title="Customers" subtitle="Everyone who has booked, searchable by phone." icon={Users} phase={7}>
      Instant phone-first search, visit history, notes and spend, duplicate merging and a blocklist.
    </ComingSoon>
  ),
})
