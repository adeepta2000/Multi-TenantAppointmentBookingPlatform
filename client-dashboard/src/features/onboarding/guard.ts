import { requireAuth, requirePermission } from '@/lib/auth/guards'
import { Permission } from '@/lib/auth/permissions'

/** Steps 2-5 change the business itself: signed-in, with settings.manage (the owner, or an admin). */
export function requireOnboardingAccess(location: { href: string }): void {
  requireAuth(location)
  requirePermission(Permission.SettingsManage)
}
