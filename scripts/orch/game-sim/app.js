/* app.js - Main controller for the Grand Orchestrator 'Game' tab.
   Orchestrates fixed-tick C# simulation stepping, 3D multi-LOD + 2D tactical split views,
   virtual player focus control, Unity-compatible tuning sync, and G1-G6 parity gates. */

import { createGameViewport3D } from './viewport3d.js';
import { createTactical2D } from './tactical2d.js';
import { createGamePanels } from './panels.js';
import { createRoadQaClient } from './road-audit.js';
import { createPlaytestController } from './playtest-panel.js';
import { createUnityFollowCamera } from './unity-follow-camera.js';
import { createUnityHudOverlay } from './unity-hud.js';
import { createEnviroMicroSplatBridge } from './enviro-microsplat-bridge.js';

const q = id => document.getElementById(id);
const qs = new URLSearchParams(location.search);

(function syncTheme() {
  let t = 'dark';
  try {
    const p = window.parent && window.parent.document && window.parent.document.documentElement.getAttribute('data-theme');
    t = (p === 'light' || p === 'dark') ? p : (localStorage.getItem('orchUsageTheme') || 'dark');
  } catch { }
  document.documentElement.setAttribute('data-theme', t === 'light' ? 'light' : 'dark');
})();

let csrfToken = '';
async function getCsrf() {
  if (csrfToken) return csrfToken;
  try { if (window.parent && window.parent.__ORCH_CTRL__ && window.parent.__ORCH_CTRL__.token) return (csrfToken = String(window.parent.__ORCH_CTRL__.token)); } catch { }
  try { const r = await fetch('/api/hub/me', { cache: 'no-store' }); if (r.ok) { const j = await r.json(); if (j && j.csrfToken) return (csrfToken = String(j.csrfToken)); } } catch { }
  return '';
}

const st = {
  seedId: qs.get('seed') || 'seed-1',
  running: true,
  speed: 1,
  viewMode: '3d',
  focusMode: 'camera',
  pinX: 0, pinZ: 0,
  outbreak: 0,
  pinnedBuildingIdx: null,
  inspectedBuildingIdx: null,
  floorSlice: null,
  pendingSetHour: null,
  pendingScenario: null,
  pendingReset: false,
  pendingPlayerTarget: null,
  pendingTeleportPlayer: null,
  pendingSquadOrder: null,
  pendingSquadFormation: null,
  squadFormation: 'Wedge',
  showNav: false,
  showCones: false,
  tuningEnvelope: null,
  inFlight: false,
  tickAccum: 0,
  lastFrame: null
};

const vp = createGameViewport3D(q('gs-canvas-3d'), {
  onBuildingClick: bi => inspectBuilding(bi),
  onGroundClick: (x, z) => {
    if (st.focusMode === 'player') {
      st.pendingPlayerTarget = { x, z };
      stepNow(1);
    }
  }
});

const tac2d = createTactical2D(q('gs-canvas-2d'), pt => {
  if (st.focusMode === 'player') {
    st.pendingPlayerTarget = { x: pt.x, z: pt.z };
    stepNow(1);
  } else if (st.focusMode === 'pin') {
    st.pinX = pt.x; st.pinZ = pt.z;
    stepNow(1);
  } else {
    vp.focusXZ(pt.x, pt.z, 175);
    stepNow(1);
  }
});

