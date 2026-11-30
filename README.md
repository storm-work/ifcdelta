# IfcDelta

> A "git diff" for building models: compare two versions of an IFC model and see exactly what was added, removed or changed.

<!-- ![demo](docs/demo.gif)  (added in M3) -->

[![CI (.NET)](https://github.com/storm-work/IfcDelta/actions/workflows/ci-dotnet.yml/badge.svg)](https://github.com/storm-work/IfcDelta/actions) [![CI (web)](https://github.com/storm-work/IfcDelta/actions/workflows/ci-web.yml/badge.svg)](https://github.com/storm-work/IfcDelta/actions)

> 🚧 **Work in progress.** Diff engine, IFC parser, web API, web UI and 3D viewer are done. Docker, the demo GIF and a public demo are next.

## The problem
Building models are re-issued every week. Architects, engineers and contractors need to know **what changed** between v1 and v2: which doors got a new fire rating, which walls moved, what was deleted. Today that means manual checking or expensive commercial tools. IFC (the open BIM standard) already gives every element a persistent GlobalId, so a precise, Git-style diff is possible.

## Features
- ✅ Parses IFC2x3 / IFC4 / IFC4x3 files into flat, comparable element snapshots: class, name, storey, property sets, quantities, type data, absolute location in metres
- ✅ Diffs two versions by GlobalId: **added / removed / modified**, with every changed field (before → after) and the distance moved
- ✅ Tolerant where it should be, exact where it matters: numeric tolerance only for real numbers (quantities, measures), exact compare for text (so a tag `007` → `7` is caught), a 1 mm location tolerance, ignorable properties; duplicate or missing IDs become warnings, not crashes
- ✅ Web API: upload, background parsing, live progress (SignalR), filterable/paged changes, before/after detail ([API design](docs/DESIGN.md#api-ifcdeltaapi))
- ✅ Web UI: projects and uploads with live progress, summary cards, changes per IFC class, filters and search kept in the URL, paged table, before/after property panel
- ✅ Colour-coded 3D viewer: v2 with added (green) and modified (amber) elements, removed elements as a red ghost from v1; click a row to fly to the element, click the model to open its details ([ADR 0003](docs/adr/0003-viewer-web-ifc-three.md))
- ✅ CSV / JSON export
- ⏳ AI "ask the diff" chat with OpenAI tool-calling and an eval set

## Architecture
```
IFC v1 ─┐                                     ┌─ Added
        ├─ IfcModelReader ─ ElementSnapshot[] ─┤  ModelDiffer ─ Removed
IFC v2 ─┘   (xBIM, in-memory)                 └─ Modified (field-by-field)
```
- **`IfcDelta.Core`**: pure diff engine, with no dependencies and full unit tests.
- **`IfcDelta.Ifc`**: IFC parsing with xBIM Essentials. Placement chains are resolved with its own small transform maths, so it runs on Linux without the Windows-only geometry engine ([ADR 0002](docs/adr/0002-placement-not-geometry.md)).
- **`IfcDelta.Api`**: ASP.NET Core 10 Minimal API. EF Core + PostgreSQL (jsonb properties), a `Channel` + `BackgroundService` job queue that recovers unfinished work after a restart, SignalR progress, OpenAPI docs at `/scalar`.
- **`web/`**: React 19 + TypeScript + Vite. TanStack Query for server state, a SignalR hook that refreshes data the moment a job changes status (with polling as a fallback), filters in the URL so views can be shared.
- **3D viewer**: web-ifc (WASM) parses both IFC files in the browser; three.js renders meshes grouped by GlobalId and coloured from the diff. Lazy-loaded on the diff page only.

## Tech stack
| Layer | Tech |
|---|---|
| Core | C# / .NET 10, nullable enabled, warnings as errors |
| IFC | xBIM Essentials 6 |
| API | ASP.NET Core 10 Minimal API, EF Core 10, PostgreSQL (Neon), SignalR, Scalar |
| Tests | xUnit, WebApplicationFactory, hand-made fixtures + public sample models |
| CI | GitHub Actions |
| Web | React 19, TypeScript, Vite, TanStack Query, React Router, @microsoft/signalr, Vitest + Testing Library, oxlint |
| 3D | web-ifc (WASM), three.js |
| Planned | Docker, public demo, AI "ask the diff" |

## Getting started
```bash
# prerequisites: .NET 10 SDK, a PostgreSQL database (e.g. a free Neon project)
cp .env.example .env              # set ConnectionStrings__Default (Npgsql or postgresql:// URL form)
dotnet test                       # database tests are skipped if no connection string is set
dotnet run --project src/IfcDelta.Api   # API docs at http://localhost:5297/scalar

# web UI (Node 22): proxies /api and /hubs to the API
cd web && npm install && npm run dev   # http://localhost:5173
```
Try it with the sample pairs in [`samples/`](samples/SOURCES.md).

## Design decisions
| Decision | Alternatives considered | Why this one |
|---|---|---|
| Match elements by GlobalId ([ADR 0001](docs/adr/0001-diff-by-globalid.md)) | Fuzzy geometric/semantic matching; authoring-tool IDs | It's what IFC intends; O(n), deterministic, easy to explain |
| Viewer on web-ifc + three.js, not a BIM viewer framework ([ADR 0003](docs/adr/0003-viewer-web-ifc-three.md)) | That Open Components | Small, readable, no framework upgrade churn; same GlobalId identity as the server |
| Detect moves from placement, not computed geometry ([ADR 0002](docs/adr/0002-placement-not-geometry.md)) | xBIM geometry engine bounding boxes | Cross-platform (Linux CI and hosting); the browser viewer computes geometry anyway |
| Flatten properties to `Set.Property` strings | Typed property model | One generic comparison path; invariant-culture formatting keeps diffs locale-independent |
| Pure `Core` library with no IFC dependency | Diff directly on xBIM objects | Fully unit-testable; the parser can be swapped (e.g. IfcOpenShell) |

More detail: [docs/DESIGN.md](docs/DESIGN.md).

## Testing
96 tests: 43 on the diff engine (rules, tolerances, ordering, edge cases), 15 on the parser, 27 on the API and 11 in the web app.
- **Parser:** hand-made fixtures generated by a script (IFC4 v1/v2 with scripted changes, millimetre units, a rotated storey; IFC2x3 and IFC4x3 files for schema coverage), plus the **public sample models**: real Revit (IFC2x3) and SketchUp (IFC4) exports whose v2 was made by a script, so the tests check that IfcDelta finds exactly the scripted edits.
- **Web:** Vitest + Testing Library for the viewer's placement/precision maths, the before/after table logic (only engine-reported changes are highlighted), formatting, query strings and components.
- **API:** unit tests (upload validation, CSV escaping and formula-injection guard, connection strings) and integration tests that boot the real app with its background worker and SignalR against a throw-away PostgreSQL database (a service container in CI).

## Limitations and roadmap
- A shape edit that keeps the element's placement is only detected through quantity sets (the 3D viewer will show it visually).
- Rotation-only changes and grid placements are not reported yet.
- The 3D viewer parses IFC on the main thread and draws one mesh per geometry: fine for demo-size models, not for very large ones.
- Roadmap: Docker + public demo → AI "ask the diff".

## Sample data
| Model | Source | Licence |
|---|---|---|
| `samples/large-building` | [bim-whale-ifc-samples](https://github.com/andrewisen/bim-whale-ifc-samples) by André Wisén | MIT |
| `samples/bsi-simple-scene` | [buildingSMART Certification-datasets](https://github.com/buildingSMART/Certification-datasets), © buildingSMART International | CC BY 4.0 |

The `-v2` files are modified versions made by [`tools/IfcDelta.SampleMaker`](tools/IfcDelta.SampleMaker/Recipes.cs). Every change is listed in [samples/SOURCES.md](samples/SOURCES.md).

## Third-party licences
- [xBIM Essentials](https://github.com/xBimTeam/XbimEssentials): CDDL-1.0, used unmodified as a NuGet package.
- [web-ifc](https://github.com/ThatOpen/engine_web-ifc): MPL-2.0, used unmodified as an npm package.
- [three.js](https://github.com/mrdoob/three.js): MIT.

## Licence
MIT · Built by [Alex Neborachko](https://linkedin.com/in/alex-neborachko)
