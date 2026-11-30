import * as THREE from 'three'
import { OrbitControls } from 'three/addons/controls/OrbitControls.js'
import type { BakedMesh } from './geometry'

export type Category = 'added' | 'removed' | 'modified' | 'unchanged'

export interface ViewerColors {
  added: string
  removed: string
  modified: string
  unchanged: string
  selected: string
  background: string
}

/**
 * A small three.js scene for one diff: v2 elements coloured by change type, removed v1 elements as a red ghost.
 * Renders on demand (camera moves, selection, resize) instead of every frame.
 */
export class DiffScene {
  private readonly renderer: THREE.WebGLRenderer
  private readonly scene = new THREE.Scene()
  private readonly camera = new THREE.PerspectiveCamera(45, 1, 0.05, 5000)
  private readonly controls: OrbitControls
  private readonly resize: ResizeObserver
  private readonly meshes = new Map<string, THREE.Mesh[]>()
  private readonly categories = new Map<string, Category>()
  private readonly materials: Record<Category | 'selected', THREE.MeshLambertMaterial>
  private selected: string | null = null
  private down: { x: number; y: number } | null = null
  private frame = 0
  private readonly container: HTMLElement
  private readonly onPick: (globalId: string) => void

  constructor(container: HTMLElement, colors: ViewerColors, onPick: (globalId: string) => void) {
    this.container = container
    this.onPick = onPick
    this.renderer = new THREE.WebGLRenderer({ antialias: true })
    this.renderer.setPixelRatio(Math.min(window.devicePixelRatio, 2))
    container.appendChild(this.renderer.domElement)

    this.materials = {
      added: new THREE.MeshLambertMaterial(),
      modified: new THREE.MeshLambertMaterial(),
      removed: new THREE.MeshLambertMaterial({ transparent: true, opacity: 0.45, depthWrite: false }),
      unchanged: new THREE.MeshLambertMaterial({ transparent: true, opacity: 0.16, depthWrite: false }),
      selected: new THREE.MeshLambertMaterial({ emissiveIntensity: 0.35 }),
    }
    this.setColors(colors)

    this.scene.add(new THREE.HemisphereLight(0xffffff, 0x8899aa, 2.2))
    const sun = new THREE.DirectionalLight(0xffffff, 1.6)
    sun.position.set(30, 60, 20)
    this.scene.add(sun)

    this.controls = new OrbitControls(this.camera, this.renderer.domElement)
    this.controls.addEventListener('change', () => this.render())

    const canvas = this.renderer.domElement
    canvas.addEventListener('pointerdown', (e) => (this.down = { x: e.clientX, y: e.clientY }))
    canvas.addEventListener('pointerup', (e) => this.handleClick(e))

    this.resize = new ResizeObserver(() => this.updateSize())
    this.resize.observe(container)
    this.updateSize()
  }

  setColors(colors: ViewerColors) {
    this.materials.added.color.set(colors.added)
    this.materials.modified.color.set(colors.modified)
    this.materials.removed.color.set(colors.removed)
    this.materials.unchanged.color.set(colors.unchanged)
    this.materials.selected.color.set(colors.selected)
    this.materials.selected.emissive.set(colors.selected)
    this.scene.background = new THREE.Color(colors.background)
    this.render()
  }

  /** Adds element meshes; `categoryOf` returns null for elements that should not be drawn. */
  addElements(elements: Map<string, BakedMesh[]>, categoryOf: (globalId: string) => Category | null) {
    for (const [globalId, parts] of elements) {
      const category = categoryOf(globalId)
      if (!category) continue
      this.categories.set(globalId, category)
      const list = this.meshes.get(globalId) ?? []
      for (const part of parts) {
        const geometry = new THREE.BufferGeometry()
        geometry.setAttribute('position', new THREE.BufferAttribute(part.positions, 3))
        geometry.setAttribute('normal', new THREE.BufferAttribute(part.normals, 3))
        geometry.setIndex(new THREE.BufferAttribute(part.indices, 1))
        const mesh = new THREE.Mesh(geometry, this.materials[category])
        mesh.userData.globalId = globalId
        // Draw ghosts after solids so transparency blends over them.
        mesh.renderOrder = category === 'unchanged' || category === 'removed' ? 1 : 0
        this.scene.add(mesh)
        list.push(mesh)
      }
      this.meshes.set(globalId, list)
    }
    this.render()
  }

