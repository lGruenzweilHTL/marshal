import { flushPromises, mount } from '@vue/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'
import SecurityView from './SecurityView.vue'
import { passkeysKey, type Passkeys } from '../auth/passkeys'
import { FakeServer } from '../testing/fakeServer'
import { me, mountOptions } from '../testing/mountApp'

const user = { ...me, scopes: ['conversation:write', 'tasks:read', 'tasks:write'] }

const stats = ['stats:cost', 'stats:attention', 'stats:tasks', 'stats:schedule']
const grantable = {
  standalone: ['conversation:write', 'aitasks:write'],
  groups: [
    { name: 'stats', scopes: stats },
    { name: 'tasks', scopes: ['tasks:read', 'tasks:write'] },
    { name: 'mcp', scopes: ['mcp:read', 'mcp:write'] },
  ],
  presets: [{ name: 'home-assistant', scopes: ['conversation:write', 'aitasks:write', ...stats] }],
}

function token(overrides: Record<string, unknown> = {}) {
  return { id: 't-1', name: 'Home Assistant', scopes: ['conversation:write'], kind: 'standard', createdAt: '2026-09-01T10:00:00Z', expiresAt: null, revokedAt: null, readOnly: false, ...overrides }
}

function server(providers = [{ name: 'local', type: 'local', displayName: 'Local account' }]) {
  return new FakeServer()
    .antiforgery('t')
    .on('GET', '/api/v1/me', 200, user)
    .on('GET', '/api/v1/auth/providers', 200, providers)
    .on('GET', '/api/v1/me/tokens/scopes', 200, grantable)
    .on('GET', '/api/v1/me/tokens', 200, [
      token(),
      token({ id: 't-2', name: 'old', revokedAt: '2026-09-02T10:00:00Z' }),
      token({ id: 't-3', name: 'executor', kind: 'executorCallback', readOnly: true }),
    ])
    .on('GET', '/api/v1/auth/local/passkeys', 200, [
      { id: 'pk-1', name: 'Phone', createdAt: '2026-09-01T10:00:00Z' },
      { id: 'pk-2', name: null, createdAt: '2026-09-02T10:00:00Z' },
    ])
}

const passkeys: Passkeys = { supported: () => true, get: async () => '{}', create: async () => '{"id":"new-key"}' }

async function mountSecurity(fake: FakeServer, language: 'en' | 'de' = 'en', passkeysOverride: Passkeys = passkeys) {
  const mounted = await mountOptions(fake, '/security', { language })
  const wrapper = mount(SecurityView, {
    attachTo: document.body,
    global: { ...mounted.options.global, provide: { ...mounted.options.global.provide, [passkeysKey as symbol]: passkeysOverride } },
  })
  await flushPromises()
  return wrapper
}

