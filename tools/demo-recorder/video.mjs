// Records docs/demo.mp4 (~2 min, 1280×800, captioned, silent): the full walk-through.
// Upload v1 + v2 with live status → compare → 3D tour → class filter → added / removed /
// modified (move + property change) → search → export → API docs. See README.md.

import { join } from 'node:path'
import { createProject, encode, root, startSession, V1, V2, API, WEB } from './lib.mjs'

const STACK = [
  '.NET 10 · ASP.NET Core Minimal API · EF Core + PostgreSQL',
  'BackgroundService + Channel · SignalR · xBIM (IFC parsing)',
  'React 19 + TypeScript + Vite · three.js + web-ifc',
  'xUnit + Vitest · Docker Compose · GitHub Actions',
]

function card(title, lines, foot = '') {
  return `<!doctype html><html><body style="margin:0;height:100vh;display:grid;place-items:center;background:#0f172a;color:#e2e8f0;font-family:system-ui,'Segoe UI',sans-serif">
  <div style="text-align:center;max-width:1000px">
    <div style="font-size:64px;font-weight:700;color:#fff;letter-spacing:-1px">${title}</div>
    ${lines.map((l, i) => `<div style="font-size:${i === 0 ? 30 : 22}px;margin-top:${i === 0 ? 18 : 10}px;${i === 0 ? 'color:#cbd5e1' : 'color:#94a3b8'}">${l}</div>`).join('')}
    ${foot ? `<div style="margin-top:44px;font-size:24px;color:#60a5fa">${foot}</div>` : ''}
  </div></body></html>`
}

// Preparation (not recorded): an empty project; both versions are uploaded on camera.
const project = await createProject('Office building (LargeBuilding sample)')
console.log('project:', project.id)

const s = await startSession()
const { page, now, wait, moveTo, point, click, speedUp, caption, restoreCaption, smoothScroll, waitForViewer } = s
const step = async (text, ms = 2200) => {
  await caption(text)
  await wait(ms)
}

// 0. Title card.
await page.setContent(
  card('IfcDelta', ['A “git diff” for building models', 'Upload two versions of an IFC model and see exactly what was added, removed or changed.'], STACK.join('<br>')),
)
const start = now()
await wait(6000)

// 1. Upload v1 and v2, with live status over SignalR.
await speedUp(async () => {
  await page.goto(`${WEB}/projects/${project.id}`)
  await page.getByText('● live').waitFor()
})
await moveTo(240, 320, 300)
await step('A project holds versions of one IFC model. Upload the first version…', 2000)
async function upload(file, label) {
  await point(page.getByLabel('IFC file'))
  await page.getByLabel('IFC file').setInputFiles(file)
  await wait(500)
  await click(page.getByLabel('Version label'), 350)
  await page.keyboard.type(label, { delay: 120 })
  await wait(250)
  await click(page.getByRole('button', { name: 'Upload' }), 400)
  await page.getByRole('cell', { name: label, exact: true }).waitFor()
  await moveTo(700, 560, 450)
}
await upload(V1, 'v1')
await caption('Parsing runs in a background worker (xBIM). Status is pushed live over SignalR.')
await speedUp(() => page.locator('tbody tr', { hasText: 'v1' }).getByText('Ready').waitFor({ timeout: 120000 }))
await wait(2600)
await step('…then the next version of the same model.', 1500)
await upload(V2, 'v2')
await speedUp(() => page.getByRole('button', { name: 'Compare versions' }).waitFor({ timeout: 120000 }))
await wait(1200)

// 2. Compare.
await step('Pick two versions and compare them.', 1500)
await click(page.getByRole('button', { name: 'Compare versions' }), 500)
await speedUp(async () => {
  await page.locator('.cards').waitFor({ timeout: 60000 })
  await waitForViewer()
})
await step('Elements are matched by their IFC GlobalId: 1 added, 4 removed, 9 modified, 102 unchanged.', 3500)

