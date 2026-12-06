import { useEffect, useRef, useState } from 'react';
import * as THREE from 'three';
import { constrainToPlane, lockedAxis, planeAxes, type RoutingPlane } from './planes';
import { OrbitControls } from 'three/addons/controls/OrbitControls.js';
import { SAMPLE_PIPES, anchorFor, isOccupied, type Pipe, type Route, type Point, type End } from './routing';

type Props = {
  pipes: Pipe[]; routes: Route[]; preview: Point[]; diameter: number; selectedKey: string;
  onSelect: (id: string, end: End) => void;
  onAvailability: (available: boolean) => void;
  drawing: boolean; plane: RoutingPlane; planeAnchor: Point; snap: number; ortho: boolean;
  onHover: (point: Point | null) => void; onPick: (point: Point) => void;
  onCyclePlane: (reverse: boolean) => void; onFinishDrawing: () => void; onCancelDrawing: () => void; onUndoPoint: () => void;
  view: 'iso' | 'top' | 'front'; fitKey: number; showGrid: boolean;
};
const vector = (p: Point) => new THREE.Vector3(...p).multiplyScalar(0.001);
const endpointColor = 0x42dfc4;
function disposeGroup(group: THREE.Group) {
  group.traverse(object => {
    if (object instanceof THREE.Mesh || object instanceof THREE.Line || object instanceof THREE.Sprite) {
      object.geometry?.dispose();
      const materials = Array.isArray(object.material) ? object.material : [object.material];
      materials.forEach(material => { if ('map' in material) material.map?.dispose(); material.dispose(); });
    }
  });
  group.clear();
}
function label(text: string, color = '#91a5bc') {
  const canvas = document.createElement('canvas');
  canvas.width = 640; canvas.height = 96;
  const context = canvas.getContext('2d')!;
  context.font = '500 27px ui-monospace, monospace';
  context.textAlign = 'center'; context.fillStyle = color;
  context.fillText(text, 320, 58);
  const texture = new THREE.CanvasTexture(canvas);
  texture.colorSpace = THREE.SRGBColorSpace;
  const sprite = new THREE.Sprite(new THREE.SpriteMaterial({ map: texture, transparent: true, depthTest: false }));
  sprite.scale.set(3.5, 0.525, 1);
  return sprite;
}
function segment(group: THREE.Group, a: THREE.Vector3, b: THREE.Vector3, radius: number, color: number, opacity = 1) {
  const delta = b.clone().sub(a);
  if (delta.length() < 1e-6) return;
  const mesh = new THREE.Mesh(new THREE.CylinderGeometry(radius, radius, delta.length(), 24),
    new THREE.MeshStandardMaterial({ color, roughness: 0.32, metalness: 0.6, transparent: opacity < 1, opacity }));
  mesh.position.copy(a).add(b).multiplyScalar(0.5);
  mesh.quaternion.setFromUnitVectors(new THREE.Vector3(0, 1, 0), delta.normalize());
  group.add(mesh);
}
function drawRoute(group: THREE.Group, points: Point[], diameter: number, color: number, draft: boolean) {
  const vectors = points.map(vector);
  const radius = Math.max(diameter / 2000, 0.045);
  for (let i = 1; i < vectors.length; i++) segment(group, vectors[i - 1], vectors[i], radius, color, draft ? 0.65 : 1);
  // Schematic collars: not a Revit fitting or fitting-clearance solution.
  vectors.slice(0, -1).forEach((p, i) => {
    const delta = vectors[i + 1].clone().sub(p).normalize().multiplyScalar(Math.max(radius * 1.6, 0.12));
    segment(group, p.clone().sub(delta), p.clone().add(delta), radius * 1.6, color, draft ? 0.8 : 1);
    if (i > 0) {
      const bend = new THREE.Mesh(new THREE.SphereGeometry(radius * 1.35, 20, 16), new THREE.MeshStandardMaterial({ color, metalness: 0.55, roughness: 0.28, transparent: draft, opacity: draft ? 0.85 : 1 }));
      bend.position.copy(p); group.add(bend);
    }
  });
  if (draft) {
    const geometry = new THREE.BufferGeometry().setFromPoints(vectors);
    const line = new THREE.Line(geometry, new THREE.LineDashedMaterial({ color: 0x8ffff0, dashSize: 0.16, gapSize: 0.12, transparent: true, opacity: 0.8, depthTest: false }));
    line.computeLineDistances(); group.add(line);
    vectors.forEach((p, i) => {
      const dot = new THREE.Mesh(new THREE.SphereGeometry(0.07, 16, 12), new THREE.MeshBasicMaterial({ color: 0x98fff0, depthTest: false }));
      dot.position.copy(p); group.add(dot);
      const tag = label(`${String(i + 1).padStart(2, '0')}`, '#6bedda');
      tag.scale.multiplyScalar(0.6); tag.position.copy(p).add(new THREE.Vector3(0, 0, 0.35)); group.add(tag);
    });
  }
}

