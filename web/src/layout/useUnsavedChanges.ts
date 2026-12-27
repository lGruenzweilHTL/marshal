import { onBeforeUnmount } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRouter } from 'vue-router'

/**
 * Asks before `dirty` changes would be lost: on navigation to another page and before the tab closes. A router-wide
 * guard rather than `onBeforeRouteLeave`: a view that Vue Router reuses across two routes (new and existing memory
 * chunk) would keep its guard on the route it was first mounted for. Query and hash changes stay on the page.
 */
export function useUnsavedChanges(dirty: () => boolean): void {
  const router = useRouter()
  const { t } = useI18n()
  const remove = router.beforeEach((to, from) => to.path === from.path || !dirty() || window.confirm(t('unsaved.leave')))
  const warn = (event: BeforeUnloadEvent) => {
    if (dirty()) event.preventDefault()
  }
  window.addEventListener('beforeunload', warn)
  onBeforeUnmount(() => {
    remove()
    window.removeEventListener('beforeunload', warn)
  })
}
