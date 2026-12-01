import { lazy, Suspense, useEffect, useRef, useState } from 'react'
import { Link, useParams, useSearchParams } from 'react-router'
import { api } from '../api/client'
import { useDiff, useDiffItem, useDiffItems, useInfo, useProject, useVersions } from '../api/hooks'
import { useProjectProgress } from '../api/progress'
import { changeTypes, NO_STOREY, type ChangeType, type ItemFilter } from '../api/types'
import { AskPanel } from '../components/AskPanel'
import { ErrorBox, StatusBadge } from '../components/Badges'
import { ClassBreakdown } from '../components/ClassBreakdown'
import { DiffTable } from '../components/DiffTable'
import { ElementPanel } from '../components/ElementPanel'
import { SummaryCards } from '../components/SummaryCards'

const PAGE_SIZE = 50

// three.js + web-ifc (WASM) are large: load them only on this page.
const ModelViewer = lazy(() => import('../viewer/ModelViewer'))

/** Filters live in the URL, so a filtered view can be shared or bookmarked. */
function useFilterParams() {
  const [params, setParams] = useSearchParams()
  const type = params.get('type')
  const filter: ItemFilter = {
    type: changeTypes.includes(type as ChangeType) ? (type as ChangeType) : undefined,
    ifcClass: params.get('class') ?? undefined,
    storey: params.get('storey') ?? undefined,
    q: params.get('q') ?? undefined,
    page: Math.max(1, Number(params.get('page') ?? 1) || 1),
    pageSize: PAGE_SIZE,
  }
  const selected = params.get('el')

  const update = (changes: Record<string, string | undefined>, resetPage = true) =>
    setParams(
      (prev) => {
        const next = new URLSearchParams(prev)
        for (const [k, v] of Object.entries(changes)) {
          if (v) next.set(k, v)
          else next.delete(k)
        }
        if (resetPage) next.delete('page')
        return next
      },
      { replace: true },
    )

  return { filter, selected, update }
}

export function DiffPage() {
  const { id = '' } = useParams()
  const diff = useDiff(id)
  const run = diff.data?.run
  const project = useProject(run?.projectId ?? '')
  const versions = useVersions(run?.projectId)
  const { events } = useProjectProgress(run?.projectId)
  const { filter, selected, update } = useFilterParams()
  const ready = run?.status === 'Ready'
  const items = useDiffItems(id, filter, ready)
  const detail = useDiffItem(id, selected)
  const info = useInfo()
  const viewerRef = useRef<HTMLDivElement>(null)

  /** From an answer link: select the element (table row, panel, 3D zoom) and bring the viewer into view. */
  const showElement = (globalId: string) => {
    update({ el: globalId }, false)
    viewerRef.current?.scrollIntoView?.({ behavior: 'smooth', block: 'start' })
  }

  // Debounced search box.
  const [search, setSearch] = useState(filter.q ?? '')
  useEffect(() => {
    const t = setTimeout(() => {
      if ((filter.q ?? '') !== search.trim()) update({ q: search.trim() || undefined })
    }, 300)
    return () => clearTimeout(t)
  })

  const label = (versionId?: string) => versions.data?.find((v) => v.id === versionId)?.label ?? '…'

  return (
    <>
      <nav className="crumbs">
        <Link to="/">Projects</Link> / {run && <Link to={`/projects/${run.projectId}`}>{project.data?.name ?? '…'}</Link>} /
      </nav>
      <div className="title-row">
        <h1>
          {label(run?.fromVersionId)} <span className="muted">→</span> {label(run?.toVersionId)}
        </h1>
        {ready && (
          <div className="row">
            <a className="button" href={api.exportUrl(id, 'csv')} download>
              Export CSV
            </a>
            <a className="button" href={api.exportUrl(id, 'json')} download>
              Export JSON
            </a>
          </div>
        )}
      </div>

      <ErrorBox error={diff.error} />
      {run && !ready && (
        <div className="box">
          <StatusBadge status={run.status} live={events[run.id]} /> {run.error ?? events[run.id]?.message}
        </div>
      )}

      {ready && diff.data && (
        <>
          <SummaryCards run={run} active={filter.type} onSelect={(t) => update({ type: t })} />
          {run.warnings.length > 0 && (
            <details className="warnings">
              <summary>{run.warnings.length} warning(s) in the input files</summary>
              <ul>
                {run.warnings.map((w) => (
                  <li key={w}>{w}</li>
                ))}
              </ul>
            </details>
          )}

          {info.data?.ai && <AskPanel key={id} diffId={id} asksPerHour={info.data.asksPerHour} onSelect={showElement} />}

          <div ref={viewerRef} className={`workspace${selected ? ' with-panel' : ''}`}>
            <div className="main-col">
              <Suspense fallback={<div className="viewer viewer-placeholder muted">Loading 3D viewer…</div>}>
                <ModelViewer
                  diffId={id}
                  fromVersionId={run.fromVersionId}
                  toVersionId={run.toVersionId}
                  selected={selected}
                  onPick={(g) => update({ el: g }, false)}
                />
              </Suspense>

              <ClassBreakdown byClass={diff.data.byClass} active={filter.ifcClass} onSelect={(c) => update({ class: c })} />

              <div className="filters">
                <div className="segmented" role="group" aria-label="Change type">
                  {[undefined, ...changeTypes].map((t) => (
                    <button key={t ?? 'all'} type="button" aria-pressed={filter.type === t} onClick={() => update({ type: t })}>
                      {t ?? 'All'}
                    </button>
                  ))}
                </div>
                <select aria-label="IFC class" value={filter.ifcClass ?? ''} onChange={(e) => update({ class: e.target.value || undefined })}>
                  <option value="">All classes</option>
                  {diff.data.byClass.map((c) => (
                    <option key={c.ifcClass} value={c.ifcClass}>
                      {c.ifcClass}
                    </option>
                  ))}
                </select>
                <select aria-label="Storey" value={filter.storey ?? ''} onChange={(e) => update({ storey: e.target.value || undefined })}>
                  <option value="">All storeys</option>
                  {diff.data.storeys.map((s) => (
                    <option key={s ?? NO_STOREY} value={s ?? NO_STOREY}>
                      {s ?? '(no storey)'}
                    </option>
                  ))}
                </select>
                <input type="search" aria-label="Search name or GlobalId" placeholder="Search name or GlobalId" value={search} onChange={(e) => setSearch(e.target.value)} />
              </div>

              <ErrorBox error={items.error} />
              {items.data && (
                <DiffTable
                  data={items.data}
                  selected={selected}
                  loading={items.isFetching}
                  onSelect={(g) => update({ el: g }, false)}
                  onPage={(p) => update({ page: String(p) }, false)}
                />
              )}
            </div>

            {selected && (
              <div className="side-col">
                <ErrorBox error={detail.error} />
                {detail.data && <ElementPanel key={selected} detail={detail.data} onClose={() => update({ el: undefined }, false)} />}
              </div>
            )}
          </div>
        </>
      )}
    </>
  )
}
