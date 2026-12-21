import { createFileRoute } from '@tanstack/react-router'
import { UsersRound } from 'lucide-react'
import { requirePermission } from '@/lib/auth/guards'
import { Permission } from '@/lib/auth/permissions'
import { ComingSoon } from '@/features/shell/coming-soon'

export const Route = createFileRoute('/_app/team')({
  beforeLoad: () => requirePermission(Permission.UsersView),
  component: () => (
    <ComingSoon title="Team" subtitle="Team members, roles and invitations." icon={UsersRound} phase={2}>
      Invite people, choose what each role can see and do, and deactivate accounts. Invitations already work from onboarding.
    </ComingSoon>
  ),
})
