import { SubNav } from '@/features/setup/parts'

export function StaffNav() {
  return (
    <SubNav
      label="Staff"
      items={[
        { label: 'People', link: { to: '/staff' }, exact: true },
        { label: 'Time off', link: { to: '/staff/time-off' } },
      ]}
    />
  )
}
