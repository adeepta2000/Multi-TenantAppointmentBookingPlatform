import { useState } from 'react'
import { createFileRoute } from '@tanstack/react-router'
import { useQuery } from '@tanstack/react-query'
import { FolderOpen, Plus } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { Card, Chip, PageHeader } from '@/components/ui/card'
import { FormDialog } from '@/components/ui/dialog'
import { Alert } from '@/components/ui/feedback'
import { Field, Input } from '@/components/ui/form'
import { catalogApi } from '@/lib/api/endpoints'
import type { CategoryView } from '@/lib/api/types'
import { plural } from '@/lib/format'
import { categoriesQuery, servicesQuery } from '@/lib/queries'
import { ServicesNav } from '@/features/services/services-nav'
import { errorText } from '@/features/setup/draft'
import { swapOrder } from '@/features/setup/order'
import { Empty, Loaded, MoveButtons, RowAction } from '@/features/setup/parts'
import { useBusiness, useSave } from '@/features/setup/use-business'

/** Screen 34. */
export const Route = createFileRoute('/_app/services/categories')({ component: CategoriesPage })

function CategoriesPage() {
  const { tenantId } = useBusiness()
  const categories = useQuery(categoriesQuery(tenantId))
  const services = useQuery(servicesQuery(tenantId))
  const [editing, setEditing] = useState<CategoryView | 'new' | null>(null)
  const change = useSave((rows: { id: string; displayOrder?: number; isActive?: boolean }[]) =>
    Promise.all(rows.map(({ id, ...body }) => catalogApi.updateCategory(id, body))),
  )
  const all = categories.data ?? []

  return (
    <>
      <PageHeader
        title="Service categories"
        subtitle="The headings your services sit under on the booking page, in this order. An archived one can't be picked for a service."
        actions={
          <Button onClick={() => setEditing('new')}>
            <Plus className="size-4" aria-hidden /> Add category
          </Button>
        }
      />
      <ServicesNav />
      {change.error && (
        <Alert tone="error" className="mb-5">
          {errorText(change.error)}
        </Alert>
      )}
      <Loaded queries={[categories, services]} what="your categories">
        {() => (
          <Card className="max-w-3xl">
            {all.length === 0 ? (
              <Empty icon={FolderOpen} title="No categories">
                A short list of services doesn't need any.
              </Empty>
            ) : (
              <ul className="divide-y divide-rule">
                {all.map((c, i) => (
                  <li key={c.id} className="flex items-center gap-3 px-6 py-3">
                    <MoveButtons
                      name={c.name}
                      busy={change.isPending}
                      onUp={i > 0 ? () => change.mutate(swapOrder(all, c.id, all[i - 1]!.id)) : undefined}
                      onDown={i < all.length - 1 ? () => change.mutate(swapOrder(all, c.id, all[i + 1]!.id)) : undefined}
                    />
                    <div className="min-w-0 flex-1">
                      <p className="truncate text-14 font-semibold text-ink">{c.name}</p>
                      <p className="text-12 text-ink-muted">{plural(services.data!.filter((s) => s.categoryId === c.id).length, 'service')}</p>
                    </div>
                    {!c.isActive && <Chip tone="pink">Archived</Chip>}
                    <RowAction label={`Rename ${c.name}`} onClick={() => setEditing(c)}>
                      Rename
                    </RowAction>
                    <RowAction label={`${c.isActive ? 'Archive' : 'Restore'} ${c.name}`} disabled={change.isPending} onClick={() => change.mutate([{ id: c.id, isActive: !c.isActive }])}>
                      {c.isActive ? 'Archive' : 'Restore'}
                    </RowAction>
                  </li>
                ))}
              </ul>
            )}
          </Card>
        )}
      </Loaded>
      {editing && <CategoryDialog category={editing === 'new' ? null : editing} nextOrder={all.length} onClose={() => setEditing(null)} />}
    </>
  )
}

function CategoryDialog({ category, nextOrder, onClose }: { category: CategoryView | null; nextOrder: number; onClose: () => void }) {
  const [name, setName] = useState(category?.name ?? '')
  const save = useSave(() => (category ? catalogApi.updateCategory(category.id, { name }) : catalogApi.createCategory({ name, displayOrder: nextOrder })))
  return (
    <FormDialog title={category ? 'Rename category' : 'Add category'} submitLabel="Save" disabled={!name.trim()} onSubmit={() => save.mutateAsync(undefined)} onClose={onClose}>
      <Field label="Name">{(a11y) => <Input {...a11y} autoFocus value={name} maxLength={100} onChange={(e) => setName(e.target.value)} />}</Field>
    </FormDialog>
  )
}
