import { flushPromises, mount } from '@vue/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'
import ConfigEditorView from './ConfigEditorView.vue'
import { fakeConfig, fakeVersion, type FakeConfigOptions } from '../testing/fakeConfig'
import { FakeServer } from '../testing/fakeServer'
import { me, mountOptions } from '../testing/mountApp'

const admin = { ...me, roles: ['admin'], scopes: ['conversation:write', 'admin'] }
const risk = 'rules:\n  - tool: ha.*\n    tier: confirm\n'
const base = (): Record<string, string> => ({
  'risk.yaml': risk,
  'satellites.yaml': 'satellites: {}\n',
  'mcp/ha.yaml': 'id: ha\n',
  'skills/weather/SKILL.md': '---\nname: weather\n---\nAnswer weather questions.\n',
})

async function mountEditor(config: Partial<FakeConfigOptions> = {}, path = 'risk.yaml', language: 'en' | 'de' = 'en') {
  const files = (config.files ??= base())
  const fake = fakeConfig(new FakeServer().antiforgery('t').on('GET', '/api/v1/me', 200, admin), config as FakeConfigOptions)
  const { options } = await mountOptions(fake, `/system/config/edit/${path}`, { language })
  const wrapper = mount(ConfigEditorView, options)
  await flushPromises()
  return { wrapper, fake, files }
}

async function mountEditorWithRouter(path = 'risk.yaml') {
  const fake = fakeConfig(new FakeServer().antiforgery('t').on('GET', '/api/v1/me', 200, admin), { files: base() } as FakeConfigOptions)
  const { options, router } = await mountOptions(fake, `/system/config/edit/${path}`)
  const wrapper = mount(ConfigEditorView, { ...options, attachTo: document.body })
  await flushPromises()
  return { wrapper, fake, router }
}

const editor = (wrapper: Awaited<ReturnType<typeof mountEditor>>['wrapper']) => wrapper.get<HTMLTextAreaElement>('[data-test="editor"]')

afterEach(() => vi.useRealTimers())

