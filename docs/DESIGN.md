# IfcDelta: design

The full product design (scope, data model, API, UI, presentation) is in `../../../Job/07_Public_Project_IfcDelta.md`. This file records **how the code is built** and **where it departs from that design**.

## Components

```
src/
├─ IfcDelta.Core/   pure diff engine + domain records. No dependencies. Fully unit-tested.
├─ IfcDelta.Ifc/    IFC → ElementSnapshot (xBIM Essentials, in-memory model only)
├─ IfcDelta.Api/    ASP.NET Core 10 Minimal API, EF Core/PostgreSQL, SignalR, BackgroundService
web/                React 19 + TypeScript + Vite, 3D viewer on web-ifc + three.js (ADR 0003)
tests/
├─ IfcDelta.Core.Tests/   diff rules, tolerances, ordering, edge cases
├─ IfcDelta.Ifc.Tests/    parser against hand-made IFC4 fixtures + end-to-end diff
└─ IfcDelta.Api.Tests/    unit tests (validation, CSV, connection strings) + HTTP/worker/SignalR integration tests
```

Data flow: `IFC file → IfcModelReader.Read → ElementSnapshot[] → ModelDiffer.Compare(v1, v2) → DiffResult`.

## API (IfcDelta.Api)

| Area | How it works |
|---|---|
| Upload | `POST /api/projects/{id}/versions` (multipart). Checks `.ifc` extension, 50 MB limit and the `ISO-10303-21` header, saves the file via `IFileStore` (local disk; Blob later), queues a parse job, returns **202**. |
| Background work | One `Channel<Job>` read by `ProcessingWorker` (`BackgroundService`), one job at a time, each in its own DI scope. Job state lives in the DB; at start-up the worker re-queues versions/diffs left unfinished. |
| Parse | xBIM → `ElementSnapshot` → `elements` rows (properties as `jsonb`, numeric keys as `text[]`, placement x/y/z), inserted in batches of 1000. |
| Diff | `POST /api/projects/{id}/diffs` needs both versions `Ready` (else 409); the same pair is reused. Rows go into `diff_items` in engine order, so `id` order = report order. |
| Read | Summary + per-class counts + storeys; items filtered by type/class/storey/search with paging; before/after detail; CSV (formula-injection safe) and JSON export; raw IFC file for the viewer. |
| Progress | SignalR `/hubs/progress`: clients call `Watch(projectId)` and get `progress` events `{kind, id, projectId, status, percent, message}`. |
| Schema | snake_case tables and columns (EFCore.NamingConventions), enums as text, so ad-hoc SQL and the M4 AI tools read cleanly. Migrations in `Data/Migrations`, applied at start-up (`Database:MigrateOnStartup`). |
| Config | `ConnectionStrings__Default` from env or the git-ignored `.env` (DotNetEnv). Npgsql key/value **or** Neon's `postgresql://` URL both work. API docs at `/scalar`, spec at `/openapi/v1.json`. |
| Tests | Integration tests boot the real app (`WebApplicationFactory`) against a **throw-away database** created on the configured server (CI Postgres container, or Neon locally) and dropped afterwards; skipped when no server is configured. |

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

## Web (web/)

| Area | How it works |
|---|---|
| Pages | `/` projects · `/projects/:id` upload (XHR for upload progress), versions with live status, compare form, past comparisons · `/diffs/:id` summary cards, per-class bars, filters, paged table, before/after panel, CSV/JSON export |
| Server state | TanStack Query. Hooks in `src/api/hooks.ts`; slow polling only while something is still running |
| Live progress | `useProjectProgress` (SignalR): `Watch(projectId)`, shows percent, invalidates the matching queries on every event; re-watches after reconnect |
| URL state | Diff filters, page and selected element live in the query string (`?type=Modified&class=IfcDoor&el=…`), so views can be shared |
| Before/after | Highlighted rows come from the engine's reported changes, not string comparison, so values equal within tolerance are not flagged |
| API URL | Dev: Vite proxy for `/api` and `/hubs` (no CORS). Production: `VITE_API_URL` at build time; `public/_redirects` gives SPA routing on Cloudflare Pages |
| 3D viewer | `src/viewer/`: `loadIfc` (web-ifc, meshes per GlobalId, placements baked in float64 around a shared origin), `DiffScene` (three.js, materials per change type, raycast picking, zoom-to-element, on-demand rendering), `ModelViewer` (React, lazy-loaded). Colours come from `GET /api/diffs/{id}/changes` and the CSS theme tokens. ADR 0003 |
| Quality | oxlint (warnings fail), `tsc -b` strict, Vitest + Testing Library, `ci-web.yml` |