  setUnchangedVisible(visible: boolean) {
    for (const [globalId, list] of this.meshes) {
      if (this.categories.get(globalId) === 'unchanged') list.forEach((m) => (m.visible = visible))
    }
    this.render()
  }

  /** Highlights one element (or none) and, if asked, flies the camera to it. */
  select(globalId: string | null, zoom: boolean) {
    if (this.selected) this.restore(this.selected)
    this.selected = globalId && this.meshes.has(globalId) ? globalId : null
    if (this.selected) {
      for (const m of this.meshes.get(this.selected)!) {
        m.material = this.materials.selected
        m.visible = true
        m.renderOrder = 2
      }
      if (zoom) this.frame3d(this.meshes.get(this.selected)!, 2.2)
    }
    this.render()
  }

  /** Frames the whole model (changed and unchanged elements). */
  fitAll() {
    this.frame3d([...this.meshes.values()].flat(), 1.1, true)
  }

  dispose() {
    this.resize.disconnect()
    cancelAnimationFrame(this.frame)
    this.controls.dispose()
    for (const list of this.meshes.values()) list.forEach((m) => m.geometry.dispose())
    Object.values(this.materials).forEach((m) => m.dispose())
    this.renderer.dispose()
    this.renderer.domElement.remove()
  }

  private restore(globalId: string) {
    const category = this.categories.get(globalId)!
    for (const m of this.meshes.get(globalId) ?? []) {
      m.material = this.materials[category]
      m.renderOrder = category === 'unchanged' || category === 'removed' ? 1 : 0
    }
  }

  private frame3d(meshes: THREE.Mesh[], padding: number, resetDirection = false) {
    if (meshes.length === 0) return
    const box = new THREE.Box3()
    meshes.forEach((m) => box.expandByObject(m))
    const center = box.getCenter(new THREE.Vector3())
    const radius = Math.max(box.getSize(new THREE.Vector3()).length() / 2, 0.5)
    const distance = (radius * padding) / Math.sin(THREE.MathUtils.degToRad(this.camera.fov / 2))

    const direction = resetDirection
      ? new THREE.Vector3(1, 0.8, 1).normalize()
      : this.camera.position.clone().sub(this.controls.target).normalize()
    if (direction.lengthSq() === 0) direction.set(1, 0.8, 1).normalize()

    this.controls.target.copy(center)
    this.camera.position.copy(center).addScaledVector(direction, distance)
    this.camera.near = Math.max(distance / 1000, 0.01)
    this.camera.far = distance * 100
    this.camera.updateProjectionMatrix()
    this.controls.update()
  }

  private handleClick(e: PointerEvent) {
    const start = this.down
    this.down = null
    if (!start || Math.hypot(e.clientX - start.x, e.clientY - start.y) > 4) return // it was a drag

    const rect = this.renderer.domElement.getBoundingClientRect()
    const pointer = new THREE.Vector2(((e.clientX - rect.left) / rect.width) * 2 - 1, -((e.clientY - rect.top) / rect.height) * 2 + 1)
    const raycaster = new THREE.Raycaster()
    raycaster.setFromCamera(pointer, this.camera)
    const candidates = [...this.meshes.values()].flat().filter((m) => m.visible)

    // Skip unchanged ghosts: only changed elements are selectable (they are the ones in the table).
    const hit = raycaster
      .intersectObjects(candidates, false)
      .find((h) => this.categories.get(h.object.userData.globalId as string) !== 'unchanged')
    if (hit) this.onPick(hit.object.userData.globalId as string)
  }

  private updateSize() {
    const { clientWidth: w, clientHeight: h } = this.container
    if (w === 0 || h === 0) return
    this.renderer.setSize(w, h, false)
    this.camera.aspect = w / h
    this.camera.updateProjectionMatrix()
    this.render()
  }

  private render() {
    cancelAnimationFrame(this.frame)
    this.frame = requestAnimationFrame(() => this.renderer.render(this.scene, this.camera))
  }
}
