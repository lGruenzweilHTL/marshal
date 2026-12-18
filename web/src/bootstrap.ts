import { createApp, type Component } from 'vue'
import App from './App.vue'
import { createApiSession, type Api } from './api/client'
import { ApiFailure } from './api/errors'
import { apiKey } from './api/inject'
import { createAppI18n } from './i18n'
import { browserLocale, createLocale, localeKey, type BrowserLocale, type LocaleStore } from './i18n/locale'
import { bannerKey, createErrorBanner, installGlobalErrorHandlers, type ErrorBanner } from './layout/banner'
import { createLiveEvents, liveKey, type LiveEvents } from './live/liveEvents'
import { createAppRouter } from './router'
import { createUserSession, sessionKey } from './session'
import { applyStoredAppearance } from './ui/appearance'
import { createToasts, toastKey } from './ui/toast'
import './ui/tokens.css'
import './ui/fonts.css'
import './ui/base.css'

export interface StartOptions {
  /** The API's fetch (preview mode passes its fake API). */
  fetch?: typeof globalThis.fetch
  /** The live-update stream (preview mode passes a silent one). */
  live?: (baseUrl: string, probe: () => Promise<unknown>) => LiveEvents
  /** Language and time zone before sign-in. */
  browser?: BrowserLocale
  /** The root component (preview mode wraps the app with its panel). */
  root?: Component
}

/**
 * Loads the user's preferences after sign-in. A failure keeps the browser's language and time zone and goes to the
 * banner, so the user knows why the interface is not in the saved language.
 */
export async function loadPreferencesReporting(locale: LocaleStore, api: Api, banner: ErrorBanner): Promise<void> {
  const result = await locale.loadPreferences(api)
  if (result.error) banner.report(new ApiFailure(result.error))
}

/** Creates and mounts the app; the production entry and preview mode share it. */
export function startApp(options: StartOptions = {}) {
  applyStoredAppearance()
  const api = createApiSession({ fetch: options.fetch })
  const user = createUserSession(api)
  const i18n = createAppI18n()
  const locale = createLocale(i18n, options.browser ?? browserLocale())
  const banner = createErrorBanner()
  const router = createAppRouter(user, undefined, () => loadPreferencesReporting(locale, api, banner), (key) => i18n.global.t(key))
  const app = createApp(options.root ?? App)
  app.provide(apiKey, api)
  app.provide(sessionKey, user)
  app.provide(localeKey, locale)
  app.provide(bannerKey, banner)
  app.provide(toastKey, createToasts())
  const probe = () => api.call((client) => client.GET('/api/v1/me'))
  app.provide(liveKey, options.live ? options.live(api.baseUrl, probe) : createLiveEvents(api.baseUrl, undefined, { probe }))
  installGlobalErrorHandlers(app, router, banner)
  app.use(i18n)
  app.use(router)
  app.mount('#app')
  return { app, api, locale, router }
}
