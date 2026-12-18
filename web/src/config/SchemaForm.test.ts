import { flushPromises, mount } from '@vue/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'
import SchemaForm from './SchemaForm.vue'
import { FakeServer, json } from '../testing/fakeServer'
import { me, mountOptions } from '../testing/mountApp'

const duration = '^-?(\\d+\\.)?\\d{2}:\\d{2}:\\d{2}(\\.\\d{1,7})?$'
const schema = {
  type: 'object',
  properties: {
    name: { type: 'string' },
    maxSteps: { type: 'integer', minimum: 1, maximum: 50 },
    untrusted: { type: 'boolean' },
    transport: { enum: ['http', 'stdio'] },
    timeout: { type: ['string', 'null'], pattern: duration, 'x-marshal': 'duration' },
    authTokenSecret: { type: ['string', 'null'], 'x-marshal': 'secretName' },
    args: { type: 'array', items: { type: 'string' } },
    envSecrets: {
      type: 'array',
      items: { type: 'object', properties: { variable: { type: 'string' }, secret: { type: 'string', 'x-marshal': 'secretName' } } },
    },
    labels: { type: 'object', additionalProperties: { type: 'string' } },
    match: true,
    ha: { type: 'object', properties: { url: { type: 'string' }, tokenSecret: { type: ['string', 'null'], 'x-marshal': 'secretName' } } },
  },
}
const values = (): Record<string, unknown> => ({
  name: 'ha',
  maxSteps: 8,
  untrusted: false,
  transport: 'http',
  timeout: '00:01:00',
  args: ['--a', '--b'],
  envSecrets: [{ variable: 'TOKEN', secret: 'ha_token' }],
  labels: { first: 'one', 'a.b': 'dotted' },
})
const secrets = [
  { name: 'ha_token', scope: 'instance', origin: 'database', updatedAt: null, readOnly: false },
  { name: 'moonraker', scope: 'instance', origin: 'environment', updatedAt: null, readOnly: true },
]

async function mountForm(props: Record<string, unknown> = {}) {
  const fake = new FakeServer()
    .antiforgery('t')
    .on('GET', '/api/v1/me', 200, { ...me, roles: ['admin'] })
    .on('GET', '/api/v1/secrets/instance', 200, secrets)
    .handle('PUT', '/api/v1/secrets/instance/{name}', () => json(204))
  const { options } = await mountOptions(fake, '/system/config/edit/mcp/ha.yaml')
  const wrapper = mount(SchemaForm, { ...options, props: { schema, values: values(), rawOnlyPaths: [], ...props }, attachTo: document.body })
  await flushPromises()
  return { wrapper, fake }
}
type Wrapper = Awaited<ReturnType<typeof mountForm>>['wrapper']
const lastOps = (wrapper: Wrapper) => (wrapper.emitted('change') ?? []).at(-1)?.[0]
const field = (wrapper: Wrapper, path: string) => wrapper.get(`[data-field="${path.replace(/\\/g, '\\\\')}"]`)

afterEach(() => {
  document.body.innerHTML = ''
  vi.restoreAllMocks()
})

describe('SchemaForm secret names', () => {
  it('says the secret list could not be loaded and offers a retry', async () => {
    const fake = new FakeServer()
      .antiforgery('t')
      .on('GET', '/api/v1/me', 200, { ...me, roles: ['admin'] })
      .on('GET', '/api/v1/secrets/instance', 503, undefined)
    const { options } = await mountOptions(fake, '/system/config/edit/mcp/ha.yaml')
    const wrapper = mount(SchemaForm, { ...options, props: { schema, values: values(), rawOnlyPaths: [] }, attachTo: document.body })
    await flushPromises()

    const failed = wrapper.get('[data-test="secrets-failed"]')
    expect(failed.text()).toContain('secret names could not be loaded')

    fake.on('GET', '/api/v1/secrets/instance', 200, secrets)
    await wrapper.get('[data-test="secrets-retry"]').trigger('click')
    await flushPromises()
    expect(wrapper.find('[data-test="secrets-failed"]').exists()).toBe(false)
  })
})

