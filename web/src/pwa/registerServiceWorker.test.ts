import { afterEach, describe, expect, it, vi } from 'vitest'
import { registerServiceWorker } from './registerServiceWorker'

afterEach(() => vi.restoreAllMocks())

describe('registerServiceWorker', () => {
  it('registers the worker next to the page with the page as its scope', async () => {
    const register = vi.fn().mockResolvedValue({})

    expect(await registerServiceWorker({ register })).toBe('registered')

    expect(register).toHaveBeenCalledWith('./sw.js', { scope: './' })
  })

  it('does nothing in a browser without service workers', async () => {
    expect(await registerServiceWorker(undefined)).toBe('unsupported')
  })

  it('swallows a failed registration on a certificate the browser does not trust', async () => {
    const info = vi.spyOn(console, 'info').mockImplementation(() => {})
    const register = vi
      .fn()
      .mockRejectedValue(new DOMException('Failed to register a ServiceWorker: An SSL certificate error occurred when fetching the script.', 'SecurityError'))

    expect(await registerServiceWorker({ register })).toBe('failed')

    // Not an error, so neither the error banner nor an unhandled rejection shows it; the console names the reason.
    expect(info).toHaveBeenCalledOnce()
    expect(String(info.mock.calls[0]![0])).toContain('SSL certificate')
  })

  it('swallows a registration that throws at once', async () => {
    vi.spyOn(console, 'info').mockImplementation(() => {})
    const register = vi.fn(() => {
      throw new TypeError('bad script URL')
    })

    expect(await registerServiceWorker({ register })).toBe('failed')
  })
})
