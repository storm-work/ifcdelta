import type { DiffItem, Point3 } from '../api/types'

export function formatBytes(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`
  return `${(bytes / (1024 * 1024)).toFixed(1)} MB`
}

const dateFormat = new Intl.DateTimeFormat('en-GB', { dateStyle: 'medium', timeStyle: 'short' })

export function formatDate(iso: string): string {
  return dateFormat.format(new Date(iso))
}

export function formatMetres(m: number): string {
  return m >= 1 ? `${m.toFixed(2)} m` : `${Math.round(m * 1000)} mm`
}

export function formatPoint(p: Point3 | null | undefined): string {
  return p ? `(${p.x.toFixed(3)}, ${p.y.toFixed(3)}, ${p.z.toFixed(3)})` : '–'
}

export function formatCount(n: number): string {
  return n.toLocaleString('en-GB')
}

/** "Set.Property" → "Property" (the set name is shown elsewhere). */
export function propertyName(key: string): string {
  const dot = key.indexOf('.')
  return dot < 0 ? key : key.slice(dot + 1)
}

/** A short "what changed" text for the table, e.g. "FireRating, moved 600 mm". */
export function changeSummary(item: DiffItem, max = 3): string {
  if (item.changeType !== 'Modified') return ''
  const parts: string[] = []
  for (const c of item.changes) {
    const label =
      c.kind === 'Location'
        ? `moved ${item.movedBy != null ? formatMetres(item.movedBy) : ''}`.trim()
        : c.kind === 'Property'
          ? propertyName(c.key)
          : c.key
    if (!parts.includes(label)) parts.push(label)
  }
  const shown = parts.slice(0, max).join(', ')
  return parts.length > max ? `${shown} +${parts.length - max} more` : shown
}
