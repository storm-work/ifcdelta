import type { ElementDetail } from '../api/types'

/** One property in the before/after table. `undefined` means "not present on that side". */
export interface CompareRow {
  key: string
  name: string
  before: string | null | undefined
  after: string | null | undefined
  changed: boolean
}

export interface CompareGroup {
  set: string
  rows: CompareRow[]
}

/**
 * Builds the before/after property table, grouped by property set.
 * "Changed" comes from the diff engine, not from string comparison, so values that are equal
 * within the numeric tolerance (e.g. "3" vs "3.0000000001") are not highlighted.
 */
export function buildCompareGroups(detail: ElementDetail, onlyChanged: boolean): CompareGroup[] {
  const before = detail.before?.properties ?? {}
  const after = detail.after?.properties ?? {}
  const changedKeys = new Set(detail.item.changes.filter((c) => c.kind === 'Property').map((c) => c.key))
  const keys = [...new Set([...Object.keys(before), ...Object.keys(after)])].sort((a, b) => a.localeCompare(b))

  const groups = new Map<string, CompareRow[]>()
  for (const key of keys) {
    const changed = changedKeys.has(key)
    if (onlyChanged && !changed) continue
    const dot = key.indexOf('.')
    const set = dot < 0 ? '(other)' : key.slice(0, dot)
    const row: CompareRow = {
      key,
      name: dot < 0 ? key : key.slice(dot + 1),
      before: key in before ? before[key] : undefined,
      after: key in after ? after[key] : undefined,
      changed,
    }
    groups.set(set, [...(groups.get(set) ?? []), row])
  }

  return [...groups].map(([set, rows]) => ({ set, rows }))
}
