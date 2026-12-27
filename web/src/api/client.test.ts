import { afterEach, describe, expect, it, vi } from 'vitest'
import { createApiSession, xhrUpload } from './client'
import { FakeServer, json } from '../testing/fakeServer'

const base = 'https://marshal.test'

describe('api client', () => {
  it('sends the antiforgery token on state-changing requests only', async () => {
    const server = new FakeServer().antiforgery('t-1').on('POST', '/api/v1/auth/logout', 204).on('GET', '/api/v1/me', 200, { id: 'u' })
    const api = createApiSession({ baseUrl: base, fetch: server.fetch })

    await api.call((c) => c.GET('/api/v1/me'))
    await api.call((c) => c.POST('/api/v1/auth/logout'))

    expect(server.request('GET', '/api/v1/me')?.headers.get('X-XSRF-TOKEN')).toBeNull()
    expect(server.request('POST', '/api/v1/auth/logout')?.headers.get('X-XSRF-TOKEN')).toBe('t-1')
  })

  it('fetches the token once until it is reset', async () => {
    const server = new FakeServer().antiforgery('t-1').on('POST', '/api/v1/auth/logout', 204)
    const api = createApiSession({ baseUrl: base, fetch: server.fetch })

    await api.call((c) => c.POST('/api/v1/auth/logout'))
    await api.call((c) => c.POST('/api/v1/auth/logout'))
    api.resetAntiforgery()
    await api.call((c) => c.POST('/api/v1/auth/logout'))

    expect(server.count('GET', '/api/v1/auth/antiforgery')).toBe(2)
  })
})

