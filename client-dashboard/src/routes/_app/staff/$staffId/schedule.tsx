import { createFileRoute } from '@tanstack/react-router'
import { useQuery } from '@tanstack/react-query'
import { Alert } from '@/components/ui/feedback'
import { breaksQuery, locationsQuery, scheduleQuery } from '@/lib/queries'
import { Loaded } from '@/features/setup/parts'
import { useBusiness } from '@/features/setup/use-business'
import { ScheduleEditor } from '@/features/staff/schedule-editor'
import { useStaffMember } from '@/features/staff/use-staff-member'

/** Screen 37. */
export const Route = createFileRoute('/_app/staff/$staffId/schedule')({ component: SchedulePage })

function SchedulePage() {
  const { tenantId } = useBusiness()
  const staff = useStaffMember()
  const schedule = useQuery(scheduleQuery(tenantId, staff.id))
  const breaks = useQuery(breaksQuery(tenantId, staff.id))
  const locations = useQuery(locationsQuery(tenantId))
  return (
    <Loaded queries={[schedule, breaks, locations]} what="this schedule">
      {() => {
        // A closed location stays editable while someone still has hours there, or they could never be ended.
        const choices = locations.data!.filter((l) => l.isActive || schedule.data!.some((b) => b.locationId === l.id))
        return choices.length === 0 ? (
          <Alert tone="info">Hours are set per location. Add a location first.</Alert>
        ) : (
          <ScheduleEditor staff={staff} blocks={schedule.data!} breaks={breaks.data!} locations={choices} />
        )
      }}
    </Loaded>
  )
}
