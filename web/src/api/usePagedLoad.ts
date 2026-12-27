import { computed, shallowRef } from 'vue'
import type { ApiResult } from './errors'
import { useLoad, type Load } from './useLoad'
import { useSubmit } from './useSubmit'

/**
 * A list the API pages with `before` + `limit`: the first page as a {@link Load}, older pages appended by `more`.
 * A full page means there may be older items; the API has no total count. `refresh` (live updates) keeps the older
 * pages already loaded; `retry` (a changed filter, an error) starts over.
 */
export function usePagedLoad<T extends { id: string }>(fetchPage: (before: string | undefined, limit: number) => Promise<ApiResult<T[]>>, cursor: (item: T) => string, pageSize = 50) {
  const older = shallowRef<T[]>([])
  const lastPage = shallowRef<number | null>(null)
  const load: Load<T[]> = useLoad(async () => {
    const result = await fetchPage(undefined, pageSize)
    if (result.data && lastPage.value !== null) {
      // The first page moved on: keep what it pushed out, without what it now contains.
      const fresh = new Set(result.data.map((item) => item.id))
      older.value = items.value.filter((item) => !fresh.has(item.id))
    }
    return result
  })
  const first: Load<T[]> = {
    ...load,
    retry() {
      older.value = []
      lastPage.value = null
      load.retry()
    },
  }
  // Before "more" the first page is the whole list; after it, `older` holds everything the current first page does not.
  const items = computed(() => {
    const page = load.data.value ?? []
    const shown = new Set(page.map((item) => item.id))
    return [...page, ...older.value.filter((item) => !shown.has(item.id))]
  })
  const hasMore = computed(() => (lastPage.value ?? load.data.value?.length) === pageSize)
  const more = useSubmit(async () => {
    const last = items.value.at(-1)
    const result = await fetchPage(last ? cursor(last) : undefined, pageSize)
    if (result.data) {
      older.value = [...older.value, ...result.data]
      lastPage.value = result.data.length
    }
    return result
  })
  return { load: first, items, hasMore, more }
}
