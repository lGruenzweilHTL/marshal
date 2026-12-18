import { describe, expect, it } from 'vitest'
import { de, en } from '../i18n/common'
import { errorMessage, type Translator } from './errorMessage'

const catalog: Record<string, string> = {
  'errors.code.auth.https_required': 'Marshal muss über HTTPS geöffnet werden.',
  'errors.code.auth.antiforgery_token_missing': 'Der Anfrage fehlte das Sicherheitstoken.',
  'errors.code.auth.antiforgery_cookie_insecure': 'Öffne Marshal über https://.',
  'errors.code.auth.antiforgery_cookie_missing': 'Erlaube Cookies für diese Seite.',
  'errors.status.404': 'Nicht gefunden.',
  'errors.status.other': 'Anfrage fehlgeschlagen ({status}).',
  'errors.network': 'Marshal ist nicht erreichbar.',
  'errors.unexpected': 'Unerwarteter Fehler.',
}
const t: Translator = {
  te: (key) => key in catalog,
  t: (key, named) => (catalog[key] ?? key).replace(/\{(\w+)\}/g, (_, name: string) => String(named?.[name] ?? '')),
}

describe('errorMessage', () => {
  it('translates a known problem code instead of the server detail', () => {
    expect(errorMessage({ kind: 'problem', status: 400, code: 'auth.https_required', detail: 'Browser sessions require HTTPS.' }, t)).toBe('Marshal muss über HTTPS geöffnet werden.')
  })

  it.each([
    ['auth.antiforgery_token_missing', 'Der Anfrage fehlte das Sicherheitstoken.'],
    ['auth.antiforgery_cookie_insecure', 'Öffne Marshal über https://.'],
    ['auth.antiforgery_cookie_missing', 'Erlaube Cookies für diese Seite.'],
  ])('translates the antiforgery code %s', (code, text) => {
    expect(errorMessage({ kind: 'problem', status: 400, code, detail: 'server detail' }, t)).toBe(text)
  })

  it('uses the server detail for an unknown code', () => {
    expect(errorMessage({ kind: 'problem', status: 409, code: 'task.busy', detail: 'The task is running.' }, t)).toBe('The task is running.')
  })

  it('falls back to the status message, then the generic one', () => {
    expect(errorMessage({ kind: 'problem', status: 404 }, t)).toBe('Nicht gefunden.')
    expect(errorMessage({ kind: 'problem', status: 418 }, t)).toBe('Anfrage fehlgeschlagen (418).')
  })

  it('has messages for network and unexpected failures', () => {
    expect(errorMessage({ kind: 'network' }, t)).toBe('Marshal ist nicht erreichbar.')
    expect(errorMessage({ kind: 'unexpected', cause: new Error('x') }, t)).toBe('Unerwarteter Fehler.')
  })
})

/** The real catalogs as a translator (flattened keys, `{name}` placeholders). */
function catalogOf(tree: object): Translator {
  const flat: Record<string, string> = {}
  const walk = (node: object, prefix: string) => {
    for (const [key, value] of Object.entries(node)) {
      if (typeof value === 'string') flat[`${prefix}${key}`] = value
      else walk(value as object, `${prefix}${key}.`)
    }
  }
  walk(tree, '')
  return {
    te: (key) => key in flat,
    t: (key, named) => (flat[key] ?? key).replace(/\{(\w+)\}/g, (_, name: string) => String(named?.[name] ?? '')),
  }
}
const real = { en: catalogOf(en), de: catalogOf(de) }

describe('errorMessage order', () => {
  it('shows file too large for 413 in German', () => {
    expect(errorMessage({ kind: 'problem', status: 413 }, real.de)).toBe(de.errors.status[413])
    expect(de.errors.status[413]).toMatch(/groß/)
  })

  it('has a timeout text for 408', () => {
    expect(errorMessage({ kind: 'problem', status: 408 }, real.en)).toBe(en.errors.status[408])
  })

  it('names the seconds of a 429 with Retry-After', () => {
    expect(errorMessage({ kind: 'problem', status: 429, retryAfter: 30 }, real.en)).toContain('30')
    expect(errorMessage({ kind: 'problem', status: 429, retryAfter: 30 }, real.de)).toContain('30')
    expect(errorMessage({ kind: 'problem', status: 429 }, real.en)).toBe(en.errors.status[429])
  })

  it('prefers the status text over the detail for 502', () => {
    expect(errorMessage({ kind: 'problem', status: 502, detail: '<html>Bad gateway</html>' }, real.en)).toBe(en.errors.status[502])
  })

  it('prefers the status text over the detail for 401', () => {
    expect(errorMessage({ kind: 'problem', status: 401, detail: 'Authentication required.' }, real.en)).toBe(en.errors.status[401])
  })

  it('still prefers a known code over the status', () => {
    expect(errorMessage({ kind: 'problem', status: 503, code: 'printer.offline' }, real.en)).toBe(en.errors.code.printer.offline)
  })

  it('uses the detail for 400, 409 and 422 without a known code', () => {
    for (const status of [400, 409, 422]) expect(errorMessage({ kind: 'problem', status, detail: 'Field x is wrong.' }, real.en)).toBe('Field x is wrong.')
  })

  it('appends the detail to a generic code text', () => {
    expect(errorMessage({ kind: 'problem', status: 422, code: 'mail.auth_failed', detail: 'AUTHENTICATE failed.' }, real.en)).toBe(`${en.errors.code.mail.auth_failed} AUTHENTICATE failed.`)
    expect(errorMessage({ kind: 'problem', status: 400, code: 'auth.passkey_invalid', detail: 'Origin mismatch.' }, real.en)).toContain('Origin mismatch.')
  })

  it('does not append anything without a detail, and not to specific codes', () => {
    expect(errorMessage({ kind: 'problem', status: 422, code: 'mail.auth_failed' }, real.en)).toBe(en.errors.code.mail.auth_failed)
    expect(errorMessage({ kind: 'problem', status: 409, code: 'tasks.name_taken', detail: 'x' }, real.en)).toBe(en.errors.code.tasks.name_taken)
  })

  it('has user-facing texts for the new problem codes in both languages', () => {
    const codes = [
      'auth.unauthenticated', 'auth.forbidden', 'auth.passkey_failed',
      'request.invalid', 'request.malformed', 'request.too_large', 'request.method_not_allowed', 'request.unsupported_media_type',
      'spa.not_built', 'token.invalid_request', 'config.invalid_request', 'memory.invalid_request',
      'conversation.turn_failed', 'mail.secret_write_failed', 'music.control_failed',
      'executor.unavailable', 'mail.imap_refused', 'rss.bad_response',
    ]
    for (const language of ['en', 'de'] as const)
      for (const code of codes) expect(real[language].te(`errors.code.${code}`), `${language} ${code}`).toBe(true)
  })
})
