# Deploying the public demo

The demo runs on free tiers: the **API** as a Docker web service on **Render**, the **web UI** on **Cloudflare Pages**,
and the **database** on **Neon** (PostgreSQL). Everything else is in the repo:

| Piece | How it gets there |
|---|---|
| API service definition | [`render.yaml`](../render.yaml) (Render Blueprint): Docker, free plan, Frankfurt, health check, settings |
| API deploys | [`deploy-api.yml`](../.github/workflows/deploy-api.yml): once **CI (.NET)** and **Docker** both pass on `main`, call Render's deploy hook for that exact commit, wait until `/api/info` reports it live, smoke-test |
| Web | Cloudflare Pages builds `web/` from the repo on every push |
| Database schema | EF Core migrations run when the API starts |
| Uploaded files | Stored in PostgreSQL (`Storage__Provider=Database`), because Render's free disk is wiped on every restart |
| Demo content | `Demo__SeedSamples=true`: on an empty database the API loads the [sample pairs](../samples/SOURCES.md) and compares them |

## 1. Database (Neon)
Use a separate branch for the demo (e.g. `production`) and copy its **direct** connection string
(*Connect* → connection pooling off). The `postgresql://user:password@host/db?sslmode=require` form is accepted as is.

## 2. Web address first (Cloudflare Pages project name)
Decide the Pages project name now (e.g. `ifcdelta` → `https://ifcdelta.pages.dev`); the API needs it for CORS.
If the name is taken, Cloudflare adds a suffix: use the address it shows you in step 5.

## 3. API (Render)
1. *Dashboard → New → Blueprint* → connect GitHub and pick this repository. Render reads `render.yaml`.
2. It asks for the two `sync: false` values:
   - `ConnectionStrings__Default` = the Neon string from step 1
   - `CORS_ORIGINS` = the web address from step 2 (no trailing slash)
3. *Apply*. If the page says "A Blueprint file was found, but there were a few issues" without listing any, click *Retry*. The first build and deploy start immediately (about 5–10 minutes on the free plan).
4. Open the service → *Settings*:
   - copy the service URL (`https://ifcdelta-api….onrender.com`)
   - under *Deploy Hook*, copy the hook URL (it is a secret: anyone with it can trigger deploys)

## 4. GitHub
Repo → *Settings → Secrets and variables → Actions*:

| Kind | Name | Value |
|---|---|---|
| Secret | `RENDER_DEPLOY_HOOK_URL` | the deploy hook URL |
| Variable | `API_URL` | the service URL, with `https://`, no trailing slash |

From now on every green push to `main` is deployed. To deploy right away: *Actions → Deploy API (Render) → Run workflow*.

## 5. Web UI (Cloudflare Pages)
*Workers & Pages → Create application*. Cloudflare shows the **Workers** flow first (with a *Deploy command*): don't use it. Scroll to the bottom, click **"Looking to deploy Pages? Get started"** → *Import an existing Git repository* → this repository, then:

| Setting | Value |
|---|---|
| Project name | the name from step 2 |
| Framework preset | None |
| Root directory | `web` |
| Build command | `npm run build` |
| Build output directory | `dist` |
| Environment variable 1 | name `VITE_API_URL`, value: the `API_URL` above only, e.g. `https://ifcdelta-api.onrender.com` |
| Environment variable 2 | name `NODE_VERSION`, value `22` |
| Build watch paths (optional) | include `web/*` |

These are **two separate variables**. A wrong `VITE_API_URL` (e.g. both pasted into one value) now fails the build with
a clear message; before that check it built a site whose every API call failed with `ERR_INVALID_URL`.
After changing a variable, run *Deployments → Retry deployment*: Vite bakes it in at build time.

`web/public/_redirects` makes deep links such as `/diffs/<id>` work. If the final `*.pages.dev` address differs
from step 2, update `CORS_ORIGINS` in the Render dashboard (*Environment*).

## Free-tier behaviour
- Render spins a free service down after 15 minutes without traffic; the next request takes up to about a minute
  (the UI says so while it waits). An open SignalR connection counts as traffic. Unfinished background jobs are
  re-queued when the service starts again.
- Free instances have 512 MB RAM and 0.1 CPU, so uploads are capped at 20 MB; parsing the 1.3 MB sample takes a few seconds.
- Visitors' projects are deleted after 24 hours and each client can make 20 uploads, projects or comparisons per hour.
- Neon scales to zero when idle and wakes in about a second.
