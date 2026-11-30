/** Pure geometry helpers (no WebGL), so they can be unit-tested. */

export interface Vec3 {
  x: number
  y: number
  z: number
}

export interface BakedMesh {
  positions: Float32Array
  normals: Float32Array
  indices: Uint32Array
}

/**
 * Applies web-ifc's placement matrix (column-major 4×4) to interleaved [x,y,z,nx,ny,nz] vertex data
 * and subtracts a shared origin, in float64, before storing float32.
 * Baking the transform this way keeps precision for models far from the origin (e.g. georeferenced),
 * and using the SAME origin for v1 and v2 keeps the two models aligned.
 */
export function bakeMesh(vertexData: Float32Array, indexData: Uint32Array, m: ArrayLike<number>, origin: Vec3): BakedMesh {
  const count = vertexData.length / 6
  const positions = new Float32Array(count * 3)
  const normals = new Float32Array(count * 3)

  for (let i = 0; i < count; i++) {
    const x = vertexData[i * 6]
    const y = vertexData[i * 6 + 1]
    const z = vertexData[i * 6 + 2]
    positions[i * 3] = m[0] * x + m[4] * y + m[8] * z + m[12] - origin.x
    positions[i * 3 + 1] = m[1] * x + m[5] * y + m[9] * z + m[13] - origin.y
    positions[i * 3 + 2] = m[2] * x + m[6] * y + m[10] * z + m[14] - origin.z

    const nx = vertexData[i * 6 + 3]
    const ny = vertexData[i * 6 + 4]
    const nz = vertexData[i * 6 + 5]
    const tx = m[0] * nx + m[4] * ny + m[8] * nz
    const ty = m[1] * nx + m[5] * ny + m[9] * nz
    const tz = m[2] * nx + m[6] * ny + m[10] * nz
    const len = Math.hypot(tx, ty, tz) || 1
    normals[i * 3] = tx / len
    normals[i * 3 + 1] = ty / len
    normals[i * 3 + 2] = tz / len
  }

  return { positions, normals, indices: new Uint32Array(indexData) }
}

/** The translation part of a column-major 4×4 matrix. */
export function translationOf(m: ArrayLike<number>): Vec3 {
  return { x: m[12], y: m[13], z: m[14] }
}
