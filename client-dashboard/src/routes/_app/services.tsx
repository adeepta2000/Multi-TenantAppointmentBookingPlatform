import { createFileRoute, Outlet } from '@tanstack/react-router'
import { requirePermission } from '@/lib/auth/guards'
import { Permission } from '@/lib/auth/permissions'
import { SetupArea } from '@/features/setup/setup-area'

/** Screens 32-34, 42 and 44: what the business offers. */
export const Route = createFileRoute('/_app/services')({
  beforeLoad: () => requirePermission(Permission.ServicesManage),
  component: () => (
    <SetupArea>
      <Outlet />
    </SetupArea>
  ),
})
