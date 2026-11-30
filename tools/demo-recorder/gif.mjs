// Records docs/demo.gif (~20 s): upload v2 next to v1 → live parse status (SignalR) → compare →
// summary cards + colour-coded 3D → filter "Modified" → pick a door → 3D zooms to it and the
// before/after panel shows the changed fire rating. See README.md for how to run it.

import { join } from 'node:path'
import { createProject, encode, root, startSession, uploadAndWait, V1, V2, VIEW, WEB } from './lib.mjs'

// Preparation (not recorded): a fresh project with v1 already parsed.
const project = await createProject('Office building (LargeBuilding sample)')
await uploadAndWait(project.id, V1, 'v1')
console.log('project ready:', project.id)

const { page, now, fast, wait, moveTo, point, click, speedUp, smoothScroll, waitForViewer, finish } = await startSession()

// Scene 1: project page with v1 ready; add v2.
await page.goto(`${WEB}/projects/${project.id}`)
await page.getByText('● live').waitFor()
await page.getByRole('cell', { name: 'v1', exact: true }).waitFor()
const start = now() // drop the blank page load
await moveTo(200, 300, 300)
await wait(500)
await point(page.getByLabel('IFC file'))
await page.getByLabel('IFC file').setInputFiles(V2)
await wait(500)
await click(page.getByLabel('Version label'), 350)
await page.keyboard.type('v2', { delay: 120 })
await wait(250)
await click(page.getByRole('button', { name: 'Upload' }), 400)

// Scene 2: live progress until v2 is Ready and the compare form appears.
await page.getByRole('cell', { name: 'v2', exact: true }).waitFor()
await moveTo(700, 560, 500)
await speedUp(() => page.waitForFunction(() => document.querySelectorAll('select option').length >= 4, null, { timeout: 120000 }))
await wait(1100)

// Scene 3: compare → cards and the 3D view; zoom in and orbit out and back
// (so the later zoom-to-element uses the default view direction).
await click(page.getByRole('button', { name: 'Compare versions' }), 500)
await speedUp(async () => {
  await page.locator('.cards').waitFor({ timeout: 60000 })
  await waitForViewer()
})
await wait(700)
const cb = await page.locator('.viewer-canvas canvas').boundingBox()
const cx = cb.x + cb.width / 2
const cy = cb.y + cb.height / 2
await moveTo(cx, cy + 40, 500)
for (let i = 0; i < 8; i++) {
  await page.mouse.wheel(0, -120)
  await wait(40)
}
await wait(300)
await page.mouse.down()
await moveTo(cx + 170, cy + 10, 700)
await moveTo(cx, cy + 40, 700)
await page.mouse.up()
await wait(500)

// Scene 4: filter to Modified, pick a door, back up to the 3D view + before/after panel.
await click(page.locator('.card-modified'), 600)
await wait(500)
await smoothScroll(await page.evaluate(() => document.querySelector('.filters').getBoundingClientRect().top + scrollY - 140))
await click(page.locator('.diff-table tbody tr').first(), 500)
await page.locator('.panel').waitFor()
await wait(900)
await smoothScroll(0)
await point(page.locator('.panel tbody tr').first(), 600)
await wait(2500)
const end = now()

encode({
  video: await finish(),
  start,
  end,
  fast,
  out: join(root, 'docs/demo.gif'),
  tail: `fps=10,scale=${Math.round(VIEW.width * 0.75)}:-1:flags=lanczos,split[a][b];[a]palettegen=max_colors=128:stats_mode=diff[p];[b][p]paletteuse=dither=bayer:bayer_scale=4:diff_mode=rectangle`,
  outputArgs: ['-loop', '0'],
})
