/**
 * The object every tool of a plugin gets as second argument (plugin API version 1).
 *
 * Scripts are plain JavaScript modules in one file. There is no fetch, require, timer, file or process, and async
 * functions, generators and BigInt are not supported: calls of `marshal.http` answer directly.
 */
interface Marshal {
  /** Requests to the connections declared in `plugin.yaml`. */
  readonly http: MarshalHttp;
  /** Values of the declared settings, defaults included. */
  readonly settings: Readonly<Record<string, any>>;
  /** Language of the conversation: `de` or `en`. */
  readonly language: string;
  /** IANA name of the user's time zone, for example `Europe/Vienna`. */
  readonly timeZone: string;
  /** The current time in the user's time zone as ISO 8601 text, for example `2026-12-17T20:07:04+01:00`. */
  now(): string;
  /** Writes a line to Marshal's log. Never log personal data. */
  log(text: unknown): void;
  /**
   * Ends the call with the error `<namespace>.<code>`. The model sees the message only when the tool declares
   * `trustedOutput`; otherwise it sees the code.
   */
  fail(code: string, message?: string): never;
}

interface MarshalHttp {
  /** Sends a `GET` request. `path` is relative to the URL of the connection and cannot leave it. */
  get(connection: string, path: string, options?: MarshalGetOptions): MarshalResponse;
  /** Sends a request with one of the methods the tool declares. */
  request(connection: string, options: MarshalRequestOptions): MarshalResponse;
}

type MarshalQuery = Record<string, string | number | boolean | null | undefined | ReadonlyArray<string | number | boolean>>;

interface MarshalGetOptions {
  /** Added to the URL and encoded. `null` and `undefined` are left out; a list repeats the key. */
  query?: MarshalQuery;
  /** Value of the `Accept` header. */
  accept?: string;
}

/** At most one of `json`, `form` and `text`. */
interface MarshalRequestOptions {
  /** `GET` when left out. */
  method?: 'GET' | 'POST' | 'PUT' | 'PATCH' | 'DELETE';
  path?: string;
  query?: MarshalQuery;
  accept?: string;
  json?: unknown;
  form?: MarshalQuery;
  text?: string;
}

/** Redirects are not followed; the script gets their status. */
interface MarshalResponse {
  readonly status: number;
  /** True for a status from 200 to 299. */
  readonly ok: boolean;
  readonly contentType: string | null | undefined;
  text(): string;
  json(): any;
}
