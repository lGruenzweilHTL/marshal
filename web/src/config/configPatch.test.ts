import { describe, expect, it } from 'vitest'
import { diffValues, type ConfigValueSource, formatPath, parsePath, sourceFor } from './configPatch'

describe('config patch paths', () => {
  it('formats and parses keys with dots and indexes', () => {
    expect(formatPath(['satellites', 'assist_satellite.kitchen', 'verbosity'])).toBe('satellites.assist_satellite\\.kitchen.verbosity')
    expect(formatPath(['rules', 2, 'tier'])).toBe('rules[2].tier')
    expect(parsePath('rules[2].tier')).toEqual(['rules', 2, 'tier'])
    expect(parsePath('a\\.b.c')).toEqual(['a.b', 'c'])
  })
})

describe('diffValues', () => {
  it('is empty for equal values', () => {
    expect(diffValues({ a: 1, b: [1, { c: 'x' }] }, { a: 1, b: [1, { c: 'x' }] })).toEqual([])
  })

  it('adds keys to an existing mapping and removes cleared ones', () => {
    expect(diffValues({ a: 1, b: 'x' }, { a: 1, c: 'y' })).toEqual([
      { op: 'remove', path: 'b', key: null, value: null },
      { op: 'add', path: '', key: 'c', value: 'y' },
    ])
  })

  it('treats a missing root as an empty mapping', () => {
    expect(diffValues(null, { a: 'x' })).toEqual([{ op: 'add', path: '', key: 'a', value: 'x' }])
  })
})

describe('sourceFor', () => {
  const sources: ConfigValueSource[] = [
    { key: 'ha:url', origin: 'variable', variable: 'MARSHAL__HA__URL' },
    { key: 'Http:pathBase', origin: 'file', variable: null },
  ]
  it('matches case-insensitively and by ancestors', () => {
    expect(sourceFor(sources, ['ha', 'url'])).toMatchObject({ origin: 'variable', locked: true })
    expect(sourceFor(sources, ['http', 'pathbase'])).toMatchObject({ origin: 'file', locked: false })
    expect(sourceFor(sources, ['ha', 'url', 'x'])).toMatchObject({ locked: true })
    expect(sourceFor(sources, ['ha', 'other'])).toBeNull()
  })
})