export default function Viewport(props: Props) {
  const host = useRef<HTMLDivElement>(null);
  const state = useRef<{ renderer: THREE.WebGLRenderer; scene: THREE.Scene; camera: THREE.PerspectiveCamera; controls: OrbitControls; model: THREE.Group; grid: THREE.GridHelper } | null>(null);
  const latest = useRef(props); latest.current = props;
  const [error, setError] = useState(false);
  const [edgeOn, setEdgeOn] = useState(false);
  const pointer = useRef<{ x: number; y: number } | null>(null);
  const updateHover = useRef<(() => void) | null>(null);
  useEffect(() => {
    const container = host.current!;
    let renderer: THREE.WebGLRenderer;
    try { renderer = new THREE.WebGLRenderer({ antialias: true, alpha: false }); }
    catch { setError(true); latest.current.onAvailability(false); return; }
    latest.current.onAvailability(true);
    renderer.setPixelRatio(Math.min(window.devicePixelRatio, 2));
    renderer.outputColorSpace = THREE.SRGBColorSpace;
    renderer.setClearColor(0x101c2b);
    renderer.domElement.setAttribute('aria-label', 'Interactive 3D pipe simulation. Drag to orbit; click an endpoint to select it. Endpoint buttons are also available in the model panel.');
    renderer.domElement.setAttribute('role', 'img');
    container.appendChild(renderer.domElement);
    const scene = new THREE.Scene();
    scene.fog = new THREE.Fog(0x101c2b, 32, 90);
    const camera = new THREE.PerspectiveCamera(40, 1, 0.01, 1000);
    camera.up.set(0, 0, 1); camera.position.set(12, -15, 12);
    const controls = new OrbitControls(camera, renderer.domElement);
    controls.target.set(0, 1.5, 1.4); controls.enableDamping = true; controls.minDistance = 1; controls.maxDistance = 400;
    const ambient = new THREE.HemisphereLight(0xc4e4ff, 0x203442, 2.2); scene.add(ambient);
    const light = new THREE.DirectionalLight(0xffffff, 3.5); light.position.set(4, -6, 12); scene.add(light);
    const rim = new THREE.DirectionalLight(0x45e9cd, 2); rim.position.set(-6, 5, 5); scene.add(rim);
    const grid = new THREE.GridHelper(60, 60, 0x2e465a, 0x1d3042); grid.rotation.x = Math.PI / 2; scene.add(grid);
    const model = new THREE.Group(); scene.add(model);
    state.current = { renderer, scene, camera, controls, model, grid };
    const resize = new ResizeObserver(() => {
      const width = container.clientWidth, height = container.clientHeight;
      renderer.setSize(width, height); camera.aspect = width / Math.max(height, 1); camera.updateProjectionMatrix();
    });
    resize.observe(container);
    const raycaster = new THREE.Raycaster();
    let down = { x: 0, y: 0 };
    const pointOnPlane = (x: number, y: number): Point | null => {
      const current = latest.current;
      const rect = renderer.domElement.getBoundingClientRect();
      raycaster.setFromCamera(new THREE.Vector2((x - rect.left) / rect.width * 2 - 1, -(y - rect.top) / rect.height * 2 + 1), camera);
      const normal = new THREE.Vector3(); normal.setComponent(lockedAxis(current.plane), 1);
      const edge = Math.abs(camera.getWorldDirection(new THREE.Vector3()).dot(normal)) < 0.06 ||
        Math.abs(raycaster.ray.direction.dot(normal)) < 0.06;
      setEdgeOn(edge);
      if (edge) return null;
      const plane = new THREE.Plane().setFromNormalAndCoplanarPoint(normal, vector(current.planeAnchor));
      const hit = raycaster.ray.intersectPlane(plane, new THREE.Vector3());
      if (!hit) return null;
      return constrainToPlane(hit.multiplyScalar(1000).toArray() as Point, current.planeAnchor, current.plane, current.snap, current.ortho);
    };
    updateHover.current = () => {
      if (latest.current.drawing && pointer.current)
        latest.current.onHover(pointOnPlane(pointer.current.x, pointer.current.y));
    };
    const pointerMove = (event: PointerEvent) => {
      pointer.current = { x: event.clientX, y: event.clientY };
      updateHover.current?.();
    };
    const pointerLeave = () => { pointer.current = null; latest.current.onHover(null); };
    const pointerDown = (event: PointerEvent) => {
      down = { x: event.clientX, y: event.clientY };
      controls.enableRotate = !latest.current.drawing || event.altKey;
      if (latest.current.drawing) container.focus({ preventScroll: true });
    };
    const pointerUp = (event: PointerEvent) => {
      if (event.button !== 0 || event.altKey || Math.hypot(event.clientX - down.x, event.clientY - down.y) > 5) return;
      if (latest.current.drawing) {
        const point = pointOnPlane(event.clientX, event.clientY);
        if (point) latest.current.onPick(point);
        return;
      }
      const rect = renderer.domElement.getBoundingClientRect();
      raycaster.setFromCamera(new THREE.Vector2((event.clientX - rect.left) / rect.width * 2 - 1, -(event.clientY - rect.top) / rect.height * 2 + 1), camera);
      const hit = raycaster.intersectObjects(model.children, true).find(h => h.object.userData.endpoint);
      if (hit) { const { id, end } = hit.object.userData.endpoint as { id: string; end: End }; latest.current.onSelect(id, end); }
    };
    renderer.domElement.addEventListener('pointermove', pointerMove);
    renderer.domElement.addEventListener('pointerleave', pointerLeave);
    renderer.domElement.addEventListener('pointerdown', pointerDown, true);
    renderer.domElement.addEventListener('pointerup', pointerUp);
    let frame = 0;
    const animate = () => { frame = requestAnimationFrame(animate); controls.update(); renderer.render(scene, camera); };
    animate();
    return () => {
      cancelAnimationFrame(frame); resize.disconnect(); controls.dispose();
      updateHover.current = null;
      renderer.domElement.removeEventListener('pointermove', pointerMove);
      renderer.domElement.removeEventListener('pointerleave', pointerLeave);
      renderer.domElement.removeEventListener('pointerdown', pointerDown, true); renderer.domElement.removeEventListener('pointerup', pointerUp);
      disposeGroup(model); grid.geometry.dispose();
      (grid.material as THREE.Material).dispose(); renderer.dispose(); renderer.domElement.remove(); state.current = null;
    };
  }, []);

  useEffect(() => {
    const context = state.current; if (!context) return;
    const { model } = context;
    disposeGroup(model);
    for (const pipe of SAMPLE_PIPES) {
      const a = vector(pipe.points[0]), b = vector(pipe.points[1]);
      const selected = props.selectedKey.startsWith(`${pipe.id}:`);
      const r = pipe.diameter / 2000;
      segment(model, a, b, r, selected ? 0xa8bdcf : 0x657f97);
      for (const t of [0.06, 0.94]) {
        const p = a.clone().lerp(b, t), dir = b.clone().sub(a).normalize().multiplyScalar(0.06);
        segment(model, p.clone().sub(dir), p.clone().add(dir), r * 1.6, 0x788fa8);
      }
      const text = label(`${pipe.id}  /  DN${pipe.diameter}`);
      text.position.copy(a).lerp(b, 0.5).add(new THREE.Vector3(0, 0, 0.4)); model.add(text);
    }
    for (const route of props.routes) drawRoute(model, route.points, route.diameter, 0x6da5fa, false);
    if (props.preview.length > 1) drawRoute(model, props.preview, props.diameter, 0x35d9bf, true);
    for (const pipe of props.pipes) {
      for (const end of ['A', 'B'] as End[]) {
        if (pipe.generated && end === 'A') continue;
        const occupied = isOccupied(pipe, end, props.routes);
        const selected = props.selectedKey === `${pipe.id}:${end}`;
        const position = vector(anchorFor(pipe, end));
        const dot = new THREE.Mesh(new THREE.SphereGeometry(selected ? 0.16 : 0.12, 24, 16), new THREE.MeshStandardMaterial({ color: occupied ? 0xd78f61 : endpointColor, emissive: occupied ? 0x301408 : 0x0d6054, emissiveIntensity: selected ? 1 : 0.3, metalness: 0.35, roughness: 0.3 }));
        dot.position.copy(position); dot.userData.endpoint = { id: pipe.id, end }; model.add(dot);
        if (selected) {
          const ring = new THREE.Mesh(new THREE.TorusGeometry(0.28, 0.012, 8, 48), new THREE.MeshBasicMaterial({ color: endpointColor, depthTest: false }));
          ring.position.copy(position); model.add(ring);
          const tag = label(`${end}  ·  ${occupied ? 'CONNECTED' : 'SELECTED'}`, occupied ? '#e7ac7e' : '#63f0d7');
          tag.position.copy(position).add(new THREE.Vector3(0, 0, -0.45)); model.add(tag);
        }
      }
    }
    // Subtle model context: reference supports, not selectable or clash-checked.
    for (const x of [-3.5, -1.5]) {
      segment(model, new THREE.Vector3(x, 0, 0.02), new THREE.Vector3(x, 0, 1.65), 0.025, 0x344a60);
      segment(model, new THREE.Vector3(x - 0.2, 0, 1.65), new THREE.Vector3(x + 0.2, 0, 1.65), 0.025, 0x344a60);
    }
    const datum = label('LEVEL 01   ±0.000', '#526b83'); datum.position.set(-3, -2, 0.1); model.add(datum);
  }, [props.pipes, props.routes, props.preview, props.diameter, props.selectedKey]);

  useEffect(() => {
    const context = state.current; if (!context) return;
    const overlay = new THREE.Group(); context.scene.add(overlay);
    if (props.drawing) {
      const anchor = vector(props.planeAnchor);
      const [u, v] = planeAxes(props.plane);
      const positions: THREE.Vector3[] = [];
      for (let i = -4; i <= 4; i++) {
        for (const flip of [false, true]) {
          const a = anchor.clone(), b = anchor.clone();
          a.setComponent(flip ? v : u, anchor.getComponent(flip ? v : u) + i);
          b.copy(a);
          a.setComponent(flip ? u : v, anchor.getComponent(flip ? u : v) - 4);
          b.setComponent(flip ? u : v, anchor.getComponent(flip ? u : v) + 4);
          positions.push(a, b);
        }
      }
      const colors = { XY: 0x4cddba, XZ: 0x6aaeff, YZ: 0xb49aff };
      const lines = new THREE.LineSegments(new THREE.BufferGeometry().setFromPoints(positions),
        new THREE.LineBasicMaterial({ color: colors[props.plane], transparent: true, opacity: 0.35, depthTest: false }));
      overlay.add(lines);
      const surface = new THREE.Mesh(new THREE.PlaneGeometry(8, 8), new THREE.MeshBasicMaterial({ color: colors[props.plane], side: THREE.DoubleSide, transparent: true, opacity: 0.045, depthWrite: false }));
      surface.quaternion.setFromUnitVectors(new THREE.Vector3(0, 0, 1), new THREE.Vector3().setComponent(lockedAxis(props.plane), 1));
      surface.position.copy(anchor); overlay.add(surface);
    }
    return () => { context.scene.remove(overlay); disposeGroup(overlay); };
  }, [props.drawing, props.plane, props.planeAnchor]);
  useEffect(() => {
    if (state.current) state.current.controls.enableRotate = !props.drawing;
    if (props.drawing) host.current?.focus({ preventScroll: true });
    else setEdgeOn(false);
  }, [props.drawing]);
  useEffect(() => { updateHover.current?.(); }, [props.plane, props.planeAnchor, props.snap, props.ortho]);
  useEffect(() => { if (state.current) state.current.grid.visible = props.showGrid; }, [props.showGrid]);
  useEffect(() => {
    const context = state.current; if (!context) return;
    const points = [...SAMPLE_PIPES.flatMap(p => p.points), ...latest.current.routes.flatMap(r => r.points), ...latest.current.preview];
    const box = new THREE.Box3().setFromPoints(points.map(vector));
    const center = box.getCenter(new THREE.Vector3());
    const d = Math.max(box.getSize(new THREE.Vector3()).length() * 1.4, 12);
    const direction = props.view === 'top' ? new THREE.Vector3(0, -0.001, 1) : props.view === 'front' ? new THREE.Vector3(0, -1, 0.001) : new THREE.Vector3(1, -1.4, 1.1).normalize();
    context.camera.position.copy(center).add(direction.multiplyScalar(d));
    context.controls.target.copy(center); context.controls.update();
  }, [props.view, props.fitKey]);
  return <div className={`viewport ${props.drawing ? 'is-drawing' : ''}`} ref={host} data-testid="viewport" tabIndex={0} role="region" aria-label="Interactive routing viewport" aria-describedby={props.drawing ? 'drawing-shortcuts' : undefined} onKeyDown={event => {
    if (!props.drawing || event.ctrlKey || event.metaKey || event.altKey) return;
    if (!['Tab', 'Enter', 'Escape', 'Backspace'].includes(event.key)) return;
    event.preventDefault(); event.stopPropagation();
    if (event.repeat) return;
    if (event.key === 'Tab') props.onCyclePlane(event.shiftKey);
    if (event.key === 'Enter') props.onFinishDrawing();
    if (event.key === 'Escape') props.onCancelDrawing();
    if (event.key === 'Backspace') props.onUndoPoint();
  }}>{props.drawing && edgeOn && <div className="plane-edge-warning" role="status">Plane is edge-on. Alt-drag to orbit, or choose Isometric.</div>}{error && <div className="webgl-error"><strong>3D rendering is unavailable</strong><p>Enable WebGL in your browser. You can still select endpoints, edit coordinates, validate and simulate routes using the side panels.</p></div>}</div>;
}
