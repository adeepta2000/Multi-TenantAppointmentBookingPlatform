import { createFileRoute } from '@tanstack/react-router'
import { Settings as SettingsIcon } from 'lucide-react'
import { requirePermission } from '@/lib/auth/guards'
import { Permission } from '@/lib/auth/permissions'
import { ComingSoon } from '@/features/shell/coming-soon'

export const Route = createFileRoute('/_app/settings')({
  beforeLoad: () => requirePermission(Permission.SettingsManage),
  component: () => (
    <ComingSoon title="Settings" subtitle="Time zone, currency, formats and your account." icon={SettingsIcon} phase={2}>
      Business settings, your booking address, data export and account closure.
    </ComingSoon>
  ),
})
