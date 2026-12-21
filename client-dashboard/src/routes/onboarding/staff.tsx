import { useState } from 'react'
import { createFileRoute, useNavigate } from '@tanstack/react-router'
import { useQuery } from '@tanstack/react-query'
import { Plus, Trash2, User, Users } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { CopyField } from '@/components/ui/copy-field'
import { Field, Input } from '@/components/ui/form'
import { Alert, NotWiredYet } from '@/components/ui/feedback'
import { cn } from '@/lib/cn'
import { ApiError } from '@/lib/api/client'
import { teamApi } from '@/lib/api/endpoints'
import type { InvitationIssued } from '@/lib/api/types'
import { useSession } from '@/lib/auth/session'
import { rolesQuery } from '@/lib/queries'
import { createStaffMember } from '@/features/onboarding/api'
import { requireOnboardingAccess } from '@/features/onboarding/guard'
import { useOnboarding } from '@/features/onboarding/store'
import { WizardStep } from '@/features/onboarding/wizard'

/**
 * Step 4 (screen 16, first half): add staff, or "it's just me". The owner is already a bookable staff
 * member (provisioning made them one), so "just me" needs no call at all.
 */
export const Route = createFileRoute('/onboarding/staff')({
  beforeLoad: ({ location }) => requireOnboardingAccess(location),
  component: StaffStep,
})

interface Row {
  key: number
  name: string
  email: string
}

type Outcome = { name: string; invitation?: InvitationIssued; inviteError?: string }