const panels = createGamePanels({
  onSetHour: h => { st.pendingSetHour = h; stepNow(1); },
  onSetOutbreak: v => { st.outbreak = v; stepNow(1); },
  onPeekBuilding: b => {
    if (!b) return;
    st.pinnedBuildingIdx = b.buildingIdx;
    st.inspectedBuildingIdx = b.buildingIdx;
    st.floorSlice = null;
    vp.setFloorSlice(b.buildingIdx, null);
    const midY = Math.max(0, ((b.storeys || 1) - 1) * (b.storeyHeight || 3) * 0.4);
    vp.focusXZ(b.x, b.z, Math.max(24, Math.min(46, 22 + (b.storeys || 1) * 2.5)), midY);
    inspectBuilding(b.buildingIdx);
    stepNow(1);
  },
  onSelectFloor: (b, floor) => {
    if (!b) return;
    st.pinnedBuildingIdx = b.buildingIdx;
    st.inspectedBuildingIdx = b.buildingIdx;
    st.floorSlice = floor;
    vp.setFloorSlice(b.buildingIdx, floor);
    const sh = Number(b.storeyHeight || 3.0);
    const yOff = floor === null ? Math.max(0, ((b.storeys || 1) - 1) * sh * 0.4) : (floor * sh + 1.0);
    vp.focusXZ(b.x, b.z, 26, yOff);
    panels.renderInspectedBuilding(b, st.floorSlice, false);
    stepNow(1);
  },
  onClearPeek: () => { st.pinnedBuildingIdx = null; st.inspectedBuildingIdx = null; st.floorSlice = null; vp.clearInteriors(); panels.renderInspectedBuilding(null); stepNow(1); },
  onTuningChanged: async patch => {
    const tok = await getCsrf();
    const cur = (st.tuningEnvelope && st.tuningEnvelope.tuning) || {};
    const merged = { ...cur, ...patch };
    const r = await fetch('/api/game-sim/' + encodeURIComponent(st.seedId) + '/tuning', {
      method: 'POST', headers: { 'Content-Type': 'application/json', 'X-Orch-Token': tok }, body: JSON.stringify(merged)
    });
    if (r.ok) { st.tuningEnvelope = await r.json(); panels.syncTuning(st.tuningEnvelope); stepNow(1); }
  },
  onResetTuning: async () => {
    const tok = await getCsrf();
    const r = await fetch('/api/game-sim/' + encodeURIComponent(st.seedId) + '/tuning', {
      method: 'POST', headers: { 'Content-Type': 'application/json', 'X-Orch-Token': tok }, body: '{}'
    });
    if (r.ok) { st.tuningEnvelope = await r.json(); panels.syncTuning(st.tuningEnvelope); stepNow(1); }
  },
  onExportTuning: () => {
    const data = st.tuningEnvelope || { seedId: st.seedId, tuning: {} };
    const blob = new Blob([JSON.stringify(data, null, 2)], { type: 'application/json' });
    const a = document.createElement('a'); a.href = URL.createObjectURL(blob); a.download = 'zombera-sim-tuning-' + st.seedId + '.json'; a.click();
    setTimeout(() => URL.revokeObjectURL(a.href), 1000);
  },
  onRefreshGates: () => fetchGates(),
  onRefreshPlaytest: () => { if (typeof playtest !== 'undefined') playtest.onTabActivated(); },
  onRunRoadAudit: () => roadQa.runRoadAudit(),
  onRunRoadProbe: () => roadQa.runRoadProbe(),
  onReloadSeed: () => roadQa.reloadSeedNow(),
  onRefreshRoadMesh: () => roadQa.refreshRoadMesh(),
  onToggleAutoReload: v => roadQa.setAutoReload(v),
  onRoadFaultFilterChanged: k => roadQa.setFaultFilter(k),
  onJumpToFault: f => {
    if (!f) return;
    vp.setLayer('roadFaults', true);
    const chk = q('ly-road-faults'); if (chk) chk.checked = true;
    vp.setHighlightedFault(f);
    vp.focusXZ(f.x, f.z, 34);
    roadQa.ensureRoadMeshNear(f.x, f.z, 850);
    stepNow(1);
  },
  onJumpToHotspot: h => {
    if (!h) return;
    vp.setLayer('roadFaults', true);
    vp.focusXZ(h.x, h.z, 42);
    roadQa.ensureRoadMeshNear(h.x, h.z, 850);
    stepNow(1);
  }
});

