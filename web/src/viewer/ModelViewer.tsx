import { useQuery } from '@tanstack/react-query'
import { useEffect, useRef, useState } from 'react'
import { api } from '../api/client'
import type { ChangeType } from '../api/types'
import { DiffScene, type Category, type ViewerColors } from './DiffScene'
import { loadIfc, type LoadedModel } from './loadIfc'

interface Props {
  diffId: string
  fromVersionId: string
  toVersionId: string
  selected: string | null
  onPick: (globalId: string) => void
}

async function fetchModel(versionId: string, alignTo?: LoadedModel): Promise<LoadedModel> {
  const res = await fetch(api.versionFileUrl(versionId))
  if (!res.ok) throw new Error(`Could not download the IFC file (${res.status}).`)
  return loadIfc(new Uint8Array(await res.arrayBuffer()), alignTo?.origin)
}

/** Reads the colour tokens from CSS so the viewer follows the light/dark theme. */
function themeColors(): ViewerColors {
  const css = getComputedStyle(document.documentElement)
  const v = (name: string) => css.getPropertyValue(name).trim()
  return {
    added: v('--added'),
    removed: v('--removed'),
    modified: v('--modified'),
    unchanged: v('--muted'),
    selected: v('--accent'),
    background: v('--surface-2'),
  }
}

const categoryOf: Record<ChangeType, Category> = { Added: 'added', Removed: 'removed', Modified: 'modified' }

/**
 * 3D view of a diff: v2 coloured by change type, elements removed since v1 shown as a red ghost.
 * Both IFC files are parsed in the browser with web-ifc (WASM).
 */
export default function ModelViewer({ diffId, fromVersionId, toVersionId, selected, onPick }: Props) {
  const host = useRef<HTMLDivElement>(null)
  const sceneRef = useRef<DiffScene | null>(null)
  const pickRef = useRef(onPick)
  const [showUnchanged, setShowUnchanged] = useState(true)
  const [ready, setReady] = useState(false)
  const [drawn, setDrawn] = useState<ReadonlySet<string>>(new Set())

  useEffect(() => {
    pickRef.current = onPick
  })

  const changes = useQuery({ queryKey: ['changes', diffId], queryFn: () => api.getChanges(diffId), staleTime: Infinity })
  const after = useQuery({ queryKey: ['ifc', toVersionId], queryFn: () => fetchModel(toVersionId), staleTime: Infinity, gcTime: 60_000 })
  const before = useQuery({
    queryKey: ['ifc', fromVersionId, 'aligned-to', toVersionId],
    queryFn: () => fetchModel(fromVersionId, after.data),
    enabled: !!after.data,
    staleTime: Infinity,
    gcTime: 60_000,
  })

  // Build the scene once everything is loaded.
  useEffect(() => {
    if (!host.current || !changes.data || !after.data || !before.data) return
    const types = new Map(changes.data.map((c) => [c.globalId, c.changeType]))
    const scene = new DiffScene(host.current, themeColors(), (g) => pickRef.current(g))

    scene.addElements(after.data.elements, (g) => {
      const t = types.get(g)
      return t ? categoryOf[t] : 'unchanged'
    })
    scene.addElements(before.data.elements, (g) => (types.get(g) === 'Removed' ? 'removed' : null))
    scene.fitAll()
    sceneRef.current = scene
    setDrawn(new Set([...after.data.elements.keys(), ...before.data.elements.keys()]))
    setReady(true)

    const media = window.matchMedia('(prefers-color-scheme: dark)')
    const onTheme = () => scene.setColors(themeColors())
    media.addEventListener('change', onTheme)
    return () => {
      media.removeEventListener('change', onTheme)
      scene.dispose()
      sceneRef.current = null
      setReady(false)
    }
  }, [changes.data, after.data, before.data])

  useEffect(() => {
    if (ready) sceneRef.current?.setUnchangedVisible(showUnchanged)
  }, [ready, showUnchanged])

  useEffect(() => {
    if (ready) sceneRef.current?.select(selected, true)
  }, [ready, selected])

  const error = changes.error ?? after.error ?? before.error
  const loading = !ready && !error
  const notInModel = ready && !!selected && !drawn.has(selected)

  return (
    <section className="viewer" aria-label="3D view">
      <div className="viewer-toolbar">
        <span className="legend">
          <span className="dot dot-added" /> added <span className="dot dot-modified" /> modified{' '}
          <span className="dot dot-removed" /> removed (ghost from v1) <span className="dot dot-selected" /> selected
        </span>
        <label className="toggle">
          <input type="checkbox" checked={showUnchanged} onChange={(e) => setShowUnchanged(e.target.checked)} />
          Unchanged
        </label>
        <button type="button" onClick={() => sceneRef.current?.fitAll()} disabled={!ready}>
          Fit
        </button>
      </div>
      <div ref={host} className="viewer-canvas">
        {loading && (
          <div className="viewer-overlay">
            <span className="spinner" aria-hidden="true" /> {after.data ? 'Loading v1…' : 'Loading v2 and building geometry…'}
          </div>
        )}
        {error && (
          <div className="viewer-overlay error" role="alert">
            {error instanceof Error ? error.message : String(error)}
          </div>
        )}
        {notInModel && <div className="viewer-note">This element has no 3D geometry.</div>}
      </div>
      <p className="viewer-hint muted small">Drag to orbit · right-drag to pan · scroll to zoom · click a coloured element to inspect it</p>
    </section>
  )
}