function StaffStep() {
  const navigate = useNavigate()
  const tenantId = useSession((s) => s.tenant!.id)
  const slug = useSession((s) => s.tenant?.slug)
  const { mark, saveDraft } = useOnboarding()
  const roles = useQuery(rolesQuery(tenantId))

  const [mode, setMode] = useState<'solo' | 'team'>('solo')
  const [rows, setRows] = useState<Row[]>([{ key: 1, name: '', email: '' }])
  const [touched, setTouched] = useState(false)
  const [submitting, setSubmitting] = useState(false)
  const [outcomes, setOutcomes] = useState<Outcome[] | null>(null)

  const staffRoleId = roles.data?.find((r) => r.isSystem && r.name === 'Staff')?.id
  const filled = rows.filter((r) => r.name.trim() || r.email.trim())
  const rowError = (r: Row) => {
    if (!r.name.trim() && r.email.trim()) return 'Add their name too.'
    if (r.email.trim() && !/^\S+@\S+\.\S+$/.test(r.email.trim())) return 'That email does not look right.'
    return null
  }

  async function submit() {
    if (outcomes) {
      await navigate({ to: '/onboarding/live' })
      return
    }

    if (mode === 'solo') {
      mark(tenantId, 'staff', 'done')
      await navigate({ to: '/onboarding/live' })
      return
    }

    setTouched(true)
    if (filled.length === 0 || filled.some(rowError)) return

    setSubmitting(true)
    const results: Outcome[] = []
    for (const r of filled) {
      const name = r.name.trim()
      await createStaffMember(name) // PHASE 3: stub
      const outcome: Outcome = { name }
      if (r.email.trim()) {
        try {
          // Real: a login for this person, in the Staff role (FR-9.6: they see only their own calendar).
          outcome.invitation = await teamApi.invite(r.email.trim(), staffRoleId)
        } catch (err) {
          outcome.inviteError = err instanceof ApiError ? err.userMessage : 'The invitation could not be created.'
        }
      }
      results.push(outcome)
    }
    saveDraft(tenantId, { staff: results.map((o) => o.name) })
    mark(tenantId, 'staff', 'done')
    setSubmitting(false)

    // Invitation email arrives with notifications (phase 8). Until then, show the links to share.
    if (results.some((o) => o.invitation || o.inviteError)) {
      setOutcomes(results)
    } else {
      await navigate({ to: '/onboarding/live' })
    }
  }

  if (outcomes) {
    return (
      <WizardStep step="staff" title="Send your team their invitations" subtitle="Each link works once and expires in a few days. Send it by WhatsApp or text." onSubmit={submit} allowSkip={false}>
        <ul className="flex flex-col gap-4">
          {outcomes.map((o) => (
            <li key={o.name}>
              <p className="mb-1.5 text-14 font-semibold text-ink">{o.name}</p>
              {o.invitation && (
                <CopyField
                  value={`${window.location.origin}/accept-invitation?token=${encodeURIComponent(o.invitation.token)}${slug ? `&business=${encodeURIComponent(slug)}` : ''}`}
                  label={`Invitation link for ${o.name}`}
                />
              )}
              {o.inviteError && <Alert tone="error">{o.inviteError}</Alert>}
              {!o.invitation && !o.inviteError && <p className="text-13 text-ink-muted">Bookable, without a login.</p>}
            </li>
          ))}
        </ul>
      </WizardStep>
    )
  }

  return (
    <WizardStep
      step="staff"
      title="Who takes bookings?"
      subtitle="Customers can choose who they book with. You can add more people and their schedules later."
      onSubmit={submit}
      submitting={submitting}
    >
      <div className="flex flex-col gap-6">
        <div className="grid gap-3 sm:grid-cols-2" role="radiogroup" aria-label="Who takes bookings">
          <ChoiceCard selected={mode === 'solo'} onSelect={() => setMode('solo')} icon={User} title="It's just me" body="Customers book with you. You're already set up." />
          <ChoiceCard selected={mode === 'team'} onSelect={() => setMode('team')} icon={Users} title="I have a team" body="Add the people customers can book with." />
        </div>

        {mode === 'team' && (
          <fieldset className="flex flex-col gap-3">
            <legend className="mb-1 text-13 font-semibold text-ink">Team members</legend>
            {rows.map((r, i) => {
              const err = touched ? rowError(r) : null
              return (
                <div key={r.key} className="grid grid-cols-[1fr_1fr_auto] items-start gap-3">
                  <Field label={<span className="sr-only">Name {i + 1}</span>} error={err}>
                    {(a11y) => (
                      <Input {...a11y} placeholder="Name" value={r.name} onChange={(e) => setRows((rs) => rs.map((x) => (x.key === r.key ? { ...x, name: e.target.value } : x)))} />
                    )}
                  </Field>
                  <Field label={<span className="sr-only">Email {i + 1}</span>}>
                    {(a11y) => (
                      <Input
                        {...a11y}
                        type="email"
                        placeholder="Email (optional, for a login)"
                        value={r.email}
                        onChange={(e) => setRows((rs) => rs.map((x) => (x.key === r.key ? { ...x, email: e.target.value } : x)))}
                      />
                    )}
                  </Field>
                  <button
                    type="button"
                    onClick={() => setRows((rs) => (rs.length > 1 ? rs.filter((x) => x.key !== r.key) : [{ key: r.key, name: '', email: '' }]))}
                    className="mt-1.5 grid size-10 place-items-center rounded-control text-ink-muted hover:bg-pink-soft hover:text-pink-soft-ink"
                    aria-label={`Remove team member ${i + 1}`}
                  >
                    <Trash2 className="size-4" aria-hidden />
                  </button>
                </div>
              )
            })}
            {touched && filled.length === 0 && <p className="text-12 font-medium text-status-noshow">Add at least one person, or choose "It's just me".</p>}
            <Button variant="ghost" className="self-start" onClick={() => setRows((rs) => [...rs, { key: Math.max(...rs.map((x) => x.key)) + 1, name: '', email: '' }])}>
              <Plus className="size-4" aria-hidden /> Add another
            </Button>
            <p className="text-12 text-ink-muted">
              With an email, they get a login that shows only their own calendar and customers. Without one, they're bookable but can't sign in.
            </p>
          </fieldset>
        )}

        {mode === 'team' && (
          <NotWiredYet phase={3}>Invitations are real (POST /api/invitations). Creating the bookable staff member needs POST /api/staff.</NotWiredYet>
        )}
      </div>
    </WizardStep>
  )
}

function ChoiceCard({ selected, onSelect, icon: Icon, title, body }: { selected: boolean; onSelect: () => void; icon: typeof User; title: string; body: string }) {
  return (
    <label className={cn('flex cursor-pointer gap-3 rounded-control border-2 p-4 transition-colors', selected ? 'border-primary-solid bg-violet-soft' : 'border-rule bg-surface hover:border-primary-solid/40')}>
      <input type="radio" name="staff-mode" className="sr-only" checked={selected} onChange={onSelect} />
      <span className={cn('grid size-10 shrink-0 place-items-center rounded-control', selected ? 'bg-primary' : 'bg-violet-soft text-violet-soft-ink')}>
        <Icon className="size-5" aria-hidden />
      </span>
      <span>
        <span className="block text-14 font-semibold text-ink">{title}</span>
        <span className="block text-13 text-ink-muted">{body}</span>
      </span>
    </label>
  )
}