describe('ConfigEditorView raw mode', () => {
  it('lists the files grouped by kind and loads the open one', async () => {
    const { wrapper } = await mountEditor()

    expect(wrapper.findAll('[data-kind]').map((group) => group.attributes('data-kind'))).toEqual(['risk', 'satellites', 'mcp', 'skill'])
    expect(wrapper.get('[data-kind="skill"]').text()).toContain('skills/weather/SKILL.md')
    expect(wrapper.get('[data-file="risk.yaml"]').attributes('aria-current')).toBe('page')
    expect(editor(wrapper).element.value).toBe(risk)
    expect(wrapper.find('[data-test="highlight"] .tok-property').exists()).toBe(true)
  })

  it('saves with If-Match and shows the file as saved', async () => {
    const { wrapper, fake, files } = await mountEditor()

    await editor(wrapper).setValue(risk.replace('confirm', 'forbidden'))
    await wrapper.get('[data-test="save"]').trigger('click')
    await flushPromises()

    const put = fake.request('PUT', '/api/v1/config/files/risk.yaml')!
    expect(put.headers.get('If-Match')).toBe(`"${fakeVersion(risk)}"`)
    expect(JSON.parse(put.body)).toEqual({ text: risk.replace('confirm', 'forbidden') })
    expect(files['risk.yaml']).toContain('forbidden')
    expect(wrapper.find('[data-test="dirty"]').exists()).toBe(false)
    expect(wrapper.get('[data-test="saved"]').text()).toContain('Saved')
    expect(wrapper.get<HTMLButtonElement>('[data-test="save"]').element.disabled).toBe(true)
  })

  it('keeps the slashes of a nested path in the request', async () => {
    const { fake } = await mountEditor({}, 'skills/weather/SKILL.md')

    expect(fake.request('GET', '/api/v1/config/files/skills/weather/SKILL.md')).toBeDefined()
  })

  it('shows 422 errors at their lines and keeps the text', async () => {
    const validate = (_path: string, text: string) => (text.includes('forbidden') ? [{ path: 'rules[0].tier', line: 3, column: 11, message: 'tier must be safe, confirm or forbidden.' }] : [])
    const { wrapper } = await mountEditor({ validate: (path, text) => (text.includes('oops') ? [{ path: null, line: 3, column: 11, message: 'tier must be safe, confirm or forbidden.' }] : validate(path, text)) })

    await editor(wrapper).setValue(risk.replace('confirm', 'oops'))
    await wrapper.get('[data-test="save"]').trigger('click')
    await flushPromises()

    expect(wrapper.get('[data-error-line="3"]').text()).toContain('tier must be safe')
    expect(wrapper.get('[data-test="highlight"] [data-line="3"]').classes()).toContain('invalid')
    expect(editor(wrapper).element.value).toContain('oops')
    expect(wrapper.find('[data-test="saved"]').exists()).toBe(false)
  })

  it('offers reload and "show my changes" on a conflict', async () => {
    const { wrapper, files } = await mountEditor()

    await editor(wrapper).setValue(risk.replace('confirm', 'forbidden'))
    files['risk.yaml'] = risk.replace('ha.*', 'mail.*') // changed outside the editor
    await wrapper.get('[data-test="save"]').trigger('click')
    await flushPromises()

    expect(wrapper.get('[data-test="conflict"]').text()).toContain('changed on disk')
    await wrapper.get('[data-test="show-mine"]').trigger('click')
    await flushPromises()
    expect(wrapper.get('[data-test="conflict-diff"]').text()).toContain('mail.*')
    expect(wrapper.get('[data-test="conflict-diff"]').text()).toContain('forbidden')
    expect(editor(wrapper).element.value).toContain('forbidden')

    await wrapper.get('[data-test="reload"]').trigger('click')
    await flushPromises()
    expect(wrapper.find('[data-test="conflict"]').exists()).toBe(false)
    expect(editor(wrapper).element.value).toBe(files['risk.yaml'])
  })

  it('saves over the latest version after "show my changes"', async () => {
    const { wrapper, fake, files } = await mountEditor()

    await editor(wrapper).setValue(risk.replace('confirm', 'forbidden'))
    files['risk.yaml'] = risk.replace('ha.*', 'mail.*')
    await wrapper.get('[data-test="save"]').trigger('click')
    await flushPromises()
    await wrapper.get('[data-test="show-mine"]').trigger('click')
    await flushPromises()
    await wrapper.get('[data-test="overwrite"]').trigger('click')
    await flushPromises()
    await wrapper.get('[data-test="save"]').trigger('click')
    await flushPromises()

    expect(fake.request('PUT', '/api/v1/config/files/risk.yaml')!.headers.get('If-Match')).toBe(`"${fakeVersion(risk.replace('ha.*', 'mail.*'))}"`)
    expect(files['risk.yaml']).toContain('forbidden')
  })

  it.each([
    ['readOnly', 'read-only'],
    ['demo', 'demo'],
  ] as const)('hides save when the state is %s', async (blockedReason, text) => {
    const { wrapper } = await mountEditor({ blockedReason })

    expect(wrapper.find('[data-test="save"]').exists()).toBe(false)
    expect(editor(wrapper).element.readOnly).toBe(true)
    expect(wrapper.get('[data-test="blocked"]').text().toLowerCase()).toContain(text)
  })

  it('shows a save refused by the server as blocked', async () => {
    const options = { blockedReason: null } as Partial<FakeConfigOptions>
    const { wrapper } = await mountEditor(options)
    options.blockedReason = 'readOnly'

    await editor(wrapper).setValue('rules: []\n')
    await wrapper.get('[data-test="save"]').trigger('click')
    await flushPromises()

    expect(wrapper.find('[data-test="blocked"]').exists()).toBe(true)
    expect(wrapper.find('[data-test="save"]').exists()).toBe(false)
  })

  it('validates while typing, debounced', async () => {
    vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'] })
    const { wrapper, fake } = await mountEditor({ validate: (_path, text) => (text.includes('bad') ? [{ path: null, line: 1, column: 1, message: 'Nope.' }] : []) })

    for (const value of ['rules: a', 'rules: ab', 'rules: bad']) await editor(wrapper).setValue(value)
    expect(fake.count('POST', '/api/v1/config/validate/risk.yaml')).toBe(0)
    await vi.advanceTimersByTimeAsync(600)
    await flushPromises()

    expect(fake.count('POST', '/api/v1/config/validate/risk.yaml')).toBe(1)
    expect(JSON.parse(fake.request('POST', '/api/v1/config/validate/risk.yaml')!.body)).toMatchObject({ text: 'rules: bad' })
    expect(wrapper.get('[data-error-line="1"]').text()).toContain('Nope.')
  })

  it('shows restart-required and reload warnings after saving marshal.yaml', async () => {
    const { wrapper } = await mountEditor({ files: { 'marshal.yaml': 'agent:\n  maxSteps: 4\n' } }, 'marshal.yaml')

    await editor(wrapper).setValue('agent:\n  maxSteps: 5\n')
    await wrapper.get('[data-test="save"]').trigger('click')
    await flushPromises()

    expect(wrapper.get('[data-test="restart"]').text()).toContain('restart')
  })

  it('explains a missing admin scope', async () => {
    const fake = new FakeServer().on('GET', '/api/v1/me', 200, admin).on('GET', '/api/v1/config/files', 403, { status: 403 })
    const { options } = await mountOptions(fake, '/system/config/edit', {})
    const wrapper = mount(ConfigEditorView, options)
    await flushPromises()

    expect(wrapper.get('[role="alert"]').text()).toContain('admin')
  })

  it('speaks German', async () => {
    const { wrapper } = await mountEditor({}, 'risk.yaml', 'de')

    expect(wrapper.get('h1').text()).toBe('Konfiguration bearbeiten')
    expect(wrapper.get('[data-test="save"]').text()).toBe('Speichern')
  })
})

