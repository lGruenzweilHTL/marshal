import { computed, shallowRef, watch, type ComputedRef } from 'vue'
import { useApi } from '../api/inject'
import { taskLabel } from './taskFormat'

/** What to call the task `id` in a link to it: its name or goal, its id while that loads or when it cannot be read. */
export function useTaskName(id: () => string | null | undefined): ComputedRef<string> {
  const api = useApi()
  const name = shallowRef<{ id: string; label: string } | null>(null)
  watch(
    id,
    async (value) => {
      if (!value) return
      const result = await api.call((client) => client.GET('/api/v1/tasks/{id}', { params: { path: { id: value } } }))
      if (result.data?.task) name.value = { id: value, label: taskLabel(result.data.task) }
    },
    { immediate: true },
  )
  return computed(() => (name.value && name.value.id === id() ? name.value.label : (id() ?? '')))
}
