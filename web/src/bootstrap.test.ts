import { describe, expect, it } from 'vitest'
import { createApiSession } from './api/client'
import { loadPreferencesReporting } from './bootstrap'
import { createAppI18n } from './i18n'
import { createLocale } from './i18n/locale'
import { createErrorBanner } from './layout/banner'
import { FakeServer } from './testing/fakeServer'

function setup(server: FakeServer) {
  const api = createApiSession({ baseUrl: 'https://marshal.test', fetch: server.fetch })
  const locale = createLocale(createAppI18n(), { languages: ['en'], timeZone: 'Europe/Vienna' })
  return { api, locale, banner: createErrorBanner() }
}

describe('loadPreferencesReporting', () => {
  it('reports a failed preferences load and keeps the browser language', async () => {
    const { api, locale, banner } = setup(new FakeServer().on('GET', '/api/v1/me/preferences', 503, undefined))

    await loadPreferencesReporting(locale, api, banner)

    expect(banner.entries.value).toHaveLength(1)
    expect(banner.entries.value[0]!.error).toMatchObject({ kind: 'problem', status: 503 })
    expect(locale.language.value).toBe('en')
  })

  it('applies loaded preferences without a message', async () => {
    const { api, locale, banner } = setup(new FakeServer().on('GET', '/api/v1/me/preferences', 200, { language: 'de', timeZone: 'Europe/Berlin' }))

    await loadPreferencesReporting(locale, api, banner)

    expect(banner.entries.value).toEqual([])
    expect(locale.language.value).toBe('de')
  })
})
