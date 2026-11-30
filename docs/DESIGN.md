# IfcDelta: design

The full product design (scope, data model, API, UI, presentation) is in `../../../Job/07_Public_Project_IfcDelta.md`. This file records **how the code is built** and **where it departs from that design**.

## Components

```
src/
├─ IfcDelta.Core/   pure diff engine + domain records. No dependencies. Fully unit-tested.
├─ IfcDelta.Ifc/    IFC → ElementSnapshot (xBIM Essentials, in-memory model only)
├─ IfcDelta.Api/    (M2) ASP.NET Core 10 Minimal API, EF Core/PostgreSQL, SignalR, BackgroundService
web/                (M2) React + TypeScript + Vite, That Open / web-ifc viewer
tests/
├─ IfcDelta.Core.Tests/   diff rules, tolerances, ordering, edge cases
└─ IfcDelta.Ifc.Tests/    parser against hand-made IFC4 fixtures + end-to-end diff
```

Data flow: `IFC file → IfcModelReader.Read → ElementSnapshot[] → ModelDiffer.Compare(v1, v2) → DiffResult`.

## Diff rules (IfcDelta.Core)

| Rule | Detail |
|---|---|
| Identity | IFC **GlobalId**, ordinal (case-sensitive) match. ADR 0001. |
| Added / Removed | GlobalId only in v2 / only in v1 |
| Modified | Any of: IFC class, Name (switchable), storey, a property value, location |
| Properties | Flattened as `SetName.PropertyName`: property sets, quantity sets, type object (`Type.Class`, `Type.Name`, type psets), `Attributes.ObjectType`, `Attributes.Tag`. Instance values override type values. |
| Value compare | Exact string match. A relative numeric tolerance (default 1e-9) applies **only** to keys the parser marked numeric on both sides (`ElementSnapshot.NumericProperties`: quantities and number-typed IFC values). Text that looks like a number (`IfcLabel '007'`) is compared exactly. |
| Location | Absolute placement origin in metres; "moved" if it shifts more than 1 mm (configurable). ADR 0002. |
| Ignored keys | Configurable list (e.g. exporter timestamps) |
| Bad input | Blank or duplicate GlobalIds are reported as warnings; the first occurrence wins |
| Output | Sorted by change type → class → GlobalId, so results are deterministic |

## Departures from the original design

| Original | Now | Why |
|---|---|---|
| Geometry change = bounding-box delta | Geometry change = **placement-origin delta** | Bounding boxes need the xBIM geometry engine, which is Windows-only native code and would break Linux CI and hosting. ADR 0002. |
| `docker-compose.yml`, `src/ifcdelta-web/` | `compose.yml`, `web/` | Matches the shared portfolio template |
| Testcontainers for API integration tests | Postgres **service container in GitHub Actions**; locally the Neon `dev` branch | No local Docker on the dev box |
| Demo on Azure Container Apps / Fly.io | Cloudflare Pages + Azure App Service F1 + Neon | Free tiers (see `PORTFOLIO_PLAN.md` §3) |

## Known limitations (M1)
- Shape-only edits that keep the placement (e.g. a wall made longer in place) show up only if a quantity or property changes as well (e.g. `Qto_WallBaseQuantities.Length`). The 3D viewer (M2) makes these visible.
- Quantity values are compared in the file's own units. Location is converted to metres.
- Grid and linear placements are not resolved (location = none).
- Rotation changes without a move are not reported.

## Test fixtures
`tests/IfcDelta.Ifc.Tests/Fixtures/minimal-v1.ifc` and `minimal-v2.ifc` are hand-made, schema-valid IFC4 files with no geometry, created by `generate_fixtures.py` in the same folder. They contain scripted changes and use millimetre units and a rotated storey on purpose. `schema-ifc2x3.ifc` and `schema-ifc4x3.ifc` (same script) hold one wall each and prove the reader works across schemas. Real public sample models with geometry are added to `samples/` in M2 for the viewer.