const roadQa = createRoadQaClient(st, vp, panels, getCsrf, stepNow);
const playtest = createPlaytestController(q('gs-tab-playtest'), st, getCsrf, stepNow);
const unityCam = createUnityFollowCamera(q('gs-canvas-3d'), vp.camera, () => vp.getPlayerPos());
function toggleUnityCam(force) {
  const next = force === undefined ? !unityCam.isEnabled() : Boolean(force);
  if (next && st.focusMode !== 'player') {
    const pBtn = document.querySelector('#gs-focus-modes [data-focus="player"]');
    if (pBtn) pBtn.click(); else st.focusMode = 'player';
  }
  unityCam.setEnabled(next);
  vp.setExternalCameraTick(next ? (dt => unityCam.tick(dt)) : null);
  const b = q('gs-unity-cam');
  if (b) { b.setAttribute('aria-pressed', next ? 'true' : 'false'); b.classList.toggle('primary', next); }
}
const unityHud = createUnityHudOverlay({
  st, vp, unityCam, playtest, stepNow, toggleUnityCam,
  setRunning: r => { st.running = Boolean(r); q('gs-play').textContent = st.running ? 'Pause' : 'Play'; q('gs-play').classList.toggle('primary', !st.running); },
  setSpeed: s => { st.speed = Number(s) || 1; },
  setScenario: sc => { st.pendingScenario = sc; stepNow(2); },
  issueSquadOrder: (order, form) => {
    const p = vp.getPlayerPos();
    if (form) { st.squadFormation = form; st.pendingSquadFormation = form; }
    st.pendingSquadOrder = { order, x: p.x, z: p.z };
    stepNow(1);
  }
});

async function fetchTuning() {
  try {
    const r = await fetch('/api/game-sim/' + encodeURIComponent(st.seedId) + '/tuning', { cache: 'no-store' });
    if (r.ok) { st.tuningEnvelope = await r.json(); panels.syncTuning(st.tuningEnvelope); }
  } catch { }
}

async function fetchGates() {
  try {
    const r = await fetch('/api/game-sim/gates', { cache: 'no-store' });
    if (r.ok) panels.renderGates(await r.json());
  } catch { }
}

async function inspectBuilding(bi) {
  try {
    st.inspectedBuildingIdx = bi;
    const c = vp.camera.position;
    const r = await fetch('/api/game-sim/' + encodeURIComponent(st.seedId) + '/building/' + bi + '?camX=' + c.x.toFixed(1) + '&camZ=' + c.z.toFixed(1));
    if (!r.ok) return;
    const j = await r.json();
    if (j && j.ok && j.building) panels.renderInspectedBuilding(j.building, st.floorSlice, true);
  } catch { }
}

const held = new Set();
window.addEventListener('keydown', ev => {
  if (ev.target && (ev.target.tagName === 'INPUT' || ev.target.tagName === 'SELECT')) return;
  if (ev.code === 'Space') { ev.preventDefault(); togglePlay(); return; }
  if (['KeyW', 'KeyA', 'KeyS', 'KeyD', 'KeyQ', 'KeyE', 'ShiftLeft', 'ShiftRight'].includes(ev.code)) held.add(ev.code);
});
window.addEventListener('keyup', ev => held.delete(ev.code));
window.addEventListener('blur', () => held.clear());

function readMoveAxes() {
  const f = (held.has('KeyW') ? 1 : 0) - (held.has('KeyS') ? 1 : 0);
  const r = (held.has('KeyD') ? 1 : 0) - (held.has('KeyA') ? 1 : 0);
  const u = (held.has('KeyE') ? 1 : 0) - (held.has('KeyQ') ? 1 : 0);
  const fast = held.has('ShiftLeft') || held.has('ShiftRight');
  return { f, r, u, fast };
}

function playerWorldMove(inp) {
  if (st.focusMode !== 'player' || (!inp.f && !inp.r)) return { x: 0, z: 0 };
  const dir = vp.camera.getWorldDirection(new vp.camera.position.constructor());
  dir.y = 0; const len = Math.hypot(dir.x, dir.z) || 1; dir.x /= len; dir.z /= len;
  const rx = -dir.z, rz = dir.x;
  return { x: dir.x * inp.f + rx * inp.r, z: dir.z * inp.f + rz * inp.r };
}

