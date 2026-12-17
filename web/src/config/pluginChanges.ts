import type { Schemas } from '../api/client'

type Tool = Schemas['PluginToolInfo']
type Connection = Schemas['PluginConnectionInfo']

/** An entry of the permission summary and, for an update, its approved version when that differs. */
export interface Changed<T> {
  item: T
  change: 'new' | 'changed' | null
  before: T | null
}

/** Pairs current and approved entries by name; without an approved version nothing is marked. */
export function changes<T extends { name: string }>(current: T[], approved: T[] | undefined, same: (a: T, b: T) => boolean): Changed<T>[] {
  return current.map((item) => {
    if (!approved) return { item, change: null, before: null }
    const before = approved.find((entry) => entry.name === item.name)
    if (!before) return { item, change: 'new', before: null }
    return same(item, before) ? { item, change: null, before: null } : { item, change: 'changed', before }
  })
}

export const names = <T extends { name: string }>(current: T[], approved: T[] | undefined) =>
  (approved ?? []).map((entry) => entry.name).filter((name) => !current.some((entry) => entry.name === name))

export const sameMethods = (a: Tool, b: Tool) => a.methods.join() === b.methods.join()
export const sameParameters = (a: Tool, b: Tool) => JSON.stringify(a.parameters) === JSON.stringify(b.parameters)
export const sameTool = (a: Tool, b: Tool) =>
  a.tier === b.tier && a.trustedOutput === b.trustedOutput && a.persists === b.persists && a.description === b.description && sameMethods(a, b) && sameParameters(a, b)

/** An address from the user's settings is no change of the plugin. */
export const sameConnection = (a: Connection, b: Connection) => a.fixedUrl === b.fixedUrl && (!a.fixedUrl || a.url === b.url) && a.auth === b.auth && a.authFormat === b.authFormat

/** The lines for `plugins.yaml` that set the missing keys (`connections.api.url`) of a plugin. */
export function settingsYaml(id: string, keys: string[]): string {
  const lines = ['plugins:', `  ${id}:`]
  let open: string[] = []
  for (const key of keys) {
    const parts = key.split('.')
    const parents = parts.slice(0, -1)
    let shared = 0
    while (shared < parents.length && shared < open.length && parents[shared] === open[shared]) shared++
    for (let depth = shared; depth < parents.length; depth++) lines.push(`${'  '.repeat(depth + 2)}${parents[depth]}:`)
    lines.push(`${'  '.repeat(parts.length + 1)}${parts.at(-1)}: …`)
    open = parents
  }
  return lines.join('\n')
}
