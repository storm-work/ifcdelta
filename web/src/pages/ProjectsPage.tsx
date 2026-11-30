import { useState, type FormEvent } from 'react'
import { Link, useNavigate } from 'react-router'
import { useCreateProject, useProjects } from '../api/hooks'
import { ErrorBox } from '../components/Badges'
import { formatDate } from '../lib/format'

export function ProjectsPage() {
  const projects = useProjects()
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
        {projects.isPending && <p className="muted">Loading…</p>}
        {projects.data?.length === 0 && <p className="muted">No projects yet. Create one above.</p>}
        <ul className="list">
          {projects.data?.map((p) => (
            <li key={p.id}>
              <Link to={`/projects/${p.id}`}>{p.name}</Link>
              <span className="muted small">{formatDate(p.createdAt)}</span>
            </li>
          ))}
        </ul>
      </section>
    </>
  )
}