async function stepNow(forcedTicks) {
  if (st.inFlight || !vp.world.manifest) return;
  st.inFlight = true;
  try {
    const tok = await getCsrf();
    const inp = readMoveAxes();
    const pm = playerWorldMove(inp);
    const dir = vp.camera.getWorldDirection(new vp.camera.position.constructor());
    const fx = st.focusMode === 'pin' ? st.pinX : vp.controls.target.x;
    const fz = st.focusMode === 'pin' ? st.pinZ : vp.controls.target.z;
    const peekDist = (st.tuningEnvelope && st.tuningEnvelope.tuning && st.tuningEnvelope.tuning.interiorPeekDistMeters) || 58;
    const allowAutoPeek = vp.layers.interiors && vp.getCamAltitude() <= peekDist * 1.25;

    const payload = {
      ticks: forcedTicks,
      focusMode: st.focusMode,
      focusX: fx, focusZ: fz,
      playerMoveX: pm.x, playerMoveZ: pm.z,
      playerTargetX: st.pendingPlayerTarget ? st.pendingPlayerTarget.x : null,
      playerTargetZ: st.pendingPlayerTarget ? st.pendingPlayerTarget.z : null,
      teleportPlayerX: st.pendingTeleportPlayer ? st.pendingTeleportPlayer.x : null,
      teleportPlayerZ: st.pendingTeleportPlayer ? st.pendingTeleportPlayer.z : null,
      playerSprint: inp.fast,
      camX: vp.camera.position.x, camY: vp.camera.position.y, camZ: vp.camera.position.z,
      facingX: dir.x, facingZ: dir.z,
      outbreak: st.outbreak,
      setHour: st.pendingSetHour,
      autoPeek: allowAutoPeek,
      pinnedBuildingIdx: st.pinnedBuildingIdx,
      scenario: st.pendingScenario,
      reset: st.pendingReset,
      squadOrder: st.pendingSquadOrder ? st.pendingSquadOrder.order : null,
      squadFormation: st.pendingSquadFormation,
      squadTargetX: st.pendingSquadOrder ? st.pendingSquadOrder.x : null,
      squadTargetZ: st.pendingSquadOrder ? st.pendingSquadOrder.z : null
    };
    st.pendingSetHour = null; st.pendingScenario = null; st.pendingReset = false;
    st.pendingPlayerTarget = null; st.pendingTeleportPlayer = null;
    st.pendingSquadOrder = null; st.pendingSquadFormation = null;

    const r = await fetch('/api/game-sim/' + encodeURIComponent(st.seedId) + '/step', {
      method: 'POST', headers: { 'Content-Type': 'application/json', 'X-Orch-Token': tok }, body: JSON.stringify(payload)
    });
    if (!r.ok) return;
    const frame = await r.json();
    if (!frame || !frame.ok) return;
    st.lastFrame = frame;
    st.outbreak = frame.outbreak;
    frame._showNav = st.showNav;
    frame._showCones = st.showCones;
    vp.ingestFrame(frame);
    unityHud.onFrame(frame);
    if (st.viewMode !== '3d') tac2d.render(frame);
    updateHud(frame);
    panels.renderFrame(frame, st.pinnedBuildingIdx);
    if (st.inspectedBuildingIdx !== null && Array.isArray(frame.peekBuildings)) {
      const liveB = frame.peekBuildings.find(x => x.buildingIdx === st.inspectedBuildingIdx);
      if (liveB) panels.renderInspectedBuilding(liveB, st.floorSlice, false);
    }
  } catch { }
  finally { st.inFlight = false; }
}