describe('ConfigEditorView history', () => {
  const older = 'rules:\n  - tool: ha.*\n    tier: safe\n'
  const history = {
    'risk.yaml': [
      { id: '20261215T101500Z', createdAt: '2026-12-15T10:15:00Z', files: { 'risk.yaml': older } },
      { id: '20261214T090000Z', createdAt: '2026-12-14T09:00:00Z', files: { 'risk.yaml': 'rules: []\n' } },
    ],
    'skills/weather/SKILL.md': [{ id: '20261215T080000Z', createdAt: '2026-12-15T08:00:00Z', isFolder: true, files: { 'SKILL.md': '---\nname: weather\n---\nOld text.\n', 'references/codes.md': 'codes' } }],
  }

  async function openHistory(config: Partial<FakeConfigOptions> = {}, path = 'risk.yaml') {
    const mounted = await mountEditor({ history, ...config }, path)
    await mounted.wrapper.get('[data-test="history-toggle"]').trigger('click')
    await flushPromises()
    return mounted
  }

  it('lists the earlier versions newest first', async () => {
    const { wrapper } = await openHistory()

    const entries = wrapper.findAll('[data-history]')
    expect(entries.map((entry) => entry.attributes('data-history'))).toEqual(['20261215T101500Z', '20261214T090000Z'])
    expect(wrapper.get('[data-test="history"]').text()).toContain('Pick a version')
  })

  it('shows an empty state without earlier versions', async () => {
    const { wrapper } = await openHistory({ history: {} })

    expect(wrapper.get('[data-test="history"]').text()).toContain('No earlier versions yet.')
  })

  it('compares a version with the current text in the approval diff view', async () => {
    const { wrapper } = await openHistory()

    await wrapper.get('[data-history="20261215T101500Z"]').trigger('click')
    await flushPromises()

    const diff = wrapper.get('[data-test="history-diff"]')
    expect(diff.get('[data-side="before"]').text()).toContain('tier: safe')
    expect(diff.get('[data-side="before"] .changed.before').text()).toContain('tier: safe')
    expect(diff.get('[data-side="after"] .changed.after').text()).toContain('tier: confirm')
  })

  it('compares the file of a skill folder copy', async () => {
    const { wrapper } = await openHistory({}, 'skills/weather/SKILL.md')

    expect(wrapper.get('[data-test="history"]').text()).toContain('folder copy')
    await wrapper.get('[data-history="20261215T080000Z"]').trigger('click')
    await flushPromises()

    expect(wrapper.get('[data-test="history-diff"]').text()).toContain('Old text.')
  })

  it('restores a version with the saved version in If-Match and shows its text', async () => {
    const { wrapper, fake, files } = await openHistory()

    await wrapper.get('[data-history="20261215T101500Z"]').trigger('click')
    await flushPromises()
    await wrapper.get('[data-test="restore"]').trigger('click')
    await flushPromises()

    const post = fake.request('POST', '/api/v1/config/restore/20261215T101500Z/risk.yaml')!
    expect(post.headers.get('If-Match')).toBe(`"${fakeVersion(risk)}"`)
    expect(files['risk.yaml']).toBe(older)
    expect(editor(wrapper).element.value).toBe(older)
    expect(wrapper.find('[data-test="history-diff"]').exists()).toBe(false)
  })

  it('does not restore over unsaved changes', async () => {
    const { wrapper } = await openHistory()

    await wrapper.get('[data-history="20261215T101500Z"]').trigger('click')
    await flushPromises()
    await editor(wrapper).setValue('rules: []\n')

    expect(wrapper.get<HTMLButtonElement>('[data-test="restore"]').element.disabled).toBe(true)
    expect(wrapper.get('[data-test="history-diff"]').text()).toContain('Save or discard')
  })

  it('does not restore in read-only mode', async () => {
    const { wrapper } = await openHistory({ blockedReason: 'readOnly' })

    await wrapper.get('[data-history="20261215T101500Z"]').trigger('click')
    await flushPromises()

    expect(wrapper.get<HTMLButtonElement>('[data-test="restore"]').element.disabled).toBe(true)
  })

  it('speaks German', async () => {
    const mounted = await mountEditor({ history }, 'risk.yaml', 'de')
    await mounted.wrapper.get('[data-test="history-toggle"]').trigger('click')
    await flushPromises()

    expect(mounted.wrapper.get('[data-test="history"]').text()).toContain('Frühere Versionen')
  })
})

