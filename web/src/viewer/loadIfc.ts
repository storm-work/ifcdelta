import { GEOM_TRIANGLES, IFCOPENINGELEMENT, IFCSPACE, IfcAPI } from 'web-ifc'
import wasmUrl from 'web-ifc/web-ifc.wasm?url'
import { bakeMesh, translationOf, type BakedMesh, type Vec3 } from './geometry'

let apiPromise: Promise<IfcAPI> | null = null

/** One shared, single-threaded web-ifc instance (multi-threading would need cross-origin isolation headers). */
function ifcApi(): Promise<IfcAPI> {
  apiPromise ??= (async () => {
    const api = new IfcAPI()
    await api.Init(() => wasmUrl, true)
    return api
  })()
  return apiPromise
}

/** Element meshes keyed by IFC GlobalId. */
export interface LoadedModel {
  elements: Map<string, BakedMesh[]>
  origin: Vec3
}

/** Spaces are volumes and openings are voids: drawing them would hide the real elements. */
const skipTypes = new Set<number>([IFCSPACE, IFCOPENINGELEMENT])

/**
 * Parses an IFC file in the browser and returns triangle meshes per GlobalId.
 * Pass the origin of an already loaded model to align a second model with it.
 */
export async function loadIfc(bytes: Uint8Array, origin?: Vec3): Promise<LoadedModel> {
  const api = await ifcApi()
  const modelID = api.OpenModel(bytes, { COORDINATE_TO_ORIGIN: false })
  const elements = new Map<string, BakedMesh[]>()
  const globalIds = new Map<number, string | null>()
  let shared = origin

  try {
    api.StreamAllMeshes(modelID, (mesh) => {
      const expressID = mesh.expressID
      if (!globalIds.has(expressID)) {
        const type = api.GetLineType(modelID, expressID) as number
        const line = skipTypes.has(type) ? null : api.GetLine(modelID, expressID)
        globalIds.set(expressID, (line?.GlobalId?.value as string | undefined) ?? null)
      }
      const globalId = globalIds.get(expressID)
      if (!globalId) return

      const placed = mesh.geometries
      for (let i = 0; i < placed.size(); i++) {
        const pg = placed.get(i)
        if (pg.geomType !== GEOM_TRIANGLES) continue
        shared ??= translationOf(pg.flatTransformation) // first placement becomes the shared origin

        const geometry = api.GetGeometry(modelID, pg.geometryExpressID)
        const vertices = api.GetVertexArray(geometry.GetVertexData(), geometry.GetVertexDataSize())
        const indices = api.GetIndexArray(geometry.GetIndexData(), geometry.GetIndexDataSize())
        const baked = bakeMesh(vertices, indices, pg.flatTransformation, shared)
        geometry.delete()

        const list = elements.get(globalId)
        if (list) list.push(baked)
        else elements.set(globalId, [baked])
      }
    })
  } finally {
    api.CloseModel(modelID)
  }

  return { elements, origin: shared ?? { x: 0, y: 0, z: 0 } }
}
