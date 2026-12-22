import { afterEach, describe, expect, it, vi } from 'vitest'
import { browserPasskeys } from './passkeys'
import { isIpAddress } from './secureContext'

describe('isIpAddress', () => {
  it.each(['10.0.0.35', '192.168.1.2', '127.0.0.1', '[fe80::1]', '[::1]', '[2001:db8::1]'])('%s is an address', (host) => {
    expect(isIpAddress(host)).toBe(true)
  })

  it.each(['marshal.example', 'localhost', 'marshal.local', 'a1.b2.c3.d4', '10.0.0', '10.0.0.256.1', '1e3.example'])('%s is a name', (host) => {
    expect(isIpAddress(host)).toBe(false)
  })
})

describe('browserPasskeys.supported', () => {
  afterEach(() => vi.unstubAllGlobals())

  function browser(hostname: string) {
    vi.stubGlobal('PublicKeyCredential', { parseRequestOptionsFromJSON: () => ({}) })
    vi.stubGlobal('location', { hostname })
  }

  it('is true on a domain name', () => {
    browser('marshal.example')
    expect(browserPasskeys.supported()).toBe(true)
  })

  it('is true on localhost', () => {
    browser('localhost')
    expect(browserPasskeys.supported()).toBe(true)
  })

  it.each(['10.0.0.35', '[fe80::1]'])('is false on the address %s, where a passkey cannot be bound to the page', (host) => {
    browser(host)
    expect(browserPasskeys.supported()).toBe(false)
  })

  it('is false without the WebAuthn helpers', () => {
    vi.stubGlobal('PublicKeyCredential', undefined)
    vi.stubGlobal('location', { hostname: 'marshal.example' })
    expect(browserPasskeys.supported()).toBe(false)
  })
})
