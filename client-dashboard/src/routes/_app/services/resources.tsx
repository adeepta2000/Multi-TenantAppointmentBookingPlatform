import { useState } from 'react'
import { createFileRoute } from '@tanstack/react-router'
import { useQuery } from '@tanstack/react-query'
import { DoorOpen, Plus } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { Card, Chip, PageHeader } from '@/components/ui/card'
import { FormDialog } from '@/components/ui/dialog'
import { Alert } from '@/components/ui/feedback'
import { Field, Input, Select } from '@/components/ui/form'
import { catalogApi } from '@/lib/api/endpoints'
import type { LocationView, ResourceTypeView, ResourceView } from '@/lib/api/types'
import { joinNames } from '@/lib/format'
import { locationsQuery, resourcesQuery, resourceTypesQuery, servicesQuery } from '@/lib/queries'
import { ServicesNav } from '@/features/services/services-nav'
import { errorText } from '@/features/setup/draft'
import { Empty, Loaded, RowAction, Section } from '@/features/setup/parts'
import { useBusiness, useSave } from '@/features/setup/use-business'

/** Screen 42: rooms, chairs and machines (FR-3.9). */
export const Route = createFileRoute('/_app/services/resources')({ component: ResourcesPage })

type Editing = { kind: 'type'; type: ResourceTypeView | null } | { kind: 'resource'; type: ResourceTypeView; resource: ResourceView | null }

function ResourcesPage() {
  const { tenantId } = useBusiness()
  const types = useQuery(resourceTypesQuery(tenantId))
  const resources = useQuery(resourcesQuery(tenantId))
  const locations = useQuery(locationsQuery(tenantId))
  const services = useQuery(servicesQuery(tenantId))
  const [editing, setEditing] = useState<Editing | null>(null)
  const toggle = useSave(({ kind, id, isActive }: { kind: Editing['kind']; id: string; isActive: boolean }) =>
    kind === 'type' ? catalogApi.updateResourceType(id, { isActive }) : catalogApi.updateResource(id, { isActive }),
  )

  return (
    <>
      <PageHeader
        title="Resources"
        subtitle="Rooms, chairs and machines a booking takes up, so two people can't use the one laser machine at once."
        actions={
          <Button onClick={() => setEditing({ kind: 'type', type: null })}>
            <Plus className="size-4" aria-hidden /> Add type
          </Button>
        }
      />
      <ServicesNav />
      {toggle.error && (
        <Alert tone="error" className="mb-5">
          {errorText(toggle.error)}
        </Alert>
      )}
      <Loaded queries={[types, resources, locations, services]} what="your resources">
        {() => (
          <div className="flex max-w-3xl flex-col gap-5">
            {types.data!.length === 0 && (
              <Card>
                <Empty icon={DoorOpen} title="No resources">
                  You only need these when a room, chair or machine limits how many bookings you can take at once. Start with a type, such as "Treatment room", then add each one you have.
                </Empty>
              </Card>
            )}
            {types.data!.map((t) => {
              const own = resources.data!.filter((r) => r.resourceTypeId === t.id)
              const users = services.data!.filter((s) => s.isActive && s.resourceTypes.some((r) => r.resourceTypeId === t.id)).map((s) => s.name)
              return (
                <Section
                  key={t.id}
                  title={t.name}
                  hint={users.length > 0 ? `Needed by ${joinNames(users)}.` : 'No service needs this yet. Choose it in a service.'}
                  aside={
                    <div className="flex items-center gap-1">
                      {!t.isActive && <Chip tone="pink">Off</Chip>}
                      <RowAction label={`Rename ${t.name}`} onClick={() => setEditing({ kind: 'type', type: t })}>
                        Rename
                      </RowAction>
                      <RowAction label={`Turn ${t.isActive ? 'off' : 'on'} ${t.name}`} disabled={toggle.isPending} onClick={() => toggle.mutate({ kind: 'type', id: t.id, isActive: !t.isActive })}>
                        {t.isActive ? 'Turn off' : 'Turn on'}
                      </RowAction>
                    </div>
                  }
                >
                  {users.length > 0 && t.isActive && !own.some((r) => r.isActive) && (
                    <Alert tone="warning" className="mb-3">
                      You have none of these in use, so services that need one can't be booked.
                    </Alert>
                  )}
                  <ul className="divide-y divide-rule">
                    {own.map((r) => (
                      <li key={r.id} className="flex items-center gap-3 py-2.5">
                        <span className="min-w-0 flex-1 truncate text-14 text-ink">{r.name}</span>
                        <span className="text-13 text-ink-muted">{locations.data!.find((l) => l.id === r.locationId)?.name}</span>
                        {!r.isActive && <Chip tone="pink">Off</Chip>}
                        <RowAction label={`Rename ${r.name}`} onClick={() => setEditing({ kind: 'resource', type: t, resource: r })}>
                          Rename
                        </RowAction>
                        <RowAction label={`Turn ${r.isActive ? 'off' : 'on'} ${r.name}`} disabled={toggle.isPending} onClick={() => toggle.mutate({ kind: 'resource', id: r.id, isActive: !r.isActive })}>
                          {r.isActive ? 'Turn off' : 'Turn on'}
                        </RowAction>
                      </li>
                    ))}
                  </ul>
                  <Button variant="secondary" size="sm" className="mt-3" onClick={() => setEditing({ kind: 'resource', type: t, resource: null })}>
                    <Plus className="size-4" aria-hidden /> Add {t.name.toLowerCase()}
                  </Button>
                </Section>
              )
            })}
          </div>
        )}
      </Loaded>
      {editing?.kind === 'type' && <TypeDialog type={editing.type} onClose={() => setEditing(null)} />}
      {editing?.kind === 'resource' && <ResourceDialog type={editing.type} resource={editing.resource} locations={(locations.data ?? []).filter((l) => l.isActive)} onClose={() => setEditing(null)} />}
    </>
  )
}

