import { create } from 'zustand'
import { persist } from 'zustand/middleware'
import type { HoursRow, ServiceDraft } from './api'

export const STEPS = [
  { id: 'business', path: '/onboarding/business', title: 'Your business' },
  { id: 'hours', path: '/onboarding/hours', title: 'Opening hours' },
  { id: 'service', path: '/onboarding/service', title: 'First service' },
  { id: 'staff', path: '/onboarding/staff', title: 'Your team' },
  { id: 'live', path: '/onboarding/live', title: 'Go live' },
] as const

export type StepId = (typeof STEPS)[number]['id']
export type StepStatus = 'done' | 'skipped'

/**
 * What the owner entered in steps 2-4. PHASE 3: while hours, service and staff saves are stubs (see
 * api.ts), the step 5 preview overlays these drafts on the server's data so it shows what the owner
 * chose. Once the saves are real the server data already matches and the overlay can go.
 */
export interface OnboardingDrafts {
  hours?: HoursRow[]
  service?: { id: string; draft: ServiceDraft }
  staff?: string[]
}

interface TenantProgress {
  steps: Partial<Record<StepId, StepStatus>>
  finished: boolean
  drafts?: OnboardingDrafts
}

interface OnboardingState {
  /** Keyed by tenant public id: two businesses in one browser never share progress. */
  byTenant: Record<string, TenantProgress>
  mark(tenantId: string, step: StepId, status: StepStatus): void
  finish(tenantId: string): void
  saveDraft(tenantId: string, drafts: OnboardingDrafts): void
}

/**
 * Onboarding progress, per tenant, in this browser. There is no server-side "onboarding complete" flag
 * yet; when one exists this store becomes a cache of it.
 */
export const useOnboarding = create<OnboardingState>()(
  persist(
    (set) => ({
      byTenant: {},
      mark: (tenantId, step, status) =>
        set((s) => {
          const current = s.byTenant[tenantId] ?? { steps: {}, finished: false }
          return { byTenant: { ...s.byTenant, [tenantId]: { ...current, steps: { ...current.steps, [step]: status } } } }
        }),
      finish: (tenantId) =>
        set((s) => {
          const current = s.byTenant[tenantId] ?? { steps: {}, finished: false }
          return { byTenant: { ...s.byTenant, [tenantId]: { ...current, finished: true } } }
        }),
      saveDraft: (tenantId, drafts) =>
        set((s) => {
          const current = s.byTenant[tenantId] ?? { steps: {}, finished: false }
          return { byTenant: { ...s.byTenant, [tenantId]: { ...current, drafts: { ...current.drafts, ...drafts } } } }
        }),
    }),
    { name: 'slotly:onboarding', version: 1 },
  ),
)

export function progressFor(tenantId: string | undefined): TenantProgress {
  return (tenantId && useOnboarding.getState().byTenant[tenantId]) || { steps: {}, finished: false }
}

/** The first step not yet done or skipped, after signup (step 1 is always done for a signed-in owner). */
export function nextStep(progress: TenantProgress): (typeof STEPS)[number] {
  return STEPS.slice(1).find((s) => !progress.steps[s.id]) ?? STEPS[STEPS.length - 1]!
}
