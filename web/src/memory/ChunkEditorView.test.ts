import { flushPromises, mount } from '@vue/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'
import ChunkEditorView from './ChunkEditorView.vue'
import { chunk, project, projectId } from './fixtures'
import { FakeServer, json } from '../testing/fakeServer'
import { me, mountOptions } from '../testing/mountApp'

const id = 'AAAAAAAAAAAAAAAAAAAAAAAAAA'
const detail = {
  chunk: chunk(),
  versions: [{ chunkId: id, content: '0.5 mm nozzle.', importance: 3, sourceRef: null, replacedAt: '2026-09-21T10:00:00Z' }],
  edges: [{ from: id, to: 'PPPPPPPPPPPPPPPPPPPPPPPPPP', kind: 'supersedes', createdAt: '2026-09-20T10:00:00Z' }],
}
const history = [
  { chunkId: 'PPPPPPPPPPPPPPPPPPPPPPPPPP', kind: 'predecessor', title: 'Printer nozzle', content: '0.4 mm.', importance: 3, validFrom: '2026-09-01T10:00:00Z' },
  { chunkId: id, kind: 'version', title: 'Voron nozzle', content: '0.5 mm nozzle.', importance: 3, validFrom: '2026-09-20T10:00:00Z', validTo: '2026-09-21T10:00:00Z' },
  { chunkId: id, kind: 'current', title: 'Voron nozzle', content: '0.6 mm nozzle.', importance: 3, validFrom: '2026-09-21T10:00:00Z' },
]

function server() {
  return new FakeServer()
    .antiforgery('t')
    .on('GET', '/api/v1/me', 200, me)
    .on('GET', '/api/v1/memory/projects', 200, [project()])
    .on('GET', `/api/v1/memory/chunks/${id}`, 200, detail)
    .on('GET', `/api/v1/memory/chunks/${id}/history`, 200, history)
    .on('GET', `/api/v1/memory/chunks/${id}/graph`, 200, neighbourhood(['PPPPPPPPPPPPPPPPPPPPPPPPPP']))
}

const node = (nodeId: string, title: string) => ({ id: nodeId, title, type: 'device', projectId: null, pinned: false, importance: 3 })
function neighbourhood(neighbours: string[]) {
  return {
    nodes: [node(id, 'Voron nozzle'), ...neighbours.map((neighbour, index) => node(neighbour, `Neighbour ${index + 1}`))],
    edges: neighbours.map((neighbour) => ({ from: id, to: neighbour, kind: 'relatesTo', createdAt: '2026-09-20T10:00:00Z' })),
  }
}

// The graph canvas loads lazily: the dynamic import, then the data.
async function settle() {
  for (let round = 0; round < 3; round++) {
    await flushPromises()
    await vi.dynamicImportSettled()
  }
  await flushPromises()
}

async function mountEditor(fake: FakeServer, path = `/memory/chunks/${id}`) {
  const { options, router } = await mountOptions(fake, path)
  const wrapper = mount(ChunkEditorView, { ...options, attachTo: document.body })
  await settle()
  return { wrapper, router }
}

