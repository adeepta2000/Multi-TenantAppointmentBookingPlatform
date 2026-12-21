import { createFileRoute } from '@tanstack/react-router'
import { Scissors } from 'lucide-react'
import { requirePermission } from '@/lib/auth/guards'
import { Permission } from '@/lib/auth/permissions'
import { ComingSoon } from '@/features/shell/coming-soon'

export const Route = createFileRoute('/_app/services')({
  beforeLoad: () => requirePermission(Permission.ServicesManage),
  component: () => (
    <ComingSoon title="Services" subtitle="What customers can book, with durations, buffers and prices." icon={Scissors} phase={3}>
      Edit your services, categories, buffers and deposits, with a visual of the real time each booking takes.
    </ComingSoon>
  ),
})
