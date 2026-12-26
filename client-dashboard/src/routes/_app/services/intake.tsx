import { useState } from 'react'
import { createFileRoute } from '@tanstack/react-router'
import { useQuery } from '@tanstack/react-query'
import { ClipboardList, Plus } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { Card, Chip, PageHeader } from '@/components/ui/card'
import { ConfirmDialog, FormDialog } from '@/components/ui/dialog'
import { Alert } from '@/components/ui/feedback'
import { CheckField, Field, Input, Select, Textarea } from '@/components/ui/form'
import { catalogApi } from '@/lib/api/endpoints'
import { CustomFieldType, type CustomFieldView, type ServiceView } from '@/lib/api/types'
import { customFieldsQuery, servicesQuery } from '@/lib/queries'
import { ServicesNav } from '@/features/services/services-nav'
import { errorText } from '@/features/setup/draft'
import { swapOrder } from '@/features/setup/order'
import { Empty, Loaded, MoveButtons, RowAction } from '@/features/setup/parts'
import { useBusiness, useSave } from '@/features/setup/use-business'

/** Screen 44: extra questions on the booking form (FR-5.3). */
export const Route = createFileRoute('/_app/services/intake')({ component: IntakePage })

const TYPE_NAMES: Record<CustomFieldType, string> = {
  [CustomFieldType.Text]: 'Text',
  [CustomFieldType.Number]: 'Number',
  [CustomFieldType.Date]: 'Date',
  [CustomFieldType.Select]: 'Choose one',
  [CustomFieldType.Checkbox]: 'Tick box',
}

function IntakePage() {
  const { tenantId } = useBusiness()
  const fields = useQuery(customFieldsQuery(tenantId))
  const services = useQuery(servicesQuery(tenantId))
  const [editing, setEditing] = useState<CustomFieldView | 'new' | null>(null)
  const [removing, setRemoving] = useState<CustomFieldView | null>(null)
  const remove = useSave((id: string) => catalogApi.removeCustomField(id))
  const reorder = useSave((rows: { id: string; displayOrder: number }[]) => Promise.all(rows.map((r) => catalogApi.updateCustomField(r.id, { displayOrder: r.displayOrder }))))
  const all = fields.data ?? []

  return (
    <>
      <PageHeader
        title="Intake questions"
        subtitle="Asked when someone books, in this order. Name and phone are always asked."
        actions={
          <Button onClick={() => setEditing('new')}>
            <Plus className="size-4" aria-hidden /> Add question
          </Button>
        }
      />
      <ServicesNav />
      {reorder.error && (
        <Alert tone="error" className="mb-5">
          {errorText(reorder.error)}
        </Alert>
      )}
      <Loaded queries={[fields, services]} what="your questions">
        {() => (
          <Card className="max-w-3xl">
            {all.length === 0 ? (
              <Empty icon={ClipboardList} title="No extra questions">
                Every question makes booking a little harder, so only ask what you need before the visit, such as allergies.
              </Empty>
            ) : (
              <ul className="divide-y divide-rule">
                {all.map((f, i) => (
                  <li key={f.id} className="flex items-center gap-3 px-6 py-3">
                    <MoveButtons
                      name={f.label}
                      busy={reorder.isPending}
                      onUp={i > 0 ? () => reorder.mutate(swapOrder(all, f.id, all[i - 1]!.id)) : undefined}
                      onDown={i < all.length - 1 ? () => reorder.mutate(swapOrder(all, f.id, all[i + 1]!.id)) : undefined}
                    />
                    <div className="min-w-0 flex-1">
                      <p className="truncate text-14 font-semibold text-ink">{f.label}</p>
                      <p className="truncate text-12 text-ink-muted">
                        {TYPE_NAMES[f.fieldType]}
                        {f.options.length > 0 && `: ${f.options.join(', ')}`} · {f.serviceId ? (services.data!.find((s) => s.id === f.serviceId)?.name ?? 'One service') : 'Every service'}
                      </p>
                    </div>
                    {f.isRequired && <Chip>Required</Chip>}
                    <RowAction label={`Edit ${f.label}`} onClick={() => setEditing(f)}>
                      Edit
                    </RowAction>
                    <RowAction label={`Remove ${f.label}`} onClick={() => setRemoving(f)}>
                      Remove
                    </RowAction>
                  </li>
                ))}
              </ul>
            )}
          </Card>
        )}
      </Loaded>
      {editing && <QuestionDialog field={editing === 'new' ? null : editing} services={(services.data ?? []).filter((s) => s.isActive)} nextOrder={all.length} onClose={() => setEditing(null)} />}
      {removing && (
        <ConfirmDialog title={`Stop asking “${removing.label}”?`} confirmLabel="Remove question" onClose={() => setRemoving(null)} onConfirm={() => remove.mutateAsync(removing.id)}>
          New bookings won't be asked this. Answers customers already gave stay with their bookings.
        </ConfirmDialog>
      )}
    </>
  )
}

