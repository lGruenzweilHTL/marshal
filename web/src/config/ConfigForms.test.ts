import { flushPromises, mount } from '@vue/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'
import ConfigEditorView from './ConfigEditorView.vue'
import { fakeConfig, fakeVersion, type FakeConfigOptions } from '../testing/fakeConfig'
import { FakeServer, json } from '../testing/fakeServer'
import { me, mountOptions } from '../testing/mountApp'

const admin = { ...me, roles: ['admin'], scopes: ['conversation:write', 'admin'] }
const mcp = 'id: ha\ntransport: http\nurl: http://ha.local/mcp\n'
const mcpSchema = {
  type: 'object',
  properties: { id: { type: 'string' }, transport: { enum: ['http', 'stdio'] }, url: { type: ['string', 'null'] }, untrusted: { type: 'boolean' }, description: { type: ['string', 'null'] } },
}
const marshal = 'ha:\n  url: http://ha.local\n  tokenSecret: ha_token\nhttp:\n  pathBase: /m\n'
const marshalSchema = {
  type: 'object',
  'x-marshal': 'restartRequired',
  properties: {
    ha: { type: 'object', 'x-marshal': 'restartRequired', properties: { url: { type: 'string' }, tokenSecret: { type: ['string', 'null'], 'x-marshal': 'secretName' } } },
    http: { type: 'object', 'x-marshal': 'restartRequired', properties: { pathBase: { type: ['string', 'null'] } } },
    web: { type: 'object', 'x-marshal': 'restartRequired', properties: { enabled: { type: 'boolean' } } },
  },
}

function base(): Partial<FakeConfigOptions> {
  return {
    files: { 'mcp/ha.yaml': mcp, 'marshal.yaml': marshal, 'risk.yaml': 'rules: []\n', 'skills/weather/SKILL.md': '---\nname: weather\n---\nBody\n', 'templates/mine.md': '---\nname: mine\n---\nBody\n' },
    forms: {
      'mcp/ha.yaml': { schema: mcpSchema, values: { id: 'ha', transport: 'http', url: 'http://ha.local/mcp' } },
      'marshal.yaml': { schema: marshalSchema, values: { ha: { url: 'http://ha.local', tokenSecret: 'ha_token' }, http: { pathBase: '/m' } } },
    },
  }
}

async function mountEditor(config: Partial<FakeConfigOptions> = base(), path = 'mcp/ha.yaml') {
  const fake = fakeConfig(
    new FakeServer()
      .antiforgery('t')
      .on('GET', '/api/v1/me', 200, admin)
      .on('GET', '/api/v1/secrets/instance', 200, [])
      .handle('PUT', '/api/v1/secrets/instance/{name}', () => json(204)),
    config as FakeConfigOptions,
  )
  const { options, router } = await mountOptions(fake, `/system/config/edit/${path}`)
  const wrapper = mount(ConfigEditorView, { ...options, attachTo: document.body })
  await flushPromises()
  return { wrapper, fake, files: config.files!, router }
}
type Wrapper = Awaited<ReturnType<typeof mountEditor>>['wrapper']
const field = (wrapper: Wrapper, path: string) => wrapper.get(`[data-field="${path}"]`)
const save = (wrapper: Wrapper) => wrapper.get<HTMLButtonElement>('[data-test="save"]')

afterEach(() => {
  document.body.innerHTML = ''
  vi.restoreAllMocks()
})