describe('SecurityView', () => {
  afterEach(() => {
    vi.restoreAllMocks()
    document.body.innerHTML = ''
  })

  it('lists tokens; only active standard tokens can be revoked', async () => {
    const wrapper = await mountSecurity(server())

    expect(wrapper.get('[data-token="t-1"]').text()).toContain('conversation:write')
    expect(wrapper.get('[data-token="t-1"]').find('[data-test="revoke"]').exists()).toBe(true)
    expect(wrapper.get('[data-token="t-2"]').text()).toContain('revoked')
    expect(wrapper.get('[data-token="t-2"]').find('[data-test="revoke"]').exists()).toBe(false)
    expect(wrapper.get('[data-token="t-3"]').text()).toContain('read-only')
    expect(wrapper.get('[data-token="t-3"]').find('[data-test="revoke"]').exists()).toBe(false)
  })

  it('creates a token with the user’s own scopes and shows the plaintext once', async () => {
    const fake = server().on('POST', '/api/v1/me/tokens', 201, { info: token({ id: 't-9', name: 'script' }), token: 'mrs_secret_value' })
    const wrapper = await mountSecurity(fake)

    const offered = wrapper.findAll('input[name="scope"]').map((input) => input.attributes('value'))
    expect(offered).toEqual(['conversation:write', 'aitasks:write', ...stats, 'tasks:read', 'tasks:write', 'mcp:read', 'mcp:write'])
    expect(new Set(offered).size).toBe(offered.length)
    await wrapper.get('input[name="tokenName"]').setValue('script')
    await wrapper.get('input[name="scope"][value="tasks:read"]').setValue(true)
    await wrapper.get('form[data-test="create-token"]').trigger('submit')
    await flushPromises()

    expect(JSON.parse(fake.request('POST', '/api/v1/me/tokens')!.body)).toEqual({ name: 'script', scopes: ['tasks:read'], expiresAt: null, kind: null })
    expect(wrapper.get('[data-test="new-token"]').text()).toContain('mrs_secret_value')
    expect(fake.count('GET', '/api/v1/me/tokens')).toBe(2)

    await wrapper.get('[data-test="dismiss-token"]').trigger('click')
    expect(wrapper.text()).not.toContain('mrs_secret_value')
  })

  it('explains the MCP scopes in the token dialog, in English and German', async () => {
    const english = await mountSecurity(server())
    const read = english.get('input[name="scope"][value="mcp:read"]').element.closest('label')!
    const write = english.get('input[name="scope"][value="mcp:write"]').element.closest('label')!

    expect(read.textContent).toContain('memory, notes and tasks')
    expect(write.textContent).toContain('ask Marshal to act')
    expect(english.get('input[name="scope"][value="stats:cost"]').element.closest('label')!.querySelector('.description')).not.toBeNull()

    document.body.innerHTML = ''
    const german = await mountSecurity(server(), 'de')
    expect(german.get('input[name="scope"][value="mcp:write"]').element.closest('label')!.textContent).toContain('Marshal handeln lassen')
  })

  it('shows a scope without a translation by its name', async () => {
    const fake = server().on('GET', '/api/v1/me/tokens/scopes', 200, { ...grantable, standalone: ['future:scope'], groups: [{ name: 'later', scopes: ['later:a'] }], presets: [] })
    const wrapper = await mountSecurity(fake)

    const label = wrapper.get('input[name="scope"][value="future:scope"]').element.closest('label')!
    expect(label.textContent).toContain('future:scope')
    expect(label.querySelector('.description')).toBeNull()
    expect(wrapper.get('input[name="scope-group"][value="later"]').element.closest('label')!.textContent).toContain('later')
  })

  it('selects and clears a whole group and shows the mixed state', async () => {
    const wrapper = await mountSecurity(server())
    const group = () => wrapper.get('input[name="scope-group"][value="stats"]')
    const checked = () => wrapper.findAll('input[name="scope"]').filter((input) => (input.element as HTMLInputElement).checked).map((input) => input.attributes('value'))

    await group().setValue(true)
    expect(checked()).toEqual(stats)
    expect((group().element as HTMLInputElement).checked).toBe(true)
    expect((group().element as HTMLInputElement).indeterminate).toBe(false)

    await wrapper.get('input[name="scope"][value="stats:cost"]').setValue(false)
    expect((group().element as HTMLInputElement).indeterminate).toBe(true)
    expect((group().element as HTMLInputElement).checked).toBe(false)

    await group().setValue(true)
    expect(checked()).toEqual(stats)
    await group().setValue(false)
    expect(checked()).toEqual([])
    expect((group().element as HTMLInputElement).indeterminate).toBe(false)
  })

  it('selects the scopes of a preset, keeps each removable and sends only individual scopes', async () => {
    const fake = server().on('POST', '/api/v1/me/tokens', 201, { info: token(), token: 'x' })
    const wrapper = await mountSecurity(fake)

    await wrapper.get('[data-preset="home-assistant"]').trigger('click')
    await wrapper.get('input[name="scope"][value="stats:cost"]').setValue(false)
    expect((wrapper.get('input[name="scope-group"][value="stats"]').element as HTMLInputElement).indeterminate).toBe(true)

    await wrapper.get('input[name="tokenName"]').setValue('ha')
    await wrapper.get('form[data-test="create-token"]').trigger('submit')
    await flushPromises()

    const body = JSON.parse(fake.request('POST', '/api/v1/me/tokens')!.body)
    expect(body.scopes.slice().sort()).toEqual(['aitasks:write', 'conversation:write', 'stats:attention', 'stats:schedule', 'stats:tasks'])
  })

  it('marks admin as full access', async () => {
    const fake = server().on('GET', '/api/v1/me/tokens/scopes', 200, { ...grantable, standalone: [...grantable.standalone, 'admin'] })
    const wrapper = await mountSecurity(fake)

    const row = wrapper.get('input[name="scope"][value="admin"]').element.closest('label')!
    expect(row.closest('[data-admin]')!.textContent).toContain('Full access')
    expect(row.closest('[data-admin]')).not.toBeNull()
  })

  it('shows an error with retry when the scopes cannot be loaded', async () => {
    const fake = server().on('GET', '/api/v1/me/tokens/scopes', 500, { title: 'boom' })
    const wrapper = await mountSecurity(fake)

    expect(wrapper.find('input[name="scope"]').exists()).toBe(false)
    expect(wrapper.find('form[data-test="create-token"] .load-state.error').exists()).toBe(true)
    expect(wrapper.get('form[data-test="create-token"] button[type="submit"]').attributes('disabled')).toBeDefined()
  })

  it('sends the expiry as the end of the chosen day', async () => {
    const fake = server().on('POST', '/api/v1/me/tokens', 201, { info: token(), token: 'x' })
    const wrapper = await mountSecurity(fake)

    await wrapper.get('input[name="tokenName"]').setValue('temp')
    await wrapper.get('input[name="scope"][value="conversation:write"]').setValue(true)
    await wrapper.get('input[name="expiresAt"]').setValue('2026-12-31')
    await wrapper.get('form[data-test="create-token"]').trigger('submit')
    await flushPromises()

    const expiresAt = JSON.parse(fake.request('POST', '/api/v1/me/tokens')!.body).expiresAt as string
    expect(new Date(expiresAt).getTime()).toBe(new Date(2026, 11, 31, 23, 59, 59).getTime())
  })

  it('revokes a token only after confirming in a dialog', async () => {
    const fake = server().on('DELETE', '/api/v1/me/tokens/t-1', 204)
    const wrapper = await mountSecurity(fake)

    await wrapper.get('[data-token="t-1"] [data-test="revoke"]').trigger('click')
    await flushPromises()
    expect(fake.count('DELETE', '/api/v1/me/tokens/t-1')).toBe(0)

    ;(document.body.querySelector('[data-test="confirm-revoke"]') as HTMLButtonElement).click()
    await flushPromises()

    expect(fake.count('DELETE', '/api/v1/me/tokens/t-1')).toBe(1)
    expect(fake.count('GET', '/api/v1/me/tokens')).toBe(2)
  })

  it('adds a passkey when the local provider is active', async () => {
    const fake = server()
      .on('POST', '/api/v1/auth/local/passkeys/creation-options', 200, { challenge: 'c' })
      .on('POST', '/api/v1/auth/local/passkeys', 204)
    const wrapper = await mountSecurity(fake)

    await wrapper.get('input[name="passkeyName"]').setValue('Phone')
    await wrapper.get('form[data-test="add-passkey"]').trigger('submit')
    await flushPromises()

    expect(JSON.parse(fake.request('POST', '/api/v1/auth/local/passkeys')!.body)).toEqual({ credentialJson: '{"id":"new-key"}', name: 'Phone' })
    expect(wrapper.find('[data-test="passkey-added"]').exists()).toBe(true)
  })

  it('says that the device already has a passkey', async () => {
    const failing: Passkeys = { ...passkeys, create: async () => Promise.reject(new DOMException('x', 'InvalidStateError')) }
    const fake = server().on('POST', '/api/v1/auth/local/passkeys/creation-options', 200, { challenge: 'c' })
    const wrapper = await mountSecurity(fake, 'en', failing)

    await wrapper.get('form[data-test="add-passkey"]').trigger('submit')
    await flushPromises()

    expect(wrapper.get('[data-test="passkey-error"]').text()).toContain('already has a passkey')
  })

  it('lists passkeys and removes one after a confirmation', async () => {
    const fake = server().on('DELETE', '/api/v1/auth/local/passkeys/pk-1', 204)
    const wrapper = await mountSecurity(fake)

    expect(wrapper.get('[data-passkey="pk-1"]').text()).toContain('Phone')
    expect(wrapper.get('[data-passkey="pk-2"]').text()).toContain('Passkey')
    await wrapper.get('[data-passkey="pk-1"] [data-test="remove-passkey"]').trigger('click')
    await flushPromises()
    expect(fake.count('DELETE', '/api/v1/auth/local/passkeys/pk-1')).toBe(0)
    ;(document.body.querySelector('[data-test="confirm-remove-passkey"]') as HTMLButtonElement).click()
    await flushPromises()

    expect(fake.count('DELETE', '/api/v1/auth/local/passkeys/pk-1')).toBe(1)
    expect(fake.count('GET', '/api/v1/auth/local/passkeys')).toBe(2)
  })

  it('explains why the last way to sign in stays', async () => {
    const fake = server().on('DELETE', '/api/v1/auth/local/passkeys/pk-1', 409, { code: 'auth.last_credential' })
    const wrapper = await mountSecurity(fake)

    await wrapper.get('[data-passkey="pk-1"] [data-test="remove-passkey"]').trigger('click')
    await flushPromises()
    ;(document.body.querySelector('[data-test="confirm-remove-passkey"]') as HTMLButtonElement).click()
    await flushPromises()

    expect(document.body.textContent).toContain('your last way to sign in')
  })

  it('lists passkeys in a browser that cannot create one', async () => {
    const wrapper = await mountSecurity(server(), 'en', { ...passkeys, supported: () => false })

    expect(wrapper.find('[data-passkey="pk-1"]').exists()).toBe(true)
    expect(wrapper.find('form[data-test="add-passkey"]').exists()).toBe(false)
  })

  it('shows a token past its expiry as expired', async () => {
    const fake = server().on('GET', '/api/v1/me/tokens', 200, [token({ expiresAt: new Date(Date.now() - 3 * 86_400_000).toISOString() })])
    const wrapper = await mountSecurity(fake)

    expect(wrapper.get('[data-token="t-1"]').text()).toContain('expired')
    expect(wrapper.get('[data-token="t-1"]').text()).not.toContain('-')
  })

  it('links to the secrets section', async () => {
    const wrapper = await mountSecurity(server())

    expect(wrapper.get('nav a[href="/security/secrets"]').text()).toContain('Secrets')
  })

  it('speaks German', async () => {
    const wrapper = await mountSecurity(server(), 'de')

    expect(wrapper.get('h1').text()).toBe('Sicherheit')
    expect(wrapper.get('[data-token="t-2"]').text()).toContain('widerrufen')
  })

  it('hides passkeys without a local provider', async () => {
    const wrapper = await mountSecurity(server([{ name: 'authentik', type: 'oidc', displayName: 'Authentik' }]))

    expect(wrapper.find('form[data-test="add-passkey"]').exists()).toBe(false)
  })
})
