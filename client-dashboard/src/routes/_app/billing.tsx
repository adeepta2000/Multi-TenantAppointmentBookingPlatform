import { createFileRoute } from '@tanstack/react-router'
import { CreditCard } from 'lucide-react'
import { requirePermission } from '@/lib/auth/guards'
import { Permission } from '@/lib/auth/permissions'
import { ComingSoon } from '@/features/shell/coming-soon'

export const Route = createFileRoute('/_app/billing')({
  beforeLoad: () => requirePermission(Permission.BillingManage),
  component: () => (
    <ComingSoon title="Plan & billing" subtitle="Your plan, usage and invoices." icon={CreditCard} phase={9}>
      Usage in plain numbers, upgrades when you need them, and your billing history.
    </ComingSoon>
  ),
})
