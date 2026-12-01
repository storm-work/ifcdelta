// Mirrors the DTOs in src/IfcDelta.Api/Endpoints/Contracts.cs (JSON: camelCase, enums as strings).

export type VersionStatus = 'Uploaded' | 'Parsing' | 'Ready' | 'Failed'
export type DiffStatus = 'Queued' | 'Running' | 'Ready' | 'Failed'
export type ChangeType = 'Added' | 'Removed' | 'Modified'
export type FieldKind = 'Attribute' | 'Property' | 'Location'

export const changeTypes: readonly ChangeType[] = ['Added', 'Removed', 'Modified']

export interface Project {
  id: string
  name: string
  createdAt: string
  isSample: boolean
}

export interface ApiInfo {
  demo: boolean
  uploadRetentionHours: number | null
  writesPerHour: number | null
  maxUploadMb: number
  commit: string | null
  /** True when an AI provider is configured ("ask the diff"). */
  ai: boolean
  asksPerHour: number | null
}

export interface Version {
  id: string
  projectId: string
  label: string
  fileName: string
  fileSize: number
  status: VersionStatus
  error: string | null
  elementCount: number
  uploadedAt: string
  parsedAt: string | null
}

export interface DiffRun {
  id: string
  projectId: string
  fromVersionId: string
  toVersionId: string
  status: DiffStatus
  error: string | null
  added: number
  removed: number
  modified: number
  unchanged: number
  warnings: string[]
  createdAt: string
  completedAt: string | null
}

export interface ClassCount {
  ifcClass: string
  added: number
  removed: number
  modified: number
}

export interface DiffSummary {
  run: DiffRun
  byClass: ClassCount[]
  storeys: (string | null)[]
}

export interface FieldChange {
  kind: FieldKind
  key: string
  before: string | null
  after: string | null
}

export interface DiffItem {
  globalId: string
  changeType: ChangeType
  ifcClass: string
  name: string | null
  storey: string | null
  movedBy: number | null
  changes: FieldChange[]
}

export interface ChangeMapEntry {
  globalId: string
  changeType: ChangeType
}

export interface Paged<T> {
  items: T[]
  page: number
  pageSize: number
  total: number
}

export interface Point3 {
  x: number
  y: number
  z: number
}

export interface ElementState {
  globalId: string
  ifcClass: string
  name: string | null
  storey: string | null
  location: Point3 | null
  properties: Record<string, string | null>
}

export interface ElementDetail {
  item: DiffItem
  before: ElementState | null
  after: ElementState | null
}

export interface ProgressEvent {
  kind: 'version' | 'diff'
  id: string
  projectId: string
  status: string
  percent: number | null
  message: string | null
}

export interface ItemFilter {
  type?: ChangeType
  ifcClass?: string
  storey?: string
  q?: string
  page: number
  pageSize: number
}

/** Storey filter value for elements without a storey (matches ApiEndpoints.NoStorey). */
export const NO_STOREY = '(none)'

// ---------- AI: ask the diff (POST /api/diffs/{id}/ask) ----------

export interface AskTurn {
  role: 'user' | 'assistant'
  text: string
}

export interface AskToolCall {
  name: string
  /** JSON of the arguments the model passed. */
  arguments: string
  summary: string
}

export interface AskResponse {
  answer: string
  /** GlobalIds in the answer that the tools really returned (safe to link). */
  elements: string[]
  tools: AskToolCall[]
  model: string
  tokens: number | null
}
