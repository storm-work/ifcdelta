import { useState } from 'react'
import type { ElementDetail } from '../api/types'
import { buildCompareGroups } from '../lib/compare'
import { formatMetres, formatPoint } from '../lib/format'
import { ChangeBadge } from './Badges'

function Value({ value }: { value: string | null | undefined }) {
  if (value === undefined) return <span className="muted">absent</span>
  if (value === null) return <span className="muted">(empty)</span>
  return <>{value}</>
}

/** Before/after view of one changed element. */
export function ElementPanel({ detail, onClose }: { detail: ElementDetail; onClose: () => void }) {
  const { item, before, after } = detail
  const [onlyChanged, setOnlyChanged] = useState(item.changeType === 'Modified')
  const groups = buildCompareGroups(detail, onlyChanged)
  const attributes = item.changes.filter((c) => c.kind === 'Attribute')
  const showBefore = item.changeType !== 'Added'
  const showAfter = item.changeType !== 'Removed'

  return (
    <aside className="panel" aria-label="Element details">
      <header className="panel-head">
        <div>
          <ChangeBadge type={item.changeType} />
          <h2>{item.name ?? '(no name)'}</h2>
          <p className="muted mono small">
            {item.ifcClass} · {item.globalId}
            {item.storey ? ` · ${item.storey}` : ''}
          </p>
        </div>
        <button type="button" className="icon-button" onClick={onClose} aria-label="Close details">
          ×
        </button>
      </header>

      {item.movedBy != null && (
        <section className="callout">
          <strong>Moved {formatMetres(item.movedBy)}</strong>
          <div className="mono small">
            {formatPoint(before?.location)} → {formatPoint(after?.location)}
          </div>
        </section>
      )}

      {attributes.length > 0 && (
        <table className="compare">
          <tbody>
            {attributes.map((a) => (
              <tr key={a.key} className="changed">
                <th scope="row">{a.key}</th>
                <td>
                  <Value value={a.before} />
                </td>
                <td>
                  <Value value={a.after} />
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}

      <div className="panel-toolbar">
        <h3>Properties</h3>
        {item.changeType === 'Modified' && (
          <label className="toggle">
            <input type="checkbox" checked={onlyChanged} onChange={(e) => setOnlyChanged(e.target.checked)} />
            Only changed
          </label>
        )}
      </div>

      {groups.length === 0 ? (
        <p className="muted small">{onlyChanged ? 'No property changes.' : 'No properties.'}</p>
      ) : (
        <table className="compare">
          <thead>
            <tr>
              <th scope="col">Property</th>
              {showBefore && <th scope="col">Before (v1)</th>}
              {showAfter && <th scope="col">After (v2)</th>}
            </tr>
          </thead>
          {groups.map((g) => (
            <tbody key={g.set}>
              <tr className="group">
                <th colSpan={1 + Number(showBefore) + Number(showAfter)} scope="colgroup">
                  {g.set}
                </th>
              </tr>
              {g.rows.map((r) => (
                <tr key={r.key} className={r.changed ? 'changed' : undefined}>
                  <th scope="row">{r.name}</th>
                  {showBefore && (
                    <td>
                      <Value value={r.before} />
                    </td>
                  )}
                  {showAfter && (
                    <td>
                      <Value value={r.after} />
                    </td>
                  )}
                </tr>
              ))}
            </tbody>
          ))}
        </table>
      )}
    </aside>
  )
}
