/** What went wrong in a WebAuthn ceremony; each kind has its own text under `auth.passkeyError`. */
export type PasskeyErrorKind = 'cancelled' | 'insecure' | 'alreadyRegistered' | 'unsupported' | 'failed'

/** Maps the `name` of the error `navigator.credentials` threw. Unknown errors are logged so they can be diagnosed. */
export function passkeyError(error: unknown): PasskeyErrorKind {
  switch (errorName(error)) {
    case 'NotAllowedError':
      return 'cancelled'
    case 'SecurityError':
      return 'insecure'
    case 'InvalidStateError':
      return 'alreadyRegistered'
    case 'NotSupportedError':
      return 'unsupported'
    default:
      console.error(error)
      return 'failed'
  }
}

/** `DOMException` is not an `Error` in every realm (jsdom), so read `name` by shape. */
function errorName(error: unknown): string {
  return typeof error === 'object' && error !== null && 'name' in error && typeof error.name === 'string' ? error.name : ''
}
