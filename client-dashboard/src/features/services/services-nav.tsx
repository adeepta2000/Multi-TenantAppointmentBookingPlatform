import { SubNav } from '@/features/setup/parts'

export function ServicesNav() {
  return (
    <SubNav
      label="Services"
      items={[
        { label: 'Services', link: { to: '/services' }, exact: true },
        { label: 'Categories', link: { to: '/services/categories' } },
        { label: 'Resources', link: { to: '/services/resources' } },
        { label: 'Intake questions', link: { to: '/services/intake' } },
      ]}
    />
  )
}
