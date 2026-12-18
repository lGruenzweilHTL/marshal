import { onScopeDispose, shallowRef, type Ref } from 'vue'

/** Whether the browser reports a network connection; follows the window's `online` and `offline` events. */
export function useOnline(): Readonly<Ref<boolean>> {
  const online = shallowRef(typeof navigator === 'undefined' ? true : navigator.onLine)
  const up = () => (online.value = true)
  const down = () => (online.value = false)
  window.addEventListener('online', up)
  window.addEventListener('offline', down)
  onScopeDispose(() => {
    window.removeEventListener('online', up)
    window.removeEventListener('offline', down)
  })
  return online
}
