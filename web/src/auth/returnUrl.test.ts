import { describe, expect, it } from 'vitest'
import { returnUrl } from './returnUrl'

describe('returnUrl', () => {
  it('keeps a path on this origin', () => {
    expect(returnUrl({ returnUrl: '/tasks/1?tab=runs#step-2' })).toBe('/tasks/1?tab=runs#step-2')
  })

  it.each(['https://evil.example', '//evil.example', '/\t/evil.example', '/\n/evil.example', '/a\\b', '/a\u007f'])('replaces %j with the start page', (value) => {
    expect(returnUrl({ returnUrl: value })).toBe('/')
  })
})
