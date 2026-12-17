import { FakeServer, json, type RecordedRequest } from './fakeServer'

/** A validation error as the API reports it. */
export interface FakeConfigError {
  path: string | null
  line: number | null
  column: number | null
  message: string
}

export interface FakeConfigOptions {
  /** Files by path relative to `/config`. */
  files: Record<string, string>
  /** `demo` or `readOnly` blocks saving (409), like the API. */
  blockedReason?: 'demo' | 'readOnly' | null
  /** Errors for a text; a non-empty list makes a save fail with 422 `config.invalid`. */
  /** Paths whose writes always answer 409 `config.conflict`, as if the file changed on disk meanwhile. */
  alwaysConflict?: string[]
  /** Errors for patch operations; a non-empty list makes a PATCH fail with 422 `config.invalid`. */
  validatePatch?: (path: string, operations: FakeOperation[]) => FakeConfigError[]
  validate?: (path: string, text: string) => FakeConfigError[]
  /** Form data by path: the schema, the parsed values and the raw-only paths the read returns. PATCH changes `values`. */
  forms?: Record<string, { schema: unknown; values: unknown; rawOnlyPaths?: string[] }>
  /** Answer of `GET /config/sources`. */
  sources?: { sources: { key: string; origin: 'default' | 'file' | 'variable'; variable: string | null }[]; restartPending: string[] }
  /** History entries by path (newest first), each with the files of the snapshot. */
  history?: Record<string, { id: string; createdAt: string; isFolder?: boolean; files: Record<string, string> }[]>
}

/** A patch operation as the API takes it. */
export interface FakeOperation {
  op: 'set' | 'remove' | 'append' | 'add'
  path: string
  key: string | null
  value: unknown
}

/** Splits a patch path (`rules[2].a\\.b`) into keys and indexes. */
function segments(path: string): (string | number)[] {
  const result: (string | number)[] = []
  let key = ''
  for (let index = 0; index < path.length; index++) {
    const char = path[index]!
    if (char === '\\') key += path[++index] ?? ''
    else if (char === '.') {
      if (key) result.push(key)
      key = ''
    } else if (char === '[') {
      if (key) result.push(key)
      key = ''
      const end = path.indexOf(']', index)
      result.push(Number(path.slice(index + 1, end)))
      index = end
    } else key += char
  }
  if (key) result.push(key)
  return result
}

/** Applies patch operations to a JSON tree, like the YAML patcher does to the file (creating missing mappings). */
export function applyOperations(root: unknown, operations: FakeOperation[]): unknown {
  const tree = structuredClone(root ?? {}) as Record<string, unknown>
  const walk = (path: (string | number)[], create: boolean): Record<string | number, unknown> => {
    let node = tree as Record<string | number, unknown>
    for (const segment of path) {
      if (node[segment] === undefined && create) node[segment] = {}
      node = node[segment] as Record<string | number, unknown>
    }
    return node
  }
  for (const operation of operations) {
    const path = segments(operation.path)
    if (operation.op === 'add') walk(path, true)[operation.key!] = operation.value
    else if (operation.op === 'append') {
      const parent = walk(path.slice(0, -1), true)
      const last = path.at(-1)
      if (last === undefined) throw new Error('append at root')
      ;((parent[last] ??= []) as unknown[]).push(operation.value)
    } else {
      const parent = walk(path.slice(0, -1), true)
      const last = path.at(-1)!
      if (operation.op === 'set') parent[last] = operation.value
      else if (Array.isArray(parent)) parent.splice(last as number, 1)
      else delete parent[last]
    }
  }
  return tree
}

/** Stable short hash standing in for the SHA-256 version. */
export function fakeVersion(text: string): string {
  let hash = 5381
  for (let index = 0; index < text.length; index++) hash = (Math.imul(hash, 33) ^ text.charCodeAt(index)) >>> 0
  return hash.toString(16).padStart(8, '0')
}

const kindOf = (path: string) =>
  path === 'marshal.yaml' ? 'marshal' : path === 'risk.yaml' ? 'risk' : path === 'satellites.yaml' ? 'satellites' : path === 'plugins.yaml' ? 'plugins' : path.startsWith('mcp/') ? 'mcp' : path.startsWith('skills/') ? 'skill' : 'template'

/**
 * Config editing endpoints for a {@link FakeServer}: list, read, raw save with `If-Match`, validate, history and restore,
 * with the API's error codes. `files` is the live state, so tests can change a file "outside" the editor.
 */
