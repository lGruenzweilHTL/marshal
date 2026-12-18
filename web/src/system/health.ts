import type { Api, ApiResult, Schemas } from '../api/client'

export type HealthStatus = 'healthy' | 'degraded' | 'unhealthy'

/**
 * The overall status from the unversioned `/health` (status only, anonymous) and the warnings from the signed-in
 * `/api/v1/system/health`. `warnings` is null when the details could not be read; the status still shows.
 */
export interface HealthReport {
  status: HealthStatus
  warnings: Schemas['HealthWarningView'][] | null
}

/** Reads both; an unhealthy instance answers `/health` with 503 and the same body, so 503 is data, not a failure. */
export async function loadHealth(api: Api): Promise<ApiResult<HealthReport>> {
  const [probe, details] = await Promise.all([api.fetch('/health'), api.call((client) => client.GET('/api/v1/system/health'))])
  if (probe.error) return probe
  const response = probe.data
  if (!response.ok && response.status !== 503) return { error: { kind: 'problem', status: response.status } }
  let status: HealthStatus
  try {
    status = ((await response.json()) as { status: HealthStatus }).status
  } catch (cause) {
    return { error: { kind: 'unexpected', cause } }
  }
  return { data: { status, warnings: details.error ? null : details.data.warnings } }
}
