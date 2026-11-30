# Deploying the public demo

The demo runs on free tiers: the **API** on Azure App Service (F1, Linux), the **web UI** on Cloudflare Pages,
and the **database** on Neon (PostgreSQL). Everything else is in the repo:

| Piece | How it gets there |
|---|---|
| API | [`deploy-api.yml`](../.github/workflows/deploy-api.yml): after `CI (.NET)` passes on `main`, publish and deploy that exact commit, then smoke-test it |
| Web | Cloudflare Pages builds `web/` from the repo on every push |
| Database schema | EF Core migrations run when the API starts |
| Demo content | `Demo__SeedSamples=true`: on an empty database the API loads the [sample pairs](../samples/SOURCES.md) and compares them |

## 1. Database (Neon)
Use a separate branch for the demo (e.g. `production`) and copy its **direct** connection string
(*Connect* → connection pooling off). The `postgresql://user:password@host/db?sslmode=require` form is accepted as is.

## 2. API (Azure App Service)
1. **Create a Web App**: Publish *Code*, Runtime *.NET 10 (LTS)*, OS *Linux*, a region near your database
   (e.g. West Europe for Neon Frankfurt), pricing plan **Free F1**.
2. **Settings → Environment variables → App settings**:

   | Name | Value | Why |
   |---|---|---|
   | `ConnectionStrings__Default` | the Neon connection string | database |
   | `Demo__SeedSamples` | `true` | load the sample projects on first start |
   | `Demo__WritesPerHour` | `20` | per-IP limit on uploads, projects and comparisons |
   | `Demo__DeleteUploadsAfterHours` | `24` | visitors' projects are removed after a day (samples stay) |
   | `Uploads__MaxBytes` | `20971520` | 20 MB: keeps parsing inside the F1 CPU quota |
   | `Storage__Root` | `/home/data/uploads` | `/home` is the persistent disk on Linux App Service |
   | `CORS_ORIGINS` | `https://<your-pages-project>.pages.dev` | the web UI's address (step 4) |

3. **Settings → Configuration → General settings**: *Web sockets* **On** (SignalR), *HTTPS Only* **On**,
   *SCM Basic Auth Publishing Credentials* **On** (needed for the publish profile).
4. **Overview → Download publish profile**.

## 3. GitHub
Repo → *Settings → Secrets and variables → Actions*:

| Kind | Name | Value |
|---|---|---|
| Secret | `AZURE_WEBAPP_PUBLISH_PROFILE` | the whole content of the publish profile file |
| Variable | `AZURE_WEBAPP_NAME` | the Web App name |
| Variable | `API_URL` | the app's URL from *Overview → Default domain*, with `https://`, no trailing slash |

Then *Actions → Deploy API (Azure) → Run workflow*. The last step waits for the cold start and checks `/health`,
`/api/info` and the seeded projects.

## 4. Web UI (Cloudflare Pages)
*Workers & Pages → Create → Pages → Connect to Git* → this repository, then:

| Setting | Value |
|---|---|
| Framework preset | None |
| Root directory | `web` |
| Build command | `npm run build` |
| Build output directory | `dist` |
| Environment variables | `VITE_API_URL` = the `API_URL` above · `NODE_VERSION` = `22` |
| Build watch paths (optional) | include `web/*` |

`web/public/_redirects` makes deep links such as `/diffs/<id>` work. After the first deploy, put the
`*.pages.dev` address into the API's `CORS_ORIGINS` (step 2) if you did not know it before.

## Free-tier behaviour
- F1 has no *Always On*: after ~20 idle minutes the API sleeps and the next request takes up to ~30 s.
  The UI says so while it waits. Unfinished background jobs are re-queued when the app starts again.
- F1 allows about 60 CPU minutes per day; parsing a 1–2 MB model takes a second or two.
- Neon scales to zero when idle and wakes in about a second.
