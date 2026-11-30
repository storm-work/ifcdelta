import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import type { DiffRun, ElementDetail } from '../api/types'
import { ElementPanel } from './ElementPanel'
import { SummaryCards } from './SummaryCards'

const run: DiffRun = {
  id: 'r1', projectId: 'p1', fromVersionId: 'v1', toVersionId: 'v2', status: 'Ready', error: null,
  added: 1, removed: 4, modified: 9, unchanged: 1102, warnings: [], createdAt: '2026-11-30T12:00:00Z', completedAt: null,
}

describe('SummaryCards', () => {
  it('shows the counts and toggles the type filter', async () => {
    const onSelect = vi.fn()
    const { rerender } = render(<SummaryCards run={run} onSelect={onSelect} />)

    expect(screen.getByRole('button', { name: /4\s*removed/ })).toBeInTheDocument()
    expect(screen.getByText('1,102')).toBeInTheDocument()

    await userEvent.click(screen.getByRole('button', { name: /9\s*modified/ }))
    expect(onSelect).toHaveBeenLastCalledWith('Modified')

    rerender(<SummaryCards run={run} active="Modified" onSelect={onSelect} />)
    expect(screen.getByRole('button', { name: /9\s*modified/ })).toHaveAttribute('aria-pressed', 'true')
    await userEvent.click(screen.getByRole('button', { name: /9\s*modified/ }))
    expect(onSelect).toHaveBeenLastCalledWith(undefined)
  })
})

describe('ElementPanel', () => {
  const detail: ElementDetail = {
    item: {
      globalId: '2cXV28XOjE6f6irgi0CO8w', changeType: 'Modified', ifcClass: 'IfcWindow', name: 'Window 355158', storey: 'Level 2',
      movedBy: 0.6,
      changes: [
        { kind: 'Location', key: 'Location', before: null, after: null },
        { kind: 'Property', key: 'Pset_WindowCommon.ThermalTransmittance', before: '3.6886', after: '1.1' },
      ],
    },
    before: {
      globalId: 'g', ifcClass: 'IfcWindow', name: 'Window 355158', storey: 'Level 2', location: { x: -14.583, y: 1.322, z: 4.305 },
      properties: { 'Pset_WindowCommon.ThermalTransmittance': '3.6886', 'Pset_WindowCommon.IsExternal': 'true' },
    },
    after: {
      globalId: 'g', ifcClass: 'IfcWindow', name: 'Window 355158', storey: 'Level 2', location: { x: -14.583, y: 1.922, z: 4.305 },
      properties: { 'Pset_WindowCommon.ThermalTransmittance': '1.1', 'Pset_WindowCommon.IsExternal': 'true' },
    },
  }

  it('shows the move and only changed properties by default, all on request', async () => {
    render(<ElementPanel detail={detail} onClose={() => {}} />)

    expect(screen.getByText('Moved 600 mm')).toBeInTheDocument()
    expect(screen.getByText('ThermalTransmittance').closest('tr')).toHaveClass('changed')
    expect(screen.queryByText('IsExternal')).not.toBeInTheDocument()

    await userEvent.click(screen.getByLabelText('Only changed'))
    expect(screen.getByText('IsExternal').closest('tr')).not.toHaveClass('changed')
  })
})
