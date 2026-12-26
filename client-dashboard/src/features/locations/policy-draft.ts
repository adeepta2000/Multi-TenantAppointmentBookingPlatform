import { FeeType, type AnyStaffStrategy, type PolicyRules, type PolicyView, type SlotMode } from '@/lib/api/types'
import { formatMinutes } from '@/lib/format'
import { parseNumber } from '@/features/services/service-draft'

export const GRANULARITIES = [5, 10, 15, 20, 30, 60]

/** Numbers as typed. Lead time is edited in hours or minutes, whichever reads naturally. */
export interface PolicyDraft {
  lead: string
  leadUnit: 'minutes' | 'hours'
  horizon: string
  hasCutoff: boolean
  cutoff: string
  granularity: number
  slotMode: SlotMode
  freeHours: string
  lateFeeType: FeeType
  lateFee: string
  noShowFee: string
  allowOnlineReschedule: boolean
  anyStaffStrategy: AnyStaffStrategy
}

export function toPolicyDraft(p: PolicyView): PolicyDraft {
  const inHours = p.minLeadTimeMinutes % 60 === 0
  return {
    lead: String(inHours ? p.minLeadTimeMinutes / 60 : p.minLeadTimeMinutes),
    leadUnit: inHours ? 'hours' : 'minutes',
    horizon: String(p.maxHorizonDays),
    hasCutoff: p.sameDayCutoffTime !== null,
    cutoff: p.sameDayCutoffTime ?? '12:00',
    granularity: p.slotGranularityMinutes,
    slotMode: p.slotMode,
    freeHours: String(p.freeCancellationHours),
    lateFeeType: p.lateCancellationFeeType,
    lateFee: p.lateCancellationFeeType === FeeType.None ? '' : String(p.lateCancellationFeeValue),
    noShowFee: String(p.noShowFeeValue),
    allowOnlineReschedule: p.allowOnlineReschedule,
    anyStaffStrategy: p.anyStaffStrategy,
  }
}

const leadMinutes = (d: PolicyDraft) => {
  const n = parseNumber(d.lead)
  return n === null ? null : n * (d.leadUnit === 'hours' ? 60 : 1)
}

export function validatePolicy(d: PolicyDraft): Partial<Record<keyof PolicyDraft, string>> {
  const errors: Partial<Record<keyof PolicyDraft, string>> = {}
  const lead = leadMinutes(d)
  const horizon = parseNumber(d.horizon)
  const free = parseNumber(d.freeHours)
  const late = parseNumber(d.lateFee)
  const noShow = parseNumber(d.noShowFee)
  if (lead === null || !Number.isInteger(lead) || lead < 0 || lead > 10_080) errors.lead = 'Between 0 and 7 days (168 hours).'
  if (horizon === null || !Number.isInteger(horizon) || horizon < 1 || horizon > 730) errors.horizon = 'Between 1 and 730 days.'
  if (d.hasCutoff && !d.cutoff) errors.cutoff = 'Choose a time.'
  if (free === null || !Number.isInteger(free) || free < 0 || free > 720) errors.freeHours = 'Between 0 and 720 hours.'
  if (d.lateFeeType === FeeType.Fixed && !(late !== null && late > 0)) errors.lateFee = 'Enter an amount above 0.'
  if (d.lateFeeType === FeeType.Percentage && !(late !== null && late > 0 && late <= 100)) errors.lateFee = 'Between 1 and 100 percent.'
  if (noShow === null || noShow < 0) errors.noShowFee = 'Enter 0 or more.'
  return errors
}

/** Only for a draft that validates. */
export function toPolicyRules(d: PolicyDraft): PolicyRules {
  return {
    minLeadTimeMinutes: leadMinutes(d)!,
    maxHorizonDays: Number(d.horizon),
    sameDayCutoffTime: d.hasCutoff ? d.cutoff : '', // '' clears it
    slotGranularityMinutes: d.granularity,
    slotMode: d.slotMode,
    freeCancellationHours: Number(d.freeHours),
    lateCancellationFeeType: d.lateFeeType,
    lateCancellationFeeValue: d.lateFeeType === FeeType.None ? 0 : Number(d.lateFee),
    noShowFeeValue: Number(d.noShowFee),
    allowOnlineReschedule: d.allowOnlineReschedule,
    anyStaffStrategy: d.anyStaffStrategy,
  }
}

/** The rules as a customer would live them, so a wrong number is noticed before it is saved. */
export function policyInWords(r: PolicyRules, money: (n: number) => string, time: (t: string) => string): string[] {
  const hours = (n: number) => `${n} ${n === 1 ? 'hour' : 'hours'}`
  const fee = r.lateCancellationFeeType === FeeType.Fixed ? money(r.lateCancellationFeeValue) : `${r.lateCancellationFeeValue}% of the price`
  return [
    `Customers can book ${r.minLeadTimeMinutes === 0 ? 'right up to the start' : `until ${formatMinutes(r.minLeadTimeMinutes)} before`}, and up to ${r.maxHorizonDays} days ahead.`,
    r.sameDayCutoffTime ? `Bookings for the same day close at ${time(r.sameDayCutoffTime)}.` : null,
    r.lateCancellationFeeType === FeeType.None
      ? `There is no fee for cancelling. Deposits are refunded until ${r.freeCancellationHours === 0 ? 'the start' : `${hours(r.freeCancellationHours)} before`}.`
      : r.freeCancellationHours === 0
        ? 'Cancelling is free until the start.'
        : `Cancelling is free until ${hours(r.freeCancellationHours)} before; later it costs ${fee}.`,
    r.noShowFeeValue > 0 ? `Not turning up costs ${money(r.noShowFeeValue)}.` : null,
    r.allowOnlineReschedule ? 'Customers can move a booking themselves.' : 'To move a booking, customers have to contact you.',
  ].filter((line) => line !== null)
}
