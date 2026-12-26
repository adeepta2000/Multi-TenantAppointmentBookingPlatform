import { createFileRoute, Outlet } from '@tanstack/react-router'
import { requirePermission } from '@/lib/auth/guards'
import { Permission } from '@/lib/auth/permissions'
import { SetupArea } from '@/features/setup/setup-area'

/** Screens 40 and 41. */
export const Route = createFileRoute('/_app/locations')({
  beforeLoad: () => requirePermission(Permission.SettingsManage),
  component: () => (
    <SetupArea>
      <Outlet />
    </SetupArea>
  ),
})