function QuestionDialog({ field, services, nextOrder, onClose }: { field: CustomFieldView | null; services: ServiceView[]; nextOrder: number; onClose: () => void }) {
  const [label, setLabel] = useState(field?.label ?? '')
  const [fieldType, setFieldType] = useState<CustomFieldType>(field?.fieldType ?? CustomFieldType.Text)
  const [options, setOptions] = useState(field?.options.join('\n') ?? '')
  const [serviceId, setServiceId] = useState('')
  const [isRequired, setIsRequired] = useState(field?.isRequired ?? false)

  const isSelect = fieldType === CustomFieldType.Select
  const list = options.split('\n').map((o) => o.trim()).filter(Boolean)
  const repeated = new Set(list.map((o) => o.toLowerCase())).size !== list.length
  const save = useSave(() => {
    const body = { label, fieldType, options: isSelect ? list : [], isRequired }
    return field ? catalogApi.updateCustomField(field.id, body) : catalogApi.createCustomField({ ...body, serviceId: serviceId || undefined, displayOrder: nextOrder })
  })

  return (
    <FormDialog
      title={field ? 'Edit question' : 'Add question'}
      submitLabel="Save"
      disabled={!label.trim() || (isSelect && (list.length === 0 || repeated))}
      onSubmit={() => save.mutateAsync(undefined)}
      onClose={onClose}
    >
      <Field label="Question">
        {(a11y) => <Input {...a11y} autoFocus placeholder="Do you have any allergies?" value={label} maxLength={150} onChange={(e) => setLabel(e.target.value)} />}
      </Field>
      <Field label="Answer">
        {(a11y) => (
          <Select {...a11y} value={fieldType} onChange={(e) => setFieldType(Number(e.target.value) as CustomFieldType)}>
            {Object.values(CustomFieldType).map((t) => (
              <option key={t} value={t}>
                {TYPE_NAMES[t]}
              </option>
            ))}
          </Select>
        )}
      </Field>
      {isSelect && (
        <Field label="Choices" hint="One per line." error={repeated ? 'Each choice may appear once.' : null}>
          {(a11y) => <Textarea {...a11y} rows={4} value={options} onChange={(e) => setOptions(e.target.value)} />}
        </Field>
      )}
      {field ? (
        <p className="text-13 text-ink-muted">Asked for {field.serviceId ? (services.find((s) => s.id === field.serviceId)?.name ?? 'one service') : 'every service'}. To change that, remove it and add it again.</p>
      ) : (
        <Field label="Ask for">
          {(a11y) => (
            <Select {...a11y} value={serviceId} onChange={(e) => setServiceId(e.target.value)}>
              <option value="">Every service</option>
              {services.map((s) => (
                <option key={s.id} value={s.id}>
                  {s.name}
                </option>
              ))}
            </Select>
          )}
        </Field>
      )}
      <CheckField label="Required" hint={fieldType === CustomFieldType.Checkbox ? 'They have to tick it to book, as for consent.' : "They can't book without answering."} checked={isRequired} onChange={(e) => setIsRequired(e.target.checked)} />
    </FormDialog>
  )
}