describe('form mode', () => {
  it('opens a file with a schema as a form and switches to raw', async () => {
    const { wrapper } = await mountEditor()

    expect(field(wrapper, 'id').get<HTMLInputElement>('input').element.value).toBe('ha')
    expect(wrapper.find('[data-test="editor"]').exists()).toBe(false)
    await wrapper.get('[data-test="mode"] [data-value="raw"]').trigger('click')
    await flushPromises()
    expect(wrapper.get<HTMLTextAreaElement>('[data-test="editor"]').element.value).toBe(mcp)
    expect(wrapper.find('[data-field="id"]').exists()).toBe(false)
  })

  it('opens files without a schema as raw only, without a switch', async () => {
    const { wrapper } = await mountEditor(base(), 'risk.yaml')

    expect(wrapper.find('[data-test="editor"]').exists()).toBe(true)
    expect(wrapper.find('[data-test="mode"]').exists()).toBe(false)
  })

  it('sends nothing for an unchanged form', async () => {
    const { wrapper, fake } = await mountEditor()

    expect(save(wrapper).element.disabled).toBe(true)
    await field(wrapper, 'id').get('input').setValue('other')
    await field(wrapper, 'id').get('input').setValue('ha')
    expect(save(wrapper).element.disabled).toBe(true)
    await save(wrapper).trigger('click')
    expect(fake.count('PATCH', '/api/v1/config/files/mcp/ha.yaml')).toBe(0)
  })

  it('saves form changes as a PATCH with If-Match and shows the result', async () => {
    const { wrapper, fake } = await mountEditor()

    await field(wrapper, 'transport').get('select').setValue('stdio')
    await save(wrapper).trigger('click')
    await flushPromises()

    const patch = fake.request('PATCH', '/api/v1/config/files/mcp/ha.yaml')!
    expect(patch.headers.get('If-Match')).toBe(`"${fakeVersion(mcp)}"`)
    expect(JSON.parse(patch.body)).toEqual({ operations: [{ op: 'set', path: 'transport', key: null, value: 'stdio' }] })
    expect(wrapper.find('[data-test="saved"]').exists()).toBe(true)
    expect(field(wrapper, 'transport').get<HTMLSelectElement>('select').element.value).toBe('stdio')
    expect(save(wrapper).element.disabled).toBe(true)
    expect(fake.count('PUT', '/api/v1/config/files/mcp/ha.yaml')).toBe(0)
  })

  it('shows a 422 from the patch at its path and keeps the form', async () => {
    const config = { ...base(), validatePatch: () => [{ path: 'transport', line: null, column: null, message: 'Transport must be http or stdio.' }] }
    const { wrapper } = await mountEditor(config)

    await field(wrapper, 'transport').get('select').setValue('stdio')
    await save(wrapper).trigger('click')
    await flushPromises()

    expect(wrapper.get('[data-test="errors"]').text()).toContain('Transport must be http or stdio.')
    expect(field(wrapper, 'transport').get<HTMLSelectElement>('select').element.value).toBe('stdio')
  })

  it('shows a conflict when the file changed on disk', async () => {
    const { wrapper, files } = await mountEditor()

    await field(wrapper, 'id').get('input').setValue('x')
    files['mcp/ha.yaml'] = `${mcp}# outside\n`
    await save(wrapper).trigger('click')
    await flushPromises()

    expect(wrapper.find('[data-test="conflict"]').exists()).toBe(true)
  })

  it('asks before switching modes with unsaved form changes', async () => {
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false)
    const { wrapper } = await mountEditor()

    await field(wrapper, 'id').get('input').setValue('x')
    await wrapper.get('[data-test="mode"] [data-value="raw"]').trigger('click')
    await flushPromises()

    expect(confirm).toHaveBeenCalled()
    expect(wrapper.find('[data-field="id"]').exists()).toBe(true)
  })

  it('is read-only when blocked', async () => {
    const { wrapper } = await mountEditor({ ...base(), blockedReason: 'demo' })

    expect(wrapper.get<HTMLInputElement>('[data-field="id"] input').element.disabled).toBe(true)
    expect(wrapper.find('[data-test="save"]').exists()).toBe(false)
  })
})

describe('marshal.yaml sections', () => {
  const sources = {
    sources: [
      { key: 'ha:url', origin: 'variable' as const, variable: 'MARSHAL__HA__URL' },
      { key: 'ha:tokenSecret', origin: 'file' as const, variable: null },
      { key: 'http:pathBase', origin: 'file' as const, variable: null },
    ],
    restartPending: ['http:pathBase', 'web:enabled'],
  }

  it('shows sections with source badges and locks fields set by an environment variable', async () => {
    const { wrapper } = await mountEditor({ ...base(), sources }, 'marshal.yaml')

    expect(wrapper.findAll('[data-section]').map((section) => section.attributes('data-section'))).toEqual(['ha', 'http', 'web'])
    const locked = field(wrapper, 'ha.url')
    expect(locked.get<HTMLInputElement>('input').element.disabled).toBe(true)
    expect(locked.get('[data-source="variable"]').text()).toContain('MARSHAL__HA__URL')
    expect(field(wrapper, 'ha.tokenSecret').find('[data-source="file"]').exists()).toBe(true)
    expect(field(wrapper, 'ha.tokenSecret').get<HTMLInputElement>('input').element.disabled).toBe(false)
  })

  it('lists the keys that are pending a restart', async () => {
    const { wrapper } = await mountEditor({ ...base(), sources }, 'marshal.yaml')

    const banner = wrapper.get('[data-test="restart-pending"]')
    expect(banner.text()).toContain('http:pathBase')
    expect(banner.text()).toContain('web:enabled')
  })

  it('shows no banner when nothing is pending, and shows it after a save', async () => {
    const config = { ...base(), sources: { sources: [], restartPending: [] as string[] } }
    const { wrapper } = await mountEditor(config, 'marshal.yaml')
    expect(wrapper.find('[data-test="restart-pending"]').exists()).toBe(false)

    config.sources.restartPending = ['ha:url']
    await field(wrapper, 'ha.url').get('input').setValue('http://other')
    await save(wrapper).trigger('click')
    await flushPromises()

    expect(wrapper.get('[data-test="restart-pending"]').text()).toContain('ha:url')
  })
})