describe('ChunkEditorView', () => {
  afterEach(() => {
    document.body.innerHTML = ''
  })

  it('creates a chunk and opens it', async () => {
    const fake = server().on('POST', '/api/v1/memory/chunks', 201, { id, outcome: 'created' })
    const { wrapper, router } = await mountEditor(fake, '/memory/new')

    await wrapper.get('select[name="scope"]').setValue('project')
    await wrapper.get('select[name="projectId"]').setValue(projectId)
    await wrapper.get('select[name="type"]').setValue('procedure')
    await wrapper.get('input[name="title"]').setValue('Calibration')
    await wrapper.get('textarea[name="content"]').setValue('Run the z offset macro.')
    await wrapper.get('[data-test="importance"] [data-value="4"]').trigger('click')
    await wrapper.get('form[data-test="chunk"]').trigger('submit')
    await flushPromises()

    expect(JSON.parse(fake.request('POST', '/api/v1/memory/chunks')!.body)).toEqual({
      scope: 'project',
      projectId,
      type: 'procedure',
      title: 'Calibration',
      content: 'Run the z offset macro.',
      importance: 4,
      sourceRef: null,
    })
    expect(router.currentRoute.value.fullPath).toBe(`/memory/chunks/${id}`)
  })

  it('edits content and importance of an existing chunk', async () => {
    const fake = server().on('PUT', `/api/v1/memory/chunks/${id}`, 200, { id, outcome: 'updated' })
    const { wrapper } = await mountEditor(fake)

    expect((wrapper.get('input[name="title"]').element as HTMLInputElement).disabled).toBe(true)
    await wrapper.get('textarea[name="content"]').setValue('0.8 mm nozzle.')
    await wrapper.get('form[data-test="chunk"]').trigger('submit')
    await flushPromises()

    expect(JSON.parse(fake.request('PUT', `/api/v1/memory/chunks/${id}`)!.body)).toEqual({ content: '0.8 mm nozzle.', importance: 3, sourceRef: null })
    expect(wrapper.text()).toContain('Saved')
  })

  it('pins and unpins', async () => {
    const fake = server().on('PUT', `/api/v1/memory/chunks/${id}/pin`, 204)
    const { wrapper } = await mountEditor(fake)

    await wrapper.get('[data-test="pin"] input').setValue(true)
    await flushPromises()

    expect(fake.count('PUT', `/api/v1/memory/chunks/${id}/pin`)).toBe(1)
    expect(fake.count('GET', `/api/v1/memory/chunks/${id}`)).toBe(2)
  })

  it('shows predecessors, versions and the current content in order', async () => {
    const { wrapper } = await mountEditor(server())

    const entries = wrapper.findAll('[data-history]')
    expect(entries.map((entry) => entry.attributes('data-history'))).toEqual(['predecessor', 'version', 'current'])
    expect(entries[0]!.text()).toContain('0.4 mm.')
    expect(entries[0]!.get('a').attributes('href')).toBe('/memory/chunks/PPPPPPPPPPPPPPPPPPPPPPPPPP')
    expect(entries[2]!.text()).toContain('0.6 mm nozzle.')
  })

  it('shows the valid time of each history entry', async () => {
    const { wrapper } = await mountEditor(server())

    const version = wrapper.findAll('[data-history]')[1]!
    expect(version.get('[data-test="valid-time"]').text()).toMatch(/Sep 20, 2026.*–.*Sep 21, 2026/)
    expect(wrapper.findAll('[data-history]')[2]!.get('[data-test="valid-time"]').text()).toContain('since')
  })

  it('edits the valid time and sends both ends', async () => {
    const fake = server().on('PUT', `/api/v1/memory/chunks/${id}`, 200, { id, outcome: 'updated' })
    const { wrapper } = await mountEditor(fake)

    expect((wrapper.get('input[name="validFrom"]').element as HTMLInputElement).value).not.toBe('')
    expect((wrapper.get('input[name="validTo"]').element as HTMLInputElement).value).toBe('')
    await wrapper.get('input[name="validTo"]').setValue('2026-10-01T00:00')
    await wrapper.get('form[data-test="chunk"]').trigger('submit')
    await flushPromises()

    expect(JSON.parse(fake.request('PUT', `/api/v1/memory/chunks/${id}`)!.body)).toEqual({
      content: '0.6 mm nozzle.',
      importance: 3,
      sourceRef: null,
      validFrom: '2026-09-20T10:00:00.000Z',
      validTo: new Date('2026-10-01T00:00').toISOString(),
    })
  })

  it('creates a chunk with a valid time', async () => {
    const fake = server().on('POST', '/api/v1/memory/chunks', 201, { id, outcome: 'created' })
    const { wrapper } = await mountEditor(fake, '/memory/new')

    await wrapper.get('input[name="title"]').setValue('Workplace')
    await wrapper.get('textarea[name="content"]').setValue('Works at Fronius.')
    await wrapper.get('input[name="validFrom"]').setValue('2025-03-01T00:00')
    await wrapper.get('form[data-test="chunk"]').trigger('submit')
    await flushPromises()

    expect(JSON.parse(fake.request('POST', '/api/v1/memory/chunks')!.body)).toMatchObject({ title: 'Workplace', validFrom: new Date('2025-03-01T00:00').toISOString() })
  })

  it('marks a closed chunk', async () => {
    const closed = { ...detail, chunk: chunk({ validTo: '2026-09-22T10:00:00Z' }) }
    const { wrapper } = await mountEditor(server().on('GET', `/api/v1/memory/chunks/${id}`, 200, closed))

    expect(wrapper.get('[data-test="closed"]').text()).toContain('No longer true')
  })

  it('supersedes with a new identity and opens the successor', async () => {
    const successor = 'SSSSSSSSSSSSSSSSSSSSSSSSSS'
    const fake = server().on('POST', `/api/v1/memory/chunks/${id}/supersede`, 201, { id: successor, outcome: 'created' })
    const { wrapper, router } = await mountEditor(fake)

    await wrapper.get('[data-test="show-supersede"]').trigger('click')
    await wrapper.get('form[data-test="supersede"] input[name="newTitle"]').setValue('Voron hotend nozzle')
    await wrapper.get('form[data-test="supersede"] textarea[name="newContent"]').setValue('0.6 mm hardened steel.')
    await wrapper.get('form[data-test="supersede"]').trigger('submit')
    await flushPromises()

    const body = JSON.parse(fake.request('POST', `/api/v1/memory/chunks/${id}/supersede`)!.body)
    expect(body).toMatchObject({ scope: 'general', type: 'device', title: 'Voron hotend nozzle', content: '0.6 mm hardened steel.' })
    expect(router.currentRoute.value.fullPath).toBe(`/memory/chunks/${successor}`)
  })

  it('deletes after confirmation and returns to the list', async () => {
    const fake = server().on('DELETE', `/api/v1/memory/chunks/${id}`, 204)
    const { wrapper, router } = await mountEditor(fake)

    await wrapper.get('[data-test="delete"]').trigger('click')
    expect(fake.count('DELETE', `/api/v1/memory/chunks/${id}`)).toBe(0)
    ;(document.body.querySelector('[data-test="confirm-delete"]') as HTMLButtonElement).click()
    await flushPromises()

    expect(fake.count('DELETE', `/api/v1/memory/chunks/${id}`)).toBe(1)
    expect(router.currentRoute.value.fullPath).toBe('/memory')
  })

  it('shows validation problems', async () => {
    const fake = server().on('PUT', `/api/v1/memory/chunks/${id}`, 400, { title: 'Invalid', detail: 'The content must have 1–4000 characters.', code: 'memory.invalid_chunk' })
    const { wrapper } = await mountEditor(fake)

    await wrapper.get('form[data-test="chunk"]').trigger('submit')
    await flushPromises()

    expect(wrapper.get('[role="alert"]').text()).toContain('The content must have')
    expect((wrapper.get('textarea[name="content"]').element as HTMLTextAreaElement).value).toBe('0.6 mm nozzle.')
  })

  describe('local graph', () => {
    const three = ['BBBBBBBBBBBBBBBBBBBBBBBBBB', 'CCCCCCCCCCCCCCCCCCCCCCCCCC', 'DDDDDDDDDDDDDDDDDDDDDDDDDD']
    const linked = { ...detail, edges: three.map((to) => ({ from: id, to, kind: 'relatesTo', createdAt: '2026-09-20T10:00:00Z' })) }

    it('shows the chunk at the centre with its three neighbours, above the links', async () => {
      const fake = server().on('GET', `/api/v1/memory/chunks/${id}`, 200, linked).on('GET', `/api/v1/memory/chunks/${id}/graph`, 200, neighbourhood(three))
      const { wrapper } = await mountEditor(fake)

      const graph = wrapper.get('[data-test="local-graph"]')
      expect(graph.findAll('[data-node]')).toHaveLength(4)
      expect(graph.get('[data-centre="true"]').attributes('data-node')).toBe(id)
      const html = wrapper.html()
      expect(html.indexOf('data-test="local-graph"')).toBeLessThan(html.indexOf('data-test="edge"'))
    })

    it('opens a neighbour on click', async () => {
      const fake = server().on('GET', `/api/v1/memory/chunks/${id}`, 200, linked).on('GET', `/api/v1/memory/chunks/${id}/graph`, 200, neighbourhood(three))
      const { wrapper, router } = await mountEditor(fake)

      await wrapper.get(`[data-test="local-graph"] [data-node="${three[1]}"]`).trigger('click')
      await flushPromises()

      expect(router.currentRoute.value.fullPath).toBe(`/memory/chunks/${three[1]}`)
    })

    it('is left out for a chunk without links', async () => {
      const fake = server().on('GET', `/api/v1/memory/chunks/${id}`, 200, { ...detail, edges: [] })
      const { wrapper } = await mountEditor(fake)

      expect(wrapper.find('[data-test="local-graph"]').exists()).toBe(false)
      expect(fake.count('GET', `/api/v1/memory/chunks/${id}/graph`)).toBe(0)
    })

    it('shows an inline error when the graph cannot load and keeps the links usable', async () => {
      const fake = server().on('GET', `/api/v1/memory/chunks/${id}`, 200, linked).on('GET', `/api/v1/memory/chunks/${id}/graph`, 500, { title: 'Broken' })
      const { wrapper } = await mountEditor(fake)

      expect(wrapper.get('[data-test="local-graph"]').text()).toContain('Could not load')
      expect(wrapper.findAll('[data-test="edge"]')).toHaveLength(3)
    })
  })

  it('reports a missing chunk', async () => {
    const fake = server().on('GET', `/api/v1/memory/chunks/${id}`, 404, { status: 404, code: 'memory.chunk_not_found' })
    const { wrapper } = await mountEditor(fake)

    expect(wrapper.text()).toContain('This memory chunk does not exist.')
  })
})