function updateHud(f) {
  const s = f.stats || {};
  q('gs-clock-pill').textContent = 'Day ' + f.dayNumber + ' · ' + f.clockText + ' · T#' + f.fixedTick;
  q('gs-hash-pill').textContent = '#' + (f.stateHash || '--------');
  q('gs-settlement').textContent = f.settlementName || 'World';
  q('st-step').textContent = f.stepMs.toFixed(1) + ' ms';
  q('st-cars').textContent = s.carsReal + ' / ' + s.carsProxy + ' (' + s.carsActive + ')';
  q('st-peds').textContent = s.pedsReal + ' / ' + s.pedsProxy + ' (' + s.pedsActive + ')';
  q('st-zombies').textContent = f.zombiesActive + ' zmb · ' + ((f.squad && f.squad.length) || 0) + ' sqd';
  q('st-turns').textContent = f.pendingTurns + ' pend · ' + f.totalTurned + ' risen';
  const nd = q('st-nav-doors');
  if (nd) nd.textContent = (f.navTriCount || 0) + ' tris · ' + (f.doorsIntact || 0) + '/' + (f.doorsBreached || 0);
  q('st-pop').textContent = s.popT2Real + ' / ' + s.popT1Proxy + ' / ' + s.popT0Data;
  q('st-bldg').textContent = s.buildingsInteriorLive + ' / ' + s.buildingsDataSim;
  q('st-traffic-ev').textContent = f.honkTotal + ' / ' + f.uTurnTotal;
  const anEl = q('st-anims');
  if (anEl && vp.getAnimSummary) {
    const a = vp.getAnimSummary();
    const umaTag = a.umaSexes >= 2 ? 'UMA M+F' : (a.umaSexes === 1 ? 'UMA 1/2' : 'Fallback');
    anEl.textContent = a.ready ? (umaTag + ' · 3 ctrls · ' + a.riggedActors + ' rigged (' + a.playerState + ')') : 'Loading UMA M+F...';
  }
  const drEl = q('st-dressing');
  if (drEl && vp.getDressingStats) {
    const d = vp.getDressingStats();
    drEl.textContent = d.items + ' props · ' + d.polylines + ' runs (' + d.edgeKits + ' kits)';
  }
  q('gs-readout').textContent = 'Focus (' + f.focusMode + ') X ' + f.focusX + ' Z ' + f.focusZ + ' · Alt ' + Math.round(vp.getCamAltitude()) + 'm · Hash #' + f.stateHash;
  envBridge.onFrame(f);
}

function togglePlay() {
  st.running = !st.running;
  q('gs-play').textContent = st.running ? 'Pause' : 'Play';
  q('gs-play').classList.toggle('primary', !st.running);
}

async function bootSeed(seedId, initXZ) {
  st.seedId = seedId;
  st.pinnedBuildingIdx = null;
  const manifest = await vp.loadSeed(seedId, initXZ);
  if (!manifest) return;
  const sel = q('gs-site');
  while (sel.options.length > 1) sel.remove(1);
  (manifest.sites || []).slice(0, 60).forEach(s => {
    const opt = document.createElement('option');
    opt.value = s.x + ',' + s.z;
    opt.textContent = (s.name || s.kind) + ' (' + s.kind + ')';
    sel.appendChild(opt);
  });
  st.pendingTeleportPlayer = { x: vp.controls.target.x, z: vp.controls.target.z };
  await Promise.all([fetchTuning(), fetchGates(), roadQa.initSeed()]);
  stepNow(1);
}

// Wire topbar & rail controls
q('gs-seed').value = st.seedId;
q('gs-seed').addEventListener('change', e => bootSeed(e.target.value, null));
q('gs-site').addEventListener('change', e => {
  if (!e.target.value) return;
  const [x, z] = e.target.value.split(',').map(Number);
  vp.focusXZ(x, z, 170);
  if (st.focusMode === 'player') st.pendingTeleportPlayer = { x, z };
  stepNow(1);
});
q('gs-play').addEventListener('click', togglePlay);
q('gs-step1').addEventListener('click', () => { st.running = false; q('gs-play').textContent = 'Play'; q('gs-play').classList.add('primary'); stepNow(1); });
q('gs-reset').addEventListener('click', () => { st.pendingReset = true; st.pinnedBuildingIdx = null; vp.clearInteriors(); stepNow(1); });
const reloadBtnTop = q('gs-reload-seed');
if (reloadBtnTop) reloadBtnTop.addEventListener('click', () => roadQa.reloadSeedNow());

document.querySelectorAll('#gs-speeds .gs-seg-btn').forEach(b => b.addEventListener('click', () => {
  st.speed = Number(b.dataset.spd) || 1;
  document.querySelectorAll('#gs-speeds .gs-seg-btn').forEach(x => x.setAttribute('aria-pressed', x === b ? 'true' : 'false'));
}));