describe('SchemaForm fields', () => {
  it('renders string, number, boolean, enum, list and map fields with their values', async () => {
    const { wrapper } = await mountForm()

    expect(field(wrapper, 'name').get<HTMLInputElement>('input').element.value).toBe('ha')
    expect(field(wrapper, 'maxSteps').get<HTMLInputElement>('input').element.type).toBe('number')
    expect(field(wrapper, 'maxSteps').get<HTMLInputElement>('input').element.value).toBe('8')
    expect(field(wrapper, 'untrusted').get<HTMLInputElement>('input').element.checked).toBe(false)
    expect(field(wrapper, 'transport').findAll('option').map((option) => option.text())).toEqual(['Not set', 'http', 'stdio'])
    expect(field(wrapper, 'transport').get<HTMLSelectElement>('select').element.value).toBe('http')
    expect(wrapper.findAll('[data-field^="args["] input').map((input) => (input.element as HTMLInputElement).value)).toEqual(['--a', '--b'])
    expect(wrapper.findAll('[data-map-entry]').map((entry) => entry.attributes('data-map-entry'))).toEqual(['first', 'a.b'])
  })

  it('sends nothing for an unchanged form', async () => {
    const { wrapper } = await mountForm()

    expect(wrapper.emitted('change')).toBeUndefined()
    await field(wrapper, 'name').get('input').setValue('other')
    expect(lastOps(wrapper)).toHaveLength(1)
    await field(wrapper, 'name').get('input').setValue('ha')
    expect(lastOps(wrapper)).toEqual([])
  })

  it('turns edits into set operations', async () => {
    const { wrapper } = await mountForm()

    await field(wrapper, 'name').get('input').setValue('home')
    expect(lastOps(wrapper)).toEqual([{ op: 'set', path: 'name', key: null, value: 'home' }])
    await field(wrapper, 'maxSteps').get('input').setValue('12')
    await field(wrapper, 'untrusted').get('input').setValue(true)
    await field(wrapper, 'transport').get('select').setValue('stdio')
    expect(lastOps(wrapper)).toEqual([
      { op: 'set', path: 'name', key: null, value: 'home' },
      { op: 'set', path: 'maxSteps', key: null, value: 12 },
      { op: 'set', path: 'untrusted', key: null, value: true },
      { op: 'set', path: 'transport', key: null, value: 'stdio' },
    ])
  })

  it('removes a cleared optional value', async () => {
    const { wrapper } = await mountForm()

    await field(wrapper, 'timeout').get('input').setValue('')

    expect(lastOps(wrapper)).toEqual([{ op: 'remove', path: 'timeout', key: null, value: null }])
  })

  it('creates a missing section with set', async () => {
    const { wrapper } = await mountForm()

    await field(wrapper, 'ha.url').get('input').setValue('http://ha.local')

    expect(lastOps(wrapper)).toEqual([{ op: 'add', path: '', key: 'ha', value: { url: 'http://ha.local' } }])
  })

  it('edits, appends to and removes from a list', async () => {
    const { wrapper } = await mountForm()

    await field(wrapper, 'args[0]').get('input').setValue('--x')
    await wrapper.get('[data-test="add-args"]').trigger('click')
    await field(wrapper, 'args[2]').get('input').setValue('--c')
    expect(lastOps(wrapper)).toEqual([
      { op: 'set', path: 'args[0]', key: null, value: '--x' },
      { op: 'append', path: 'args', key: null, value: '--c' },
    ])

    await wrapper.get('[data-test="remove-args-1"]').trigger('click')
    expect(lastOps(wrapper)).toEqual([
      { op: 'set', path: 'args[0]', key: null, value: '--x' },
      { op: 'set', path: 'args[1]', key: null, value: '--c' },
    ])
  })

  it('edits list items that are objects', async () => {
    const { wrapper } = await mountForm()

    await field(wrapper, 'envSecrets[0].variable').get('input').setValue('HA_TOKEN')
    await wrapper.get('[data-test="add-envSecrets"]').trigger('click')
    await field(wrapper, 'envSecrets[1].variable').get('input').setValue('X')

    expect(lastOps(wrapper)).toEqual([
      { op: 'set', path: 'envSecrets[0].variable', key: null, value: 'HA_TOKEN' },
      { op: 'append', path: 'envSecrets', key: null, value: { variable: 'X' } },
    ])
  })

  it('adds, edits and removes map entries with escaped keys', async () => {
    const { wrapper } = await mountForm()

    await field(wrapper, 'labels.a\\.b').get('input').setValue('changed')
    await wrapper.get('[data-test="new-key-labels"] input').setValue('x.y')
    await wrapper.get('[data-test="add-key-labels"]').trigger('click')
    await field(wrapper, 'labels.x\\.y').get('input').setValue('new')
    await wrapper.get('[data-test="remove-labels-first"]').trigger('click')

    expect(lastOps(wrapper)).toEqual([
      { op: 'set', path: 'labels.a\\.b', key: null, value: 'changed' },
      { op: 'remove', path: 'labels.first', key: null, value: null },
      { op: 'add', path: 'labels', key: 'x.y', value: 'new' },
    ])
  })

  it('shows a duration widget with its format', async () => {
    const { wrapper } = await mountForm()
    const input = field(wrapper, 'timeout').get<HTMLInputElement>('input')

    expect(input.element.value).toBe('00:01:00')
    expect(input.element.placeholder).toBe('00:01:00')
    expect(field(wrapper, 'timeout').text()).toContain('hh:mm:ss')
    await input.setValue('00:02:30')
    expect(lastOps(wrapper)).toEqual([{ op: 'set', path: 'timeout', key: null, value: '00:02:30' }])
  })

  it('disables every control when read-only', async () => {
    const { wrapper } = await mountForm({ readonly: true })

    expect(wrapper.findAll('input, select, textarea').every((control) => (control.element as HTMLInputElement).disabled)).toBe(true)
    expect(wrapper.find('[data-test="add-args"]').exists()).toBe(false)
  })

  it('links raw-only parts to the raw editor', async () => {
    const { wrapper } = await mountForm({ rawOnlyPaths: ['args'] })

    expect(wrapper.find('[data-field="args[0]"]').exists()).toBe(false)
    expect(field(wrapper, 'args').text()).toContain('raw editor')
    await field(wrapper, 'args').get('[data-test="raw-link"]').trigger('click')
    expect(wrapper.emitted('raw')).toHaveLength(1)
  })

  it('points free-form values at the raw editor', async () => {
    const { wrapper } = await mountForm()

    await field(wrapper, 'match').get('[data-test="raw-link"]').trigger('click')
    expect(wrapper.emitted('raw')).toHaveLength(1)
  })
})

