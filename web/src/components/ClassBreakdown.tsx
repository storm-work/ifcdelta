import type { ClassCount } from '../api/types'

interface Props {
  byClass: ClassCount[]
  active?: string
  onSelect: (ifcClass: string | undefined) => void
}

/** Changes per IFC class as a stacked bar per class; clicking filters the table. */
export function ClassBreakdown({ byClass, active, onSelect }: Props) {
  const max = Math.max(1, ...byClass.map((c) => c.added + c.removed + c.modified))

  return (
    <ul className="breakdown" aria-label="Changes by IFC class">
      {byClass.map((c) => {
        const total = c.added + c.removed + c.modified
        return (
          <li key={c.ifcClass}>
            <button
              type="button"
              aria-pressed={active === c.ifcClass}
              onClick={() => onSelect(active === c.ifcClass ? undefined : c.ifcClass)}
              title={`${c.ifcClass}: +${c.added} −${c.removed} ~${c.modified}`}
            >
              <span className="breakdown-name">{c.ifcClass.replace(/^Ifc/, '')}</span>
              <span className="breakdown-bar" style={{ width: `${(100 * total) / max}%` }}>
                {c.added > 0 && <span className="seg seg-added" style={{ flexGrow: c.added }} />}
                {c.removed > 0 && <span className="seg seg-removed" style={{ flexGrow: c.removed }} />}
                {c.modified > 0 && <span className="seg seg-modified" style={{ flexGrow: c.modified }} />}
              </span>
              <span className="breakdown-total">{total}</span>
            </button>
          </li>
        )
      })}
    </ul>
  )
}
