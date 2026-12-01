// Shared plumbing for the demo recorders: config, project preparation, a browser with a
// visible cursor and caption bar, pointer helpers, and an ffmpeg encoder that cuts dead time.

import { execFileSync } from 'node:child_process'
import { mkdirSync, readdirSync, readFileSync, rmSync, statSync } from 'node:fs'
import { basename, dirname, join, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'
import { chromium } from 'playwright-core'

const here = dirname(fileURLToPath(import.meta.url))
export const root = resolve(here, '../..')
export const WEB = process.env.WEB_URL ?? 'http://localhost:5173'
export const API = process.env.API_URL ?? 'http://localhost:5297'
export const V1 = join(root, 'samples/large-building/LargeBuilding-v1.ifc')
export const V2 = join(root, 'samples/large-building/LargeBuilding-v2.ifc')
export const VIEW = { width: 1280, height: 800 }

// Gate: every run writes a project to the API's database, so only local URLs are allowed by default.
// Recording against a deployed API (e.g. the public demo) needs an explicit RECORD_ALLOW_REMOTE=1.
const isLocal = (url) => ['localhost', '127.0.0.1', '[::1]'].includes(new URL(url).hostname)
if (process.env.RECORD_ALLOW_REMOTE !== '1') {
  for (const [name, url] of [['WEB_URL', WEB], ['API_URL', API]]) {
    if (!isLocal(url)) {
      console.error(`demo-recorder: ${name}=${url} is not local. Each run creates a project in that API's database.`)
      console.error('Record against a local API on the dev database, or set RECORD_ALLOW_REMOTE=1 if you really mean it.')
      process.exit(1)
    }
  }
}
const WORK = join(here, 'out')

const chrome =
  process.env.CHROME ??
  (() => {
    const base = join(process.env.LOCALAPPDATA ?? '', 'ms-playwright')
    const dir = readdirSync(base).filter((d) => /^chromium-\d+$/.test(d)).sort().at(-1)
    return join(base, dir, 'chrome-win64/chrome.exe')
  })()
const ffmpeg =
  process.env.FFMPEG ??
  execFileSync('python', ['-c', 'import imageio_ffmpeg as f; print(f.get_ffmpeg_exe())'], { encoding: 'utf8' }).trim()

// ---------- API helpers (preparation, not recorded) ----------
export async function api(path, init) {
  const res = await fetch(API + path, init)
  if (!res.ok) throw new Error(`${init?.method ?? 'GET'} ${path} → ${res.status} ${await res.text()}`)
  return res.json()
}

export async function createProject(name) {
  return api('/api/projects', {
    method: 'POST',
    headers: { 'content-type': 'application/json' },
    body: JSON.stringify({ name }),
  })
}

export async function uploadAndWait(projectId, file, label) {
  const form = new FormData()
  form.append('file', new Blob([readFileSync(file)]), basename(file))
  form.append('label', label)
  const version = await api(`/api/projects/${projectId}/versions`, { method: 'POST', body: form })
  for (let i = 0; ; i++) {
    const v = await api(`/api/versions/${version.id}`)
    if (v.status === 'Ready') return v
    if (v.status === 'Failed' || i > 120) throw new Error(`${label} did not parse: ${v.status} ${v.error ?? ''}`)
    await new Promise((r) => setTimeout(r, 500))
  }
}

// ---------- Browser + recording session ----------
/** Injected into every page: a drawn cursor with click ripple, and `window.__caption(text)`. */
function overlays() {
  addEventListener('DOMContentLoaded', () => {
    const c = document.createElement('div')
    c.innerHTML =
      '<svg width="22" height="26" viewBox="0 0 22 26"><path d="M2 2 L2 21 L7 16 L11 24 L14 22.5 L10 15 L17 15 Z" fill="#111" stroke="#fff" stroke-width="1.6" stroke-linejoin="round"/></svg>'
    Object.assign(c.style, { position: 'fixed', left: '-40px', top: '-40px', zIndex: 2147483647, pointerEvents: 'none' })
    document.body.append(c)
    addEventListener('mousemove', (e) => {
      c.style.left = e.clientX - 2 + 'px'
      c.style.top = e.clientY - 2 + 'px'
    }, true)
    addEventListener('mousedown', (e) => {
      const r = document.createElement('div')
      Object.assign(r.style, {
        position: 'fixed', left: e.clientX - 14 + 'px', top: e.clientY - 14 + 'px', width: '28px', height: '28px',
        borderRadius: '50%', background: 'rgba(37,99,235,.35)', zIndex: 2147483646, pointerEvents: 'none',
        transition: 'transform .35s ease-out, opacity .35s ease-out',
      })
      document.body.append(r)
      requestAnimationFrame(() => { r.style.transform = 'scale(2)'; r.style.opacity = '0' })
      setTimeout(() => r.remove(), 400)
    }, true)
  })
  window.__caption = (text) => {
    let bar = document.getElementById('__caption')
    if (!bar) {
      bar = document.createElement('div')
      bar.id = '__caption'
      Object.assign(bar.style, {
        position: 'fixed', left: '50%', bottom: '28px', transform: 'translateX(-50%)', maxWidth: '980px',
        padding: '12px 22px', borderRadius: '10px', background: 'rgba(17,24,39,.88)', color: '#fff',
        font: '500 21px/1.35 system-ui, "Segoe UI", sans-serif', textAlign: 'center', zIndex: 2147483645,
        pointerEvents: 'none', boxShadow: '0 6px 24px rgba(0,0,0,.25)', transition: 'opacity .25s',
      })
      document.body.append(bar)
    }
    bar.style.opacity = text ? '1' : '0'
    if (text) bar.textContent = text
  }
}

export async function startSession() {
  rmSync(WORK, { recursive: true, force: true })
  mkdirSync(WORK, { recursive: true })
  const browser = await chromium.launch({
    executablePath: chrome,
    args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--hide-scrollbars'],
  })
  const context = await browser.newContext({ viewport: VIEW, colorScheme: 'light', recordVideo: { dir: WORK, size: VIEW } })
  await context.addInitScript(overlays)
  const page = await context.newPage()
  const t0 = Date.now()
  const now = () => (Date.now() - t0) / 1000
  const fast = [] // [from, to] in seconds: waits to collapse in the output
  const wait = (ms) => page.waitForTimeout(ms)

  async function moveTo(x, y, ms = 450) {
    // Each step is a round trip, and software WebGL makes them slow: keep steps coarse.
    await page.mouse.move(x, y, { steps: Math.max(6, Math.round(ms / 35)) })
  }
  async function point(locator, ms) {
    await locator.scrollIntoViewIfNeeded()
    const b = await locator.boundingBox()
    await moveTo(b.x + b.width / 2, b.y + b.height / 2, ms)
  }
  async function click(locator, ms) {
    await point(locator, ms)
    await wait(120)
    await page.mouse.down()
    await page.mouse.up()
  }
  async function speedUp(fn) {
    const a = now()
    await fn()
    fast.push([a, now()])
  }
  let captionText = ''
  async function caption(text = '') {
    captionText = text
    await page.evaluate((t) => window.__caption?.(t), text)
  }
  /** Re-show the caption after a full page load (the overlay lives in the DOM). */
  async function restoreCaption() {
    await page.evaluate((t) => window.__caption?.(t), captionText)
  }
  async function smoothScroll(top) {
    await page.evaluate((y) => window.scrollTo({ top: y, behavior: 'smooth' }), top)
    await wait(900)
  }
  async function waitForViewer() {
    await page.locator('.viewer-canvas canvas').waitFor({ timeout: 60000 })
    await page.waitForFunction(() => !document.querySelector('.viewer-overlay'), null, { timeout: 120000 })
  }
  async function finish() {
    await context.close() // flushes the video
    await browser.close()
    return join(WORK, readdirSync(WORK).find((f) => f.endsWith('.webm')))
  }

  return { page, now, fast, wait, moveTo, point, click, speedUp, caption, restoreCaption, smoothScroll, waitForViewer, finish }
}

// ---------- Encoding ----------
/** Keeps [start, end], collapses each `fast` segment to ~0.6 s, then applies `tail` (ffmpeg filters). */
export function encode({ video, start, end, fast, out, tail, outputArgs }) {
  const segs = []
  let cursor = start
  for (const [a, b] of fast) {
    if (a > cursor) segs.push([cursor, a, 1])
    segs.push([a, b, Math.max(1, (b - a) / 0.6)])
    cursor = b
  }
  segs.push([cursor, end, 1])
  const filter = [
    ...segs.map(([a, b, s], i) => `[0:v]trim=start=${a.toFixed(3)}:end=${b.toFixed(3)},setpts=(PTS-STARTPTS)/${s.toFixed(3)}[s${i}]`),
    `${segs.map((_, i) => `[s${i}]`).join('')}concat=n=${segs.length}:v=1:a=0,${tail}`,
  ].join(';')
  mkdirSync(dirname(out), { recursive: true })
  execFileSync(ffmpeg, ['-y', '-loglevel', 'error', '-i', video, '-filter_complex', filter, ...outputArgs, out], { stdio: 'inherit' })
  const seconds = segs.reduce((t, [a, b, s]) => t + (b - a) / s, 0)
  console.log(`video: ${video}`)
  console.log(`out:   ${out}  (${(statSync(out).size / 1e6).toFixed(2)} MB, ~${seconds.toFixed(1)} s)`)
}
