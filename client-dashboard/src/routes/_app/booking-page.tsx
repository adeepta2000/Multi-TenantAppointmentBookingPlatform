import { createFileRoute } from '@tanstack/react-router'
import { Globe } from 'lucide-react'
import { requirePermission } from '@/lib/auth/guards'
import { Permission } from '@/lib/auth/permissions'
import { ComingSoon } from '@/features/shell/coming-soon'

export const Route = createFileRoute('/_app/booking-page')({
  beforeLoad: () => requirePermission(Permission.SettingsManage),
  component: () => (
    <ComingSoon title="Booking page" subtitle="Your shopfront: colour, logo and style." icon={Globe} phase={12}>
      Pick your accent colour and style with a live preview, and get the code to embed booking on your own website.
    </ComingSoon>
  ),
})
