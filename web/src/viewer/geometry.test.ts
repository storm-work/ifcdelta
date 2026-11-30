import { describe, expect, it } from 'vitest'
import { bakeMesh, translationOf } from './geometry'

// Column-major 4×4: rotate 90° about Y, then translate by (1000, 2, 3).
// Rotation about Y: x' = z, z' = -x.
const m = [0, 0, -1, 0, 0, 1, 0, 0, 1, 0, 0, 0, 1000, 2, 3, 1]

describe('bakeMesh', () => {
  it('applies the placement, subtracts the shared origin and rotates normals', () => {
    // one vertex at (1, 0, 0) with normal +X
    const vertices = new Float32Array([1, 0, 0, 1, 0, 0])
    const baked = bakeMesh(vertices, new Uint32Array([0, 0, 0]), m, { x: 1000, y: 0, z: 0 })

    expect(Array.from(baked.positions)).toEqual([0, 2, 3 - 1]) // (0,0,-1) + (1000,2,3) - (1000,0,0)
    expect(Array.from(baked.normals).map((n) => Math.round(n * 1e6) / 1e6)).toEqual([0, 0, -1])
    expect(Array.from(baked.indices)).toEqual([0, 0, 0])
  })

  it('keeps precision far from the origin by subtracting in float64 first', () => {
    const far = [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 6_500_000.123, 4_200_000.456, 0, 1]
    const baked = bakeMesh(new Float32Array([0.001, 0, 0, 0, 0, 1]), new Uint32Array(), far, translationOf(far))
    expect(baked.positions[0]).toBeCloseTo(0.001, 6) // float32 alone would lose the millimetre at 6.5 km
  })

  it('reads the translation of a placement', () => {
    expect(translationOf(m)).toEqual({ x: 1000, y: 2, z: 3 })
  })
})
