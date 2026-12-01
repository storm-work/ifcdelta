# IfcDelta

> A "git diff" for building models: compare two versions of an IFC model and see exactly what was added, removed or changed.

![IfcDelta demo: upload a second IFC version, watch it parse live, compare, then filter the modified elements and inspect a door's fire-rating change in 3D and in the before/after panel](docs/demo.gif)

<sub>Sample model: bim-whale LargeBuilding (MIT), see [samples/SOURCES.md](samples/SOURCES.md). 2-minute captioned walk-through: [docs/demo.mp4](docs/demo.mp4). Both are recorded by a script: [tools/demo-recorder](tools/demo-recorder/).</sub>

[![CI (.NET)](https://github.com/storm-work/IfcDelta/actions/workflows/ci-dotnet.yml/badge.svg)](https://github.com/storm-work/IfcDelta/actions) [![CI (web)](https://github.com/storm-work/IfcDelta/actions/workflows/ci-web.yml/badge.svg)](https://github.com/storm-work/IfcDelta/actions) [![Docker](https://github.com/storm-work/IfcDelta/actions/workflows/docker.yml/badge.svg)](https://github.com/storm-work/IfcDelta/actions)

> 🚧 **Work in progress.** The MVP is live (below) and runs with `docker compose up`. The AI "ask the diff" chat is built and evaluated; switching it on in the public demo is next.

## Live demo
🔗 **[ifcdelta.pages.dev](https://ifcdelta.pages.dev)** (API docs: [ifcdelta-api.onrender.com/scalar](https://ifcdelta-api.onrender.com/scalar)) · runs on free tiers (Render, Cloudflare Pages, Neon), so the first load after a quiet period can take up to a minute. Two sample projects are preloaded; your own uploads are deleted after 24 h. How it is deployed: [docs/DEPLOY.md](docs/DEPLOY.md).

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
- ✅ AI **"ask the diff"**: ask questions in plain English; the model can only call read-only tools on that one diff, element IDs in answers link to the table and 3D view, and an 18-question eval set scores it ([below](#ask-the-diff-ai))

## Architecture
```mermaid
flowchart LR
    subgraph Browser["Browser: React + TypeScript"]
        UI["Diff explorer<br/>cards · filters · table · before/after"]
        V3D["3D viewer<br/>web-ifc (WASM) + three.js"]
    end
    subgraph Api["ASP.NET Core 10 API"]
        EP["Minimal API<br/>REST + OpenAPI"]
        HUB["SignalR hub<br/>/hubs/progress"]
        Q[["Job queue<br/>System.Threading.Channels"]]
        W["BackgroundService<br/>parse → diff"]
        IFC["IfcDelta.Ifc<br/>xBIM parser"]
        CORE["IfcDelta.Core<br/>diff engine"]
    end
    DB[("PostgreSQL<br/>elements · diffs (jsonb)")]
    FS[("File store<br/>raw .ifc")]

    UI -- "upload, query" --> EP
    V3D -- "GET /versions/{id}/file<br/>GET /diffs/{id}/changes" --> EP
    EP -- enqueue --> Q --> W
    W --> IFC --> CORE
    W -- "EF Core" --> DB
    EP -- "EF Core" --> DB
    EP --> FS
    W --> FS
    W -- progress --> HUB -. "live status" .-> UI
    UI -- "POST /diffs/{id}/ask" --> ASK["Ask the diff<br/>tool loop · read-only tools"]
    ASK -- "EF Core (one diff only)" --> DB
    ASK -- "OpenAI-compatible API" --> LLM(["Groq<br/>gpt-oss-120b → 20b"])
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
| AI | Microsoft.Extensions.AI (`IChatClient`) over any OpenAI-compatible API; Groq free tier (`gpt-oss-120b`, fallback `gpt-oss-20b`) |
| Delivery | Docker (multi-stage, non-root), nginx, Docker Compose, GitHub Actions (.NET, web, Docker smoke test, gated deploy), Render, Cloudflare Pages |

## Getting started
**With Docker** (one command, nothing else to install):
```bash
docker compose up --build    # web UI: http://localhost:8080 · API docs: http://localhost:8081/scalar
```
This starts PostgreSQL, the API and the web UI (nginx), and loads the two [sample pairs](samples/SOURCES.md) with a finished comparison on first start. The same stack is built and smoke-tested in CI ([docker.yml](.github/workflows/docker.yml)).

**Without Docker** (.NET 10 SDK, Node 22, any PostgreSQL, e.g. a free Neon project):
```bash
cp .env.example .env              # set ConnectionStrings__Default (Npgsql or postgresql:// URL form)
dotnet test                       # database tests are skipped if no connection string is set
dotnet run --project src/IfcDelta.Api   # API docs at http://localhost:5297/scalar

cd web && npm install && npm run dev   # http://localhost:5173 (proxies /api and /hubs to the API)
```
Set `Demo__SeedSamples=true` to preload the samples, or upload the files from [`samples/`](samples/SOURCES.md).

## Ask the diff (AI)
Ask about the open comparison: *"Which doors changed their fire rating?"*, *"Which storey has the most changes, and how many?"*, *"What was added, and what fire rating does it have?"*

- **Tool calling, not text-to-SQL** ([ADR 0004](docs/adr/0004-ai-provider-and-tools.md)). The model can call four read-only C# tools (`get_diff_summary`, `find_changes`, `count_changes`, `get_element_changes`). Each runs a fixed, parameterised query scoped on the server to the diff being viewed. It never sees SQL or other projects.
- **Answers point to evidence.** Element IDs in an answer become links only if a tool really returned them, so an invented ID can't point at a real element. "How I found this" lists every tool call.
- **Guard rails:** at most 4 tool rounds and 800 output tokens, a 45 s timeout, per-visitor and daily question limits on the demo, and fallback to a second model when the first is rate-limited. Text from IFC files is treated as data, never as instructions.
- **Provider-neutral:** one OpenAI-compatible client with an ordered provider list in config, so Groq, OpenAI or Gemini is a config change.

**Evaluation.** [`evals/ask-the-diff.json`](evals/ask-the-diff.json) has 18 questions over both sample diffs: counts, removals, fire ratings, moves and distances, renames, storeys, property search, a follow-up question, an unknown ID, an out-of-scope question (cost) and a prompt injection. Each check is deterministic: the tools that must be called, facts that must or must not appear in the answer, and the IDs that must be linked. There is no LLM judge. The runner [`tools/IfcDelta.Evals`](tools/IfcDelta.Evals/) sets up the samples through the API, keeps under the provider's tokens-per-minute limit and writes a Markdown report.

| Model (Groq, 1 Dec 2026) | Passed | Median tokens / question | Median time | Report |
|---|---|---|---|---|
| `openai/gpt-oss-120b` (primary) | **18/18** | 2,524 | 0.8 s | [results](evals/results/2026-12-01-gpt-oss-120b.md) |
| `openai/gpt-oss-20b` (fallback) | **17/18** | 2,400 | 0.9 s | [results](evals/results/2026-12-01-gpt-oss-20b.md) |

The first run scored 12/18 and found two real bugs. The provider rejected a tool call whose `limit` was over the schema maximum, and our API turned that into a 500. Added elements also showed no properties, so the model wrongly said the new wall had no fire rating. Both are fixed and covered by tests. The 20b miss is genuine: it named the floor slab's changed fields but not their values.

```bash
dotnet run --project src/IfcDelta.Api      # with GROQ_API_KEY in .env
dotnet run --project tools/IfcDelta.Evals  # local API only; --only lb-added,ss-floor for a subset
```

## Design decisions
| Decision | Alternatives considered | Why this one |
|---|---|---|
| Match elements by GlobalId ([ADR 0001](docs/adr/0001-diff-by-globalid.md)) | Fuzzy geometric/semantic matching; authoring-tool IDs | It's what IFC intends; O(n), deterministic, easy to explain |
| Viewer on web-ifc + three.js, not a BIM viewer framework ([ADR 0003](docs/adr/0003-viewer-web-ifc-three.md)) | That Open Components | Small, readable, no framework upgrade churn; same GlobalId identity as the server |
| Detect moves from placement, not computed geometry ([ADR 0002](docs/adr/0002-placement-not-geometry.md)) | xBIM geometry engine bounding boxes | Cross-platform (Linux CI and hosting); the browser viewer computes geometry anyway |
| Flatten properties to `Set.Property` strings | Typed property model | One generic comparison path; invariant-culture formatting keeps diffs locale-independent |
| AI answers through read-only tools ([ADR 0004](docs/adr/0004-ai-provider-and-tools.md)) | Text-to-SQL; RAG over an export | No injection or cross-project reads by design; every answer is traceable and testable |
| Pure `Core` library with no IFC dependency | Diff directly on xBIM objects | Fully unit-testable; the parser can be swapped (e.g. IfcOpenShell) |

More detail: [docs/DESIGN.md](docs/DESIGN.md).

## Testing
126 .NET tests (43 diff engine, 15 parser, 55 API, 13 eval scoring) and 18 web tests, plus a CI smoke test of the full Docker stack (seeded samples, diff numbers, file download, SignalR, wasm MIME type through nginx).
- **Parser:** hand-made fixtures generated by a script (IFC4 v1/v2 with scripted changes, millimetre units, a rotated storey; IFC2x3 and IFC4x3 files for schema coverage), plus the **public sample models**: real Revit (IFC2x3) and SketchUp (IFC4) exports whose v2 was made by a script, so the tests check that IfcDelta finds exactly the scripted edits.
- **Web:** Vitest + Testing Library for the viewer's placement/precision maths, the before/after table logic (only engine-reported changes are highlighted), formatting, query strings and components.
- **AI:** CI stays keyless and deterministic: the tool loop runs against a scripted fake model (tool round-trips, the round cap, fallback to the next provider, the invented-ID filter, error codes), and each tool runs against the sample diffs. Answer quality is measured separately by the [eval set](#ask-the-diff-ai).
- **API:** unit tests (upload validation, CSV escaping and formula-injection guard, connection strings) and integration tests that boot the real app with its background worker and SignalR against a throw-away PostgreSQL database (a service container in CI).

## Limitations and roadmap
- A shape edit that keeps the element's placement is only detected through quantity sets (the 3D viewer will show it visually).
- Rotation-only changes and grid placements are not reported yet.
- The 3D viewer parses IFC on the main thread and draws one mesh per geometry: fine for demo-size models, not for very large ones.
- The AI chat covers what its four tools can look up; anything else is answered with "not in this diff". The free tier allows a few questions a minute.
- Roadmap: switch the AI chat on in the public demo; viewer performance for large models.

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