// 3. 3D tour.
const cb = await page.locator('.viewer-canvas canvas').boundingBox()
const cx = cb.x + cb.width / 2
const cy = cb.y + cb.height / 2
await caption('Geometry is built in the browser (web-ifc + three.js), coloured by change type.')
await moveTo(cx, cy + 40, 500)
for (let i = 0; i < 8; i++) {
  await page.mouse.wheel(0, -120)
  await wait(50)
}
await wait(600)
await page.mouse.down()
await moveTo(cx + 200, cy + 20, 1200)
await moveTo(cx - 120, cy + 40, 1500)
await moveTo(cx, cy + 40, 800)
await page.mouse.up()
await wait(800)
await step('Removed elements stay visible as a red ghost from v1.', 3000)
await caption('Hide the unchanged elements to see only what changed.')
await click(page.getByLabel('Unchanged'), 600)
await wait(2600)
await click(page.getByLabel('Unchanged'), 500)
await wait(1200)

// 4. Class breakdown + filters in the URL.
await smoothScroll(await page.evaluate(() => document.querySelector('.breakdown').getBoundingClientRect().top + scrollY - 260))
await step('Changes per IFC class. Click a class to filter the table.', 1800)
await click(page.locator('.breakdown button', { hasText: 'Window' }), 500)
await wait(1200)
await step('Every filter is kept in the URL, so a filtered view can be bookmarked or shared.', 3000)
await click(page.locator('.breakdown button', { hasText: 'Window' }), 500)
await wait(600)

// 5. Element detail: added, removed, moved, property change.
async function inspect(cardClass, rowText, text, hold = 3200) {
  await smoothScroll(0)
  await click(page.locator(cardClass), 500)
  await wait(500)
  await smoothScroll(await page.evaluate(() => document.querySelector('.filters').getBoundingClientRect().top + scrollY - 140))
  const row = rowText ? page.locator('.diff-table tbody tr', { hasText: rowText }).first() : page.locator('.diff-table tbody tr').first()
  await click(row, 500)
  await page.locator('.panel').waitFor()
  await wait(700)
  await smoothScroll(0)
  await caption(text)
  await point(page.locator('.panel'), 500)
  await wait(hold)
}
await caption('Click a row: the 3D view zooms to the element and the panel shows the details.')
await wait(1200)
await inspect('.card-added', null, 'Added in v2: a new partition wall. The selected element turns blue.')
await inspect('.card-removed', null, 'Removed in v2: this tree exists only in v1, so it is drawn from the v1 model.')
await inspect('.card-modified', 'moved 1.20 m', 'Moves are detected from the placement origin (1 mm tolerance): this desk moved 1.20 m.', 3800)
await inspect('.card-modified', 'FireRating', 'Property changes are shown before and after, side by side.', 2800)
await caption('Untick “Only changed” to see every property of the element.')
await click(page.getByLabel('Only changed'), 500)
await wait(1500)
await page.locator('.panel').hover()
await page.mouse.wheel(0, 300)
await wait(1800)

// 6. Search + export.
await page.locator('.panel button').first().click() // close the panel
await smoothScroll(await page.evaluate(() => document.querySelector('.filters').getBoundingClientRect().top + scrollY - 140))
await caption('Search by element name or GlobalId…')
await click(page.locator('.card-modified'), 400) // clear the Modified filter
await click(page.getByLabel('Search name or GlobalId'), 400)
await page.keyboard.type('Outside wall', { delay: 90 })
await wait(2200)
await smoothScroll(0)
await caption('…and export the whole diff as CSV or JSON.')
await point(page.getByRole('link', { name: 'Export CSV' }), 600)
await wait(900)
await point(page.getByRole('link', { name: 'Export JSON' }), 400)
await wait(1500)

// 7. API docs.
await page.goto(`${API}/scalar`)
await page.waitForLoadState('networkidle')
await caption('Everything the UI does is a documented REST API (OpenAPI + Scalar).')
await restoreCaption()
await moveTo(640, 400, 400)
await wait(1500)
await page.mouse.wheel(0, 500)
await wait(2500)

// 8. End card.
await page.setContent(
  card('IfcDelta', ['Open source · MIT', 'Sample model: bim-whale LargeBuilding (MIT licence)'], 'github.com/storm-work/IfcDelta'),
)
await wait(5000)
const end = now()

encode({
  video: await s.finish(),
  start,
  end,
  fast: s.fast,
  out: join(root, 'docs/demo.mp4'),
  tail: 'fps=25,format=yuv420p',
  outputArgs: ['-c:v', 'libx264', '-preset', 'slow', '-crf', '20', '-movflags', '+faststart'],
})
