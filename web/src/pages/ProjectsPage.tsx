import { useEffect, useState, type FormEvent } from 'react'
import { Link, useNavigate } from 'react-router'
import { useCreateProject, useInfo, useProjects } from '../api/hooks'
import { ErrorBox } from '../components/Badges'
import { formatDate } from '../lib/format'

/** True once `pending` has lasted more than 3 s (a cold start on the free tier). */
function useSlow(pending: boolean) {
  const [slow, setSlow] = useState(false)
  useEffect(() => {
    if (!pending) return
    const t = setTimeout(() => setSlow(true), 3000)
    return () => clearTimeout(t)
  }, [pending])
  return pending && slow
}

export function ProjectsPage() {
  const projects = useProjects()
  const info = useInfo()
  const slow = useSlow(projects.isPending)
  const create = useCreateProject()
  const navigate = useNavigate()
  const [name, setName] = useState('')

  const submit = (e: FormEvent) => {
    e.preventDefault()
    create.mutate(name.trim(), { onSuccess: (p) => navigate(`/projects/${p.id}`) })
  }

  return (
    <>
      <section className="intro">
        <h1>What changed between two versions of a building model?</h1>
        <p>
          Upload two IFC files. IfcDelta matches every element by its IFC GlobalId and shows what was{' '}
          <span className="text-added">added</span>, <span className="text-removed">removed</span> or{' '}
          <span className="text-modified">modified</span>, down to the single property value.
        </p>
      </section>

      {info.data?.demo && (
        <p className="notice">
          <strong>Public demo.</strong> Open one of the sample projects below, or create your own and upload two IFC files (up to{' '}
          {info.data.maxUploadMb} MB).
          {info.data.uploadRetentionHours != null && <> Uploaded projects are deleted after {info.data.uploadRetentionHours} hours.</>}{' '}
          Please upload only models you are allowed to share.
        </p>
      )}

      <section className="box">
        <h2>New project</h2>
        <form className="row" onSubmit={submit}>
          <input
            aria-label="Project name"
            placeholder="e.g. Office building, Level 1–2"
            value={name}
            maxLength={200}
            onChange={(e) => setName(e.target.value)}
          />
          <button type="submit" className="primary" disabled={!name.trim() || create.isPending}>
            Create
          </button>
        </form>
        <ErrorBox error={create.error} />
      </section>

      <section>
        <h2>Projects</h2>
        <ErrorBox error={projects.error} />
        {projects.isPending && (
          <p className="muted">
            {slow ? 'Waking up the API: the free hosting tier sleeps when idle, so the first request can take up to a minute…' : 'Loading…'}
          </p>
        )}
        {projects.data?.length === 0 && <p className="muted">No projects yet. Create one above.</p>}
        <ul className="list">
          {projects.data?.map((p) => (
            <li key={p.id}>
              <Link to={`/projects/${p.id}`}>{p.name}</Link>
              {p.isSample && <span className="badge">sample</span>}
              <span className="muted small">{formatDate(p.createdAt)}</span>
            </li>
          ))}
        </ul>
      </section>
    </>
  )
}
