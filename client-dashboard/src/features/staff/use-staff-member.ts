import { useParams } from '@tanstack/react-router'
import { useQuery } from '@tanstack/react-query'
import { staffQuery } from '@/lib/queries'
import { useBusiness } from '@/features/setup/use-business'

/** The person of the /staff/$staffId pages. The layout route has loaded the list and checked they exist. */
export function useStaffMember() {
  const { staffId } = useParams({ from: '/_app/staff/$staffId' })
  const { tenantId } = useBusiness()
  return useQuery(staffQuery(tenantId)).data!.find((s) => s.id === staffId)!
}
