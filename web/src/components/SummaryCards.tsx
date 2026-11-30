import type { ChangeType, DiffRun } from '../api/types'
import { formatCount } from '../lib/format'

interface Props {
  run: DiffRun
  active?: ChangeType
  onSelect: (type: ChangeType | undefined) => void
}

/** "+1 added · −4 removed · ~9 modified · 102 unchanged". Clicking a card filters the table. */
export function SummaryCards({ run, active, onSelect }: Props) {
  const cards: { type: ChangeType; count: number; label: string }[] = [
    { type: 'Added', count: run.added, label: 'added' },
    { type: 'Removed', count: run.removed, label: 'removed' },
    { type: 'Modified', count: run.modified, label: 'modified' },
  ]

  return (
    <div className="cards">
      {cards.map((c) => (
        <button
          key={c.type}
          type="button"
          className={`card card-${c.type.toLowerCase()}`}
          aria-pressed={active === c.type}
          onClick={() => onSelect(active === c.type ? undefined : c.type)}
        >
          <span className="card-count">{formatCount(c.count)}</span>
          <span className="card-label">{c.label}</span>
        </button>
      ))}
      <div className="card card-unchanged">
        <span className="card-count">{formatCount(run.unchanged)}</span>
        <span className="card-label">unchanged</span>
      </div>
    </div>
  )
}
