import type { Api, ApiResult, Schemas } from '../api/client'
import type { PatchOperation } from './configPatch'

/** Slashes of a config path stay slashes in the URL (the API's `{*path}` tail); every segment is escaped. */
const pathSerializer = (pathname: string, params: Record<string, unknown>): string =>
  pathname.replace(/\{(\w+)\}/g, (_, name: string) =>
    String(params[name])
      .split('/')
      .map(encodeURIComponent)
      .join('/'),
  )
const options = { pathSerializer }
const ifMatch = (version: string) => ({ 'If-Match': `"${version}"` })

export type ConfigFileList = Schemas['ConfigFileList']
export type ConfigFileSummary = Schemas['ConfigFileSummary']
export type ConfigFileDetail = Schemas['ConfigFileDetail']
export type ConfigWriteResult = Schemas['ConfigWriteResult']
export type ConfigSources = Schemas['ConfigSources']
export type ConfigValidationError = Schemas['ConfigValidationError']
export type ConfigHistoryEntry = Schemas['ConfigHistoryEntry']
export type ConfigHistorySnapshot = Schemas['ConfigHistorySnapshot']

/** The config editing endpoints (`/api/v1/config/files`, `validate`, `history`, `restore`) with paths and `If-Match` handled. */
export function configFilesApi(api: Api) {
  return {
    list: (): Promise<ApiResult<ConfigFileList>> => api.call((client) => client.GET('/api/v1/config/files')),
    read: (path: string): Promise<ApiResult<ConfigFileDetail>> => api.call((client) => client.GET('/api/v1/config/files/{path}', { params: { path: { path } }, ...options })),
    /** Raw save; `version` is the version the text is based on (`absent` creates nothing here: use `create`). */
    save: (path: string, text: string, version: string): Promise<ApiResult<ConfigWriteResult>> =>
      api.call((client) => client.PUT('/api/v1/config/files/{path}', { params: { path: { path } }, body: { text }, headers: ifMatch(version), ...options })),
    /** Form save: patch operations on top of `version`. */
    patch: (path: string, operations: PatchOperation[], version: string): Promise<ApiResult<ConfigWriteResult>> =>
      api.call((client) => client.PATCH('/api/v1/config/files/{path}', { params: { path: { path } }, body: { operations }, headers: ifMatch(version), ...options })),
    /** Creates a file; an existing one answers 409 (`If-None-Match: *`). */
    create: (path: string, text: string): Promise<ApiResult<ConfigWriteResult>> =>
      api.call((client) => client.PUT('/api/v1/config/files/{path}', { params: { path: { path } }, body: { text }, headers: { 'If-None-Match': '*' }, ...options })),
    remove: (path: string, version: string): Promise<ApiResult<ConfigWriteResult>> =>
      api.call((client) => client.DELETE('/api/v1/config/files/{path}', { params: { path: { path } }, headers: ifMatch(version), ...options })),
    sources: (): Promise<ApiResult<Schemas['ConfigSources']>> => api.call((client) => client.GET('/api/v1/config/sources')),
    validate: (path: string, text: string): Promise<ApiResult<Schemas['ConfigValidationResult']>> =>
      api.call((client) => client.POST('/api/v1/config/validate/{path}', { params: { path: { path } }, body: { text, operations: null }, ...options })),
    history: (path: string): Promise<ApiResult<ConfigHistoryEntry[]>> =>
      api.call((client) => client.GET('/api/v1/config/history/{path}', { params: { path: { path } }, ...options })),
    historyEntry: (path: string, id: string): Promise<ApiResult<ConfigHistorySnapshot>> =>
      api.call((client) => client.GET('/api/v1/config/history-entries/{id}/{path}', { params: { path: { id, path } }, ...options })),
    restore: (path: string, id: string, version: string): Promise<ApiResult<ConfigWriteResult>> =>
      api.call((client) => client.POST('/api/v1/config/restore/{id}/{path}', { params: { path: { id, path } }, headers: ifMatch(version), ...options })),
  }
}

/** The kinds in the order the editor lists them. */
export const configKinds = ['marshal', 'risk', 'satellites', 'plugins', 'mcp', 'skill', 'template'] as const
