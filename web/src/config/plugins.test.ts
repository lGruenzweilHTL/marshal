import { flushPromises, mount } from '@vue/test-utils'
import { describe, expect, it } from 'vitest'
import ConfigView from './ConfigView.vue'
import PluginView from './PluginView.vue'
import { FakeServer, json } from '../testing/fakeServer'
import { me, mountOptions } from '../testing/mountApp'
import { plugin, pluginDetail } from '../testing/pluginFixtures'

const admin = { ...me, roles: ['admin'], scopes: ['conversation:write', 'admin'] }
const base = '/api/v1/config/plugins'

async function mountPlugin(detail: ReturnType<typeof pluginDetail>, options: { language?: 'en' | 'de'; server?: (fake: FakeServer) => void } = {}) {
  const fake = new FakeServer().on('GET', '/api/v1/me', 200, admin).on('GET', `${base}/sunshade`, 200, detail).on('POST', `${base}/sunshade/decision`, 200, plugin({ state: 'active', approval: 'approved' })).antiforgery('token')
  options.server?.(fake)
  const mounted = await mountOptions(fake, '/system/config/plugins/sunshade', { language: options.language })
  const wrapper = mount(PluginView, { ...mounted.options, attachTo: document.body })
  await flushPromises()
  return { wrapper, fake, router: mounted.router }
}

async function mountList(plugins: unknown[], problems: unknown[] = []) {
  const summary = { errors: [], skills: [{ name: 'shade-advice', description: 'When to close.', files: [], plugin: 'sunshade' }], templates: [], mcpServers: [], riskRules: [], models: [], satellites: [], editable: true, editBlockedReason: null }
  const fake = new FakeServer().on('GET', '/api/v1/me', 200, admin).on('GET', '/api/v1/config', 200, summary).on('GET', '/api/v1/config/mcp-tools/pending', 200, []).on('GET', base, 200, { plugins, problems })
  const { options } = await mountOptions(fake, '/system/config')
  const wrapper = mount(ConfigView, options)
  await flushPromises()
  return wrapper
}

describe('plugins in the config view', () => {
  it('lists every plugin with state and tool count and links to its page', async () => {
    const wrapper = await mountList([
      plugin({ id: 'proxmox', name: 'Proxmox', bundled: true, state: 'active', approval: null }),
      plugin(),
      plugin({ id: 'blinds', name: 'Blinds', state: 'incomplete', approval: 'approved', missing: ['connections.api.url'] }),
      plugin({ id: 'broken', name: null, description: null, state: 'invalid', approval: null, permissions: null, problems: [{ file: 'plugin.yaml', path: 'id', line: 2, column: 5, message: 'must equal the folder name.' }] }),
    ])

    const row = (id: string) => wrapper.get(`[data-plugin="${id}"]`)
    expect(row('proxmox').text()).toContain('part of Marshal')
    expect(row('sunshade').text()).toContain('waits for approval')
    expect(row('sunshade').text()).toContain('2 tools')
    expect(row('sunshade').attributes('href')).toBe('/system/config/plugins/sunshade')
    expect(row('blinds').text()).toContain('connections.api.url')
    expect(row('broken').text()).toContain('must equal the folder name.')
    expect(wrapper.get('[data-edit="plugins.yaml"]').attributes('href')).toBe('/system/config/edit/plugins.yaml')
  })

  it('shows settings that belong to no plugin, and no edit link for a skill of a plugin', async () => {
    const wrapper = await mountList([], [{ file: 'plugins.yaml', path: 'plugins.sunshde', line: null, column: null, message: 'belongs to no plugin.' }])

    expect(wrapper.get('[data-test="plugin-problems"]').text()).toContain('plugins.sunshde')
    expect(wrapper.get('#plugins').text()).toContain('No plugins.')
    expect(wrapper.find('[data-edit="skills/shade-advice/SKILL.md"]').exists()).toBe(false)
    expect(wrapper.get('[data-skill="shade-advice"]').text()).toContain('from plugin sunshade')
  })
})