describe('ConfigEditorView unsaved changes', () => {
  afterEach(() => vi.restoreAllMocks())

  async function mountDirty() {
    const mounted = await mountEditorWithRouter()
    await editor(mounted.wrapper).setValue(risk.replace('confirm', 'forbidden'))
    return mounted
  }

  it('stays on the page when leaving is cancelled', async () => {
    const { wrapper, router } = await mountDirty()
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false)

    await router.push('/system/config')
    await router.push('/system/config/edit/satellites.yaml')
    await flushPromises()

    expect(confirm).toHaveBeenCalledTimes(2)
    expect(router.currentRoute.value.path).toBe('/system/config/edit/risk.yaml')
    expect(editor(wrapper).element.value).toContain('forbidden')
  })

  it('leaves once the user agrees', async () => {
    const { router } = await mountDirty()
    vi.spyOn(window, 'confirm').mockReturnValue(true)

    await router.push('/system/config')

    expect(router.currentRoute.value.path).toBe('/system/config')
  })

  it('asks before the tab closes', async () => {
    await mountDirty()

    const event = new Event('beforeunload', { cancelable: true })
    window.dispatchEvent(event)

    expect(event.defaultPrevented).toBe(true)
  })

  it('does not ask after saving', async () => {
    const { wrapper, router } = await mountDirty()
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false)

    await wrapper.get('[data-test="save"]').trigger('click')
    await flushPromises()
    await router.push('/system/config')

    expect(confirm).not.toHaveBeenCalled()
  })

  it('does not ask when the edited file is deleted', async () => {
    const { wrapper, router } = await mountEditorWithRouter('mcp/ha.yaml')
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false)
    await editor(wrapper).setValue('id: ha2\n')

    await wrapper.get('[data-test="delete"]').trigger('click')
    await flushPromises()
    document.body.querySelector<HTMLButtonElement>('[data-test="confirm-delete"]')!.click()
    await flushPromises()

    expect(confirm).not.toHaveBeenCalled()
    expect(router.currentRoute.value.path).toBe('/system/config/edit')
  })
})

describe('ConfigEditorView file picker (phones)', () => {
  afterEach(() => vi.restoreAllMocks())

  const picker = (wrapper: Awaited<ReturnType<typeof mountEditorWithRouter>>['wrapper']) => wrapper.get<HTMLSelectElement>('select[name="configFile"]')

  it('offers the files in one control and opens the chosen one', async () => {
    const { wrapper, router } = await mountEditorWithRouter()

    expect(picker(wrapper).element.value).toBe('risk.yaml')
    expect(picker(wrapper).findAll('option').map((option) => option.element.value)).toContain('skills/weather/SKILL.md')
    await picker(wrapper).setValue('satellites.yaml')
    await flushPromises()

    expect(router.currentRoute.value.path).toBe('/system/config/edit/satellites.yaml')
  })

  it('shows the open file again when leaving is cancelled', async () => {
    const { wrapper } = await mountEditorWithRouter()
    vi.spyOn(window, 'confirm').mockReturnValue(false)
    await editor(wrapper).setValue(risk.replace('confirm', 'forbidden'))

    await picker(wrapper).setValue('satellites.yaml')
    await flushPromises()

    expect(picker(wrapper).element.value).toBe('risk.yaml')
  })
})