describe('call', () => {
  it('returns the data of a successful response', async () => {
    const server = new FakeServer().on('GET', '/api/v1/me', 200, { id: 'u', displayName: 'Lukas', roles: [], scopes: [] })
    const api = createApiSession({ baseUrl: base, fetch: server.fetch })

    const result = await api.call((c) => c.GET('/api/v1/me'))

    expect(result.error).toBeUndefined()
    expect(result.data?.displayName).toBe('Lukas')
  })

  it('returns a problem error with status, code, detail and trace id', async () => {
    const server = new FakeServer().on('GET', '/api/v1/me', 500, { code: 'server.unexpected', detail: 'Something went wrong.', traceId: '00-abc-01' })
    const api = createApiSession({ baseUrl: base, fetch: server.fetch })

    const result = await api.call((c) => c.GET('/api/v1/me'))

    expect(result.error).toEqual({ kind: 'problem', status: 500, code: 'server.unexpected', detail: 'Something went wrong.', traceId: '00-abc-01' })
  })

  it('returns a problem error without details when the body is not JSON', async () => {
    const server = new FakeServer().handle('GET', '/api/v1/me', () => new Response('Bad gateway', { status: 502, headers: { 'Content-Type': 'text/html' } }))
    const api = createApiSession({ baseUrl: base, fetch: server.fetch })

    const result = await api.call((c) => c.GET('/api/v1/me'))

    expect(result.error).toMatchObject({ kind: 'problem', status: 502, code: undefined, detail: undefined })
  })

  it('returns a network error when fetch rejects', async () => {
    const api = createApiSession({ baseUrl: base, fetch: () => Promise.reject(new TypeError('Failed to fetch')) })

    const result = await api.call((c) => c.GET('/api/v1/me'))

    expect(result.error).toEqual({ kind: 'network' })
  })

  it('returns the problem of a failing antiforgery token fetch instead of throwing', async () => {
    const server = new FakeServer()
      .on('GET', '/api/v1/auth/antiforgery', 400, { code: 'auth.https_required', detail: 'Browser sessions require HTTPS.' })
      .on('POST', '/api/v1/auth/local/setup', 204)
    const api = createApiSession({ baseUrl: base, fetch: server.fetch })

    const result = await api.call((c) => c.POST('/api/v1/auth/local/setup', { body: { userName: 'lukas', displayName: 'Lukas', password: 'x' } as never }))

    expect(result.error).toMatchObject({ kind: 'problem', status: 400, code: 'auth.https_required' })
    expect(server.count('POST', '/api/v1/auth/local/setup')).toBe(0)
  })

  it('refuses a state-changing call from a plain http page before asking the server', async () => {
    const server = new FakeServer().antiforgery('t').on('POST', '/api/v1/auth/local/setup', 204)
    const api = createApiSession({ baseUrl: base, fetch: server.fetch, page: { protocol: 'http:', hostname: '10.0.0.35' } })

    const result = await api.call((c) => c.POST('/api/v1/auth/local/setup', { body: { userName: 'lukas', displayName: 'Lukas', password: 'x' } as never }))

    expect(result.error).toMatchObject({ kind: 'problem', status: 400, code: 'auth.antiforgery_cookie_insecure' })
    expect(server.count('GET', '/api/v1/auth/antiforgery')).toBe(0)
    expect(server.count('POST', '/api/v1/auth/local/setup')).toBe(0)
  })

  it('does not refuse http on localhost, which browsers treat as a secure context', async () => {
    const server = new FakeServer().antiforgery('t').on('POST', '/api/v1/auth/local/setup', 204)
    const api = createApiSession({ baseUrl: base, fetch: server.fetch, page: { protocol: 'http:', hostname: 'localhost' } })

    const result = await api.call((c) => c.POST('/api/v1/auth/local/setup', { body: { userName: 'lukas', displayName: 'Lukas', password: 'x' } as never }))

    expect(result.error).toBeUndefined()
  })

  it('returns an unexpected error when reading the response throws', async () => {
    const server = new FakeServer().handle('GET', '/api/v1/me', () => new Response('{not json', { status: 200, headers: { 'Content-Type': 'application/json' } }))
    const api = createApiSession({ baseUrl: base, fetch: server.fetch })

    const result = await api.call((c) => c.GET('/api/v1/me'))

    expect(result.error?.kind).toBe('unexpected')
  })

  it('reports a 401 to the unauthorized listener', async () => {
    const server = new FakeServer().on('GET', '/api/v1/tasks', 401)
    const api = createApiSession({ baseUrl: base, fetch: server.fetch })
    let calls = 0
    api.onUnauthorized(() => calls++)

    await api.call((c) => c.GET('/api/v1/tasks'))

    expect(calls).toBe(1)
  })

  it('returns any status of a plain fetch as data and a rejected fetch as a network error', async () => {
    const server = new FakeServer().handle('GET', '/health', () => json(503, { status: 'unhealthy' }))
    const api = createApiSession({ baseUrl: base, fetch: server.fetch })
    const offline = createApiSession({ baseUrl: base, fetch: () => Promise.reject(new TypeError('offline')) })

    expect((await api.fetch('/health')).data?.status).toBe(503)
    expect((await offline.fetch('/health')).error).toEqual({ kind: 'network' })
  })
})

describe('failures at the edges', () => {
  it('a 401 of a plain fetch triggers unauthorized', async () => {
    const server = new FakeServer().on('GET', '/health', 401)
    const api = createApiSession({ baseUrl: base, fetch: server.fetch })
    let calls = 0
    api.onUnauthorized(() => calls++)

    const result = await api.fetch('/health')

    expect(result.data?.status).toBe(401)
    expect(calls).toBe(1)
  })

  it('a 401 of the antiforgery fetch triggers unauthorized', async () => {
    const server = new FakeServer().on('GET', '/api/v1/auth/antiforgery', 401).on('POST', '/api/v1/auth/logout', 204)
    const api = createApiSession({ baseUrl: base, fetch: server.fetch })
    let calls = 0
    api.onUnauthorized(() => calls++)

    const result = await api.call((c) => c.POST('/api/v1/auth/logout'))

    expect(result.error).toMatchObject({ kind: 'problem', status: 401 })
    expect(calls).toBe(1)
  })

  it('a TypeError thrown outside the transport is unexpected, not network', async () => {
    const api = createApiSession({ baseUrl: base, fetch: new FakeServer().fetch })

    const result = await api.call(() => {
      throw new TypeError('x is not a function')
    })

    expect(result.error?.kind).toBe('unexpected')
  })

  it('keeps the Retry-After seconds of a response', async () => {
    const server = new FakeServer().on('GET', '/api/v1/tasks', 429, { code: 'rate_limited' }, { 'Retry-After': '30' })
    const api = createApiSession({ baseUrl: base, fetch: server.fetch })

    const result = await api.call((c) => c.GET('/api/v1/tasks'))

    expect(result.error).toMatchObject({ kind: 'problem', status: 429, retryAfter: 30 })
  })

  it('ignores a Retry-After that is not a number of seconds', async () => {
    const server = new FakeServer().on('GET', '/api/v1/tasks', 503, undefined, { 'Retry-After': 'Wed, 21 Oct 2026 07:28:00 GMT' })
    const api = createApiSession({ baseUrl: base, fetch: server.fetch })

    const result = await api.call((c) => c.GET('/api/v1/tasks'))

    expect(result.error).toMatchObject({ kind: 'problem', status: 503 })
    expect(result.error && 'retryAfter' in result.error ? result.error.retryAfter : undefined).toBeUndefined()
  })

  it('a rejected upload transport is a network error', async () => {
    const server = new FakeServer().antiforgery('t')
    const api = createApiSession({ baseUrl: base, fetch: server.fetch, upload: () => Promise.reject(new TypeError('Failed to fetch')) })

    const result = await api.upload('/api/v1/artifacts', new FormData())

    expect(result.error).toEqual({ kind: 'network' })
  })
})

