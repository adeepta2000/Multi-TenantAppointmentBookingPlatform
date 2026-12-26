import { describe, expect, it } from 'vitest'
import { hostRules, tenantHost } from './hosts'

const production = hostRules({ BOOKING_ROOT_DOMAIN: 'slotly.app', BOOKING_PLATFORM_HOSTS: 'app.slotly.io, admin.slotly.io' })
const local = { ...production, localRootDomain: 'localhost' }

describe('tenantHost', () => {
  it.each([
    ['nadia.slotly.app', 'nadia.slotly.app'],
    ['Nadia.Slotly.App:443', 'nadia.slotly.app'],
    ['nadia.slotly.app.', 'nadia.slotly.app'],
    ['booking.nadiasalon.com', 'booking.nadiasalon.com'],
    ['nadiasalon.com:3000', 'nadiasalon.com'],
  ])('resolves %s to %s', (host, expected) => expect(tenantHost(host, production)).toBe(expected))

  it.each([
    null,
    '',
    'slotly.app',
    'app.slotly.io',
    'a.b.slotly.app', // nobody owns a nested subdomain
    'xn--nadia.slotly.app', // look-alike hosts: the API bans "--" too
    '-nadia.slotly.app',
    'localhost',
    '127.0.0.1:3000',
    '[::1]:3000',
    'evil.com/../nadia.slotly.app',
    'nadia.slotly.app@evil.com',
  ])('refuses %s', (host) => expect(tenantHost(host, production)).toBeNull())

  it('maps {slug}.localhost to the real subdomain only when local development is switched on', () => {
    expect(tenantHost('nadia.localhost:3000', local)).toBe('nadia.slotly.app')
    expect(tenantHost('localhost:3000', local)).toBeNull()
    // Without the switch it is just an unknown domain, which the API answers with 404.
    expect(tenantHost('nadia.localhost:3000', production)).toBe('nadia.localhost')
  })
})