document.querySelectorAll('#gs-view-modes .gs-seg-btn').forEach(b => b.addEventListener('click', () => {
  st.viewMode = b.dataset.view;
  document.querySelectorAll('#gs-view-modes .gs-seg-btn').forEach(x => x.setAttribute('aria-pressed', x === b ? 'true' : 'false'));
  q('gs-stage').className = 'gs-stage view-' + st.viewMode;
  setTimeout(() => { vp.resize(); if (st.lastFrame && st.viewMode !== '3d') tac2d.render(st.lastFrame); }, 30);
}));

document.querySelectorAll('#gs-focus-modes .gs-seg-btn').forEach(b => b.addEventListener('click', () => {
  st.focusMode = b.dataset.focus;
  document.querySelectorAll('#gs-focus-modes .gs-seg-btn').forEach(x => x.setAttribute('aria-pressed', x === b ? 'true' : 'false'));
  if (st.focusMode === 'pin') { st.pinX = vp.controls.target.x; st.pinZ = vp.controls.target.z; }
  if (st.focusMode === 'player') st.pendingTeleportPlayer = { x: vp.controls.target.x, z: vp.controls.target.z };
  stepNow(1);
}));

document.querySelectorAll('[data-scen]').forEach(b => b.addEventListener('click', () => {
  st.pendingScenario = b.dataset.scen;
  st.pinnedBuildingIdx = null;
  vp.clearInteriors();
  stepNow(1);
}));

q('gs-fly-city').addEventListener('click', () => { const p = vp.flyToCity(165); if (p && st.focusMode === 'player') st.pendingTeleportPlayer = { x: p.x, z: p.z }; stepNow(1); });
q('gs-cam-street').addEventListener('click', () => vp.focusXZ(vp.controls.target.x, vp.controls.target.z, 52));
q('gs-cam-block').addEventListener('click', () => vp.focusXZ(vp.controls.target.x, vp.controls.target.z, 185));
q('gs-cam-top').addEventListener('click', () => { const t = vp.controls.target; vp.camera.position.set(t.x + 1, t.y + 320, t.z + 1); vp.controls.update(); });
q('gs-cam-player').addEventListener('click', () => { const p = vp.getPlayerPos(); vp.focusXZ(p.x, p.z, 55); });

[['ly-terrain', 'terrain'], ['ly-roads', 'roads'], ['ly-road-mesh', 'roadMesh'], ['ly-road-faults', 'roadFaults'], ['ly-buildings', 'buildings'], ['ly-real-bldg', 'realBldg'],
 ['ly-trees', 'trees'], ['ly-street', 'street'], ['ly-fences', 'fences'], ['ly-overlays', 'overlays'],
 ['ly-cars', 'cars'], ['ly-peds', 'peds'], ['ly-zombies', 'zombies'], ['ly-squad', 'squad'],
 ['ly-interiors', 'interiors'], ['ly-rings', 'rings'], ['ly-nav', 'nav'], ['ly-cones', 'cones']]
  .forEach(([id, key]) => {
    const n = q(id);
    if (!n) return;
    n.addEventListener('change', () => {
      if (key === 'nav') st.showNav = n.checked;
      if (key === 'cones') st.showCones = n.checked;
      vp.setLayer(key, n.checked);
      if (st.lastFrame && st.viewMode !== '3d') {
        st.lastFrame._showNav = st.showNav; st.lastFrame._showCones = st.showCones;
        tac2d.render(st.lastFrame);
      }
    });
  });

const formSel = q('gs-formation');
if (formSel) formSel.addEventListener('change', e => {
  st.squadFormation = e.target.value;
  st.pendingSquadFormation = e.target.value;
  stepNow(1);
});
document.querySelectorAll('[data-sq]').forEach(b => b.addEventListener('click', () => {
  const t = vp.controls.target;
  st.pendingSquadOrder = { order: b.dataset.sq, x: t.x, z: t.z };
  st.pendingSquadFormation = st.squadFormation;
  stepNow(1);
}));

