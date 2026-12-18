import { afterEach, describe, expect, it, vi } from 'vitest'
import { passkeyError } from './passkeyError'

function dom(name: string) {
  return new DOMException('x', name)
}

describe('passkeyError', () => {
  afterEach(() => vi.restoreAllMocks())

  it.each([
    ['NotAllowedError', 'cancelled'],
    ['SecurityError', 'insecure'],
    ['InvalidStateError', 'alreadyRegistered'],
    ['NotSupportedError', 'unsupported'],
  ])('maps %s to %s', (name, kind) => {
    expect(passkeyError(dom(name))).toBe(kind)
  })

  it('keeps unknown failures generic and logs them', () => {
    const log = vi.spyOn(console, 'error').mockImplementation(() => {})
    const error = new Error('boom')

    expect(passkeyError(error)).toBe('failed')
    expect(log).toHaveBeenCalledWith(error)
  })

  it('does not log the mapped ones', () => {
    const log = vi.spyOn(console, 'error').mockImplementation(() => {})

    passkeyError(dom('NotAllowedError'))

    expect(log).not.toHaveBeenCalled()
  })
})
