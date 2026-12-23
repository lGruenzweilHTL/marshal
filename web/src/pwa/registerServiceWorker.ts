/** What the page needs of `navigator.serviceWorker`. */
export interface WorkerContainer {
  register(scriptUrl: string, options: { scope: string }): Promise<unknown>
}

/**
 * Registers the app shell worker (`sw.js` next to the page, which the host serves under any base path).
 *
 * A failure is expected, not an error: browsers refuse a worker on a page with a certificate they do not trust (a LAN
 * install with its own root before the root is installed). The app works without the worker, so the failure goes to the
 * console as information and never to an unhandled rejection or the error banner.
 */
export async function registerServiceWorker(
  container: WorkerContainer | undefined = 'serviceWorker' in navigator ? navigator.serviceWorker : undefined,
): Promise<'registered' | 'unsupported' | 'failed'> {
  if (!container) return 'unsupported'
  try {
    await container.register('./sw.js', { scope: './' })
    return 'registered'
  } catch (error) {
    console.info(`Marshal works without its offline page: the service worker could not be registered (${error instanceof Error ? error.message : String(error)})`)
    return 'failed'
  }
}
