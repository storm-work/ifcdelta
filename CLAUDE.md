# Project context: IfcDelta

> Loaded automatically for sessions in this folder (after `Alex/CLAUDE.md` and `Portfolios-IT/CLAUDE.md`).
> Product design: `../../Job/07_Public_Project_IfcDelta.md` · Code design + departures: `docs/DESIGN.md` · ADRs: `docs/adr/`.

## One-liner
A "git diff" for building models: upload two IFC versions and see added/removed/modified elements in a table and a colour-coded 3D viewer, with an optional AI "ask the diff" chat.

## Why it exists (portfolio purpose)
- **Proves CV claim(s):** ASP.NET Core + React/TS full-stack, EF Core/PostgreSQL, background processing + SignalR, 3D on the web, AI tool-calling with evals, and IFC/openBIM domain depth.
- **Target roles:** IT-1 ★★★ · X-1 ★★★ · IT-2 / X-5 ★★ (with AI chat) · X-2 ★
- **Type:** NEW · Tag **A+B** (home: Portfolios-IT; CV bullets needed for both CV-A and CV-B)

## Scope
- **MVP:** upload two IFC versions → background parse → diff by GlobalId → summary cards, filterable table, before/after detail → colour-coded 3D viewer → SignalR progress → CSV/JSON export.
- **Stretch:** AI "ask the diff" (OpenAI tool-calling over safe parameterised queries + 15–20 question eval set); public demo deploy.
- **Out of scope:** user accounts, files > ~50 MB, BCF export, collaboration.

## Stack and key decisions
| Decision | Choice | Why |
|---|---|---|
| Backend | .NET 10, ASP.NET Core Minimal API, EF Core | Current LTS |
| IFC parsing | xBIM Essentials 6.1 (`MemoryModel` only) | Cross-platform; no Windows-only geometry engine (ADR 0002) |
| Diff identity | GlobalId, ordinal | ADR 0001 |
| "Moved" detection | Absolute placement origin, 1 mm tolerance | ADR 0002 |
| Frontend | React + TS + Vite, That Open / web-ifc | Geometry computed in the browser |
| Database | Neon project `ifcdelta`: `production` = demo, `dev` = development | Free, auto-wakes |
| Hosting | Cloudflare Pages (web) + Render free Docker web service (API, `render.yaml`) | Free tiers. Azure was the plan, but Alex's account is not eligible for the Azure free offer (30 Nov 2026) |
| CI | GitHub Actions `ci-dotnet.yml`; Docker built in CI only (from M2) | No local Docker |
| Tests | xUnit; CLI test runs need `C:\Program Files\dotnet` on PATH | |

## Clean-room note
New project, not a re-implementation of client or employer work. No client/employer code, data, names or branding. Test fixtures are hand-made (`tests/IfcDelta.Ifc.Tests/Fixtures/generate_fixtures.py`). Demo samples (M2) will be public buildingSMART sample files; credit the source and licence in the README.

## Milestones
| # | Milestone | Done? | Date |
|---|---|---|---|
| M1 | Parse (xBIM) + diff engine + tests | ☑ | 30 Nov 2026 |
| M2 | API (EF Core, background worker, SignalR) + web UI + 3D viewer | ☑ | 30 Nov 2026 |
| M3 | Dockerfile + compose + CI green + README with GIF + architecture diagram + demo video | ☑ | 30 Nov 2026 |
| M4 | AI "ask the diff" + eval set | ☑ | 1 Dec 2026 |
| M5 | Public demo deploy | ☑ | 1 Dec 2026 |
| CV | CV-A, CV-B, master CV, LinkedIn updated (after M3) | ☑ docs (LinkedIn profile edits: Alex) | 30 Nov 2026 |

