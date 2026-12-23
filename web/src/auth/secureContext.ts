const LOCAL_HOSTS = new Set(['localhost', '127.0.0.1', '[::1]'])

/** True when the page is not a secure context and not on a loopback host: passkeys and secure cookies cannot work there. */
export function insecureContext(): boolean {
  return window.isSecureContext === false && !LOCAL_HOSTS.has(window.location.hostname)
}

/** True for an IPv4 or IPv6 address as `location.hostname` reports it; a passkey cannot be bound to such a page. */
export function isIpAddress(hostname: string): boolean {
  if (hostname.startsWith('[') && hostname.endsWith(']')) return true
  const parts = hostname.split('.')
  return parts.length === 4 && parts.every((part) => /^\d{1,3}$/.test(part) && Number(part) <= 255)
}
