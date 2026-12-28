import { flushPromises, mount } from '@vue/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { defineComponent, h } from 'vue'
import { createMemoryHistory, RouterView } from 'vue-router'
import { createApiSession } from './api/client'
import { apiKey } from './api/inject'
import { createAppI18n } from './i18n'
import { createAppRouter } from './router'
import { createUserSession, sessionKey } from './session'
import { FakeServer } from './testing/fakeServer'
import { me } from './testing/mountApp'
import { FakeLiveEvents } from './testing/fakeLiveEvents'
import { liveKey } from './live/liveEvents'

function setup(server: FakeServer) {
  const api = createApiSession({ baseUrl: 'https://marshal.test', fetch: server.fetch })
  const user = createUserSession(api)
  return { api, user, router: createAppRouter(user, createMemoryHistory()) }
}

describe('router', () => {
  it('sends anonymous users to the login page with a return URL', async () => {
    const { router } = setup(new FakeServer().on('GET', '/api/v1/me', 401))

    await router.push('/runs/7')

    expect(router.currentRoute.value.path).toBe('/login')
    expect(router.currentRoute.value.query).toEqual({ returnUrl: '/runs/7' })
  })

  it('lets signed-in users through', async () => {
    const { router } = setup(new FakeServer().on('GET', '/api/v1/me', 200, me))

    await router.push('/runs/7')

    expect(router.currentRoute.value.fullPath).toBe('/runs/7')
  })

  it('returns to the login page with "expired" when a request after sign-in gets 401', async () => {
    const server = new FakeServer().on('GET', '/api/v1/me', 200, me).on('GET', '/api/v1/tasks', 401)
    const { api, router } = setup(server)
    await router.push('/tasks?state=active')

    await api.call((client) => client.GET('/api/v1/tasks'))
    await flushPromises()

    expect(router.currentRoute.value.path).toBe('/login')
    expect(router.currentRoute.value.query).toEqual({ reason: 'expired', returnUrl: '/tasks?state=active' })
  })

  it('shows a full-page error with retry when /me fails with another status', async () => {
    const server = new FakeServer().on('GET', '/api/v1/me', 503, { detail: 'Starting.' })
    const { api, user, router } = setup(server)
    await router.push('/tasks')
    expect(router.currentRoute.value.name).toBe('unavailable')
    expect(router.currentRoute.value.query).toEqual({ returnUrl: '/tasks' })

    const App = defineComponent({ render: () => h(RouterView) })
    const wrapper = mount(App, {
      global: { plugins: [router, createAppI18n()], provide: { [apiKey as symbol]: api, [sessionKey as symbol]: user, [liveKey as symbol]: new FakeLiveEvents() }, stubs: { AppShell: true } },
      attachTo: document.body,
    })
    await flushPromises()
    expect(wrapper.get('[role=alert]').text()).toContain('Marshal is not available right now.')

    server.on('GET', '/api/v1/me', 200, me)
    await wrapper.get('[data-test="retry"]').trigger('click')
    await flushPromises()

    expect(router.currentRoute.value.fullPath).toBe('/tasks')
    wrapper.unmount()
  })
})

describe('router: the unavailable page', () => {
  it('never continues to an external returnUrl after a retry', async () => {
    const server = new FakeServer().on('GET', '/api/v1/me', 503, { detail: 'Starting.' })
    const { api, user, router } = setup(server)
    await router.push('/unavailable?returnUrl=//evil.example/x')
    const App = defineComponent({ render: () => h(RouterView) })
    const wrapper = mount(App, {
      global: { plugins: [router, createAppI18n()], provide: { [apiKey as symbol]: api, [sessionKey as symbol]: user, [liveKey as symbol]: new FakeLiveEvents() }, stubs: { AppShell: true } },
      attachTo: document.body,
    })
    await flushPromises()

    server.on('GET', '/api/v1/me', 200, me)
    await wrapper.get('[data-test="retry"]').trigger('click')
    await flushPromises()

    expect(router.currentRoute.value.fullPath).toBe('/')
    wrapper.unmount()
  })
})

describe('router: paths of the previous layout', () => {
  it.each([
    ['/review/a-1', '/inbox/approvals/a-1'],
    ['/review', '/inbox'],
    ['/notifications', '/inbox'],
    ['/secrets', '/security/secrets'],
    ['/config', '/system/config'],
    ['/memory/graph', '/memory/map'],
  ])('redirects %s to %s', async (from, to) => {
    const { router } = setup(new FakeServer().on('GET', '/api/v1/me', 200, me))
    await router.push(from)
    expect(router.currentRoute.value.path).toBe(to)
  })
})

describe('scroll position', () => {
  const behavior = () => setup(new FakeServer()).router.options.scrollBehavior!
  const route = (path: string, name = 'runs', hash = '') => ({ path, name, hash }) as never

  afterEach(() => {
    Reflect.deleteProperty(document.documentElement, 'scrollHeight')
    vi.useRealTimers()
  })

  it('opens a new page at its top and leaves the position alone within a page', async () => {
    expect(await behavior()(route('/runs'), route('/tasks', 'tasks'), null)).toEqual({ top: 0 })
    expect(await behavior()(route('/runs'), route('/runs'), null)).toBe(false)
    expect(await behavior()(route('/chat/1', 'chat'), route('/runs'), null)).toBe(false)
  })

  it('restores the position when going back, once the content is there', async () => {
    vi.useFakeTimers()
    let height = 100
    Object.defineProperty(document.documentElement, 'scrollHeight', { configurable: true, get: () => height })
    let restored: unknown
    void Promise.resolve(behavior()(route('/runs'), route('/runs/1', 'run'), { top: 900, left: 0 })).then((position) => (restored = position))

    await vi.advanceTimersByTimeAsync(200)
    expect(restored).toBeUndefined()

    height = 3000
    await vi.advanceTimersByTimeAsync(100)
    expect(restored).toEqual({ top: 900, left: 0 })
  })
})
