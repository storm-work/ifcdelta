import type { DiffItem, Paged } from '../api/types'
import { changeSummary } from '../lib/format'
import { ChangeBadge } from './Badges'

interface Props {
  data: Paged<DiffItem>
  selected: string | null
  loading: boolean
  onSelect: (globalId: string) => void
  onPage: (page: number) => void
}

export function DiffTable({ data, selected, loading, onSelect, onPage }: Props) {
  const first = data.total === 0 ? 0 : (data.page - 1) * data.pageSize + 1
  const last = Math.min(data.page * data.pageSize, data.total)
  const pages = Math.max(1, Math.ceil(data.total / data.pageSize))

  return (
    <div className={`table-wrap${loading ? ' is-loading' : ''}`}>
      <table className="diff-table">
        <thead>
          <tr>
            <th scope="col">Change</th>
            <th scope="col">Class</th>
            <th scope="col">Name</th>
            <th scope="col">Storey</th>
            <th scope="col">What changed</th>
          </tr>
        </thead>
        <tbody>
          {data.items.map((item) => (
            <tr
              key={item.globalId}
              className={item.globalId === selected ? 'selected' : undefined}
              onClick={() => onSelect(item.globalId)}
              onKeyDown={(e) => (e.key === 'Enter' || e.key === ' ') && (e.preventDefault(), onSelect(item.globalId))}
              tabIndex={0}
              aria-selected={item.globalId === selected}
            >
              <td>
                <ChangeBadge type={item.changeType} />
              </td>
              <td className="mono">{item.ifcClass}</td>
              <td className="truncate" title={item.name ?? undefined}>
                {item.name ?? <span className="muted">(no name)</span>}
              </td>
              <td>{item.storey ?? <span className="muted">–</span>}</td>
              <td className="truncate muted">{changeSummary(item)}</td>
            </tr>
          ))}
          {data.items.length === 0 && (
            <tr>
              <td colSpan={5} className="empty">
                No changes match these filters.
              </td>
            </tr>
          )}
        </tbody>
      </table>
      <div className="pager">
        <span className="muted">
          {first}–{last} of {data.total}
        </span>
        <button type="button" disabled={data.page <= 1} onClick={() => onPage(data.page - 1)}>
          ← Prev
        </button>
        <button type="button" disabled={data.page >= pages} onClick={() => onPage(data.page + 1)}>
          Next →
        </button>
      </div>
    </div>
  )
}
