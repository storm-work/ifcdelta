import type { ChangeType, DiffStatus, ProgressEvent, VersionStatus } from '../api/types'

const changeSymbol: Record<ChangeType, string> = { Added: '+', Removed: '−', Modified: '~' }

export function ChangeBadge({ type }: { type: ChangeType }) {
  return (
    <span className={`badge change-${type.toLowerCase()}`}>
      <span aria-hidden="true">{changeSymbol[type]}</span> {type}
    </span>
  )
}

/** Status with live percentage from SignalR while work is running. */
export function StatusBadge({ status, live }: { status: VersionStatus | DiffStatus; live?: ProgressEvent }) {
  const busy = status === 'Uploaded' || status === 'Parsing' || status === 'Queued' || status === 'Running'
  const percent = busy && live?.percent != null ? ` ${live.percent}%` : ''
  return (
    <span className={`badge status-${status.toLowerCase()}`} title={live?.message ?? undefined}>
      {busy && <span className="spinner" aria-hidden="true" />}
      {status}
      {percent}
    </span>
  )
}

export function ErrorBox({ error }: { error: unknown }) {
  if (!error) return null
  const message = error instanceof Error ? error.message : String(error)
  return (
    <p className="error" role="alert">
      {message}
    </p>
  )
}
