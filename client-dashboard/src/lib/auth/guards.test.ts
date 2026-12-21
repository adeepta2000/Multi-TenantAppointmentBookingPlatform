import { describe, expect, it } from 'vitest'
import { safeRedirect } from './guards'
import { hasAny, Permission } from './permissions'
import { visibleNavigation } from '@/features/shell/navigation'

describe('safeRedirect (no open redirect after sign-in)', () => {
  it.each([
    ['/calendar?day=2026-12-21', '/calendar?day=2026-12-21'],
    [undefined, '/'],
    ['https://evil.example/', '/'],
    ['//evil.example/', '/'],
    ['/\\evil.example', '/'],
    ['javascript:alert(1)', '/'],
  ])('%s -> %s', (input, expected) => {
    expect(safeRedirect(input)).toBe(expected)
  })
})

describe('permission-filtered navigation', () => {
  it('shows the Staff role only its own calendar and customers (FR-9.6)', () => {
    const staff = [Permission.CalendarViewOwn, Permission.BookingsViewOwn, Permission.CustomersViewOwn]
    const items = visibleNavigation(staff).flatMap((s) => s.items.map((i) => i.label))
    expect(items).toEqual(['Today', 'Calendar', 'Customers'])
  })

  it('drops empty sections', () => {
    expect(visibleNavigation([Permission.BillingManage]).map((s) => s.label)).toEqual(['Business'])
  })

  it('hides billing from an Admin, who lacks billing.manage', () => {
    const admin = Object.values(Permission).filter((p) => p !== Permission.BillingManage)
    const items = visibleNavigation(admin).flatMap((s) => s.items.map((i) => i.label))
    expect(items).not.toContain('Plan & billing')
    expect(items).toContain('Settings')
  })

  it('treats an empty requirement as any signed-in user', () => {
    expect(hasAny([], [])).toBe(true)
    expect(hasAny([], [Permission.ReportsView])).toBe(false)
  })
})
