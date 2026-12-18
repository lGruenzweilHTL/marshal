import { flushPromises, mount } from '@vue/test-utils'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import LoginPage from './LoginPage.vue'
import * as secureContext from './secureContext'
import { FakeServer } from '../testing/fakeServer'
import { mountOptions } from '../testing/mountApp'

function server(setup = 404) {
  return new FakeServer()
    .on('GET', '/api/v1/auth/providers', 200, [
      { name: 'authentik', type: 'oidc', displayName: 'Authentik' },
      { name: 'local', type: 'local', displayName: 'Local account' },
    ])
    .on('GET', '/api/v1/auth/local/setup', setup, setup === 200 ? { available: true } : undefined)
}

describe('LoginPage', () => {
  beforeEach(() => vi.restoreAllMocks())

  it('offers one sign-in per provider, keeping the return URL', async () => {
    const { options } = await mountOptions(server(), '/login?returnUrl=%2Fruns%2F1')
    const wrapper = mount(LoginPage, options)
    await flushPromises()

    const oidc = wrapper.get('a[data-provider="authentik"]')
    expect(oidc.text()).toContain('Authentik')
    expect(oidc.attributes('href')).toBe('https://marshal.test/api/v1/auth/login/authentik?returnUrl=%2Fruns%2F1')
    const local = wrapper.get('a[data-provider="local"]')
    expect(local.attributes('href')).toBe('/login/local?returnUrl=/runs/1')
  })

  it('links to the first-run setup while it is available', async () => {
    const { options } = await mountOptions(server(200), '/login')
    const wrapper = mount(LoginPage, options)
    await flushPromises()

    expect(wrapper.find('a[href="/setup"]').exists()).toBe(true)
  })

  it('hides the setup link once the instance is claimed', async () => {
    const { options } = await mountOptions(server(404), '/login')
    const wrapper = mount(LoginPage, options)
    await flushPromises()

    expect(wrapper.find('a[href="/setup"]').exists()).toBe(false)
  })

  it('explains a denied login', async () => {
    const { options } = await mountOptions(server(), '/login?error=access_denied')
    const wrapper = mount(LoginPage, options)
    await flushPromises()

    expect(wrapper.get('[role="alert"]').text()).toContain('no access')
  })

  it('says that the session expired', async () => {
    const { options } = await mountOptions(server(), '/login?reason=expired&returnUrl=%2Ftasks')
    const wrapper = mount(LoginPage, options)
    await flushPromises()

    expect(wrapper.get('[data-test="expired"]').text()).toContain('session expired')
  })

  it('speaks the browser language before sign-in', async () => {
    const { options } = await mountOptions(server(), '/login', { language: 'de' })
    const wrapper = mount(LoginPage, options)
    await flushPromises()

    expect(wrapper.get('h1').text()).toBe('Anmelden')
    expect(wrapper.get('a[data-provider="authentik"]').text()).toContain('Mit Authentik anmelden')
  })

  it('shows an error when the providers cannot be loaded', async () => {
    const fake = server().on('GET', '/api/v1/auth/providers', 500, { status: 500 })
    const { options } = await mountOptions(fake, '/login')
    const wrapper = mount(LoginPage, options)
    await flushPromises()

    expect(wrapper.find('[role="alert"]').exists()).toBe(true)
  })
  it.each([
    ['cookie_blocked', 'did not send the sign-in cookie'],
    ['provider_error', 'identity provider reported an error'],
    ['login_failed', 'Sign-in failed'],
  ])('explains the %s failure', async (code, text) => {
    const { options } = await mountOptions(server(), `/login?error=${code}`)
    const wrapper = mount(LoginPage, options)
    await flushPromises()

    expect(wrapper.get('[role="alert"]').text()).toContain(text)
  })

  it('warns when the page is not a secure context', async () => {
    vi.spyOn(secureContext, 'insecureContext').mockReturnValue(true)
    const { options } = await mountOptions(server(), '/login')
    const wrapper = mount(LoginPage, options)
    await flushPromises()

    expect(wrapper.get('[data-test="insecure"]').text()).toContain('https://')
  })

  it('shows no insecure warning on a secure context', async () => {
    vi.spyOn(secureContext, 'insecureContext').mockReturnValue(false)
    const { options } = await mountOptions(server(), '/login')
    const wrapper = mount(LoginPage, options)
    await flushPromises()

    expect(wrapper.find('[data-test="insecure"]').exists()).toBe(false)
  })

  it('shows an error with retry when the setup check fails, not a missing link', async () => {
    const fake = server(500)
    const { options } = await mountOptions(fake, '/login')
    const wrapper = mount(LoginPage, options)
    await flushPromises()

    expect(wrapper.get('[data-test="setup-check-failed"]').text()).toContain('Could not check')
    expect(wrapper.find('a[href="/setup"]').exists()).toBe(false)
    await wrapper.get('[data-test="setup-retry"]').trigger('click')
    await flushPromises()
    expect(fake.count('GET', '/api/v1/auth/local/setup')).toBe(2)
  })
})