## Delivery (M3)

| Piece | Detail |
|---|---|
| `Dockerfile` (API) | Multi-stage (SDK → aspnet runtime), restore layer cached on `.csproj` files, runs as the non-root `app` user, uploads under `/app/data` (volume), bundles `samples/` for seeding |
| `web/Dockerfile` | Node 22 build → nginx. `web/nginx.conf` proxies `/api` and `/hubs` (WebSocket upgrade) to the API, so the browser sees one origin; SPA fallback; one-year cache for hashed assets |
| `compose.yml` | PostgreSQL 18 + API + web. `Demo__SeedSamples=true` loads the sample pairs into an empty database (`DemoSeeder`) |
| `docker.yml` | Builds both images, runs the stack and smoke-tests it through nginx: seeded projects, diff numbers (+1 −4 ~9), change map, CSV, raw file, SignalR negotiate, `application/wasm` MIME type |

## Public demo (M5)

| Piece | Detail |
|---|---|
| Hosting | API: Render free web service built from the `Dockerfile` (`render.yaml` Blueprint, Frankfurt). Web: Cloudflare Pages (`VITE_API_URL`). DB: Neon `production` branch. Step by step: `docs/DEPLOY.md` |
| File storage | `Storage:Provider` = `Disk` (local, Docker volume) or `Database` (`DbFileStore`, bytea rows in `stored_files`). The demo uses Database because Render's free disk is wiped on every restart. The parser gets a temporary local copy |
| Deploy | `deploy-api.yml` runs after **CI (.NET)** succeeds on `main`, waits for **Docker** on the same SHA, calls the Render deploy hook with `?ref=<sha>`, waits until `/api/info.commit` (from `RENDER_GIT_COMMIT`) equals that SHA, then smoke-tests. Skips itself until the hook secret and `API_URL` exist |
| Abuse limits | `Demo:WritesPerHour` (ASP.NET Core rate limiter, fixed window per client IP, right-most `X-Forwarded-For`), `Demo:DeleteUploadsAfterHours` (`DemoCleanup`, hourly; samples are flagged `is_sample` and kept), `Uploads:MaxBytes` 20 MB on the 512 MB instance |
| UI | `GET /api/info` drives a demo notice; a wake-up hint appears if the first request takes over 3 s |

## Departures from the original design

| Original | Now | Why |
|---|---|---|
| Geometry change = bounding-box delta | Geometry change = **placement-origin delta** | Bounding boxes need the xBIM geometry engine, which is Windows-only native code and would break Linux CI and hosting. ADR 0002. |
| `docker-compose.yml`, `src/ifcdelta-web/` | `compose.yml`, `web/` | Matches the shared portfolio template |
| Testcontainers for API integration tests | Postgres **service container in GitHub Actions**; locally a temporary database on the Neon `dev` server | No local Docker on the dev box |
| `Element.BBoxMin/BBoxMax` | `elements.x/y/z` (placement origin) | Same reason as ADR 0002 |
| Unique index `(VersionId, GlobalId)` | Non-unique | Bad files can repeat a GlobalId; the engine warns and the first occurrence wins |
| That Open Components viewer | web-ifc + three.js directly | Smaller and stable API; ADR 0003 |
| Demo on Azure Container Apps / Fly.io | Cloudflare Pages + Render (Docker) + Neon | Free tiers; the Azure account was not eligible for the free offer (30 Nov 2026) |

## Known limitations (M1)
- Shape-only edits that keep the placement (e.g. a wall made longer in place) show up only if a quantity or property changes as well (e.g. `Qto_WallBaseQuantities.Length`). The 3D viewer (M2) makes these visible.
- Quantity values are compared in the file's own units. Location is converted to metres.
- Grid and linear placements are not resolved (location = none).
- Rotation changes without a move are not reported.

## Test fixtures
`tests/IfcDelta.Ifc.Tests/Fixtures/minimal-v1.ifc` and `minimal-v2.ifc` are hand-made, schema-valid IFC4 files with no geometry, created by `generate_fixtures.py` in the same folder. They contain scripted changes and use millimetre units and a rotated storey on purpose. `schema-ifc2x3.ifc` and `schema-ifc4x3.ifc` (same script) hold one wall each and prove the reader works across schemas. Real public models with geometry live in `samples/` (sources, licences and the exact v2 edits: `samples/SOURCES.md`). Their v2 files are made by `tools/IfcDelta.SampleMaker` (xBIM edits: delete with openings, move via a fresh placement, retype-safe property changes, a new extruded wall) and checked by `SampleModelTests`.
