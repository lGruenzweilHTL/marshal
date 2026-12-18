/** Why an API call failed. Every failure of {@link Api.call} is one of these; `call` never throws. */
export type ApiError =
  /** No response: the server or the network could not be reached. */
  | { kind: 'network' }
  /** An error status, with the ProblemDetails `code`, `detail` and `traceId` when the body carries them. */
  | { kind: 'problem'; status: number; code?: string; detail?: string; traceId?: string; errors?: ProblemError[]; retryAfter?: number }
  /** Anything thrown while preparing the request or reading the response. */
  | { kind: 'unexpected'; cause: unknown }

/** One entry of the `errors` list some problems carry (config validation): a message at an optional key path and position. */
export interface ProblemError {
  path?: string | null
  line?: number | null
  column?: number | null
  message: string
}

/** Result of an API call: the response data, or why it failed. Check `error` first; `data` may be `undefined` on 204. */
export type ApiResult<T> = { data: T; error?: undefined } | { data?: undefined; error: ApiError }

/** Thrown inside the API layer (for example by the antiforgery token fetch) and turned back into an {@link ApiError}. */
export class ApiFailure extends Error {
  constructor(readonly error: ApiError) {
    super(`API call failed: ${error.kind}`)
  }
}

/**
 * Runs the transport (`fetch` or the upload) and turns its rejection into a network failure: `fetch` rejects with a
 * TypeError when no response arrives (offline, DNS, refused, CORS). Only the transport call is wrapped, so a TypeError
 * from our own code stays `unexpected`. An abort is not a network failure and passes through.
 */
export async function reach<T>(transport: () => Promise<T>): Promise<T> {
  try {
    return await transport()
  } catch (cause) {
    if (cause instanceof TypeError) throw new ApiFailure({ kind: 'network' })
    throw cause
  }
}

/** Maps anything thrown during a call to an {@link ApiError}; unknown causes are logged once. */
export function fromThrown(cause: unknown): ApiError {
  if (cause instanceof ApiFailure) return cause.error
  if (!(cause instanceof DOMException && cause.name === 'AbortError')) console.error(cause)
  return { kind: 'unexpected', cause }
}

/** The problem error for an error response; `body` is the parsed JSON body when there was one. */
export function fromResponse(status: number, body: unknown, headers?: Headers): ApiError {
  const problem = body && typeof body === 'object' ? (body as Record<string, unknown>) : {}
  const text = (key: string) => (typeof problem[key] === 'string' && problem[key] !== '' ? (problem[key] as string) : undefined)
  const errors = Array.isArray(problem.errors)
    ? (problem.errors as unknown[]).filter((entry): entry is ProblemError => !!entry && typeof (entry as ProblemError).message === 'string')
    : undefined
  const seconds = Number(headers?.get('Retry-After'))
  const retryAfter = Number.isInteger(seconds) && seconds > 0 ? seconds : undefined
  return { kind: 'problem', status, code: text('code'), detail: text('detail'), traceId: text('traceId'), ...(errors ? { errors } : {}), ...(retryAfter ? { retryAfter } : {}) }
}

/** Reads an error response body as JSON when it is JSON; anything else counts as no body. */
export async function problemBody(response: Response): Promise<unknown> {
  if (!(response.headers.get('Content-Type') ?? '').includes('json')) return undefined
  try {
    return await response.json()
  } catch {
    return undefined
  }
}
