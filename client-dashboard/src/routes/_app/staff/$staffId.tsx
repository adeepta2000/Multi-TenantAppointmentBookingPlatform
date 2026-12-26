import { createFileRoute, Link, Outlet } from '@tanstack/react-router'
import { useQuery } from '@tanstack/react-query'
import { ArrowLeft } from 'lucide-react'
import { NotFound } from '@/components/not-found'
import { Chip, PageHeader } from '@/components/ui/card'
import { staffQuery } from '@/lib/queries'
import { Loaded, SubNav } from '@/features/setup/parts'
import { useBusiness } from '@/features/setup/use-business'

/** One person: details and services, weekly schedule, breaks. */
export const Route = createFileRoute('/_app/staff/$staffId')({ component: StaffMemberLayout })

function StaffMemberLayout() {
  const { staffId } = Route.useParams()
  const { tenantId } = useBusiness()
  const staff = useQuery(staffQuery(tenantId))

  return (
    <Loaded queries={[staff]} what="this person">
      {() => {
        const person = staff.data!.find((s) => s.id === staffId)
        if (!person) return <NotFound />
        return (
          <>
            <Link to="/staff" className="mb-2 inline-flex items-center gap-1 text-13 font-semibold text-primary-solid hover:underline">
              <ArrowLeft className="size-4" aria-hidden /> Staff
            </Link>
            <PageHeader title={person.displayName} actions={!person.isActive && <Chip tone="pink">Inactive</Chip>} />
            <SubNav
              label={person.displayName}
              items={[
                { label: 'Details and services', link: { to: '/staff/$staffId', params: { staffId } }, exact: true },
                { label: 'Weekly schedule', link: { to: '/staff/$staffId/schedule', params: { staffId } } },
                { label: 'Breaks', link: { to: '/staff/$staffId/breaks', params: { staffId } } },
                { label: 'Time off', link: { to: '/staff/time-off', search: { person: staffId } } },
              ]}
            />
            <Outlet key={staffId} />
          </>
        )
      }}
    </Loaded>
  )
}