export function fakeConfig(server: FakeServer, options: FakeConfigOptions) {
  const files = options.files
  const blocked = () => options.blockedReason ?? null
  const tail = (request: RecordedRequest, prefix: string) => decodeURIComponent(request.path.slice(prefix.length))
  const problem = (status: number, code: string, extra: object = {}) => json(status, { title: code, status, code, ...extra })
  const summary = (path: string) => ({ path, kind: kindOf(path), version: fakeVersion(files[path]!), requiresRestart: path === 'marshal.yaml', reloadError: null })
  const unquote = (value: string | null) => value?.replace(/^"|"$/g, '') ?? null

  server.handle('GET', '/api/v1/config/sources', () => json(200, options.sources ?? { sources: [], restartPending: [] }))
  server.handle('GET', '/api/v1/config/files', () =>
    json(200, { editable: blocked() === null, blockedReason: blocked(), files: Object.keys(files).sort().map(summary) }),
  )
  server.handle('GET', '/api/v1/config/files/{*path}', (request) => {
    const path = tail(request, '/api/v1/config/files/')
    if (path.startsWith('tasks/')) return problem(404, 'config.not_editable')
    if (!(path in files)) return problem(404, 'config.not_found')
    const form = options.forms?.[path]
    return json(200, { ...summary(path), text: files[path], schema: form?.schema ?? null, values: form?.values ?? null, rawOnlyPaths: form?.rawOnlyPaths ?? [] }, { ETag: `"${fakeVersion(files[path]!)}"` })
  })
  server.handle('PUT', '/api/v1/config/files/{*path}', (request) => {
    const path = tail(request, '/api/v1/config/files/')
    if (blocked() === 'demo') return problem(409, 'config.demo')
    if (blocked() === 'readOnly') return problem(409, 'config.read_only')
    if (options.alwaysConflict?.includes(path)) return problem(409, 'config.conflict')
    const text = (JSON.parse(request.body) as { text: string }).text
    const expected = unquote(request.headers.get('If-Match'))
    if (expected === null && request.headers.get('If-None-Match') !== '*') return problem(428, 'config.precondition_required')
    if (expected === null && path in files) return problem(409, 'config.conflict')
    if (expected !== null && expected !== (path in files ? fakeVersion(files[path]!) : 'absent')) return problem(409, 'config.conflict')
    const errors = options.validate?.(path, text) ?? []
    if (errors.length) return problem(422, 'config.invalid', { errors })
    files[path] = text
    return json(200, { path, version: fakeVersion(text), reloadError: null, restartRequired: path === 'marshal.yaml' })
  })
  server.handle('PATCH', '/api/v1/config/files/{*path}', (request) => {
    const path = tail(request, '/api/v1/config/files/')
    if (blocked() === 'demo') return problem(409, 'config.demo')
    if (blocked() === 'readOnly') return problem(409, 'config.read_only')
    if (!(path in files)) return problem(404, 'config.not_found')
    if (options.alwaysConflict?.includes(path)) return problem(409, 'config.conflict')
    if (unquote(request.headers.get('If-Match')) !== fakeVersion(files[path]!)) return problem(409, 'config.conflict')
    const form = options.forms?.[path]
    const operations = (JSON.parse(request.body) as { operations: FakeOperation[] }).operations
    const errors = options.validatePatch?.(path, operations) ?? []
    if (errors.length) return problem(422, 'config.invalid', { errors })
    if (form) form.values = applyOperations(form.values, operations)
    files[path] = `${files[path]}# patched ${operations.length}\n`
    return json(200, { path, version: fakeVersion(files[path]), reloadError: null, restartRequired: path === 'marshal.yaml' })
  })
  server.handle('DELETE', '/api/v1/config/files/{*path}', (request) => {
    const path = tail(request, '/api/v1/config/files/')
    if (blocked() === 'demo') return problem(409, 'config.demo')
    if (blocked() === 'readOnly') return problem(409, 'config.read_only')
    if (!(path in files)) return problem(404, 'config.not_found')
    if (unquote(request.headers.get('If-Match')) !== fakeVersion(files[path]!)) return problem(409, 'config.conflict')
    delete files[path]
    return json(200, { path, version: null, reloadError: null, restartRequired: false })
  })
  server.handle('POST', '/api/v1/config/validate/{*path}', (request) => {
    const path = tail(request, '/api/v1/config/validate/')
    const errors = options.validate?.(path, (JSON.parse(request.body) as { text: string }).text) ?? []
    return json(200, { valid: errors.length === 0, errors })
  })
  server.handle('GET', '/api/v1/config/history/{*path}', (request) =>
    json(200, (options.history?.[tail(request, '/api/v1/config/history/')] ?? []).map(({ id, createdAt, isFolder }) => ({ id, createdAt, isFolder: isFolder ?? false }))),
  )
  server.handle('GET', '/api/v1/config/history-entries/{id}/{*path}', (request) => {
    const [id, ...rest] = tail(request, '/api/v1/config/history-entries/').split('/')
    const entry = options.history?.[rest.join('/')]?.find((candidate) => candidate.id === id)
    if (!entry) return problem(404, 'config.not_found')
    return json(200, { entry: { id: entry.id, createdAt: entry.createdAt, isFolder: entry.isFolder ?? false }, files: entry.files })
  })
  server.handle('POST', '/api/v1/config/restore/{id}/{*path}', (request) => {
    const [id, ...rest] = tail(request, '/api/v1/config/restore/').split('/')
    const path = rest.join('/')
    if (blocked() === 'demo') return problem(409, 'config.demo')
    if (blocked() === 'readOnly') return problem(409, 'config.read_only')
    const entry = options.history?.[path]?.find((candidate) => candidate.id === id)
    if (!entry) return problem(404, 'config.not_found')
    if (unquote(request.headers.get('If-Match')) !== fakeVersion(files[path] ?? '')) return problem(409, 'config.conflict')
    files[path] = Object.values(entry.files)[0] ?? ''
    return json(200, { path, version: fakeVersion(files[path]), reloadError: null, restartRequired: false })
  })
  return server
}
