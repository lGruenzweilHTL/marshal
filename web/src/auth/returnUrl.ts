import type { LocationQuery } from 'vue-router'

/** Browsers drop control characters and read a backslash as a slash, so either can turn a path into another origin. */
const unsafe = /[\u0000-\u001f\u007f-\u009f\\]/

/** The in-app path to continue with after login; anything that could leave the app falls back to `/`. */
export function returnUrl(query: LocationQuery): string {
  const value = query.returnUrl
  return typeof value === 'string' && value.startsWith('/') && !value.startsWith('//') && !unsafe.test(value) ? value : '/'
}
