import { Field, Input } from '@/components/ui/form'

const ROOT = import.meta.env.VITE_BOOKING_ROOT_DOMAIN ?? 'slotly.app'

/**
 * Which business to sign in to. Accounts are per tenant (the same email can hold accounts at two
 * businesses), so the email alone does not say which one; the booking address does.
 */
export function BusinessField({ value, onChange, error }: { value: string; onChange: (v: string) => void; error?: string | null }) {
  return (
    <Field label="Business address" hint={`The address of your booking page: yourbusiness.${ROOT}`} error={error}>
      {(a11y) => (
        <div className="relative">
          <Input
            {...a11y}
            name="business"
            autoComplete="organization"
            autoCapitalize="none"
            spellCheck={false}
            required
            value={value}
            onChange={(e) => onChange(normaliseBusiness(e.target.value))}
            placeholder="nadia-salon"
            className="pr-28"
          />
          <span className="pointer-events-none absolute inset-y-0 right-3.5 flex items-center text-13 text-ink-muted">.{ROOT}</span>
        </div>
      )}
    </Field>
  )
}

/** Accepts a pasted URL ("https://nadia.slotly.app/") as well as the bare slug. */
export function normaliseBusiness(input: string): string {
  let v = input.trim().toLowerCase().replace(/^https?:\/\//, '')
  const suffix = `.${ROOT}`
  const at = v.indexOf(suffix)
  if (at > 0) v = v.slice(0, at)
  return v.replace(/[^a-z0-9-]/g, '')
}
