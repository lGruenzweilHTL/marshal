import type { Schemas } from '../api/client'

export type PatchOperation = Schemas['ConfigPatchOperation']
export type ConfigValueSource = Schemas['ConfigValueSource']
export type Segment = string | number
export type Json = null | boolean | number | string | Json[] | { [key: string]: Json }

/** The parts of a JSON Schema (with the server's `x-marshal` hint) the form renderer reads. */
export interface FormSchema {
  type?: string | string[]
  enum?: unknown[]
  properties?: Record<string, FormSchema | boolean>
  additionalProperties?: FormSchema | boolean
  items?: FormSchema
  pattern?: string
  minimum?: number
  maximum?: number
  'x-marshal'?: string
}

const escapeKey = (key: string) => key.replace(/\\/g, '\\\\').replace(/\./g, '\\.').replace(/\[/g, '\\[')

/** Writes segments as the patch API's path: `satellites.assist_satellite\.kitchen.verbosity`, `rules[2].tier`. */
export function formatPath(segments: readonly Segment[]): string {
  let path = ''
  for (const segment of segments) {
    if (typeof segment === 'number') path += `[${segment}]`
    else path += (path ? '.' : '') + escapeKey(segment)
  }
  return path
}

/** The inverse of {@link formatPath}. */
export function parsePath(path: string): Segment[] {
  const segments: Segment[] = []
  let key = ''
  for (let index = 0; index < path.length; index++) {
    const char = path[index]!
    if (char === '\\') key += path[++index] ?? ''
    else if (char === '.') {
      if (key) segments.push(key)
      key = ''
    } else if (char === '[') {
      if (key) segments.push(key)
      key = ''
      const end = path.indexOf(']', index)
      segments.push(Number(path.slice(index + 1, end)))
      index = end
    } else key += char
  }
  if (key) segments.push(key)
  return segments
}

const isObject = (value: unknown): value is { [key: string]: Json } => typeof value === 'object' && value !== null && !Array.isArray(value)
const same = (a: unknown, b: unknown) => JSON.stringify(a) === JSON.stringify(b)

/** A value as it goes into the file: empty strings, unset values and `NaN` are dropped from mappings. */
export function clean(value: unknown): Json | undefined {
  if (value === undefined || value === '' || (typeof value === 'number' && Number.isNaN(value))) return undefined
  if (Array.isArray(value)) return value.map((item) => clean(item) ?? '')
  if (isObject(value)) {
    const result: { [key: string]: Json } = {}
    for (const [key, item] of Object.entries(value)) {
      const kept = clean(item)
      if (kept !== undefined && kept !== null) result[key] = kept
    }
    return result
  }
  return value as Json
}

const op = (kind: PatchOperation['op'], path: string, key: string | null = null, value: Json | null = null): PatchOperation => ({ op: kind, path, key, value }) as PatchOperation

function diffNode(before: Json | undefined, after: Json | undefined, path: Segment[], out: PatchOperation[]) {
  if (isObject(before) && isObject(after)) {
    const parent = formatPath(path)
    const removed: PatchOperation[] = []
    for (const key of Object.keys(before)) {
      const next = clean(after[key])
      if (next === undefined || next === null) {
        if (before[key] !== undefined) removed.push(op('remove', formatPath([...path, key])))
      } else diffNode(before[key], next, [...path, key], out)
    }
    out.push(...removed)
    for (const key of Object.keys(after)) {
      if (key in before) continue
      const added = clean(after[key])
      if (added !== undefined && added !== null) out.push(op('add', parent, key, added))
    }
    return
  }
  if (Array.isArray(before) && Array.isArray(after)) {
    const shared = Math.min(before.length, after.length)
    for (let index = 0; index < shared; index++) {
      const item = after[index]!
      if (isObject(before[index]) && isObject(item)) diffNode(before[index], item, [...path, index], out)
      else if (!same(before[index], item)) out.push(op('set', formatPath([...path, index]), null, clean(item) ?? ''))
    }
    for (let index = before.length - 1; index >= after.length; index--) out.push(op('remove', formatPath([...path, index])))
    for (let index = shared; index < after.length; index++) out.push(op('append', formatPath(path), null, clean(after[index]) ?? ''))
    return
  }
  if (!same(before, after)) out.push(op('set', formatPath(path), null, after ?? null))
}

/**
 * The patch operations that turn `before` into `after`: nothing for equal values; `set` for changed values and list
 * items, `remove` for cleared ones, `add` for new keys, `append` for new list items.
 */
export function diffValues(before: unknown, after: unknown): PatchOperation[] {
  const out: PatchOperation[] = []
  const left = (isObject(before) ? before : {}) as Json
  const right = (clean(after) ?? {}) as Json
  diffNode(left, right, [], out)
  return out
}

export interface SourceMatch {
  origin: ConfigValueSource['origin']
  variable: string | null
  /** True when an environment variable sets this key or one above it, so the file cannot change it. */
  locked: boolean
}

/** Where the value at `segments` comes from, matched case-insensitively against colon-separated keys; `null` = a default. */
export function sourceFor(sources: readonly ConfigValueSource[], segments: readonly Segment[]): SourceMatch | null {
  const key = segments.join(':').toLowerCase()
  const keyed = sources.map((source) => ({ source, key: source.key.toLowerCase() }))
  const ancestor = keyed.find((entry) => entry.source.origin === 'variable' && key.startsWith(`${entry.key}:`))
  const exact = keyed.find((entry) => entry.key === key)
  const below = keyed.filter((entry) => entry.key.startsWith(`${key}:`))
  const match = ancestor ?? exact ?? below.find((entry) => entry.source.origin === 'variable') ?? below[0]
  if (!match) return null
  return { origin: match.source.origin, variable: match.source.variable, locked: match.source.origin === 'variable' && (match === ancestor || match === exact) }
}