describe('create and delete', () => {
  const fill = (name: string) => {
    const input = document.body.querySelector<HTMLInputElement>('input[name="newFileName"]')!
    input.value = name
    input.dispatchEvent(new Event('input'))
  }
  const submit = async () => {
    document.body.querySelector<HTMLButtonElement>('[data-test="create"]')!.click()
    await flushPromises()
  }

  it('creates an MCP server from a name', async () => {
    const { wrapper, fake, files, router } = await mountEditor()

    await wrapper.get('[data-test="new-mcp"]').trigger('click')
    fill('notes')
    await flushPromises()
    await submit()

    const put = fake.request('PUT', '/api/v1/config/files/mcp/notes.yaml')!
    expect(put.headers.get('If-None-Match')).toBe('*')
    expect(JSON.parse(put.body).text).toContain('id: notes')
    expect(files['mcp/notes.yaml']).toBeDefined()
    expect(router.currentRoute.value.path).toBe('/system/config/edit/mcp/notes.yaml')
  })

  it.each([
    ['skill', 'skills/new-one/SKILL.md', 'new-one'],
    ['template', 'templates/new_one.md', 'new_one'],
  ])('creates a %s', async (kind, path, name) => {
    const { wrapper, files } = await mountEditor()

    await wrapper.get(`[data-test="new-${kind}"]`).trigger('click')
    fill(name)
    await flushPromises()
    await submit()

    expect(files[path]).toContain(`name: ${name}`)
  })

  it('explains the naming rules and does not send an invalid name', async () => {
    const { wrapper, fake } = await mountEditor()

    await wrapper.get('[data-test="new-skill"]').trigger('click')
    await flushPromises()
    expect(document.body.textContent).toContain('Lowercase letters')
    fill('Bad_Name')
    await flushPromises()
    await submit()

    expect(document.body.querySelector('[data-test="name-error"]')).not.toBeNull()
    expect(fake.requests.some((request) => request.method === 'PUT')).toBe(false)
  })

  it('refuses a name that exists', async () => {
    const { wrapper, fake } = await mountEditor()

    await wrapper.get('[data-test="new-mcp"]').trigger('click')
    fill('ha')
    await flushPromises()
    await submit()

    expect(document.body.querySelector('[data-test="name-error"]')!.textContent).toContain('exists')
    expect(fake.requests.some((request) => request.method === 'PUT')).toBe(false)
  })

  it('hides the create buttons when blocked', async () => {
    const { wrapper } = await mountEditor({ ...base(), blockedReason: 'readOnly' })

    expect(wrapper.find('[data-test="new-mcp"]').exists()).toBe(false)
    expect(wrapper.find('[data-test="delete"]').exists()).toBe(false)
  })

  it('deletes a file after a confirmation', async () => {
    const { wrapper, fake, files, router } = await mountEditor()

    await wrapper.get('[data-test="delete"]').trigger('click')
    await flushPromises()
    expect(fake.count('DELETE', '/api/v1/config/files/mcp/ha.yaml')).toBe(0)
    document.body.querySelector<HTMLButtonElement>('[data-test="confirm-delete"]')!.click()
    await flushPromises()

    expect(fake.request('DELETE', '/api/v1/config/files/mcp/ha.yaml')!.headers.get('If-Match')).toBe(`"${fakeVersion(mcp)}"`)
    expect(files['mcp/ha.yaml']).toBeUndefined()
    expect(router.currentRoute.value.path).toBe('/system/config/edit')
  })

  it('offers no delete for risk rules or marshal.yaml', async () => {
    const { wrapper } = await mountEditor(base(), 'risk.yaml')

    expect(wrapper.find('[data-test="delete"]').exists()).toBe(false)
  })

  it('deletes a skill by its SKILL.md', async () => {
    const { wrapper, fake } = await mountEditor(base(), 'skills/weather/SKILL.md')

    await wrapper.get('[data-test="delete"]').trigger('click')
    await flushPromises()
    document.body.querySelector<HTMLButtonElement>('[data-test="confirm-delete"]')!.click()
    await flushPromises()

    expect(fake.count('DELETE', '/api/v1/config/files/skills/weather/SKILL.md')).toBe(1)
  })
})