## Status / next steps *(update at the end of every session)*
- **Last session (30 Nov 2026):** Scaffolded from the template. Built `IfcDelta.Core` (ModelDiffer, 39 tests) and `IfcDelta.Ifc` (IfcModelReader + PlacementMath, 9 tests incl. end-to-end diff on fixtures). Format check, `-warnaserror` Release build and all 48 tests pass locally. Wrote DESIGN.md and ADR 0001/0002. **Review fixes (same day):** numeric tolerance now only for values the parser marks numeric (`ElementSnapshot.NumericProperties`), so number-like text (`'007'` → `'7'`) is a real change; added IFC2x3 + IFC4x3 fixtures and tests; xBIM CDDL credit in README; removed csproj settings duplicated in `Directory.Build.props`. Now 55 tests (43 Core, 12 Ifc), format check and `-warnaserror` Release build pass. xBIM logging now routed to ASP.NET Core logging (session 2).
- **Session 2 (30 Nov 2026), M2 part 1 done:** `IfcDelta.Api` built (all design endpoints, Channel + BackgroundService with restart recovery, SignalR progress, CSV/JSON export, Scalar docs). EF migration `InitialCreate` applied to Neon `dev`. `IfcDelta.Api.Tests`: 22 unit + 5 integration tests (temporary DB per run). All 82 tests pass locally against Neon; format check and `-warnaserror` build clean. Packages pinned to 10.x (NuGet default is now .NET 11). Repo pushed, first CI run green. Neon done; `.env` filled (direct string, URL form accepted).
- **Session 2, samples:** public models added to `samples/` with credits in `samples/SOURCES.md`: bim-whale `LargeBuilding` (MIT, Revit IFC2x3, 115 elements, main demo) and buildingSMART Simple-Scene `Building-Architecture` (CC BY 4.0, IFC4). v2 files made by `tools/IfcDelta.SampleMaker` (`make` / `list` / `diff` modes; scripted edits by GlobalId). `SampleModelTests` locks the results (LargeBuilding +1 −4 ~9). `samples/**/*.ifc` is `-text` in `.gitattributes` (byte-identical originals). 85 tests pass; API smoke test on Neon with the real pair OK. Rejected samples and why: Schependomlaan (academic only), opensourceBIM (CC BY-ND), ThatOpen `school_str` (Autodesk sample), KIT FZK-Haus (no licence found).
- **Session 2, web UI:** `web/` built (Vite 8, React 19, TS 7, TanStack Query, React Router 7, SignalR client 10.x, Vitest, oxlint): projects, upload with progress, live version/diff status via SignalR, compare, diff page (cards, per-class bars, URL filters, paged table, before/after panel, export). 8 web tests; lint, `tsc -b`, build pass. `ci-web.yml` added. Checked through the dev proxy (API + SignalR negotiate); visual check by Alex pending.
- **Session 2, 3D viewer:** `web/src/viewer/` on web-ifc 0.0.81 + three 0.187 (ADR 0003, not That Open Components): v2 coloured by change type, removed v1 elements as red ghost, shared origin for alignment, row → zoom, click → select, unchanged toggle, theme-aware colours, lazy-loaded. New API endpoint `GET /api/diffs/{id}/changes`. Verified web-ifc meshes in Node for all 4 sample files (every changed element has geometry, incl. the scripted wall). 96 tests pass; lint/typecheck/build clean. **Visual check in a browser by Alex pending** → then tick M2.
- **Session 2, M3 part 1:** `Dockerfile` (API), `web/Dockerfile` + `web/nginx.conf`, `compose.yml` (db + api + web, seeding on), `.dockerignore`s, `docker.yml` (build + full-stack smoke test through nginx). `DemoSeeder` (`Demo:SeedSamples`) loads the sample pairs into an empty DB and compares them; test added (87 .NET tests; an earlier note said 98, which was a miscount). Docker never run locally; first `docker.yml` run (commit 40b342d) **green**: stack built in 38 s, all smoke checks passed through nginx. All 3 workflows green. README now has a Mermaid architecture diagram and Docker quick start.
- **Session 3 (30 Nov 2026), M3 done:** `tools/demo-recorder/` (Playwright scripts; playwright-core 1.65.1 pinned to the installed chromium-1255; ffmpeg from pip `imageio-ffmpeg` because ffmpeg-static's download is blocked here) records `docs/demo.gif` (`npm run gif`, ~21 s, 3.5 MB, embedded in README) and `docs/demo.mp4` (`npm run video`, 2:02, 3.8 MB, captioned, silent; linked from README). Both run against the local API on Neon `dev`; each run adds one project there. Alex approved the GIF.
- **CV sync done (30 Nov 2026):** registry, master CV, CV-A, CV-B and `06_LinkedIn_Profile_Review.md` (experience bullet + Featured/Projects text) updated; LinkedIn post drafted in chat.
- **Next:** Alex commits + pushes (GitHub Desktop), applies the LinkedIn changes and posts. Optional: Alex records a voice-over on `demo.mp4` and posts it on LinkedIn/YouTube. After that: M5 deploy clicks (`docs/DEPLOY.md`) or M4 AI chat.
- **Session 2, M5 prep:** public-demo guards: `Demo:WritesPerHour` (rate limiter, per IP), `Demo:DeleteUploadsAfterHours` (`DemoCleanup`, keeps `is_sample` projects; migration `AddProjectIsSample`), `GET /api/info` → UI demo notice, cold-start hint, sample badge. Samples now ship in `dotnet publish` output. `deploy-api.yml` (workflow_run after CI (.NET), publish-profile deploy, smoke test; self-skips until configured). Step-by-step `docs/DEPLOY.md`. 93 .NET + 11 web tests pass.
- **Session 2, switch to Render:** Azure free offer not available to Alex → API hosted on **Render** (free Docker web service, Frankfurt) via `render.yaml`. Render's disk is ephemeral → new `DbFileStore` (`Storage:Provider=Database`, table `stored_files`, migration `AddStoredFiles`); integration tests now run with the Database store. `deploy-api.yml` rewritten: after CI (.NET) passes, waits for Docker on the same SHA, calls the Render deploy hook `?ref=<sha>`, waits for `/api/info.commit` (`RENDER_GIT_COMMIT`) = SHA, smoke-tests. `docs/DEPLOY.md` rewritten. 95 .NET + 11 web tests pass.
- **Next (M5, Alex does the clicks, follow `docs/DEPLOY.md`):** Neon `production` string → choose Pages name → Render Blueprint (enter `ConnectionStrings__Default`, `CORS_ORIGINS`) → GitHub secret `RENDER_DEPLOY_HOOK_URL` + variable `API_URL` → Cloudflare Pages → put the live link in README, LinkedIn, CVs.
- **Session 4 (1 Dec 2026), M5 done:** live at **https://ifcdelta.pages.dev** (Cloudflare Pages, project `ifcdelta`) + **https://ifcdelta-api.onrender.com** (Render Blueprint `ifcdelta`, service `ifcdelta-api`, free, Frankfurt) on Neon `production`. Checked from here: health, `/api/info` (demo, commit 8059c74), both samples seeded with the ready diff (+1 −4 ~9), CORS + SignalR negotiate for the Pages origin, deep links, bundle points at the Render API. Render's Blueprint UI first showed "a few issues" with no details (file passes Render's JSON schema); retrying got the Blueprint through. Cloudflare now hides Pages: *Create application → "Looking to deploy Pages? Get started"* (noted in DEPLOY.md). `tools/demo-recorder` now refuses non-localhost URLs unless `RECORD_ALLOW_REMOTE=1`. Live link added to README, master CV, LinkedIn notes.
- **Next:** Alex runs *Actions → Deploy API (Render)* once to confirm the hook; a browser check of the live site; LinkedIn: add the live link to Featured/Projects. Then M4 AI "ask the diff" (needs an OpenAI key).
- **Session 4 (1 Dec 2026), M4 step 1 (backend) done:** provider decided: Gemini free tier refused for new projects on Alex's account (403), so **Groq free tier** (`GROQ_API_KEY` in `.env`; `openai/gpt-oss-120b` → `gpt-oss-20b`; 1,000 req/day + 8,000 tokens/min per model). ADR 0004 accepted; DESIGN.md section "AI: ask the diff (M4)". Built `src/IfcDelta.Api/Ai/` (AiOptions, ConfiguredAiProviders via Microsoft.Extensions.AI 10.11.1 + OpenAI adapter with base URL, DiffTools: 4 read-only tools, AskService: own tool loop, round cap, provider fall-through, answer clean-up, linked-id filter; AskQuota daily cap) and `POST /api/diffs/{id}/ask` (rate policy `asks`, `Demo:AsksPerHour`); `/api/info` has `ai` + `asksPerHour`. Tests use a scripted `FakeChatClient` (no network). 111 .NET tests pass (53 API), format + `-warnaserror` clean. Live check against Groq on Neon dev: fire-rating, moved windows, storey, cost (declined), injection (declined) all correct; typical question 1–2k tokens, fire-rating 2.6k.
- **Session 4 (1 Dec 2026), M4 step 2 (chat panel) done:** `web/src/components/AskPanel.tsx` + `web/src/lib/answer.ts` (link splitting, history, call text); shown on the diff page when `info.ai`; suggested questions, GlobalId links → select + scroll to viewer, "How I found this", error text + question kept for retry, privacy/limit note. 18 web tests (7 new); lint, typecheck, build clean. Checked in headless Chromium against the local API + Groq: fire-rating question answered with 3 linked doors (1 lookup, 2,577 tokens); link click selects the door in table/panel/3D; phone layout OK.
- **Session 4 (1 Dec 2026), M4 step 3 (evals) done:** `evals/ask-the-diff.json` (18 questions), runner `tools/IfcDelta.Evals` (HTTP, local only, reusable `Evals: <sample>` projects, TPM pacing, Markdown report), `tests/IfcDelta.Evals.Tests` (13). First run 12/18 found 2 bugs (Groq 400 `tool_use_failed` on schema max → 500; added/removed elements had no properties) → fixed + tests; `find_changes` no-match `hint`; 2 over-strict checks adjusted. Final: **120b 18/18, 20b 17/18** (`evals/results/2026-12-01-*.md`, README table). 126 .NET tests (55 API) + 18 web; format + `-warnaserror` clean. Local dev DB now has 2 `Evals:` projects (reused by later runs).
- **Session 4 (1 Dec 2026), M4 step 4 in progress:** `GROQ_API_KEY` set in Render + restart → live `/api/info` `ai: true`; live ask (added wall → EI60, linked, 3,440 tokens, CORS OK). **Found: the live website was broken since M5**: Pages `VITE_API_URL` = "https://ifcdelta-api.onrender.com · NODE_VERSION = 22" (DEPLOY.md listed both variables on one row) → every call `ERR_INVALID_URL`. The M5 check grepped the bundle for "onrender" and missed it. Fixed DEPLOY.md (two rows) + `web/vite.config.ts` build guard (bad value fails the build). Alex: fix the Pages variable, retry the deployment.
- **M4 done (1 Dec 2026):** Pages variable fixed by Alex + redeployed; live bundle API base = Render URL (checked the exact string this time). Headless browser on ifcdelta.pages.dev: fire-rating question → 3 doors linked; link click → table/panel/3D selection. CV sync: master CV (AI bullets + eval numbers), LinkedIn notes (experience + Projects text), FOCUS_KITS A2/B5, registry, Portfolios-IT table; README WIP banner removed.
- **Next:** Alex applies the LinkedIn text (Projects + experience); optional LinkedIn post about the AI chat; CV-A/CV-B "Key projects" sections still placeholders (write when tailoring). Optional: remove the unusable `GEMINI_API_KEY` line from `.env`. Project is feature-complete; next portfolio project per `PORTFOLIO_PLAN.md` (SpecPilot). `.env` still has the unusable new `GEMINI_API_KEY` (harmless).
- **Open questions for Alex:** none.

## Neon set-up (done 30 Nov 2026)
Agreed 30 Nov 2026: **no local Postgres**. Each app gets one Neon project (free tier) with two branches.

**Status 30 Nov 2026:** project `ifcdelta` created in AWS eu-central-1 (Frankfurt), database `ifcdelta`, role `ifcdelta_owner`. The first password was pasted into chat by mistake, so **Alex is resetting it**. Still to do (Alex): create the `dev` branch, and put its strings in `IfcDelta/.env` as **`DATABASE_URL`** (direct) and **`DATABASE_URL_POOLED`** (pooled), in Neon's `postgresql://…` URI format. **M2 task:** the API converts the `DATABASE_URL` URI to an Npgsql connection string (`SSL Mode=Require`, `Channel Binding=Require`), so the `ConnectionStrings__Default` row below is replaced by `DATABASE_URL`; update `.env.example` to match. At the start of M2, confirm with Alex that the password was reset; don't print `.env` contents.

| Item | Value |
|---|---|
| Project | `ifcdelta` |
| Postgres version | 18 (matches `pgvector/pgvector:pg18` in CI and compose) |
| Region | an EU region (e.g. Frankfurt), close to Madeira and to the Render Frankfurt API |
| Branches | `production` (Neon's default) = live demo, used from M5 · `dev` = development, used from M2 |
| Database | `ifcdelta` (or Neon's default `neondb`) |
| Local config | Copy the `dev` branch connection string into `IfcDelta/.env` as `ConnectionStrings__Default` (Npgsql format, `SSL Mode=Require`). `.env` is git-ignored. **Never paste the password into chat or commit it.** |
| Pooled vs direct | Use the **direct** (non-pooled) string for EF Core migrations; the pooled one is fine for the app |
| Production string | Entered in the Render dashboard (`ConnectionStrings__Default`, M5), never in the repo |

How M2 uses it: the API reads `ConnectionStrings__Default` from `.env` locally (load via `DotNetEnv` or user-secrets; decide in M2). EF Core migrations run against `dev`. CI integration tests use the Postgres service container, not Neon.
