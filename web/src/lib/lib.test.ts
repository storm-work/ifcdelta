import { describe, expect, it } from 'vitest'
import { itemQuery } from '../api/client'
import type { DiffItem, ElementDetail } from '../api/types'
import { buildCompareGroups } from './compare'
import { changeSummary, formatBytes, formatMetres, propertyName } from './format'

const item = (over: Partial<DiffItem> = {}): DiffItem => ({
  globalId: 'G1',
  changeType: 'Modified',
  ifcClass: 'IfcDoor',
  name: 'Door',
  storey: 'Level 1',
  movedBy: null,
  changes: [],
  ...over,
})

describe('format', () => {
  it('formats sizes and distances', () => {
    expect(formatBytes(512)).toBe('512 B')
    expect(formatBytes(1292595)).toBe('1.2 MB')
    expect(formatMetres(0.6)).toBe('600 mm')
    expect(formatMetres(2)).toBe('2.00 m')
  })

  it('strips the property-set prefix only once', () => {
    expect(propertyName('Pset_DoorCommon.FireRating')).toBe('FireRating')
    expect(propertyName('Set.Name.With.Dots')).toBe('Name.With.Dots')
    expect(propertyName('NoSet')).toBe('NoSet')
  })

  it('summarises changes without duplicates and caps the list', () => {
    const door = item({
      movedBy: 0.6,
      changes: [
        { kind: 'Property', key: 'Pset_DoorCommon.FireRating', before: 'a', after: 'EI30' },
        { kind: 'Property', key: 'Pset_ConcreteElementGeneral.FireRating', before: 'a', after: 'EI30' },
        { kind: 'Location', key: 'Location', before: null, after: null },
        { kind: 'Attribute', key: 'Name', before: 'x', after: 'y' },
        { kind: 'Property', key: 'Pset.Other', before: '1', after: '2' },
      ],
    })
    expect(changeSummary(door)).toBe('FireRating, moved 600 mm, Name +1 more')
    expect(changeSummary(item({ changeType: 'Added' }))).toBe('')
  })
})

describe('itemQuery', () => {
  it('only sends filters that are set', () => {
    expect(itemQuery({ page: 2, pageSize: 50 })).toBe('page=2&pageSize=50')
    expect(itemQuery({ type: 'Modified', ifcClass: 'IfcDoor', storey: '(none)', q: 'W 1', page: 1, pageSize: 50 })).toBe(
      'type=Modified&ifcClass=IfcDoor&storey=%28none%29&q=W+1&page=1&pageSize=50',
    )
  })
})

describe('buildCompareGroups', () => {
  const detail: ElementDetail = {
    item: item({ changes: [{ kind: 'Property', key: 'Pset_DoorCommon.FireRating', before: 'EI30', after: 'EI60' }] }),
    before: {
      globalId: 'G1', ifcClass: 'IfcDoor', name: 'Door', storey: 'Level 1', location: null,
      properties: { 'Pset_DoorCommon.FireRating': 'EI30', 'Pset_DoorCommon.IsExternal': 'false', 'Qto.Width': '0.9' },
    },
    after: {
      globalId: 'G1', ifcClass: 'IfcDoor', name: 'Door', storey: 'Level 1', location: null,
      // "0.9000000001" is equal within tolerance: the engine did not report it, so it must not be highlighted
      properties: { 'Pset_DoorCommon.FireRating': 'EI60', 'Pset_DoorCommon.IsExternal': 'false', 'Qto.Width': '0.9000000001', 'Qto.Height': '2.1' },
    },
  }

  it('groups by property set and marks only engine-reported changes', () => {
    const groups = buildCompareGroups(detail, false)
    expect(groups.map((g) => g.set)).toEqual(['Pset_DoorCommon', 'Qto'])
    const fire = groups[0].rows.find((r) => r.name === 'FireRating')!
    expect(fire).toMatchObject({ before: 'EI30', after: 'EI60', changed: true })
    const width = groups[1].rows.find((r) => r.name === 'Width')!
    expect(width.changed).toBe(false)
    const height = groups[1].rows.find((r) => r.name === 'Height')!
    expect(height.before).toBeUndefined()
  })

  it('can show only the changed rows', () => {
    const groups = buildCompareGroups(detail, true)
    expect(groups).toHaveLength(1)
    expect(groups[0].rows.map((r) => r.name)).toEqual(['FireRating'])
  })
})
