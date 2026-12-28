import { flushPromises } from '@vue/test-utils'
import { describe, expect, it } from 'vitest'
import { usePagedLoad } from './usePagedLoad'

const item = (id: number) => ({ id: `i-${id}`, at: String(1000 - id) })
const page = (from: number) => Array.from({ length: 2 }, (_, index) => item(from + index))

function list() {
  let newest = 2
  const paged = usePagedLoad(
    (before) => Promise.resolve({ data: before === undefined ? page(newest) : page(newest + 2) }),
    (entry) => entry.at,
    2,
  )
  return { paged, arrive: () => newest-- }
}

const ids = (items: { id: string }[]) => items.map((entry) => entry.id)

describe('usePagedLoad', () => {
  it('keeps the loaded older pages on a refresh and starts over on a retry', async () => {
    const { paged, arrive } = list()
    await flushPromises()
    await paged.more.submit()
    expect(ids(paged.items.value)).toEqual(['i-2', 'i-3', 'i-4', 'i-5'])

    arrive()
    paged.load.refresh()
    await flushPromises()
    expect(ids(paged.items.value)).toEqual(['i-1', 'i-2', 'i-3', 'i-4', 'i-5'])

    paged.load.retry()
    await flushPromises()
    expect(ids(paged.items.value)).toEqual(['i-1', 'i-2'])
  })
})