function TypeDialog({ type, onClose }: { type: ResourceTypeView | null; onClose: () => void }) {
  const [name, setName] = useState(type?.name ?? '')
  const save = useSave(() => (type ? catalogApi.updateResourceType(type.id, { name }) : catalogApi.createResourceType(name)))
  return (
    <FormDialog title={type ? `Rename ${type.name}` : 'Add a type of resource'} submitLabel="Save" disabled={!name.trim()} onSubmit={() => save.mutateAsync(undefined)} onClose={onClose}>
      <Field label="Name" hint="The kind of thing, not one of them: “Treatment room”, not “Room 2”.">
        {(a11y) => <Input {...a11y} autoFocus value={name} maxLength={100} onChange={(e) => setName(e.target.value)} />}
      </Field>
    </FormDialog>
  )
}

function ResourceDialog({ type, resource, locations, onClose }: { type: ResourceTypeView; resource: ResourceView | null; locations: LocationView[]; onClose: () => void }) {
  const [name, setName] = useState(resource?.name ?? '')
  const [locationId, setLocationId] = useState(locations[0]?.id ?? '')
  const save = useSave(() => (resource ? catalogApi.updateResource(resource.id, { name }) : catalogApi.createResource({ name, resourceTypeId: type.id, locationId })))
  return (
    <FormDialog
      title={resource ? `Rename ${resource.name}` : `Add ${type.name.toLowerCase()}`}
      submitLabel="Save"
      disabled={!name.trim() || (!resource && !locationId)}
      onSubmit={() => save.mutateAsync(undefined)}
      onClose={onClose}
    >
      <Field label="Name">{(a11y) => <Input {...a11y} autoFocus placeholder={`${type.name} 1`} value={name} maxLength={100} onChange={(e) => setName(e.target.value)} />}</Field>
      {!resource && (
        <Field label="Location" hint="It can't be moved later. Turn it off and add it at the other place instead.">
          {(a11y) => (
            <Select {...a11y} value={locationId} onChange={(e) => setLocationId(e.target.value)}>
              {locations.map((l) => (
                <option key={l.id} value={l.id}>
                  {l.name}
                </option>
              ))}
            </Select>
          )}
        </Field>
      )}
    </FormDialog>
  )
}
