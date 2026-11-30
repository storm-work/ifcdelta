# ADR 0002: Detect moves from placement, not from computed geometry

**Status:** accepted · 30 Nov 2026

## Context
The original design detected geometry changes from each element's bounding box. Computing bounding boxes on the server requires the **xBIM geometry engine**, which is native Windows-only code. The project must build, test and run on **Linux** (GitHub Actions runners, Docker images, Azure App Service / Render), and the dev box has no local Docker.

## Decision
- The server parser uses **xBIM Essentials only** (`MemoryModel`, which is cross-platform).
- "Moved" = the **absolute placement origin** moved more than a tolerance (default 1 mm). The origin is computed by composing the `IfcLocalPlacement` chain (`PlacementMath`), including rotated parent placements, and converted to metres using the model's length unit.
- Shape changes are caught indirectly through quantity sets (Length/Area/Volume) when exporters write them, and shown visually by the browser viewer (web-ifc computes geometry client-side in M2).

## Consequences
- ✅ Cross-platform, fast, no native dependencies; parsing stays cheap enough to run in a background worker on free hosting tiers.
- ✅ Placement maths is small, pure and unit-tested (rotated storey + mm units fixture).
- ❌ A shape edit that keeps the placement and has no quantity set isn't flagged as "modified". This is documented in the README limitations.
- ❌ Rotation-only changes aren't reported yet (the full frame is available in `PlacementMath.AbsoluteFrame`, so this is an easy extension).
- ❌ Grid/linear placements aren't resolved.
- Revisit if xBIM ships a cross-platform geometry engine, or if web-ifc (WASM) becomes practical to run server-side.
