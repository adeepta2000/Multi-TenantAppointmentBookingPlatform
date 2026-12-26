import { useState } from 'react'
import { createFileRoute, Link } from '@tanstack/react-router'
import { useQuery } from '@tanstack/react-query'
import { Plus, Scissors } from 'lucide-react'
import { Card, Chip, PageHeader } from '@/components/ui/card'
import { Alert } from '@/components/ui/feedback'
import { CheckField } from '@/components/ui/form'
import { cn } from '@/lib/cn'
import { catalogApi } from '@/lib/api/endpoints'
import { DepositType, type ServiceView } from '@/lib/api/types'
import { formatMinutes, plural } from '@/lib/format'
import { categoriesQuery, locationsQuery, servicesQuery } from '@/lib/queries'
import { ServicesNav } from '@/features/services/services-nav'
import { errorText } from '@/features/setup/draft'
import { swapOrder } from '@/features/setup/order'
import { Empty, Loaded, MoveButtons } from '@/features/setup/parts'
import { useBusiness, useSave } from '@/features/setup/use-business'

/** Screen 32: every service, grouped as customers see them. */
export const Route = createFileRoute('/_app/services/')({ component: ServicesPage })

function ServicesPage() {
  const { tenantId, money } = useBusiness()
  const services = useQuery(servicesQuery(tenantId))
  const categories = useQuery(categoriesQuery(tenantId))
  const locations = useQuery(locationsQuery(tenantId))
  const [showInactive, setShowInactive] = useState(false)
  const reorder = useSave((rows: { id: string; displayOrder: number }[]) => Promise.all(rows.map((r) => catalogApi.updateService(r.id, { displayOrder: r.displayOrder }))))

  const all = services.data ?? []
  const inactive = all.filter((s) => !s.isActive).length
  const shown = all.filter((s) => s.isActive || showInactive)
  const groups = [
    ...(categories.data ?? []).map((c) => ({ id: c.id, name: c.name, archived: !c.isActive, items: shown.filter((s) => s.categoryId === c.id) })),
    { id: 'none', name: 'No category', archived: false, items: shown.filter((s) => s.categoryId === null) },
  ].filter((g) => g.items.length > 0)

  return (
    <>
      <PageHeader
        title="Services"
        subtitle="What customers can book, with the real time each booking takes."
        actions={
          <Link to="/services/new" className="inline-flex h-10 items-center gap-2 rounded-control bg-primary px-4 text-14 font-semibold shadow-button hover:brightness-110">
            <Plus className="size-4" aria-hidden /> Add service
          </Link>
        }
      />
      <div className="flex items-center justify-between">
        <ServicesNav />
        {inactive > 0 && <CheckField className="mb-5" label={`Show ${inactive} not offered`} checked={showInactive} onChange={(e) => setShowInactive(e.target.checked)} />}
      </div>
      {reorder.error && (
        <Alert tone="error" className="mb-5">
          {errorText(reorder.error)}
        </Alert>
      )}

      <Loaded queries={[services, categories, locations]} what="your services">
        {() =>
          groups.length === 0 ? (
            <Card>
              <Empty icon={Scissors} title="No services yet">
                Add the first thing customers can book.
              </Empty>
            </Card>
          ) : (
            <div className="flex flex-col gap-5">
              {groups.map((group) => (
                <Card key={group.id} className="overflow-hidden">
                  <h2 className="flex items-center gap-2 px-6 pt-5 pb-3 font-display text-18 font-semibold text-ink">
                    {group.name}
                    {group.archived && <Chip tone="pink">Archived category</Chip>}
                  </h2>
                  <table className="w-full table-fixed text-left text-14">
                    <thead className="sr-only">
                      <tr>
                        <th>Service</th>
                        <th>Time</th>
                        <th>Price</th>
                        <th>Order</th>
                      </tr>
                    </thead>
                    <tbody>
                      {group.items.map((s, i) => (
                        <tr key={s.id} className="border-t border-rule hover:bg-canvas">
                          <td className="py-3 pl-6">
                            <div className="flex items-center gap-3">
                              <span aria-hidden className="h-9 w-1.5 shrink-0 rounded-pill" style={{ backgroundColor: s.colorHex }} />
                              <div className="min-w-0">
                                <Link to="/services/$serviceId" params={{ serviceId: s.id }} className={cn('font-semibold hover:underline', s.isActive ? 'text-ink' : 'text-ink-muted')}>
                                  {s.name}
                                </Link>
                                <Facts service={s} locationCount={locations.data!.length} />
                              </div>
                            </div>
                          </td>
                          <td className="num w-60 py-3 text-ink">
                            <Time service={s} />
                          </td>
                          <td className="num w-36 py-3 text-ink">
                            {priceText(s, money)}
                            {s.depositType !== DepositType.None && (
                              <span className="block text-12 text-ink-muted">{s.depositType === DepositType.Fixed ? money(s.depositValue) : `${s.depositValue}%`} deposit</span>
                            )}
                          </td>
                          <td className="w-24 py-3 pr-4 text-right">
                            <MoveButtons
                              name={s.name}
                              busy={reorder.isPending}
                              onUp={i > 0 ? () => reorder.mutate(swapOrder(all, s.id, group.items[i - 1]!.id)) : undefined}
                              onDown={i < group.items.length - 1 ? () => reorder.mutate(swapOrder(all, s.id, group.items[i + 1]!.id)) : undefined}
                            />
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </Card>
              ))}
            </div>
          )
        }
      </Loaded>
    </>
  )
}

const activeVariants = (s: ServiceView) => s.variants.filter((v) => v.isActive)

/** "45 min" and, when there are buffers, the block it really takes. */
function Time({ service: s }: { service: ServiceView }) {
  const lengths = activeVariants(s).map((v) => v.durationMinutes)
  if (lengths.length === 0) lengths.push(s.durationMinutes)
  const buffers = s.bufferBeforeMinutes + s.bufferAfterMinutes
  const range = (extra: number) => [...new Set([Math.min(...lengths), Math.max(...lengths)])].map((m) => formatMinutes(m + extra)).join(' to ')
  return (
    <>
      {range(0)}
      {buffers > 0 && <span className="block text-12 text-ink-muted">{range(buffers)} with buffers</span>}
    </>
  )
}

function priceText(s: ServiceView, money: (n: number) => string): string {
  const prices = activeVariants(s).map((v) => v.price)
  if (prices.length === 0) return s.price === 0 ? 'Free' : money(s.price)
  const [low, high] = [Math.min(...prices), Math.max(...prices)]
  return low === high ? money(low) : `${money(low)} to ${money(high)}`
}

function Facts({ service: s, locationCount }: { service: ServiceView; locationCount: number }) {
  const facts = [
    !s.isActive && 'Not offered',
    s.isActive && !s.isBookableOnline && 'Phone only',
    s.capacity > 1 && `Group of ${s.capacity}`,
    activeVariants(s).length > 0 && plural(activeVariants(s).length, 'option'),
    locationCount > 1 && s.locationIds.length < locationCount && (s.locationIds.length === 0 ? 'No location' : `${s.locationIds.length} of ${locationCount} locations`),
    s.resourceTypes.length > 0 && `Needs ${s.resourceTypes.map((r) => (r.quantity > 1 ? `${r.quantity} × ${r.name}` : r.name)).join(', ')}`,
  ].filter(Boolean)
  return facts.length > 0 ? <p className="truncate text-12 text-ink-muted">{facts.join(' · ')}</p> : null
}