describe('SchemaForm secret names', () => {
  it('suggests the instance secrets and accepts free text', async () => {
    const { wrapper } = await mountForm()
    const widget = field(wrapper, 'authTokenSecret')

    expect(widget.findAll('[data-secret]').map((button) => button.attributes('data-secret'))).toEqual(['ha_token', 'moonraker'])
    await widget.get('[data-secret="moonraker"]').trigger('click')
    expect(lastOps(wrapper)).toEqual([{ op: 'add', path: '', key: 'authTokenSecret', value: 'moonraker' }])
    await widget.get('input').setValue('typed_name')
    expect(lastOps(wrapper)).toEqual([{ op: 'add', path: '', key: 'authTokenSecret', value: 'typed_name' }])
  })

  it('creates a new secret through the secret API, then sets the name', async () => {
    const { wrapper, fake } = await mountForm()

    await field(wrapper, 'authTokenSecret').get('[data-test="new-secret"]').trigger('click')
    await flushPromises()
    const dialog = document.body
    ;(dialog.querySelector('input[name="newSecretName"]') as HTMLInputElement).value = 'voron_key'
    dialog.querySelector('input[name="newSecretName"]')!.dispatchEvent(new Event('input'))
    ;(dialog.querySelector('input[name="newSecretValue"]') as HTMLInputElement).value = 's3cret'
    dialog.querySelector('input[name="newSecretValue"]')!.dispatchEvent(new Event('input'))
    await flushPromises()
    ;(dialog.querySelector('[data-test="create-secret"]') as HTMLButtonElement).click()
    await flushPromises()

    const put = fake.request('PUT', '/api/v1/secrets/instance/voron_key')!
    expect(JSON.parse(put.body)).toEqual({ value: 's3cret' })
    expect(lastOps(wrapper)).toEqual([{ op: 'add', path: '', key: 'authTokenSecret', value: 'voron_key' }])
    expect(fake.requests.some((request) => request.path.startsWith('/api/v1/config') && request.body.includes('s3cret'))).toBe(false)
    expect(field(wrapper, 'authTokenSecret').find('[data-secret="voron_key"]').exists()).toBe(true)
  })
})
