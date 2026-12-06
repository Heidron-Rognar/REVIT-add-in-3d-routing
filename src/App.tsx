import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { ArrowDown, ArrowUp, ArrowLeft, ArrowRight, Box, Check, CheckCircle2, ChevronDown, ChevronRight, CircleDot, CornerUpRight, Download, Expand, Eye, EyeOff, GitBranch, Grid2X2, HelpCircle, Layers, LockKeyhole, MousePointer2, Move3d, Plus, RotateCcw, Route as RouteIcon, Undo2, X, AlertTriangle } from 'lucide-react';
import Viewport from './Viewport';
import { cyclePlane, type RoutingPlane } from './planes';
import { DEFAULT_OFFSETS, SAMPLE_PIPES, add, allPipes, anchorFor, formatOffsets, isOccupied, keyFor, parseOffsets, previewRoute, straightOffsets, subtract, type End, type Point, type Route } from './routing';

const mm = (n: number) => n.toLocaleString('en-US', { maximumFractionDigits: 1 });
const m = (n: number) => (n / 1000).toFixed(2);
export default function App() {
  const [routes, setRoutes] = useState<Route[]>([]);
  const [selectedKey, setSelectedKey] = useState('P-001:B');
  const [draft, setDraft] = useState(DEFAULT_OFFSETS);
  const [drawPoints, setDrawPoints] = useState<Point[] | null>(null);
  const [hoverPoint, setHoverPoint] = useState<Point | null>(null);
  const [routingPlane, setRoutingPlane] = useState<RoutingPlane>('XY');
  const [ortho, setOrtho] = useState(true);
  const [snap, setSnap] = useState(250);
  const savedDraft = useRef(DEFAULT_OFFSETS);
  const savedPreview = useRef(true);
  const [editor, setEditor] = useState<'xyz' | 'steps'>('xyz');
  const [step, setStep] = useState('1500');
  const [view, setView] = useState<'iso' | 'top' | 'front'>('iso');
  const [fitKey, setFitKey] = useState(0);
  const [hasRenderer, setHasRenderer] = useState(true);
  const [showGrid, setShowGrid] = useState(true);
  const [showPreview, setShowPreview] = useState(true);
  const [leftTab, setLeftTab] = useState<'model' | 'activity'>('model');
  const [modal, setModal] = useState<'help' | 'reset' | null>(null);
  const [notice, setNotice] = useState('Sample project loaded. Select an open endpoint to get started.');
  const sequence = useRef(1);
  const modalClose = useRef<HTMLButtonElement>(null);
  const modalReturnFocus = useRef<HTMLElement | null>(null);
  const pipes = useMemo(() => allPipes(routes), [routes]);
  const [pipeId, endText] = selectedKey.split(':');
  const end = endText as End;
  const pipe = pipes.find(p => p.id === pipeId) ?? SAMPLE_PIPES[0];
  const anchor = anchorFor(pipe, end);
  const occupied = isOccupied(pipe, end, routes);
  const result = useMemo(() => {
    try { return { value: previewRoute(pipe, end, draft, routes), error: '' }; }
    catch (error) { return { value: null, error: error instanceof Error ? error.message : 'Invalid route.' }; }
  }, [pipe, end, draft, routes]);
  const preview = useMemo(() => drawPoints
    ? hoverPoint ? [...drawPoints, hoverPoint] : drawPoints
    : showPreview && result.value ? result.value.points : [], [showPreview, result, drawPoints, hoverPoint]);
  const planeAnchor = drawPoints?.[drawPoints.length - 1] ?? anchor;
  const updateHover = useCallback((point: Point | null) => setHoverPoint(previous => {
    if (previous === point || (previous && point && previous.every((v, i) => v === point[i]))) return previous;
    return point;
  }), []);
  function beginDrawing() {
    if (occupied || !hasRenderer) return;
    savedDraft.current = draft; savedPreview.current = showPreview;
    setDrawPoints([[...anchor]]); setHoverPoint(null); setRoutingPlane('XY');
    setDraft('0, 0, 0'); setShowPreview(true);
    setNotice('Click to place route points. Tab changes plane at the last point; Enter finishes; Esc restores your previous draft.');
  }
  function pickDrawPoint(point: Point) {
    if (!drawPoints) return;
    const points = [...drawPoints, point];
    const offsets = formatOffsets(points.map(p => subtract(p, anchor)));
    try {
      previewRoute(pipe, end, offsets, routes);
      setDrawPoints(points); setDraft(offsets); setHoverPoint(null);
    } catch (error) { setNotice(error instanceof Error ? error.message : 'Cannot place this point.'); }
  }
  function finishDrawing() {
    if (!drawPoints) return;
    if (drawPoints.length < 2) { setNotice('Click at least one point after the source, or press Esc to cancel.'); return; }
    setDrawPoints(null); setHoverPoint(null);
    setNotice('Drawing finished. Review the clicked route, then create the simulated route.');
  }
  function cancelDrawing() {
    setDrawPoints(null); setHoverPoint(null); setDraft(savedDraft.current); setShowPreview(savedPreview.current);
    setNotice('Drawing cancelled. Your previous draft was restored; no simulated routes were changed.');
  }
  function undoDrawPoint() {
    if (!drawPoints || drawPoints.length < 2) return;
    const points = drawPoints.slice(0, -1);
    setDrawPoints(points); setDraft(formatOffsets(points.map(p => subtract(p, anchor)))); setHoverPoint(null);
  }
  const committedLength = routes.reduce((total, route) => total + route.points.slice(1).reduce((sum, p, i) => sum + Math.hypot(...subtract(p, route.points[i])), 0), 0);

  const select = (id: string, selectedEnd: End) => {
    const selected = pipes.find(p => p.id === id);
    if (!selected) return;
    setDrawPoints(null); setHoverPoint(null);
    setSelectedKey(keyFor(id, selectedEnd));
    setDraft(straightOffsets(selected, selectedEnd));
    setShowPreview(true);
    setNotice(isOccupied(selected, selectedEnd, routes)
      ? `${id} · End ${selectedEnd} is already connected. Choose an open endpoint.`
      : `${id} · End ${selectedEnd} selected. Route starts at this connector's exact position.`);
  };
  const undo = useCallback(() => {
    const last = routes[routes.length - 1]; if (!last) return;
    setDrawPoints(null); setHoverPoint(null);
    setRoutes(routes.slice(0, -1));
    setSelectedKey(last.sourceKey);
    setDraft(formatOffsets(last.points.map(p => subtract(p, last.points[0]))));
    setNotice(`${last.id} undone. The source endpoint is open again; its route has been restored as a draft.`);
  }, [routes]);
  useEffect(() => {
    const handler = (event: KeyboardEvent) => {
      const target = event.target as HTMLElement | null;
      if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'z' && !target?.closest('input, textarea, [contenteditable="true"]') && !modal) {
        event.preventDefault(); undo();
      }
      if (event.key === 'Escape') setModal(null);
    };
    window.addEventListener('keydown', handler); return () => window.removeEventListener('keydown', handler);
  }, [undo, modal]);
  useEffect(() => {
    if (!modal) return;
    modalReturnFocus.current = document.activeElement as HTMLElement;
    modalClose.current?.focus();
    return () => modalReturnFocus.current?.focus();
  }, [modal]);

  function createRoute() {
    if (!result.value || drawPoints) return;
    const id = `R-${String(sequence.current++).padStart(3, '0')}`;
    const route: Route = { id, sourceKey: selectedKey, points: result.value.points.map(p => [...p]), diameter: pipe.diameter,
      type: pipe.type, system: pipe.system, level: pipe.level, startFitting: result.value.startFitting };
    const next = [...routes, route];
    const nextPipe = allPipes(next).find(p => p.id === id)!;
    setRoutes(next); setSelectedKey(keyFor(id, 'B')); setDraft(straightOffsets(nextPipe, 'B')); setShowPreview(false);
    setNotice(`${id} created in the simulator. Its free end is selected for another extension. No Revit model was changed.`);
  }
  function preset(kind: 'straight' | 'turn' | 'riser') {
    setDrawPoints(null); setHoverPoint(null);
    if (kind === 'straight') setDraft(straightOffsets(pipe, end));
    else if (kind === 'turn') setDraft('0, 0, 0\n0, 3000, 0\n2500, 3000, 0');
    else setDraft(DEFAULT_OFFSETS);
    setShowPreview(true);
  }
  function appendStep(axis: number, sign: number) {
    try {
      const size = Number(step);
      if (!Number.isFinite(size) || size < 3 || size > 100000) throw new Error('Step length must be between 3 and 100,000 mm.');
      const offsets = draft.trim() === '0, 0, 0' ? [[0, 0, 0] as Point] : parseOffsets(draft);
      if (offsets.length >= 200) throw new Error('The demo supports up to 200 route points.');
      const delta: Point = [0, 0, 0]; delta[axis] = sign * size;
      setDrawPoints(null); setHoverPoint(null);
      setDraft(formatOffsets([...offsets, add(offsets[offsets.length - 1], delta)])); setShowPreview(true);
    } catch (error) { setNotice(error instanceof Error ? error.message : 'Unable to add step.'); }
  }
  function exportRoutes() {
    const blob = new Blob([JSON.stringify({ schemaVersion: 1, simulationOnly: true, units: 'millimeters', axes: 'internal XYZ, Z up',
      disclaimer: 'Browser geometry only. Not a Revit import file; fittings, collisions and clearances are not validated.', samplePipes: SAMPLE_PIPES, routes }, null, 2)], { type: 'application/json' });
    const url = URL.createObjectURL(blob);
    const link = document.createElement('a'); link.href = url; link.download = 'smoothroute-simulation.json'; link.click();
    setTimeout(() => URL.revokeObjectURL(url), 1000); setNotice('Simulation geometry exported as JSON. This file cannot currently be imported into Revit.');
  }
  let pointCount = 0;
  try { pointCount = parseOffsets(draft).length; } catch { /* Validation is displayed below. */ }

  return <div className="app-shell">
    <header className="app-header">
      <a className="brand" href="#" onClick={e => e.preventDefault()} aria-label="SmoothRoute home"><span className="brand-mark"><RouteIcon size={23} strokeWidth={2.4} /></span><span>Smooth<span className="brand-light">Route</span><small>ROUTING WORKSPACE</small></span></a>
      <div className="header-divider" /><span className="lab-badge">BROWSER LAB <span>01</span></span>
      <nav className="header-actions" aria-label="Workspace actions"><span className="local-indicator"><span /> Local simulation</span><button className="quiet-button" aria-label="Quick guide" onClick={() => setModal('help')}><HelpCircle size={16} /><span>Quick guide</span></button><button className="avatar" aria-label="About this simulator" onClick={() => setModal('help')}>SR</button></nav>
    </header>
    <div className="simulation-banner"><span><span className="banner-dot" /> Simulation environment</span><span className="banner-description">Explore the workflow. No Revit connection or project changes.</span><span className="banner-tag">REVIT 2026 COMPANION</span></div>
    <div className="workspace-heading"><div><div className="breadcrumbs">Workspace <ChevronRight size={12} /> Sample mechanical project</div><h1>Pipe extension <span>Sandbox</span></h1></div><div className="heading-actions"><button className="secondary-button" onClick={() => setModal('reset')}><RotateCcw size={14} /> Reset scene</button><button className="secondary-button" disabled={!routes.length} onClick={exportRoutes}><Download size={14} /> Export JSON</button></div></div>
    <main className="workspace">
      <aside className="model-panel">
        <div className="panel-tabs"><button className={leftTab === 'model' ? 'active' : ''} onClick={() => setLeftTab('model')}><Layers size={15} /> Model</button><button className={leftTab === 'activity' ? 'active' : ''} onClick={() => setLeftTab('activity')}>Activity <span className="count-badge">{routes.length}</span></button></div>
        <div className="model-scroll">
          {leftTab === 'model' ? <><div className="model-root"><Box size={17} /><div><strong>Mechanical plant</strong><small>Sample model · millimeters</small></div></div>
            <div className="tree-heading"><ChevronDown size={13} /> EXISTING PIPES <span>{SAMPLE_PIPES.length}</span></div>
            {pipes.filter(p => !p.generated).map(p => <div className={`pipe-card ${p.id === pipe.id ? 'selected' : ''}`} key={p.id}><div className="pipe-title"><GitBranch size={15} /><strong>{p.id}</strong><span>DN {p.diameter}</span></div><p>{p.name}</p><div className="endpoint-buttons">{(['A', 'B'] as End[]).map(e => <button key={e} className={`${keyFor(p.id, e) === selectedKey ? 'chosen' : ''} ${isOccupied(p, e, routes) ? 'occupied' : ''}`} onClick={() => select(p.id, e)} aria-label={`${p.id} end ${e}, ${isOccupied(p, e, routes) ? 'connected' : 'open'}`} aria-pressed={keyFor(p.id, e) === selectedKey}><span className="endpoint-dot" /> {e}<small>{isOccupied(p, e, routes) ? 'Connected' : 'Open'}</small></button>)}</div></div>)}
            <div className="tree-heading generated-heading"><ChevronDown size={13} /> SIMULATED ROUTES <span>{routes.length}</span></div>
            {!routes.length ? <div className="empty-model"><RouteIcon size={25} /><p>Your extensions appear here.</p><small>Create a route to try the workflow.</small></div> : pipes.filter(p => p.generated).map(p => <button className={`generated-pipe ${p.id === pipe.id ? 'active' : ''}`} key={p.id} onClick={() => select(p.id, 'B')}><RouteIcon size={17} /><span><strong>{p.id}</strong><small>DN {p.diameter} · End B {isOccupied(p, 'B', routes) ? 'connected' : 'open'}</small></span><ChevronRight size={14} /></button>)}
          </> : <div className="activity-list"><div className="section-kicker">SIMULATED TRANSACTIONS</div>{!routes.length ? <div className="empty-model"><Layers size={25} /><p>No committed routes yet.</p><small>Create a simulation to see it here.</small></div> : routes.map((route, i) => <div className="activity-item" key={route.id}><span className="activity-number">{String(i + 1).padStart(2, '0')}</span><div><strong>{route.id} created</strong><small>From {route.sourceKey.replace(':', ' · end ')}<br />{route.points.length - 1} segments · {route.startFitting.toLowerCase()} connection</small></div></div>)}</div>}
        </div>
        <div className="model-footer"><div className="section-kicker">SESSION TOTAL</div><div><strong>{routes.length}<small> routes</small></strong><strong>{m(committedLength)}<small> m created</small></strong></div><button className="undo-button" disabled={!routes.length} onClick={undo}><Undo2 size={15} /> Undo last route <kbd>⌘ / Ctrl Z</kbd></button></div>
      </aside>

      <section className="scene-panel" aria-label="Route preview">
        <div className="scene-toolbar"><div className="scene-title"><span className="live-dot" /><span>3D WORKSPACE</span><small>Level 01</small></div><div className="scene-buttons"><button className="draw-route-button" disabled={occupied || !!drawPoints || !hasRenderer} onClick={beginDrawing}><MousePointer2 size={14} /> Draw route</button><button title={showGrid ? 'Hide grid' : 'Show grid'} aria-label="Toggle grid" aria-pressed={showGrid} className={showGrid ? 'is-active' : ''} onClick={() => setShowGrid(!showGrid)}><Grid2X2 size={16} /></button><button title="Fit model to view" aria-label="Fit model to view" onClick={() => setFitKey(n => n + 1)}><Expand size={16} /></button></div></div>
        <div className={`scene-container ${drawPoints ? 'is-routing' : ''}`}><Viewport pipes={pipes} routes={routes} preview={preview} diameter={pipe.diameter} selectedKey={selectedKey} onSelect={select} view={view} fitKey={fitKey} showGrid={showGrid}
          onAvailability={setHasRenderer} drawing={!!drawPoints} plane={routingPlane} planeAnchor={planeAnchor} snap={snap} ortho={ortho}
          onHover={updateHover} onPick={pickDrawPoint} onCyclePlane={reverse => { setRoutingPlane(p => cyclePlane(p, reverse)); setHoverPoint(null); }}
          onFinishDrawing={finishDrawing} onCancelDrawing={cancelDrawing} onUndoPoint={undoDrawPoint} />
          {drawPoints && <div className="routing-controls" aria-label="Interactive routing controls"><div className="routing-control-row"><strong data-testid="active-plane">{routingPlane} plane</strong><button onClick={() => { setRoutingPlane(p => cyclePlane(p)); setHoverPoint(null); }}>Cycle plane <kbd>Tab</kbd></button><button aria-pressed={ortho} onClick={() => setOrtho(!ortho)}>Ortho {ortho ? 'on' : 'off'}</button><label>Snap <select aria-label="Routing snap interval" value={snap} onChange={event => setSnap(Number(event.target.value))}>{[50, 100, 250, 500, 1000].map(n => <option key={n} value={n}>{n} mm</option>)}</select></label><button onClick={undoDrawPoint} disabled={drawPoints.length < 2}><Undo2 size={12} /> Point</button><button onClick={finishDrawing}>Finish</button><button onClick={cancelDrawing}>Cancel</button></div><p id="drawing-shortcuts">Click viewport to focus · Tab / Shift+Tab: plane · Enter: finish · Esc: cancel · Backspace: undo point · Alt-drag: orbit</p><code data-testid="drawing-cursor">{hoverPoint ? `Cursor XYZ ${hoverPoint.map(mm).join(' / ')} mm` : `Plane through XYZ ${planeAnchor.map(mm).join(' / ')} mm`}</code></div>}
          <div className="scene-top-overlay"><div className="view-switch" aria-label="Camera view">{(['iso', 'top', 'front'] as const).map(v => <button key={v} className={view === v ? 'active' : ''} aria-pressed={view === v} onClick={() => setView(v)}>{v === 'iso' ? 'Isometric' : v === 'top' ? 'Top' : 'Front'}</button>)}</div><span className="unit-chip">mm <span>/</span> Z-up</span></div>
          <div className="selected-overlay"><MousePointer2 size={14} /><span>{pipe.id} <i>/</i> End {end}</span><span className={occupied ? 'small-status amber' : 'small-status'}>{occupied ? 'Connected' : 'Open connector'}</span></div>
          <div className="axis-compass" aria-hidden="true"><span className="axis-z">Z</span><span className="axis-y">Y</span><span className="axis-x">X</span><i className="z-line" /><i className="x-line" /><i className="y-line" /><b /></div>
          <div className="scene-bottom-overlay"><div className="legend"><span><i className="legend-existing" /> Existing</span><span><i className="legend-preview" /> Draft</span><span><i className="legend-created" /> Created</span></div><div className="navigation-hint">{drawPoints ? 'Click: point · Tab: switch plane · Enter: finish · Esc: cancel' : <>Drag to orbit <span>·</span> Right-drag to pan <span>·</span> Scroll to zoom</>}</div></div>
        </div>
        <div className="route-summary"><div><span className="summary-icon"><RouteIcon size={19} /></span><span><small>DRAFT LENGTH</small><strong>{result.value ? m(result.value.totalLength) : '—'} <em>m</em></strong></span></div><div><small>SEGMENTS</small><strong>{result.value?.segments ?? '—'}</strong></div><div><small>START FITTING</small><strong>{result.value?.startFitting ?? '—'} {result.value && <span className="teal-tag">SIM</span>}</strong></div><div><small>ROUTE ELBOWS</small><strong>{result.value?.elbows ?? '—'}</strong></div></div>
        <div className="scene-footnote"><AlertTriangle size={13} /> Schematic geometry only. Fitting clearance, collisions and Revit connectivity are not validated.</div>
      </section>

      <aside className="inspector-panel"><div className="inspector-heading"><div><CornerUpRight size={18} /><h2>Extend pipe</h2></div><span className="step-badge">01 — 03</span></div>
        <div className="inspector-scroll"><section className="inspector-section"><div className="section-heading"><span className="step-number">1</span><h3>Source connection</h3><LockKeyhole size={12} /></div><div className="source-card"><div><span className="source-icon"><GitBranch size={17} /></span><strong>{pipe.id} <span>· End {end}</span></strong><span className="inherited-badge">INHERITED</span></div><dl><div><dt>System</dt><dd>{pipe.system}</dd></div><div><dt>Pipe type</dt><dd>{pipe.type}</dd></div><div><dt>Diameter</dt><dd>DN {pipe.diameter} <span>mm</span></dd></div><div><dt>Reference</dt><dd>{pipe.level}</dd></div></dl></div><div className="anchor-coordinates"><span>ANCHOR XYZ</span><code>{anchor.map(mm).join(' / ')} <small>mm</small></code></div></section>
          <section className="inspector-section route-input"><div className="section-heading"><span className="step-number">2</span><h3>Define extension</h3><span className="section-unit">mm</span></div><div className="input-tabs"><button className={editor === 'xyz' ? 'active' : ''} onClick={() => setEditor('xyz')}><Move3d size={14} /> XYZ offsets</button><button className={editor === 'steps' ? 'active' : ''} onClick={() => setEditor('steps')}><Plus size={14} /> Step builder</button></div>
            <div className="preset-row"><span>Try a route</span><button onClick={() => preset('straight')}>Straight</button><button onClick={() => preset('turn')}>90° turn</button><button onClick={() => preset('riser')}>3D rise</button></div>
            {editor === 'xyz' ? <><label className="editor-caption" htmlFor="route-offsets"><span>X <i>/</i> Y <i>/</i> Z</span><small>{pointCount || '—'} points</small></label><textarea id="route-offsets" spellCheck={false} aria-describedby="offset-help route-validation" value={draft} onChange={e => { setDrawPoints(null); setHoverPoint(null); setDraft(e.target.value); setShowPreview(true); }} /><p className="input-help" id="offset-help">One point per row, relative to the anchor.<br />Start at <code>0, 0, 0</code>. Z controls the rise.</p></> : <div className="step-builder"><label htmlFor="step-length">Step length <span>mm</span></label><input id="step-length" type="number" min="3" max="100000" value={step} onChange={e => setStep(e.target.value)} /><div className="direction-buttons">{[{ axis: 0, sign: 1, label: '+X', icon: ArrowRight }, { axis: 1, sign: 1, label: '+Y', icon: ArrowUp }, { axis: 2, sign: 1, label: '+Z', icon: ArrowUp }, { axis: 0, sign: -1, label: '−X', icon: ArrowLeft }, { axis: 1, sign: -1, label: '−Y', icon: ArrowDown }, { axis: 2, sign: -1, label: '−Z', icon: ArrowDown }].map(({ axis, sign, label, icon: Icon }) => <button key={label} onClick={() => appendStep(axis, sign)}><Icon size={13} />{label}</button>)}</div><p className="input-help">Adds a step from your last draft point along an internal model axis.</p><button className="text-button" onClick={() => { setDraft('0, 0, 0'); setShowPreview(true); }}>Start again at anchor</button><pre className="step-coordinates">{draft}</pre></div>}
          </section>
          <section className="inspector-section validation-section"><div className="section-heading"><span className="step-number">3</span><h3>Review & simulate</h3></div><div id="route-validation" className={`validation-card ${result.error ? 'invalid' : ''}`} role="status">{result.error ? <AlertTriangle size={16} /> : <CheckCircle2 size={16} />}<div><strong>{result.error ? 'Draft needs attention' : 'Geometry checks passed'}</strong><p>{result.error || 'Open source, valid segments and no immediate reversals. Revit fitting checks still required.'}</p></div></div><button className="preview-toggle" onClick={() => setShowPreview(!showPreview)} aria-pressed={showPreview}>{showPreview ? <Eye size={15} /> : <EyeOff size={15} />} Show draft in viewport<span className={`toggle ${showPreview ? 'on' : ''}`} /></button></section>
        </div><div className="inspector-footer"><button className="create-button" disabled={!result.value || !!drawPoints} onClick={createRoute}><Plus size={17} /> Create simulated route <ChevronRight size={16} /></button><p>Browser only. Your Revit project is untouched.</p></div>
      </aside>
    </main>
    <footer className="status-bar"><div role="status" aria-live="polite"><Check size={13} /><span>{notice}</span></div><span className="status-right"><CircleDot size={12} /> Local session <i /> v0.1 · Experimental</span></footer>
    {modal && <div className="modal-backdrop" onMouseDown={event => { if (event.target === event.currentTarget) setModal(null); }}><section className="modal" role="dialog" aria-modal="true" aria-labelledby="modal-title" onKeyDown={event => {
      if (event.key !== 'Tab') return;
      const elements = Array.from(event.currentTarget.querySelectorAll<HTMLButtonElement>('button:not([disabled])'));
      const first = elements[0], last = elements[elements.length - 1];
      if (event.shiftKey && document.activeElement === first) { event.preventDefault(); last.focus(); }
      if (!event.shiftKey && document.activeElement === last) { event.preventDefault(); first.focus(); }
    }}><button className="modal-close" aria-label="Close dialog" ref={modalClose} onClick={() => setModal(null)}><X size={19} /></button>{modal === 'help' ? <><span className="modal-icon"><RouteIcon size={25} /></span><div className="section-kicker">SMOOTHROUTE BROWSER LAB</div><h2 id="modal-title">A safe place to try the route.</h2><p>This sandbox demonstrates the existing-pipe extension workflow. Everything stays in this tab; reloading clears your session.</p><ol><li><strong>Select an open end.</strong> Use the endpoint buttons or click a green connector in the 3D scene.</li><li><strong>Define the route.</strong> Click Draw route, then click points in the viewport. While the viewport is focused, Tab cycles XY → XZ → YZ through the last point; Enter finishes and Esc cancels. Or use XYZ offsets, presets or steps. Coordinates are relative to the source, with Z up.</li><li><strong>Simulate and inspect.</strong> Create the route, extend its new free end, or undo the last transaction.</li></ol><div className="modal-warning"><AlertTriangle size={18} /><p>This is not Revit. Fittings are schematic markers, not Autodesk families. No collision, clearance, slope or actual connection checks are performed. JSON export has no Revit importer. Test the native add-in separately in a disposable Revit 2026 project.</p></div><button className="create-button" onClick={() => setModal(null)}>Back to the workspace <ArrowRight size={16} /></button></> : <><span className="modal-icon"><RotateCcw size={25} /></span><h2 id="modal-title">Reset this sandbox?</h2><p>All {routes.length} simulated route(s) and the current draft will be removed. The two sample pipes will return to their initial state.</p><div className="modal-actions"><button className="secondary-button" onClick={() => setModal(null)}>Keep working</button><button className="create-button" onClick={() => { setDrawPoints(null); setHoverPoint(null); setRoutes([]); setSelectedKey('P-001:B'); setDraft(DEFAULT_OFFSETS); setShowPreview(true); setView('iso'); setFitKey(n => n + 1); setNotice('Scene reset. Sample pipes restored; no Revit model was changed.'); setModal(null); }}>Reset scene</button></div></>}</section></div>}
  </div>;
}
