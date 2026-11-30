# ADR 0003: 3D viewer on web-ifc + three.js directly

**Status:** accepted · 30 Nov 2026

## Context
The viewer must show v2 coloured by change type (added green, modified amber), elements removed since v1 as a red ghost, highlight and zoom to the element picked in the table, and report clicks back to the table. The original design named That Open Components (the framework built on web-ifc + three.js). Its API has changed substantially between major versions (fragments format, workers, component system), which adds setup and upgrade risk for a feature that needs only a small part of it.

## Decision
- Parse IFC in the browser with **web-ifc** (WASM, single-threaded so no cross-origin-isolation headers are needed) and render with plain **three.js** (`OrbitControls`, `Raycaster`).
- Group meshes by IFC **GlobalId**, the same identity the server diff uses ([ADR 0001](0001-diff-by-globalid.md)), so colouring is a lookup in the `GET /api/diffs/{id}/changes` map.
- Bake each placement matrix into the vertices in float64 and subtract **one shared origin** (taken from v2) for both models: v1 and v2 stay aligned, and georeferenced coordinates keep millimetre precision in float32 buffers.
- Skip `IfcSpace` and `IfcOpeningElement` meshes. Unchanged elements are a faint ghost that can be hidden.
- Render on demand (camera move, selection, resize), not every frame. Lazy-load the viewer chunk (~550 kB gzipped plus the 630 kB gzipped wasm) on the diff page only.

## Consequences
- ✅ About 300 lines of viewer code that are easy to read in a review; geometry maths is pure and unit-tested.
- ✅ Two-way link between table and model (row → zoom, click → row) with no framework glue.
- ❌ No built-in extras (clipping planes, measurements, BIM tree). Add That Open Components later if those are needed.
- ❌ One mesh per placed geometry: fine for demo-size models (hundreds to a few thousand elements); very large models would need merged geometry or instancing.
- ❌ Parsing runs on the main thread; a web worker would keep the UI responsive for big files.