describe('xhrUpload', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('rejects when the request times out', async () => {
    const listeners = new Map<string, () => void>()
    const instance = {
      upload: { addEventListener: () => {} },
      addEventListener: (name: string, listener: () => void) => listeners.set(name, listener),
      open: () => {},
      setRequestHeader: () => {},
      timeout: 0,
      send: () => queueMicrotask(() => listeners.get('timeout')?.()),
    }
    vi.stubGlobal('XMLHttpRequest', function () {
      return instance
    })

    await expect(xhrUpload('https://marshal.test/up', new FormData(), {}, () => {})).rejects.toBeInstanceOf(TypeError)
    expect(instance.timeout).toBeGreaterThan(0)
  })
})

describe('stale antiforgery token', () => {
  function server(accepted: string[]) {
    const tokens = ['old', 'new', 'newer']
    return new FakeServer()
      .handle('GET', '/api/v1/auth/antiforgery', () => json(200, { token: tokens.shift() }))
      .handle('POST', '/api/v1/approvals/{id}/approve', (request) =>
        accepted.includes(request.headers.get('X-XSRF-TOKEN')!) ? json(200, { id: 'a-1', status: 'approved' }) : json(400, { code: 'auth.antiforgery_invalid' }),
      )
  }
  const approve = (api: ReturnType<typeof createApiSession>) => api.call((client) => client.POST('/api/v1/approvals/{id}/approve', { params: { path: { id: 'a-1' } } }))

  it('fetches a new token and repeats the request once', async () => {
    const fake = server(['new'])
    const api = createApiSession({ baseUrl: 'https://marshal.test', fetch: fake.fetch })

    const result = await approve(api)

    expect(result.data).toEqual({ id: 'a-1', status: 'approved' })
    expect(fake.count('POST', '/api/v1/approvals/a-1/approve')).toBe(2)
  })

  it('gives up when the new token is refused too', async () => {
    const fake = server([])
    const api = createApiSession({ baseUrl: 'https://marshal.test', fetch: fake.fetch })

    const result = await approve(api)

    expect(result.error).toMatchObject({ code: 'auth.antiforgery_invalid' })
    expect(fake.count('POST', '/api/v1/approvals/a-1/approve')).toBe(2)
  })

  it('repeats an upload once too', async () => {
    const tokens = ['old', 'new']
    const fake = new FakeServer()
      .handle('GET', '/api/v1/auth/antiforgery', () => json(200, { token: tokens.shift() }))
      .handle('POST', '/api/v1/artifacts', (request) => (request.headers.get('X-XSRF-TOKEN') === 'new' ? json(200, { id: 'x' }) : json(400, { code: 'auth.antiforgery_invalid' })))
    const api = createApiSession({ baseUrl: 'https://marshal.test', fetch: fake.fetch, upload: fake.upload })

    const result = await api.upload('/api/v1/artifacts', new FormData())

    expect(result.data).toEqual({ id: 'x' })
  })
})
