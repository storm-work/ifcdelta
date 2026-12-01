# demo-recorder

Records the README demo GIF and the walk-through video by driving the running app with Playwright, then cuts dead time and encodes with ffmpeg. Re-run them whenever the UI changes.

| Command | Output | What it shows |
|---|---|---|
| `npm run gif` | `docs/demo.gif` (~20 s, 960 px, 10 fps) | upload v2 → live status → compare → cards + 3D → *Modified* → door fire-rating before/after |
| `npm run video` | `docs/demo.mp4` (~2 min, 1280×800, H.264, captioned, silent) | title card → upload v1 + v2 with live status → compare → 3D tour, hide unchanged → class filter → added / removed / moved / property change → search → export → API docs → end card |

## Run
1. Start the API (`dotnet run --project src/IfcDelta.Api`, port 5297) and the web dev server (`npm run dev` in `web/`, port 5173).
2. Once: `npm install` here, `pip install --user imageio-ffmpeg` (bundled ffmpeg) and Playwright's Chromium (`npx playwright-core install chromium`). `playwright-core` is pinned to the version that matches the installed Chromium build.
3. `npm run gif` or `npm run video`. The raw recording stays in `out/` (git-ignored).

Overrides: `WEB_URL`, `API_URL`, `CHROME` (path to chrome.exe), `FFMPEG` (path to ffmpeg).

## Notes
- Each run creates one project, *Office building (LargeBuilding sample)*, in the database the API uses (there is no delete endpoint). Record against `dev`, not `production`.
- **Gate:** the scripts refuse to start unless `WEB_URL` and `API_URL` point at `localhost`, so they can't write to the public demo by accident. Set `RECORD_ALLOW_REMOTE=1` to override.
- Nothing runs the recorder automatically: it is excluded from the API image (`.dockerignore` drops `tools/`), Cloudflare Pages only builds `web/`, and no workflow calls it. It runs only when someone types `npm run gif` / `npm run video` here.
- WebGL runs on SwiftShader (software), so it works headless with no GPU.
- Waits the viewer should not sit through (page loads, parsing, 3D load) collapse to ~0.6 s each.
- Headless video has no cursor, so the scripts draw one (with a click ripple) and a caption bar (`lib.mjs`).
- The video is silent on purpose: a voice-over can be recorded over it later, and captions work on muted autoplay (LinkedIn).
