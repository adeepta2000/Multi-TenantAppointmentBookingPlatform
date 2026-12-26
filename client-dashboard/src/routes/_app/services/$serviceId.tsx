import { createFileRoute } from '@tanstack/react-router'
import { useQuery } from '@tanstack/react-query'
import { NotFound } from '@/components/not-found'
import { servicesQuery } from '@/lib/queries'
import { ServiceEditor } from '@/features/services/service-editor'
import { Loaded } from '@/features/setup/parts'
import { useBusiness } from '@/features/setup/use-business'

/** Screen 33: the service editor. */
export const Route = createFileRoute('/_app/services/$serviceId')({ component: ServicePage })

function ServicePage() {
  const { serviceId } = Route.useParams()
  const { tenantId } = useBusiness()
  const services = useQuery(servicesQuery(tenantId))
  return (
    <Loaded queries={[services]} what="this service">
      {() => {
        const service = services.data!.find((s) => s.id === serviceId)
        return service ? <ServiceEditor key={service.id} service={service} serviceCount={services.data!.length} /> : <NotFound />
      }}
    </Loaded>
  )
}
