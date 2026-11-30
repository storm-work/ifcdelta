import { useQueryClient } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { Link, useNavigate, useParams } from 'react-router'
import { api } from '../api/client'
import { keys, useCreateDiff, useDiffs, useProject, useVersions } from '../api/hooks'
import { useProjectProgress } from '../api/progress'
import type { Version } from '../api/types'
import { ErrorBox, StatusBadge } from '../components/Badges'
import { formatBytes, formatCount, formatDate } from '../lib/format'

export function ProjectPage() {
  const { id = '' } = useParams()
  const project = useProject(id)
  const versions = useVersions(id)
  const diffs = useDiffs(id)
  const { events, state } = useProjectProgress(id)

  const byId = new Map((versions.data ?? []).map((v) => [v.id, v]))

  return (
    <>
      <nav className="crumbs">
        <Link to="/">Projects</Link> /
      </nav>
      <div className="title-row">
        <h1>{project.data?.name ?? '…'}</h1>
        <span className={`live live-${state}`} title="Live progress connection (SignalR)">
          {state === 'live' ? '● live' : state === 'connecting' ? '○ connecting' : '○ offline (polling)'}
        </span>
      </div>
      <ErrorBox error={project.error} />

      <div className="grid-2">
        <UploadBox projectId={id} />
        <CompareBox projectId={id} versions={versions.data ?? []} />
      </div>

      <section>
        <h2>Versions</h2>
        <ErrorBox error={versions.error} />
        {versions.data?.length === 0 && <p className="muted">No versions yet. Upload an .ifc file above.</p>}
        {!!versions.data?.length && (
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th scope="col">Label</th>
                  <th scope="col">File</th>
                  <th scope="col">Status</th>
                  <th scope="col" className="num">
                    Elements
                  </th>
                  <th scope="col">Uploaded</th>
                </tr>
              </thead>
              <tbody>
                {versions.data.map((v) => (
                  <tr key={v.id}>
                    <td>
                      <strong>{v.label}</strong>
                    </td>
                    <td className="muted">
                      {v.fileName} · {formatBytes(v.fileSize)}
                    </td>
                    <td>
                      <StatusBadge status={v.status} live={events[v.id]} />
                      {v.error && <div className="error small">{v.error}</div>}
                    </td>
                    <td className="num">{v.status === 'Ready' ? formatCount(v.elementCount) : '–'}</td>
                    <td className="muted">{formatDate(v.uploadedAt)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>

      <section>
        <h2>Comparisons</h2>
        {diffs.data?.length === 0 && <p className="muted">No comparisons yet.</p>}
        <ul className="list">
          {diffs.data?.map((d) => (
            <li key={d.id}>
              <Link to={`/diffs/${d.id}`}>
                {byId.get(d.fromVersionId)?.label ?? '?'} → {byId.get(d.toVersionId)?.label ?? '?'}
              </Link>
              {d.status === 'Ready' ? (
                <span className="counts">
                  <span className="text-added">+{d.added}</span> <span className="text-removed">−{d.removed}</span>{' '}
                  <span className="text-modified">~{d.modified}</span>
                </span>
              ) : (
                <StatusBadge status={d.status} live={events[d.id]} />
              )}
              <span className="muted small">{formatDate(d.createdAt)}</span>
            </li>
          ))}
        </ul>
      </section>
    </>
  )
}

function UploadBox({ projectId }: { projectId: string }) {
  const client = useQueryClient()
  const [file, setFile] = useState<File | null>(null)
  const [label, setLabel] = useState('')
  const [percent, setPercent] = useState<number | null>(null)
  const [error, setError] = useState<unknown>(null)

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    if (!file) return
    setError(null)
    setPercent(0)
    try {
      await api.uploadVersion(projectId, file, label, setPercent)
      setFile(null)
      setLabel('')
      ;(e.target as HTMLFormElement).reset()
      await client.invalidateQueries({ queryKey: keys.versions(projectId) })
    } catch (err) {
      setError(err)
    } finally {
      setPercent(null)
    }
  }

  return (
    <section className="box">
      <h2>Upload a version</h2>
      <form onSubmit={submit} className="stack">
        <input type="file" accept=".ifc" aria-label="IFC file" onChange={(e) => setFile(e.target.files?.[0] ?? null)} />
        <div className="row">
          <input aria-label="Version label" placeholder="Label, e.g. v2 (optional)" value={label} maxLength={200} onChange={(e) => setLabel(e.target.value)} />
          <button type="submit" className="primary" disabled={!file || percent !== null}>
            {percent === null ? 'Upload' : `Uploading ${percent}%`}
          </button>
        </div>
        <p className="muted small">IFC2x3, IFC4 or IFC4x3 (.ifc), up to 50 MB. Parsing runs in the background.</p>
      </form>
      <ErrorBox error={error} />
    </section>
  )
}

function CompareBox({ projectId, versions }: { projectId: string; versions: Version[] }) {
  const navigate = useNavigate()
  const create = useCreateDiff(projectId)
  const ready = versions.filter((v) => v.status === 'Ready')
  // Default: the two most recent ready versions, older → newer.
  const [from, setFrom] = useState('')
  const [to, setTo] = useState('')
  const fromId = from || ready.at(-2)?.id || ''
  const toId = to || ready.at(-1)?.id || ''

  const submit = (e: FormEvent) => {
    e.preventDefault()
    create.mutate({ from: fromId, to: toId }, { onSuccess: (run) => navigate(`/diffs/${run.id}`) })
  }

  const options = ready.map((v) => (
    <option key={v.id} value={v.id}>
      {v.label} ({v.fileName})
    </option>
  ))

  return (
    <section className="box">
      <h2>Compare</h2>
      {ready.length < 2 ? (
        <p className="muted">Upload two versions; you can compare them once both are Ready.</p>
      ) : (
        <form onSubmit={submit} className="stack">
          <label className="field">
            From (older)
            <select value={fromId} onChange={(e) => setFrom(e.target.value)}>
              {options}
            </select>
          </label>
          <label className="field">
            To (newer)
            <select value={toId} onChange={(e) => setTo(e.target.value)}>
              {options}
            </select>
          </label>
          <button type="submit" className="primary" disabled={!fromId || fromId === toId || create.isPending}>
            Compare versions
          </button>
        </form>
      )}
      <ErrorBox error={create.error} />
    </section>
  )
}
