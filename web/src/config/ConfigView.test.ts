import { flushPromises, mount } from '@vue/test-utils'
import { describe, expect, it } from 'vitest'
import ConfigView from './ConfigView.vue'
import { FakeServer } from '../testing/fakeServer'
import { me, mountOptions } from '../testing/mountApp'
import { useViewport } from '../testing/viewport'

const admin = { ...me, roles: ['admin'], scopes: ['conversation:write', 'admin'] }

const summary = {
  errors: [
    { file: 'risk.yaml', message: 'risk[0].tier must be safe, confirm or forbidden.', previousVersionActive: true },
    { file: 'skills/broken/SKILL.md', message: 'broken/SKILL.md: frontmatter is missing.', previousVersionActive: false },
  ],
  skills: [{ name: 'weather', description: 'Answers weather questions.', files: ['references/codes.md'] }],
  templates: [
    { name: 'default', description: 'General assistant for conversation turns.', modelTier: null, tools: ['*'], skills: null, maxSteps: null, maxAdvisorCalls: null, builtIn: true },
    { name: 'rss-scorer', description: 'Scores feed items.', modelTier: 'fast', tools: ['rss.*'], skills: [], maxSteps: 4, maxAdvisorCalls: 0, builtIn: false },
  ],
  mcpServers: [
    {
      id: 'ha',
      namespace: 'ha',
      transport: 'http',
      target: 'http://ha.local:8123/api/mcp',
      untrusted: false,
      authTokenSecret: 'ha_token',
      environmentSecrets: [],
      state: 'down',
      error: 'Connection refused',
      toolCount: 0,
      file: 'ha.yaml',
      untrustedTools: ['todo__get_items'],
      warnings: ["untrustedTools entry 'todo__get_items' matches no tool of MCP server ha."],
    },
    {
      id: 'search',
      namespace: 'search',
      transport: 'stdio',
      target: 'npx search',
      untrusted: true,
      authTokenSecret: null,
      environmentSecrets: [],
      state: 'connected',
      error: null,
      toolCount: 2,
      file: 'search.yaml',
      untrustedTools: [],
      warnings: [],
    },
    {
      id: 'tools',
      namespace: 'tools',
      transport: 'http',
      target: 'http://tools/mcp',
      untrusted: false,
      authTokenSecret: null,
      environmentSecrets: [],
      state: 'connected',
      error: null,
      toolCount: 1,
      file: 'tools.yaml',
      untrustedTools: [],
      warnings: [],
    },
  ],
  riskRules: [{ tool: 'ha.*', match: { domain: ['lock'] }, args: {}, tier: 'confirm' }],
  models: [
    { key: 'claude', tier: 'advisor', provider: 'anthropic', model: 'claude-opus-4-1', endpoint: null, apiKeySecret: 'anthropic_key', vision: true, tools: true, contextLength: 200000 },
  ],
  satellites: [{ id: 'assist_satellite.kids_room', verbosity: 'short', notes: null, denyTools: ['mail.*'], denyConfirm: [] }],
}

async function mountConfig(status = 200, body: unknown = summary, language: 'en' | 'de' = 'en') {
  const fake = new FakeServer().on('GET', '/api/v1/me', 200, admin).on('GET', '/api/v1/config', status, body).on('GET', '/api/v1/config/mcp-tools/pending', 200, []).on('GET', '/api/v1/config/plugins', 200, { plugins: [], problems: [] })
  const { options } = await mountOptions(fake, '/system/config', { language })
  const wrapper = mount(ConfigView, options)
  await flushPromises()
  return wrapper
}

describe('ConfigView editing', () => {
  const editable = { ...summary, editable: true, editBlockedReason: null }

  it('links every file to its place in the editor when editable', async () => {
    const wrapper = await mountConfig(200, editable)

    const links = Object.fromEntries(wrapper.findAll('[data-edit]').map((link) => [link.attributes('data-edit'), link.attributes('href')]))
    expect(links).toMatchObject({
      'marshal.yaml': '/system/config/edit/marshal.yaml',
      'risk.yaml': '/system/config/edit/risk.yaml',
      'satellites.yaml': '/system/config/edit/satellites.yaml',
      'mcp/ha.yaml': '/system/config/edit/mcp/ha.yaml',
      'skills/weather/SKILL.md': '/system/config/edit/skills/weather/SKILL.md',
      'templates/rss-scorer.md': '/system/config/edit/templates/rss-scorer.md',
    })
    expect(wrapper.find('[data-edit="templates/default.md"]').exists()).toBe(false)
    expect(wrapper.get('[data-edit="risk.yaml"]').attributes('aria-label')).toBe('Edit risk.yaml')
    expect(wrapper.get('[data-test="edit-files"]').attributes('href')).toBe('/system/config/edit')
    expect(wrapper.find('[data-test="read-only-note"]').exists()).toBe(false)
  })

  it.each([
    ['readOnly', 'read-only'],
    ['demo', 'Demo mode'],
  ])('shows a note instead of edit links when blocked by %s', async (reason, text) => {
    const wrapper = await mountConfig(200, { ...summary, editable: false, editBlockedReason: reason })

    expect(wrapper.get('[data-test="read-only-note"]').text()).toContain(text)
    expect(wrapper.find('[data-edit]').exists()).toBe(false)
    expect(wrapper.find('[data-test="edit-files"]').exists()).toBe(false)
  })

  it('speaks German', async () => {
    const wrapper = await mountConfig(200, { ...summary, editable: false, editBlockedReason: 'readOnly' }, 'de')

    expect(wrapper.get('[data-test="read-only-note"]').text()).toContain('schreibgeschützt')
  })
})

