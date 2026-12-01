import type { ApiInfo, AskResponse, AskTurn, ChangeMapEntry, DiffItem, DiffRun, DiffSummary, ElementDetail, ItemFilter, Paged, Project, Version } from './types'

/** Empty in development (Vite proxies /api and /hubs); the API's URL in production builds. */
export const apiBase = (import.meta.env.VITE_API_URL ?? '').replace(/\/$/, '')

export class ApiError extends Error {
  readonly status: number

  constructor(status: number, message: string) {
    super(message)
    this.status = status
  }
}

/** Reads an ASP.NET Core ProblemDetails body (detail, then title) into a readable message. */
async function errorFrom(res: Response): Promise<ApiError> {
  let message = `${res.status} ${res.statusText}`.trim()
  try {
    const problem = (await res.json()) as { detail?: string; title?: string }
    message = problem.detail ?? problem.title ?? message
  } catch {
    // body is not JSON
  }
  return new ApiError(res.status, message)
}

async function request<T>(path: string, init?: RequestInit): Promise<T> {
  const res = await fetch(apiBase + path, init)
  if (!res.ok) throw await errorFrom(res)
  return (await res.json()) as T
}

const postJson = (body: unknown): RequestInit => ({
  method: 'POST',
  headers: { 'Content-Type': 'application/json' },
  body: JSON.stringify(body),
})

export function itemQuery(filter: ItemFilter): string {
  const params = new URLSearchParams()
  if (filter.type) params.set('type', filter.type)
  if (filter.ifcClass) params.set('ifcClass', filter.ifcClass)
  if (filter.storey) params.set('storey', filter.storey)
  if (filter.q) params.set('q', filter.q)
  params.set('page', String(filter.page))
  params.set('pageSize', String(filter.pageSize))
  return params.toString()
}

export const api = {
  getInfo: () => request<ApiInfo>('/api/info'),
  listProjects: () => request<Project[]>('/api/projects'),
  createProject: (name: string) => request<Project>('/api/projects', postJson({ name })),
  getProject: (id: string) => request<Project>(`/api/projects/${id}`),

  listVersions: (projectId: string) => request<Version[]>(`/api/projects/${projectId}/versions`),
  versionFileUrl: (versionId: string) => `${apiBase}/api/versions/${versionId}/file`,

  listDiffs: (projectId: string) => request<DiffRun[]>(`/api/projects/${projectId}/diffs`),
  createDiff: (projectId: string, fromVersionId: string, toVersionId: string) =>
    request<DiffRun>(`/api/projects/${projectId}/diffs`, postJson({ fromVersionId, toVersionId })),
  getDiff: (id: string) => request<DiffSummary>(`/api/diffs/${id}`),
  getItems: (id: string, filter: ItemFilter) => request<Paged<DiffItem>>(`/api/diffs/${id}/items?${itemQuery(filter)}`),
  getItem: (id: string, globalId: string) =>
    request<ElementDetail>(`/api/diffs/${id}/items/${encodeURIComponent(globalId)}`),
  getChanges: (id: string) => request<ChangeMapEntry[]>(`/api/diffs/${id}/changes`),
  exportUrl: (id: string, format: 'csv' | 'json') => `${apiBase}/api/diffs/${id}/export?format=${format}`,
  ask: (id: string, question: string, history: AskTurn[]) =>
    request<AskResponse>(`/api/diffs/${id}/ask`, postJson({ question, history })),

  /** Multipart upload with progress (fetch cannot report upload progress, XMLHttpRequest can). */
  uploadVersion(projectId: string, file: File, label: string, onProgress?: (percent: number) => void): Promise<Version> {
    return new Promise((resolve, reject) => {
      const form = new FormData()
      form.append('file', file)
      if (label.trim()) form.append('label', label.trim())

      const xhr = new XMLHttpRequest()
      xhr.open('POST', `${apiBase}/api/projects/${projectId}/versions`)
      xhr.upload.onprogress = (e) => {
        if (e.lengthComputable) onProgress?.(Math.round((100 * e.loaded) / e.total))
      }
      xhr.onload = () => {
        const res = new Response(xhr.responseText, { status: xhr.status, statusText: xhr.statusText })
        if (xhr.status >= 200 && xhr.status < 300) res.json().then((v) => resolve(v as Version), reject)
        else errorFrom(res).then(reject, reject)
      }
      xhr.onerror = () => reject(new ApiError(0, 'Network error: is the API running?'))
      xhr.send(form)
    })
  },
}
