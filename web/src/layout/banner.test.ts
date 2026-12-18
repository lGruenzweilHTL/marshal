import { flushPromises, mount } from '@vue/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { createApp } from 'vue'
import { createMemoryHistory, createRouter } from 'vue-router'
import { ApiFailure } from '../api/errors'
import { createAppI18n } from '../i18n'
import { bannerKey, createErrorBanner, installGlobalErrorHandlers } from './banner'
import GlobalBanner from './GlobalBanner.vue'

describe('global error banner', () => {
  it('collects uncaught errors from Vue, promises and the router', async () => {
    const app = createApp({ render: () => null })
    const router = createRouter({ history: createMemoryHistory(), routes: [{ path: '/', component: { render: () => null } }] })
    const banner = createErrorBanner()
    const target = new EventTarget()
    installGlobalErrorHandlers(app, router, banner, target)

    app.config.errorHandler!(new Error('render failed'), null, 'render')
    const rejection = Object.assign(new Event('unhandledrejection'), { reason: new ApiFailure({ kind: 'network' }), preventDefault() {} })
    target.dispatchEvent(rejection)

    expect(banner.entries.value.map((entry) => entry.error.kind)).toEqual(['unexpected', 'network'])
  })

  it('shows each error with its message and trace id and can dismiss it', async () => {
    const banner = createErrorBanner()
    banner.report(new ApiFailure({ kind: 'problem', status: 500, code: 'server.unexpected', traceId: '00-abc-01' }))
    const wrapper = mount(GlobalBanner, { global: { plugins: [createAppI18n('de')], provide: { [bannerKey as symbol]: banner } } })

    expect(wrapper.text()).toContain('Bei Marshal ist ein unerwarteter Fehler aufgetreten.')
    expect(wrapper.text()).toContain('00-abc-01')

    await wrapper.get('[data-test="dismiss"]').trigger('click')
    await flushPromises()
    expect(banner.entries.value).toEqual([])
  })

  afterEach(() => {
    vi.restoreAllMocks()
    sessionStorage.clear()
  })

  it('logs an unexpected error once and shows the same message once', () => {
    const log = vi.spyOn(console, 'error').mockImplementation(() => {})
    const app = createApp({ render: () => null })
    const router = createRouter({ history: createMemoryHistory(), routes: [{ path: '/', component: { render: () => null } }] })
    const banner = createErrorBanner()
    installGlobalErrorHandlers(app, router, banner, new EventTarget())

    app.config.errorHandler!(new Error('render failed'), null, 'render')
    app.config.errorHandler!(new Error('render failed'), null, 'render')

    expect(log).toHaveBeenCalledTimes(2)
    expect(banner.entries.value).toHaveLength(1)
  })

  it('keeps the five newest entries', () => {
    vi.spyOn(console, 'error').mockImplementation(() => {})
    const banner = createErrorBanner()
    for (let index = 0; index < 8; index++) banner.report(new Error(`failure ${index}`))

    expect(banner.entries.value).toHaveLength(5)
    expect(banner.entries.value.at(-1)!.error).toMatchObject({ cause: { message: 'failure 7' } })
    expect(banner.entries.value[0]!.error).toMatchObject({ cause: { message: 'failure 3' } })
  })

  it('reloads once on a stale lazy chunk, then shows the new-version message', async () => {
    vi.spyOn(console, 'error').mockImplementation(() => {})
    const reload = vi.fn()
    const app = createApp({ render: () => null })
    const router = createRouter({
      history: createMemoryHistory(),
      routes: [{ path: '/', component: { render: () => null } }, { path: '/lazy', component: () => Promise.reject(new TypeError('Failed to fetch dynamically imported module: /assets/x.js')) }],
    })
    const banner = createErrorBanner()
    installGlobalErrorHandlers(app, router, banner, new EventTarget(), reload)

    await router.push('/lazy').catch(() => {})
    expect(reload).toHaveBeenCalledWith('/lazy')
    expect(banner.entries.value).toEqual([])

    await router.push('/lazy').catch(() => {})
    expect(reload).toHaveBeenCalledTimes(1)
    expect(banner.entries.value).toHaveLength(1)
    expect(banner.entries.value[0]!.stale).toBe(true)

    const wrapper = mount(GlobalBanner, { global: { plugins: [createAppI18n('en')], provide: { [bannerKey as symbol]: banner } } })
    expect(wrapper.text()).toContain('new version')
  })
})
