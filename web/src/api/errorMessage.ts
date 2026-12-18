import type { ApiError } from './errors'

/** The part of vue-i18n's composer that error messages need. */
export interface Translator {
  t(key: string, named?: Record<string, unknown>): string
  te(key: string): boolean
}

/** Codes whose catalog text is generic: the server's `detail` names the actual cause and is appended. */
const withDetail = new Set(['auth.passkey_invalid', 'mail.auth_failed', 'mail.unreachable'])

/**
 * The message for a failed call in the interface language: the catalog entry for a known problem `code`
 * (`errors.code.<code>`, with the server's `detail` appended for the generic codes in {@link withDetail}); else, for
 * 401, 429 and 5xx, the entry for the status (a proxy's or framework's `detail` is no use to the user), with the
 * `Retry-After` seconds for 429; else the server's `detail` (400, 409, 422 and other statuses); else the entry for the
 * status (`errors.status.<status>`, `errors.status.other`) or for the kind (`errors.network`, `errors.unexpected`).
 */
export function errorMessage(error: ApiError, i18n: Translator): string {
  if (error.kind === 'network') return i18n.t('errors.network')
  if (error.kind === 'unexpected') return i18n.t('errors.unexpected')
  if (error.code && i18n.te(`errors.code.${error.code}`)) {
    const text = i18n.t(`errors.code.${error.code}`)
    return error.detail && withDetail.has(error.code) ? `${text} ${error.detail}` : text
  }
  const status = `errors.status.${error.status}`
  if (error.status === 429 && error.retryAfter) return i18n.t('errors.retryAfter', { seconds: error.retryAfter })
  const statusFirst = error.status === 401 || error.status === 429 || error.status >= 500
  if (error.detail && !(statusFirst && i18n.te(status))) return error.detail
  return i18n.te(status) ? i18n.t(status) : i18n.t('errors.status.other', { status: error.status })
}