describe('PluginView', () => {
  it('shows what the plugin may do before its files', async () => {
    const { wrapper } = await mountPlugin(pluginDetail())

    const text = wrapper.text()
    expect(text.indexOf('What it may do')).toBeLessThan(text.indexOf('Files'))
    expect(text.indexOf('Files')).toBeLessThan(text.lastIndexOf('Approve'))
    const status = wrapper.get('[data-tool="sunshade.status"]').text()
    expect(status).toContain('Runs without asking')
    expect(status).toContain('Its results are trusted')
    expect(status).toContain('Only reads (GET)')
    const set = wrapper.get('[data-tool="sunshade.set"]').text()
    expect(set).toContain('Asks before every call')
    expect(set).toContain('third-party content')
    expect(set).toContain('Can change things (GET, POST)')
    const connection = wrapper.get('[data-connection="api"]').text()
    expect(connection).toContain('http://shades.lan/')
    expect(connection).toContain('sunshade_token')
    expect(wrapper.get('[data-permission-skill="shade-advice"]').text()).toContain('When to close.')
    expect(wrapper.get('[data-file="plugin.js"]').text()).toContain('export function status')
  })

  it('marks changed, new and removed permissions of an update and shows the file differences', async () => {
    const before = pluginDetail().plugin.permissions!
    const { wrapper } = await mountPlugin(
      pluginDetail({
        approvedPermissions: {
          ...before,
          tools: [{ ...before.tools[0]!, tier: 'confirm' }, { ...before.tools[0]!, name: 'sunshade.old' }],
          connections: [],
        },
        approvedFiles: { 'plugin.js': "export function status() { return 'old'; }\n", 'README.md': 'gone\n', 'plugin.yaml': pluginDetail().files['plugin.yaml']! },
      }),
    )

    const status = wrapper.get('[data-tool="sunshade.status"]')
    expect(status.get('[data-change]').text()).toBe('changed')
    expect(status.text()).toContain('Before: Asks before every call')
    expect(wrapper.get('[data-tool="sunshade.set"] [data-change]').text()).toBe('new')
    expect(wrapper.get('[data-connection="api"] [data-change]').text()).toBe('new')
    expect(wrapper.get('[data-test="removed"]').text()).toContain('sunshade.old')
    expect(wrapper.get('[data-file="plugin.js"] [data-side="before"] .changed').text()).toContain("'old'")
    expect(wrapper.get('[data-file="plugin.js"]').attributes('open')).toBeDefined()
    expect(wrapper.get('[data-file="plugin.yaml"]').attributes('open')).toBeUndefined()
    expect(wrapper.get('[data-file="README.md"]').text()).toContain('removed')
  })

  it('shows plugin text as text, never as HTML', async () => {
    const { wrapper } = await mountPlugin(pluginDetail())

    expect(wrapper.get('[data-tool="sunshade.status"]').text()).toContain('<b>every</b>')
    expect(wrapper.find('[data-tool] b').exists()).toBe(false)
  })

  it('approves the version that is on screen', async () => {
    const { wrapper, fake } = await mountPlugin(pluginDetail())
    fake.on('GET', `${base}/sunshade`, 200, pluginDetail({ plugin: plugin({ state: 'active', approval: 'approved' }) }))

    await wrapper.get('[data-test="approve"]').trigger('click')
    await flushPromises()

    expect(JSON.parse(fake.request('POST', `${base}/sunshade/decision`)!.body)).toEqual({ fingerprint: 'f1', approve: true })
    expect(wrapper.find('[data-test="approve"]').exists()).toBe(false)
    expect(wrapper.find('[data-test="withdraw"]').exists()).toBe(true)
  })

  it('loads the new version when the files changed during the review', async () => {
    const { wrapper, fake } = await mountPlugin(pluginDetail(), {
      server: (server) => server.handle('POST', `${base}/sunshade/decision`, () => json(409, { title: 'plugin.changed', code: 'plugin.changed', detail: 'changed' })),
    })
    fake.on('GET', `${base}/sunshade`, 200, pluginDetail({ fingerprint: 'f2', files: { 'plugin.yaml': 'id: sunshade\n', 'plugin.js': '// newer\n' } }))

    await wrapper.get('[data-test="approve"]').trigger('click')
    await flushPromises()

    expect(wrapper.get('[data-test="stale"]').text()).toContain('changed while you were reading')
    expect(wrapper.get('[data-file="plugin.js"]').text()).toContain('// newer')
    fake.on('POST', `${base}/sunshade/decision`, 200, plugin({ state: 'active', approval: 'approved' }))
    await wrapper.get('[data-test="approve"]').trigger('click')
    await flushPromises()
    expect(JSON.parse(fake.request('POST', `${base}/sunshade/decision`)!.body)).toEqual({ fingerprint: 'f2', approve: true })
    expect(wrapper.find('[data-test="stale"]').exists()).toBe(false)
  })

  it('asks before withdrawing an approval', async () => {
    const { wrapper, fake } = await mountPlugin(pluginDetail({ plugin: plugin({ state: 'active', approval: 'approved' }) }))

    await wrapper.get('[data-test="withdraw"]').trigger('click')
    expect(fake.count('POST', `${base}/sunshade/decision`)).toBe(0)
    const confirm = document.querySelector<HTMLButtonElement>('[data-test="confirm-withdraw"]')!
    confirm.click()
    await flushPromises()

    expect(JSON.parse(fake.request('POST', `${base}/sunshade/decision`)!.body)).toEqual({ fingerprint: 'f1', approve: false })
  })

  it('lists the problems of an invalid plugin and offers no decision', async () => {
    const { wrapper } = await mountPlugin(
      pluginDetail({ plugin: plugin({ state: 'invalid', approval: null, permissions: null, problems: [{ file: 'plugin.yaml', path: 'ports', line: 21, column: 1, message: 'is not a known key.' }] }) }),
    )

    expect(wrapper.get('[data-test="problems"]').text()).toContain('plugin.yaml:21:1')
    expect(wrapper.find('[data-test="approve"]').exists()).toBe(false)
    expect(wrapper.find('[data-test="withdraw"]').exists()).toBe(false)
  })

  it('names missing values of an approved plugin and shows the lines to add', async () => {
    const { wrapper } = await mountPlugin(pluginDetail({ plugin: plugin({ state: 'incomplete', approval: 'approved', missing: ['connections.api.url', 'settings.maxWind'] }) }))

    expect(wrapper.get('[data-test="missing"]').text()).toContain('plugins:\n  sunshade:\n    connections:\n      api:\n        url: …\n    settings:\n      maxWind: …')
  })

  it('offers no decision for a plugin that is part of Marshal', async () => {
    const { wrapper } = await mountPlugin(pluginDetail({ plugin: plugin({ bundled: true, state: 'active', approval: null }) }))

    expect(wrapper.text()).toContain('part of Marshal')
    expect(wrapper.find('[data-test="withdraw"]').exists()).toBe(false)
  })

  it('names marshal.yaml for a plugin of Marshal that is not set up', async () => {
    const { wrapper } = await mountPlugin(pluginDetail({ plugin: plugin({ bundled: true, state: 'disabled', approval: null }) }))

    expect(wrapper.get('[data-test="notice"]').text()).toContain('marshal.yaml')
    expect(wrapper.find('[data-test="open-settings"]').exists()).toBe(false)
  })

  it('is available in German', async () => {
    const { wrapper } = await mountPlugin(pluginDetail(), { language: 'de' })

    expect(wrapper.text()).toContain('Was es darf')
    expect(wrapper.get('[data-test="approve"]').text()).toBe('Freigeben')
  })
})
