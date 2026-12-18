const LOCAL_HOSTS = new Set(['localhost', '127.0.0.1', '[::1]'])

/** True when the page is not a secure context and not on a loopback host: passkeys and secure cookies cannot work there. */
export function insecureContext(): boolean {
  return window.isSecureContext === false && !LOCAL_HOSTS.has(window.location.hostname)
}
