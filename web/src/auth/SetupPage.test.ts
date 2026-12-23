import { flushPromises, mount } from '@vue/test-utils'
import { describe, expect, it } from 'vitest'
import SetupPage from './SetupPage.vue'
import { FakeServer } from '../testing/fakeServer'
import { me, mountOptions } from '../testing/mountApp'

describe('SetupPage', () => {
  it('claims the instance owner and opens the app', async () => {
    const server = new FakeServer().antiforgery('t').on('POST', '/api/v1/auth/local/setup', 204).on('GET', '/api/v1/me', 200, me)
    const { options, router } = await mountOptions(server, '/setup')
    const wrapper = mount(SetupPage, options)

    await wrapper.get('input[name="setupCode"]').setValue('K7M2P9XQ4T')
    await wrapper.get('input[name="userName"]').setValue('lukas')
    await wrapper.get('input[name="displayName"]').setValue('Lukas')
    await wrapper.get('input[name="password"]').setValue('correct horse battery staple')
    await wrapper.get('input[name="repeat"]').setValue('correct horse battery staple')
    await wrapper.get('form').trigger('submit')
    await flushPromises()

    expect(JSON.parse(server.request('POST', '/api/v1/auth/local/setup')!.body)).toEqual({
      userName: 'lukas',
      displayName: 'Lukas',
      password: 'correct horse battery staple',
      setupCode: 'K7M2P9XQ4T',
    })
    expect(router.currentRoute.value.fullPath).toBe('/')
  })

  it('shows why the server rejected the setup', async () => {
    const server = new FakeServer()
      .antiforgery('t')
      .on('POST', '/api/v1/auth/local/setup', 400, { code: 'auth.setup_invalid', detail: 'Passwords must be at least 12 characters.' })
    const { options } = await mountOptions(server, '/setup')
    const wrapper = mount(SetupPage, options)

    await wrapper.get('input[name="userName"]').setValue('lukas')
    await wrapper.get('input[name="password"]').setValue('twelve chars!')
    await wrapper.get('input[name="repeat"]').setValue('twelve chars!')
    await wrapper.get('form').trigger('submit')
    await flushPromises()

    expect(wrapper.get('[role="alert"]').text()).toContain('at least 12 characters')
  })

  it('shows the HTTPS problem in German and keeps the values', async () => {
    const server = new FakeServer()
      .antiforgery('t')
      .on('POST', '/api/v1/auth/local/setup', 400, { code: 'auth.https_required', detail: 'HTTPS is required.' })
    const { options } = await mountOptions(server, '/setup', { language: 'de' })
    const wrapper = mount(SetupPage, options)

    await wrapper.get('input[name="userName"]').setValue('lukas')
    await wrapper.get('input[name="password"]').setValue('correct horse battery staple')
    await wrapper.get('input[name="repeat"]').setValue('correct horse battery staple')
    await wrapper.get('form').trigger('submit')
    await flushPromises()

    expect(wrapper.get('[role="alert"]').text()).toContain('HTTPS geöffnet')
    expect((wrapper.get('input[name="userName"]').element as HTMLInputElement).value).toBe('lukas')
    expect((wrapper.get('input[name="password"]').element as HTMLInputElement).value).toBe('correct horse battery staple')
  })

  it('does not send mismatched passwords', async () => {
    const server = new FakeServer().antiforgery('t')
    const { options } = await mountOptions(server, '/setup')
    const wrapper = mount(SetupPage, options)

    await wrapper.get('input[name="userName"]').setValue('lukas')
    await wrapper.get('input[name="password"]').setValue('correct horse battery staple')
    await wrapper.get('input[name="repeat"]').setValue('correct horse battery stapler')
    await wrapper.get('form').trigger('submit')
    await flushPromises()

    expect(server.count('POST', '/api/v1/auth/local/setup')).toBe(0)
    expect(wrapper.text()).toContain('Passwords do not match')
  })
  it('blocks a password under 12 characters on the client', async () => {
    const server = new FakeServer().antiforgery('t')
    const { options } = await mountOptions(server, '/setup')
    const wrapper = mount(SetupPage, options)

    await wrapper.get('input[name="userName"]').setValue('lukas')
    await wrapper.get('input[name="password"]').setValue('short')
    await wrapper.get('input[name="repeat"]').setValue('short')
    await wrapper.get('form').trigger('submit')
    await flushPromises()

    expect(server.count('POST', '/api/v1/auth/local/setup')).toBe(0)
    expect(wrapper.text()).toContain('at least 12 characters')
  })

  it('links to the sign-in when the setup is no longer available', async () => {
    const server = new FakeServer()
      .antiforgery('t')
      .on('POST', '/api/v1/auth/local/setup', 404, { code: 'auth.setup_unavailable', detail: 'gone' })
    const { options } = await mountOptions(server, '/setup')
    const wrapper = mount(SetupPage, options)

    await wrapper.get('input[name="userName"]').setValue('lukas')
    await wrapper.get('input[name="password"]').setValue('correct horse battery staple')
    await wrapper.get('input[name="repeat"]').setValue('correct horse battery staple')
    await wrapper.get('form').trigger('submit')
    await flushPromises()

    expect(wrapper.find('a[href="/login"]').exists()).toBe(true)
  })

  it('fills the setup code from the link fragment and removes the fragment', async () => {
    const server = new FakeServer().antiforgery('t').on('POST', '/api/v1/auth/local/setup', 204).on('GET', '/api/v1/me', 200, me)
    const { options, router } = await mountOptions(server, '/setup#code=K7M2P9XQ4T')
    const wrapper = mount(SetupPage, options)
    await flushPromises()

    expect((wrapper.get('input[name="setupCode"]').element as HTMLInputElement).value).toBe('K7M2P9XQ4T')
    expect(router.currentRoute.value.path).toBe('/setup')
    expect(router.currentRoute.value.hash).toBe('')
  })

  it('sends the code from the link when the form is submitted', async () => {
    const server = new FakeServer().antiforgery('t').on('POST', '/api/v1/auth/local/setup', 204).on('GET', '/api/v1/me', 200, me)
    const { options } = await mountOptions(server, '/setup#code=K7M2P9XQ4T')
    const wrapper = mount(SetupPage, options)
    await flushPromises()

    await wrapper.get('input[name="userName"]').setValue('lukas')
    await wrapper.get('input[name="password"]').setValue('correct horse battery staple')
    await wrapper.get('input[name="repeat"]').setValue('correct horse battery staple')
    await wrapper.get('form').trigger('submit')
    await flushPromises()

    expect(JSON.parse(server.request('POST', '/api/v1/auth/local/setup')!.body).setupCode).toBe('K7M2P9XQ4T')
  })

  it('ignores a fragment that is not a code', async () => {
    const server = new FakeServer().antiforgery('t')
    const { options, router } = await mountOptions(server, '/setup#other=1')
    const wrapper = mount(SetupPage, options)
    await flushPromises()

    expect((wrapper.get('input[name="setupCode"]').element as HTMLInputElement).value).toBe('')
    expect(router.currentRoute.value.hash).toBe('#other=1')
  })

  it.each([
    ['en', 'auth.setup_code_required', 'needs the setup code'],
    ['en', 'auth.setup_code_invalid', 'setup code is wrong'],
    ['de', 'auth.setup_code_required', 'Einrichtungscode'],
    ['de', 'auth.setup_code_invalid', 'Einrichtungscode'],
  ] as const)('explains the problem %s %s and keeps the values', async (language, code, text) => {
    const server = new FakeServer().antiforgery('t').on('POST', '/api/v1/auth/local/setup', 400, { code, detail: 'server text' })
    const { options } = await mountOptions(server, '/setup', { language })
    const wrapper = mount(SetupPage, options)

    await wrapper.get('input[name="setupCode"]').setValue('AAAAAAAAAA')
    await wrapper.get('input[name="userName"]').setValue('lukas')
    await wrapper.get('input[name="password"]').setValue('correct horse battery staple')
    await wrapper.get('input[name="repeat"]').setValue('correct horse battery staple')
    await wrapper.get('form').trigger('submit')
    await flushPromises()

    const alert = wrapper.get('[role="alert"]').text()
    expect(alert).toContain(text)
    expect(alert).toContain('marshal setup-code')
    expect(alert).not.toContain('server text')
    expect((wrapper.get('input[name="setupCode"]').element as HTMLInputElement).value).toBe('AAAAAAAAAA')
  })

  it('tells where the code comes from', async () => {
    const { options } = await mountOptions(new FakeServer().antiforgery('t'), '/setup')
    const wrapper = mount(SetupPage, options)

    expect(wrapper.text()).toContain('marshal setup-code')
  })
})
