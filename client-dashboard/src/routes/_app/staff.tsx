import { createFileRoute, Outlet } from '@tanstack/react-router'
import { requirePermission } from '@/lib/auth/guards'
import { Permission } from '@/lib/auth/permissions'
import { SetupArea } from '@/features/setup/setup-area'

/** Screens 35-39: who works, on what, and when. */
export const Route = createFileRoute('/_app/staff')({
  beforeLoad: () => requirePermission(Permission.StaffManage),
  component: () => (
    <SetupArea>
      <Outlet />
    </SetupArea>
  ),
})