describe('ConfigView', () => {
  it('shows skills, templates, MCP servers, risk rules, models and satellites', async () => {
    const wrapper = await mountConfig()

    expect(wrapper.get('[data-skill="weather"]').text()).toContain('Answers weather questions.')
    const scorer = wrapper.get('[data-template="rss-scorer"]').text()
    for (const part of ['fast', 'rss.*', '4']) expect(scorer).toContain(part)
    expect(wrapper.get('[data-template="default"]').text()).toContain('built-in')
    const server = wrapper.get('[data-server="ha"]').text()
    for (const part of ['down', 'Connection refused', 'http://ha.local:8123/api/mcp', 'ha_token']) expect(server).toContain(part)
    const rule = wrapper.get('[data-rule="0"]').text()
    for (const part of ['ha.*', 'domain', 'lock', 'confirm']) expect(rule).toContain(part)
    const model = wrapper.get('[data-model="claude"]').text()
    for (const part of ['anthropic', 'claude-opus-4-1', 'anthropic_key']) expect(model).toContain(part)
    expect(wrapper.get('[data-satellite="assist_satellite.kids_room"]').text()).toContain('mail.*')
  })

  it('shows which MCP tools are untrusted and server warnings', async () => {
    const wrapper = await mountConfig()

    const ha = wrapper.get('[data-server="ha"] .untrusted')
    expect(ha.text()).toBe('some (1)')
    expect(ha.attributes('title')).toBe('todo__get_items')
    expect(wrapper.get('[data-server="search"] .untrusted').text()).toBe('all')
    expect(wrapper.get('[data-server="tools"] .untrusted').text()).toBe('no')
    expect(wrapper.get('[data-server="ha"] .warning').text()).toContain("'todo__get_items' matches no tool")
    expect(wrapper.find('[data-server="tools"] .warning').exists()).toBe(false)
  })

  it('shows untrusted MCP tools in German', async () => {
    const wrapper = await mountConfig(200, summary, 'de')

    expect(wrapper.get('[data-server="ha"] .untrusted').text()).toBe('einige (1)')
    expect(wrapper.get('[data-server="search"] .untrusted').text()).toBe('alle')
    expect(wrapper.get('[data-server="tools"] .untrusted').text()).toBe('nein')
  })

  it('shows failed loads and whether the previous version stays active', async () => {
    const wrapper = await mountConfig()

    const risk = wrapper.get('[data-error="risk.yaml"]').text()
    expect(risk).toContain('tier must be safe')
    expect(risk).toContain('previous version active')
    expect(wrapper.get('[data-error="skills/broken/SKILL.md"]').text()).toContain('skipped')
  })

  it('has no editing controls without tools waiting for approval', async () => {
    const wrapper = await mountConfig()

    expect(wrapper.findAll('input, textarea, select, button')).toHaveLength(0)
  })

  it('explains a missing admin scope', async () => {
    const wrapper = await mountConfig(403, { status: 403 })

    expect(wrapper.get('[role="alert"]').text()).toContain('admin')
  })

  it('links back to System and to each section', async () => {
    const wrapper = await mountConfig()

    expect(wrapper.get('[data-test="back"]').attributes('href')).toBe('/system')
    expect(wrapper.get('[data-test="skipped"]').text()).toContain('2 files were skipped')
    for (const section of ['models', 'mcp', 'risk', 'templates', 'skills', 'satellites']) expect(wrapper.find(`#${section}`).exists()).toBe(true)
  })

  it('speaks German', async () => {
    const wrapper = await mountConfig(200, summary, 'de')

    expect(wrapper.get('h1').text()).toBe('Konfiguration')
    expect(wrapper.get('[data-error="risk.yaml"]').text()).toContain('vorherige Version aktiv')
  })
})

describe('ConfigView section links', () => {
  it('scrolls to the section and stays on the configuration view', async () => {
    useViewport('desktop')
    const scrolled: Element[] = []
    Element.prototype.scrollIntoView = function (this: Element) {
      scrolled.push(this)
    }
    const fake = new FakeServer().on('GET', '/api/v1/me', 200, admin).on('GET', '/api/v1/config', 200, summary).on('GET', '/api/v1/config/mcp-tools/pending', 200, []).on('GET', '/api/v1/config/plugins', 200, { plugins: [], problems: [] })
    const { options, router } = await mountOptions(fake, '/system/config')
    const wrapper = mount(ConfigView, { ...options, attachTo: document.body })
    await flushPromises()

    // The href carries the whole path: a bare "#mcp" would resolve against <base href> and lead to Home.
    const link = wrapper.get('a[href="/system/config#mcp"]')
    await link.trigger('click')
    await flushPromises()

    expect(scrolled.map((element) => element.id)).toEqual(['mcp'])
    expect(router.currentRoute.value.path).toBe('/system/config')
    wrapper.unmount()
    delete (Element.prototype as { scrollIntoView?: unknown }).scrollIntoView
  })
})
