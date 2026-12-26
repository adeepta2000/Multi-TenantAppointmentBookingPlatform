import { createFileRoute } from '@tanstack/react-router'
import { useQuery } from '@tanstack/react-query'
import { servicesQuery } from '@/lib/queries'
import { ServiceEditor } from '@/features/services/service-editor'
import { Loaded } from '@/features/setup/parts'
import { useBusiness } from '@/features/setup/use-business'

/** Screen 33, for a service that does not exist yet. */
export const Route = createFileRoute('/_app/services/new')({ component: NewServicePage })

function NewServicePage() {
  const { tenantId } = useBusiness()
  const services = useQuery(servicesQuery(tenantId))
  return (
    <Loaded queries={[services]} what="your services">
      {() => <ServiceEditor service={null} serviceCount={services.data!.length} />}
    </Loaded>
  )
}
