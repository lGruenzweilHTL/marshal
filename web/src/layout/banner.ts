import { inject, shallowRef, type App, type InjectionKey, type Ref } from 'vue'
import type { Router } from 'vue-router'
import { fromThrown, type ApiError } from '../api/errors'

export interface BannerEntry {
  id: number
  error: ApiError
  /** The page's code is outdated (a lazy chunk is gone after a deploy): reloading fixes it. */
  stale?: boolean
}

const maxEntries = 5
const reloadedKey = 'marshal.chunk.reloaded'

/** A dynamic import that failed because the deployed files changed under the open page. */
export function isStaleChunk(cause: unknown): boolean {
  const message = cause instanceof Error ? cause.message : ''
  return /dynamically imported module|importing a module script failed|error loading dynamically imported/i.test(message)
}

function messageOf(error: ApiError): string {
  return error.kind === 'unexpected' ? String(error.cause instanceof Error ? error.cause.message : error.cause) : ''
}

function guard(): Storage | null {
  try {
    return sessionStorage
  } catch {
    return null
  }
}

/** Errors no view handled, shown at the top of every page until dismissed. */
export interface ErrorBanner {
  readonly entries: Readonly<Ref<BannerEntry[]>>
  /** Adds anything thrown (an `ApiFailure` keeps its API error, everything else is `unexpected`). */
  report(cause: unknown): void
  dismiss(id: number): void
}

export const bannerKey: InjectionKey<ErrorBanner> = Symbol('banner')

export function createErrorBanner(): ErrorBanner {
  const entries = shallowRef<BannerEntry[]>([])
  let next = 0
  return {
    entries,
    report(cause) {
      // The same failure reported twice in a row (a render loop) shows once.
      const stale = isStaleChunk(cause)
      const error = fromThrown(cause)
      const last = entries.value.at(-1)
      if (stale && entries.value.some((entry) => entry.stale)) return
      const same = last && (error.kind === 'unexpected' ? last.error.kind === 'unexpected' && messageOf(last.error) === messageOf(error) : JSON.stringify(last.error) === JSON.stringify(error))
      if (same) return
      entries.value = [...entries.value, { id: ++next, error, ...(stale ? { stale } : {}) }].slice(-maxEntries)
    },
    dismiss(id) {
      entries.value = entries.value.filter((entry) => entry.id !== id)
    },
  }
}

/**
 * Routes uncaught errors from Vue, promises and navigation into the banner (which logs what it does not know). A
 * navigation that failed on a stale lazy chunk reloads the page once (`reload` gets the target path); when it fails
 * again the banner offers the reload.
 */
export function installGlobalErrorHandlers(
  app: App,
  router: Router,
  banner: ErrorBanner,
  target: EventTarget = window,
  reload: (path: string) => void = (path) => window.location.assign(path),
): void {
  app.config.errorHandler = (error) => banner.report(error)
  router.onError((error, to) => {
    const store = guard()
    if (isStaleChunk(error) && store && !store.getItem(reloadedKey)) {
      store.setItem(reloadedKey, '1')
      return reload(router.resolve(to.fullPath).href)
    }
    banner.report(error)
  })
  router.afterEach(() => guard()?.removeItem(reloadedKey))
  target.addEventListener('unhandledrejection', (event) => {
    const rejection = event as PromiseRejectionEvent
    rejection.preventDefault()
    banner.report(rejection.reason)
  })
}

export function useErrorBanner(): ErrorBanner {
  const banner = inject(bannerKey)
  if (!banner) throw new Error('No error banner provided.')
  return banner
}