describe('ChunkEditorView unsaved changes', () => {
  afterEach(() => {
    vi.restoreAllMocks()
    document.body.innerHTML = ''
  })

  const content = (wrapper: Awaited<ReturnType<typeof mountEditor>>['wrapper']) => wrapper.get<HTMLTextAreaElement>('textarea[name="content"]')

  it('keeps an unsaved edit when Pin is toggled', async () => {
    let pinned = false
    const fake = server()
      .handle('GET', `/api/v1/memory/chunks/${id}`, () => json(200, { ...detail, chunk: chunk({ pinned }) }))
      .handle('PUT', `/api/v1/memory/chunks/${id}/pin`, () => {
        pinned = true
        return json(204)
      })
    const { wrapper } = await mountEditor(fake)
    await content(wrapper).setValue('My edit.')

    await wrapper.get('[data-test="pin"] input').setValue(true)
    await settle()

    expect(content(wrapper).element.value).toBe('My edit.')
    expect((wrapper.get('[data-test="pin"] input').element as HTMLInputElement).checked).toBe(true)
  })

  it('asks before leaving with an edit, and stays when cancelled', async () => {
    const { wrapper, router } = await mountEditor(server())
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false)
    await content(wrapper).setValue('My edit.')

    await router.push('/memory')

    expect(confirm).toHaveBeenCalled()
    expect(router.currentRoute.value.path).toBe(`/memory/chunks/${id}`)
  })

  it('does not ask without an edit, or after creating', async () => {
    const fake = server().on('POST', '/api/v1/memory/chunks', 201, { id, outcome: 'created' })
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false)
    const { wrapper, router } = await mountEditor(fake, '/memory/new')
    await wrapper.get('input[name="title"]').setValue('New')
    await content(wrapper).setValue('Text.')

    await wrapper.get('[data-test="chunk"]').trigger('submit')
    await settle()

    expect(router.currentRoute.value.path).toBe(`/memory/chunks/${id}`)
    await router.push('/memory')
    expect(confirm).not.toHaveBeenCalled()
  })
})

describe('ChunkEditorView links', () => {
  afterEach(() => (document.body.innerHTML = ''))

  it('shows the title of a linked chunk, not its id', async () => {
    const { wrapper } = await mountEditor(server())

    const edge = wrapper.get('[data-test="edge"]')
    expect(edge.text()).toContain('Neighbour 1')
    expect(edge.text()).not.toContain('PPPPPPPPPPPPPPPPPPPPPPPPPP')
  })
})