// Full-Tab Open / Close support (works in Desktop Hub WebView2 & normal browser)
let isStandalone = false;
try { isStandalone = window.self === window.top; } catch { }
if (isStandalone) {
  q('gs-open-full').hidden = true;
  q('gs-close-full').hidden = false;
  q('gs-close-full').addEventListener('click', () => {
    if (window.chrome && window.chrome.webview) { window.location.replace('/#game'); return; }
    window.close(); setTimeout(() => window.location.replace('/#game'), 150);
  });
} else {
  q('gs-open-full').addEventListener('click', () => {
    const t = vp.controls.target;
    window.open('/game-sim/index.html?seed=' + encodeURIComponent(st.seedId) + '&x=' + Math.round(t.x) + '&z=' + Math.round(t.z), '_blank', 'noopener');
  });
}

// Listen for cross-tab handoff from World & Seeds ("Open in Game Tab")
window.addEventListener('message', ev => {
  if (!ev.data || ev.data.type !== 'gamesim.focus') return;
  const seed = ev.data.seed || st.seedId;
  const x = Number(ev.data.x), z = Number(ev.data.z);
  const pos = (Number.isFinite(x) && Number.isFinite(z)) ? { x, z } : null;
  if (seed !== st.seedId) { q('gs-seed').value = seed; bootSeed(seed, pos); }
  else if (pos) { vp.focusXZ(pos.x, pos.z, 165); stepNow(1); }
});

// 60 fps render loop + fixed-tick server cadence (~10 Hz)
let lastTs = performance.now(), frames = 0, fpsTs = lastTs;
function loop(now) {
  requestAnimationFrame(loop);
  const dt = Math.min((now - lastTs) / 1000, 0.1);
  lastTs = now;
  const inp = readMoveAxes();
  const camFly = st.focusMode === 'player' ? null : inp;
  vp.tick(dt, camFly, st.focusMode === 'player' && !unityCam.isEnabled());
  envBridge.tick(dt); unityHud.tick(dt);

  if (st.running && !st.inFlight && vp.world.manifest) {
    st.tickAccum += dt;
    if (st.tickAccum >= 0.10) {
      const fixedDt = (st.tuningEnvelope && st.tuningEnvelope.tuning && st.tuningEnvelope.tuning.fixedDeltaSeconds) || 0.05;
      const ticks = Math.max(1, Math.min(30, Math.round((st.tickAccum * st.speed) / fixedDt)));
      st.tickAccum = 0;
      stepNow(ticks);
    }
  }
  frames++;
  if (now - fpsTs >= 600) {
    const fps = Math.round((frames * 1000) / (now - fpsTs));
    q('gs-fps').textContent = fps + ' fps';
    q('gs-fps').className = 'gs-pill ' + (fps >= 45 ? 'ok' : (fps >= 25 ? 'warn' : 'err'));
    frames = 0; fpsTs = now;
  }
}
requestAnimationFrame(loop);

const initX = Number(qs.get('x')), initZ = Number(qs.get('z'));
const initPos = (qs.has('x') && qs.has('z') && Number.isFinite(initX) && Number.isFinite(initZ)) ? { x: initX, z: initZ } : null;
if (q('gs-unity-cam')) q('gs-unity-cam').addEventListener('click', () => toggleUnityCam());
if (q('gs-unity-hud')) q('gs-unity-hud').addEventListener('click', () => { toggleUnityCam(true); unityHud.setEnabled(true); });
const envBridge = createEnviroMicroSplatBridge(vp, st, hr => { if (hr !== null) { st.pendingSetHour = hr; stepNow(1); } }, { unityHud, unityCam, playtest, stepNow, toggleUnityCam });
q('gs-play').textContent = 'Pause'; q('gs-play').classList.remove('primary');
window.__GAME_SIM__ = { vp, panels, roadQa, playtest, unityCam, unityHud, envBridge, toggleUnityCam, stepNow, st };
playtest.loadAll();
bootSeed(st.seedId, initPos).then(() => playtest.loadAll());
