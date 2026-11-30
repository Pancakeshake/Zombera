/* app.js - Inbuilt Fast 3D World Viewer & Prop Filler workbench controller.
   Progressive binary streaming: Terrain paints frame 1 in <300ms while roads, buildings,
   overlays, and saved props stream cleanly without blocking Orbit / WASD Fly. */

import * as THREE from 'three';
import { OrbitControls } from 'three/addons/controls/OrbitControls.js';
import {
  decodeTerrainBin, hAt, slopePct,
  buildTerrainMesh, buildRoadsGroup, buildBuildingsMesh, buildLotsMesh, buildOverlaysGroup
} from './world-loaders.js';
import { createBuildingLodManager } from './building-lod.js';
import { createPropEngine } from './prop-engine.js';
import { createPropPanel } from './prop-panel.js';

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

async function resolveCsrfToken() {
  try { if (window.parent && window.parent.__ORCH_CTRL__ && window.parent.__ORCH_CTRL__.token) return String(window.parent.__ORCH_CTRL__.token); } catch { }
  try { if (window.__ORCH_CTRL__ && window.__ORCH_CTRL__.token) return String(window.__ORCH_CTRL__.token); } catch { }
  try { const r = await fetch('/api/hub/me', { cache: 'no-store' }); if (r.ok) { const j = await r.json(); if (j && j.csrfToken) return String(j.csrfToken); } } catch { }
  return '';
}

const host = q('wv-canvas-host');
const renderer = new THREE.WebGLRenderer({ antialias: true, logarithmicDepthBuffer: true, powerPreference: 'high-performance' });
renderer.setPixelRatio(Math.min(window.devicePixelRatio || 1, 2));
renderer.outputColorSpace = THREE.SRGBColorSpace;
host.appendChild(renderer.domElement);

const scene = new THREE.Scene();
scene.background = new THREE.Color(0x0b1018);
const camera = new THREE.PerspectiveCamera(52, 1, 0.5, 120000);
const controls = new OrbitControls(camera, renderer.domElement);
controls.enableDamping = true;
controls.dampingFactor = 0.08;
controls.screenSpacePanning = false;
controls.maxPolarAngle = Math.PI * 0.495;

scene.add(new THREE.HemisphereLight(0xe6f0fa, 0x2c303a, 1.25));
const sun = new THREE.DirectionalLight(0xfff4e0, 2.0);
sun.position.set(-1800, 3200, 1600);
scene.add(sun);

const worldGroup = new THREE.Group();
scene.add(worldGroup);

const worldCtx = {
  seedId: qs.get('seed') || 'seed-1', step: 2, manifest: null, terrain: null, terrainApi: null,
  roadsGroup: null, roadSamples: null, buildingsMesh: null, plinthMesh: null, buildingCenters: null,
  lotsMesh: null, lotsLoaded: false, overlays: null, worldTris: 0, loadGen: 0
};

let propPanel = null;
const propEngine = createPropEngine(THREE, worldGroup, () => {
  if (propPanel) propPanel.renderPlacedSummary(propEngine.getSummary());
});

const buildingLod = createBuildingLodManager(THREE, worldGroup, camera, controls, st => {
  const realEl = q('wv-stat-real');
  const kitsEl = q('wv-stat-kits');
  const lodMsg = q('wv-lod-status');
  if (realEl) realEl.textContent = String(st.activeReal);
  if (kitsEl) kitsEl.textContent = st.loadedKits + (st.loadingKits ? ' (+' + st.loadingKits + ')' : '') + (st.totalKits ? '/' + st.totalKits : '');
  if (lodMsg) {
    if (!q('tg-real-buildings').checked) lodMsg.textContent = 'Real layouts paused (cubes only)';
    else if (st.loadingKits > 0) lodMsg.textContent = 'Streaming ' + st.loadingKits + ' layout mesh(es) · ' + st.activeReal + ' live';
    else if (st.activeReal > 0) lodMsg.textContent = st.activeReal + ' real buildings live · ' + st.loadedKits + ' layouts';
    else if (st.zoomedIn) lodMsg.textContent = 'No buildings within ' + st.lodRadius + ' m';
    else lodMsg.textContent = 'Zoom closer (<' + Math.round(st.lodRadius * 1.75) + ' m) for real layouts';
  }
});

function setProgress(text, hideAfterMs) {
  const bar = q('wv-progress-bar'), txt = q('wv-progress-text');
  if (txt) txt.textContent = text;
  if (bar) bar.hidden = false;
  if (hideAfterMs) setTimeout(() => { if (bar && txt && txt.textContent === text) bar.hidden = true; }, hideAfterMs);
}

function setLoadPill(text, cls) {
  const pill = q('wv-load-pill');
  if (!pill) return;
  pill.textContent = text;
  pill.className = 'wv-pill' + (cls ? ' ' + cls : '');
}

function clearWorldMeshes() {
  buildingLod.disposeSeed();
  const chip = q('wv-bldg-chip');
  if (chip) chip.hidden = true;
  for (let i = worldGroup.children.length - 1; i >= 0; i--) {
    const ch = worldGroup.children[i];
    if (ch === propEngine.propsGroup || ch === buildingLod.realGroup || (ch.material && ch.material.wireframe && !ch.name)) continue;
    worldGroup.remove(ch);
    ch.traverse(n => {
      if (n.geometry) n.geometry.dispose();
      if (n.material) (Array.isArray(n.material) ? n.material : [n.material]).forEach(m => m && m.dispose && m.dispose());
    });
  }
  Object.assign(worldCtx, {
    terrain: null, terrainApi: null, roadsGroup: null, roadSamples: null,
    buildingsMesh: null, plinthMesh: null, buildingCenters: null, lotsMesh: null, lotsLoaded: false, overlays: null, worldTris: 0
  });
}

function focusXZ(x, z, dist) {
  const y = worldCtx.terrain ? hAt(worldCtx.terrain, x, z) * worldGroup.scale.y : 0;
  const d = Number(dist) || 450;
  controls.target.set(x, y, z);
  camera.position.set(x + d * 0.55, y + d * 0.65, z + d * 0.55);
  controls.update();
}

function fitWholeMap() {
  if (!worldCtx.manifest) return;
  const b = worldCtx.manifest.crop.boundsXZ;
  const cx = (b[0] + b[2]) * 0.5, cz = (b[1] + b[3]) * 0.5;
  const span = Math.max(b[2] - b[0], b[3] - b[1], 1000);
  const cy = worldCtx.terrain ? hAt(worldCtx.terrain, cx, cz) : 60;
  controls.target.set(cx, cy, cz);
  camera.position.set(cx + span * 0.42, cy + span * 0.52, cz + span * 0.42);
  controls.update();
}

function fitCityFocus() {
  const f = worldCtx.manifest && worldCtx.manifest.focusXZ;
  if (f && f.length >= 2) focusXZ(f[0], f[1], 650);
  else fitWholeMap();
}

function focusStreetZoom() {
  const bc = worldCtx.buildingCenters;
  if (bc && bc.length >= 4) {
    const tx = controls.target.x, tz = controls.target.z;
    let bestI = 0, bestD = Infinity;
    for (let i = 0; i < bc.length; i += 4) {
      const d = (bc[i] - tx) * (bc[i] - tx) + (bc[i + 2] - tz) * (bc[i + 2] - tz);
      if (d < bestD) { bestD = d; bestI = i; }
    }
    focusXZ(bc[bestI], bc[bestI + 2], 145);
    buildingLod.update(performance.now(), true);
    return;
  }
  const s = worldCtx.manifest && worldCtx.manifest.sites && worldCtx.manifest.sites[0];
  if (s) focusXZ(s.x, s.z, 165);
  else fitCityFocus();
}

function applyLayerToggles() {
  if (worldCtx.terrainApi) {
    worldCtx.terrainApi.mesh.visible = q('tg-terrain').checked;
    worldCtx.terrainApi.waterMesh.visible = q('tg-water').checked;
  }
  if (worldCtx.roadsGroup) worldCtx.roadsGroup.visible = q('tg-roads').checked;
  if (worldCtx.buildingsMesh) worldCtx.buildingsMesh.visible = q('tg-buildings').checked;
  if (worldCtx.plinthMesh) worldCtx.plinthMesh.visible = q('tg-buildings').checked;
  buildingLod.setBuildingsVisible(q('tg-buildings').checked);
  buildingLod.setEnabled(q('tg-real-buildings').checked);
  if (worldCtx.lotsMesh) worldCtx.lotsMesh.visible = q('tg-lots').checked;
  if (worldCtx.overlays) {
    worldCtx.overlays.waterways.visible = q('tg-waterways').checked;
    worldCtx.overlays.infra.visible = q('tg-infra').checked;
    worldCtx.overlays.sitesGroup.visible = q('tg-sites').checked;
  }
  propEngine.setVisible(q('tg-props').checked);
}

async function ensureLotsLoaded() {
  if (worldCtx.lotsLoaded || !worldCtx.manifest) return;
  worldCtx.lotsLoaded = true;
  setProgress('Streaming 23k lots binary...', 0);
  const r = await fetch('/api/world/viewer/' + encodeURIComponent(worldCtx.seedId) + '/lots.bin');
  if (!r.ok) return;
  const mesh = buildLotsMesh(THREE, await r.arrayBuffer());
  if (mesh) { worldCtx.lotsMesh = mesh; mesh.visible = q('tg-lots').checked; worldGroup.add(mesh); }
  setProgress('Lots ready', 900);
}

async function loadSeed(seedId, step) {
  const gen = ++worldCtx.loadGen;
  worldCtx.seedId = seedId;
  worldCtx.step = step;
  const t0 = performance.now();

  clearWorldMeshes();
  q('tg-lots').checked = false;
  setLoadPill('Loading ' + seedId + '...', 'warn');
  setProgress('Fetching manifest + binary terrain...');

  const base = '/api/world/viewer/' + encodeURIComponent(seedId);
  const [mRes, tRes] = await Promise.all([fetch(base + '/manifest'), fetch(base + '/terrain.bin?step=' + step)]);
  if (gen !== worldCtx.loadGen) return;
  if (!mRes.ok || !tRes.ok) {
    setLoadPill('Scene unavailable', 'warn');
    setProgress('Could not load ' + seedId + ' (HTTP ' + mRes.status + '/' + tRes.status + ')');
    return;
  }

  const [manifest, tBuf] = await Promise.all([mRes.json(), tRes.arrayBuffer()]);
  if (gen !== worldCtx.loadGen) return;
  worldCtx.manifest = manifest;

  const tData = decodeTerrainBin(tBuf);
  worldCtx.terrain = tData;
  const tApi = buildTerrainMesh(THREE, tData);
  worldCtx.terrainApi = tApi;
  worldCtx.worldTris += tApi.tris;
  worldGroup.add(tApi.mesh, tApi.waterMesh);

  const siteSel = q('wv-site-jump');
  if (siteSel) {
    while (siteSel.options.length > 1) siteSel.remove(1);
    (manifest.sites || []).slice(0, 80).forEach(s => {
      const opt = document.createElement('option');
      opt.value = s.x + ',' + s.z;
      opt.textContent = (s.name || s.kind || 'Site') + ' (' + Math.round(s.x) + ',' + Math.round(s.z) + ')';
      siteSel.appendChild(opt);
    });
  }

  if (qs.has('x') && qs.has('z') && gen === 1) focusXZ(Number(qs.get('x')), Number(qs.get('z')), Number(qs.get('dist') || 400));
  else fitCityFocus();
  applyLayerToggles();

  const firstMs = Math.round(performance.now() - t0);
  q('wv-stat-first').textContent = firstMs + ' ms';
  setLoadPill(seedId + ' · ' + firstMs + ' ms', 'ok');
  setProgress('Terrain ready (' + firstMs + ' ms) · streaming major roads & buildings...');

  // Wave 2: lightweight major roads + buildings + saved props (fast over LAN)
  const loadMajorRoads = fetch(base + '/roads.bin?tier=major').then(r => (r.ok ? r.arrayBuffer() : null)).then(buf => {
    if (!buf || gen !== worldCtx.loadGen) return;
    const rd = buildRoadsGroup(THREE, buf);
    worldCtx.roadsGroup = rd.group; worldCtx.roadSamples = rd.roadSamples;
    rd.group.visible = q('tg-roads').checked; worldGroup.add(rd.group);
  });
  const loadBuildings = fetch(base + '/buildings.bin').then(r => (r.ok ? r.arrayBuffer() : null)).then(buf => {
    if (!buf || gen !== worldCtx.loadGen) return;
    const b = buildBuildingsMesh(THREE, buf);
    worldCtx.buildingsMesh = b.mesh; worldCtx.plinthMesh = b.plinthMesh;
    worldCtx.buildingCenters = b.centers; worldCtx.worldTris += b.tris;
    if (b.mesh) { b.mesh.visible = q('tg-buildings').checked; worldGroup.add(b.mesh); }
    if (b.plinthMesh) { b.plinthMesh.visible = q('tg-buildings').checked; worldGroup.add(b.plinthMesh); }
    q('wv-layer-summary').textContent = b.count.toLocaleString() + ' bldgs';
    buildingLod.attachBuildings(b);
  });
  const loadSavedProps = fetch(base + '/custom-props', { cache: 'no-store' }).then(r => (r.ok ? r.json() : null)).then(j => {
    if (!j || !j.ok || gen !== worldCtx.loadGen) return;
    propEngine.loadItems(j.items || []);
  });

  await Promise.allSettled([loadMajorRoads, loadBuildings, loadSavedProps]);
  if (gen !== worldCtx.loadGen) return;
  q('wv-stat-wtris').textContent = (worldCtx.worldTris / 1e3).toFixed(0) + 'k';
  setProgress('World interactive (' + Math.round(performance.now() - t0) + ' ms) · streaming local streets...', 1800);

  // Wave 3: background overlays, local streets, and deferred prop catalogue (never blocks first paint)
  propPanel.loadInitial();
  fetch(base + '/overlays').then(r => (r.ok ? r.json() : null)).then(ov => {
    if (!ov || gen !== worldCtx.loadGen) return;
    const g = buildOverlaysGroup(THREE, ov, worldCtx.terrain);
    worldCtx.overlays = g; worldGroup.add(g.waterways, g.infra, g.sitesGroup); applyLayerToggles();
  }).catch(() => {});
  fetch(base + '/roads.bin?tier=local').then(r => (r.ok ? r.arrayBuffer() : null)).then(buf => {
    if (!buf || gen !== worldCtx.loadGen) return;
    const local = buildRoadsGroup(THREE, buf);
    if (worldCtx.roadsGroup) {
      while (local.group.children.length) worldCtx.roadsGroup.add(local.group.children[0]);
    } else {
      worldCtx.roadsGroup = local.group; local.group.visible = q('tg-roads').checked; worldGroup.add(local.group);
    }
  }).catch(() => {});
}

const raycaster = new THREE.Raycaster();
const pointer = new THREE.Vector2();
let brushDown = false, lastBrushX = 0, lastBrushZ = 0;

function raycastTerrain(ev) {
  const rect = renderer.domElement.getBoundingClientRect();
  pointer.x = ((ev.clientX - rect.left) / rect.width) * 2 - 1;
  pointer.y = -((ev.clientY - rect.top) / rect.height) * 2 + 1;
  raycaster.setFromCamera(pointer, camera);
  if (!worldCtx.terrainApi || !worldCtx.terrainApi.mesh.visible) return null;
  const hits = raycaster.intersectObject(worldCtx.terrainApi.mesh, false);
  return hits.length ? hits[0].point : null;
}

let pointerDownXY = null;
renderer.domElement.addEventListener('pointermove', ev => {
  const pt = raycastTerrain(ev);
  const tool = propPanel.getTool();
  if (tool === 'orbit') {
    const bHit = buildingLod.pickAt(raycaster);
    if (bHit) {
      q('wv-readout').textContent = 'Building: ' + bHit.name + ' (' + bHit.useName + ' · '
        + bHit.width.toFixed(1) + '×' + bHit.depth.toFixed(1) + 'm · H ' + bHit.height.toFixed(1) + 'm) · Click to inspect';
      propEngine.updateGhost(null, 0, 0, 0, 0, 1, false);
      return;
    }
  }
  if (!pt || !worldCtx.terrain) { propEngine.updateGhost(null, 0, 0, 0, 0, 1, false); return; }
  const x = pt.x, z = pt.z, y = hAt(worldCtx.terrain, x, z), sl = slopePct(worldCtx.terrain, x, z);
  q('wv-readout').textContent = 'X ' + x.toFixed(1) + '  Y ' + y.toFixed(1) + '  Z ' + z.toFixed(1) + '  ·  slope ' + sl.toFixed(1) + '%  ·  mode: ' + tool;
  if (tool !== 'place' && tool !== 'brush') { propEngine.updateGhost(null, 0, 0, 0, 0, 1, false); return; }
  const active = propPanel.getActiveProp(), opts = propPanel.getPlaceOpts();
  propEngine.updateGhost(active, x, y, z, opts.yawDeg, opts.scale, Boolean(active));
  if (tool === 'brush' && brushDown && active) {
    const sp = Math.max(2, Number(q('wv-fill-spacing').value || 10));
    if (Math.hypot(x - lastBrushX, z - lastBrushZ) >= sp) {
      const pal = propPanel.getPalette();
      propEngine.addOne(pal.length ? pal[Math.floor(Math.random() * pal.length)] : active, x, z, opts, worldCtx, true);
      lastBrushX = x; lastBrushZ = z;
    }
  }
});

renderer.domElement.addEventListener('pointerdown', ev => {
  if (ev.button !== 0) return;
  const tool = propPanel.getTool();
  if (tool === 'orbit') { pointerDownXY = [ev.clientX, ev.clientY]; return; }
  const pt = raycastTerrain(ev);
  if (!pt) return;
  if (tool === 'place') {
    const active = propPanel.getActiveProp();
    if (active) propEngine.addOne(active, pt.x, pt.z, propPanel.getPlaceOpts(), worldCtx, false);
  } else if (tool === 'brush') {
    brushDown = true; controls.enabled = false;
    const pal = propPanel.getPalette(), pick = pal.length ? pal[Math.floor(Math.random() * pal.length)] : propPanel.getActiveProp();
    if (pick) { propEngine.addOne(pick, pt.x, pt.z, propPanel.getPlaceOpts(), worldCtx, false); lastBrushX = pt.x; lastBrushZ = pt.z; }
  } else if (tool === 'erase') {
    propEngine.removeNear(pt.x, pt.z, Math.max(8, Number(q('wv-fill-spacing').value || 12)));
  }
});
window.addEventListener('pointerup', ev => {
  if (brushDown) { brushDown = false; controls.enabled = true; }
  if (pointerDownXY && propPanel.getTool() === 'orbit') {
    const moved = Math.hypot(ev.clientX - pointerDownXY[0], ev.clientY - pointerDownXY[1]);
    pointerDownXY = null;
    if (moved < 5) {
      const rect = renderer.domElement.getBoundingClientRect();
      pointer.x = ((ev.clientX - rect.left) / rect.width) * 2 - 1;
      pointer.y = -((ev.clientY - rect.top) / rect.height) * 2 + 1;
      raycaster.setFromCamera(pointer, camera);
      const hit = buildingLod.pickAt(raycaster);
      const chip = q('wv-bldg-chip');
      if (hit && chip) {
        q('wv-bldg-chip-txt').textContent = hit.name + ' (' + hit.useName + ' · ' + hit.width.toFixed(0) + '×' + hit.depth.toFixed(0) + 'm)';
        q('wv-bldg-chip-link').href = '/building-viewer/?id=' + encodeURIComponent(hit.name);
        chip.hidden = false;
      } else if (chip) {
        chip.hidden = true;
      }
    }
  }
});

const held = new Set();
window.addEventListener('keydown', ev => {
  if (ev.target && (ev.target.tagName === 'INPUT' || ev.target.tagName === 'SELECT')) return;
  if (ev.code === 'Escape') { propPanel.setTool('orbit'); return; }
  if (ev.code === 'KeyR' && propPanel.getTool() !== 'orbit') { propPanel.adjustYaw(15); return; }
  if (ev.code === 'BracketLeft') { propPanel.adjustScale(0.9); return; }
  if (ev.code === 'BracketRight') { propPanel.adjustScale(1.1); return; }
  if (['KeyW', 'KeyA', 'KeyS', 'KeyD', 'KeyQ', 'KeyE', 'ShiftLeft', 'ShiftRight'].includes(ev.code)) held.add(ev.code);
});
window.addEventListener('keyup', ev => held.delete(ev.code));
window.addEventListener('blur', () => held.clear());

function tickFly(dt) {
  let f = (held.has('KeyW') ? 1 : 0) - (held.has('KeyS') ? 1 : 0);
  let r = (held.has('KeyD') ? 1 : 0) - (held.has('KeyA') ? 1 : 0);
  let u = (held.has('KeyE') ? 1 : 0) - (held.has('KeyQ') ? 1 : 0);
  if (!f && !r && !u) return;
  const fwd = new THREE.Vector3(); camera.getWorldDirection(fwd); fwd.y = 0;
  if (fwd.lengthSq() < 1e-6) fwd.set(0, 0, -1); else fwd.normalize();
  const right = new THREE.Vector3().crossVectors(fwd, camera.up).normalize();
  const move = new THREE.Vector3().addScaledVector(fwd, f).addScaledVector(right, r);
  move.y += u;
  const fast = held.has('ShiftLeft') || held.has('ShiftRight');
  move.normalize().multiplyScalar(Math.max(80, camera.position.distanceTo(controls.target)) * (fast ? 2.4 : 0.75) * dt);
  camera.position.add(move); controls.target.add(move);
}

propPanel = createPropPanel({
  onToolChanged: tool => { controls.enabled = (tool !== 'brush' || !brushDown); },
  onAutoFill: (palette, opts) => propEngine.autoFill(palette, { ...opts, cx: controls.target.x, cz: controls.target.z }, worldCtx),
  onUndo: () => propEngine.undo(),
  onClear: () => propEngine.clear(),
  onRemoveGroup: id => propEngine.removeByPropId(id),
  onFocusXZ: (x, z, d) => focusXZ(x, z, d)
});

q('wv-seed-select').value = worldCtx.seedId;
q('wv-seed-select').addEventListener('change', e => loadSeed(e.target.value, worldCtx.step));
q('wv-quality-select').addEventListener('change', e => loadSeed(worldCtx.seedId, Number(e.target.value) || 2));
q('wv-site-jump').addEventListener('change', e => {
  if (!e.target.value) return;
  const p = e.target.value.split(','); focusXZ(Number(p[0]), Number(p[1]), 260);
  buildingLod.update(performance.now(), true);
});
document.querySelectorAll('#wv-terrain-modes .wv-seg-btn').forEach(b => {
  b.addEventListener('click', () => {
    document.querySelectorAll('#wv-terrain-modes .wv-seg-btn').forEach(x => x.setAttribute('aria-pressed', x === b ? 'true' : 'false'));
    if (worldCtx.terrainApi) worldCtx.terrainApi.setMode(b.dataset.mode);
  });
});
['tg-terrain', 'tg-water', 'tg-roads', 'tg-buildings', 'tg-real-buildings', 'tg-waterways', 'tg-infra', 'tg-sites', 'tg-props'].forEach(id => { const n = q(id); if (n) n.addEventListener('change', applyLayerToggles); });
q('wv-lod-radius').addEventListener('input', e => {
  const r = Number(e.target.value) || 420;
  q('wv-lod-val').textContent = r + ' m';
  buildingLod.setLodRadius(r);
});
q('tg-lots').addEventListener('change', () => { if (q('tg-lots').checked && !worldCtx.lotsLoaded) ensureLotsLoaded(); else applyLayerToggles(); });
q('wv-cam-street').addEventListener('click', focusStreetZoom);
q('wv-cam-city').addEventListener('click', fitCityFocus);
q('wv-cam-all').addEventListener('click', fitWholeMap);
q('wv-cam-top').addEventListener('click', () => { const t = controls.target, d = Math.max(180, camera.position.distanceTo(t)); camera.position.set(t.x + 1, t.y + d, t.z + 1); controls.update(); });

q('wv-save-props').addEventListener('click', async () => {
  const btn = q('wv-save-props'); btn.disabled = true;
  try {
    const tok = await resolveCsrfToken();
    const r = await fetch('/api/world/viewer/' + encodeURIComponent(worldCtx.seedId) + '/custom-props', {
      method: 'POST', headers: { 'Content-Type': 'application/json', 'X-Orch-Token': tok },
      body: JSON.stringify({ items: propEngine.getItems() })
    });
    const j = await r.json();
    if (j && j.ok) { propEngine.markClean(); setProgress('Saved ' + j.count + ' props for ' + worldCtx.seedId, 1800); }
    else setProgress('Save failed: ' + ((j && j.error) || ('HTTP ' + r.status)), 2600);
  } catch (e) { setProgress('Save error: ' + String(e), 2600); }
  finally { btn.disabled = false; }
});

q('wv-export-props').addEventListener('click', () => {
  const blob = new Blob([JSON.stringify({ seedId: worldCtx.seedId, exportedUtc: new Date().toISOString(), items: propEngine.getItems() }, null, 2)], { type: 'application/json' });
  const a = document.createElement('a'); a.href = URL.createObjectURL(blob); a.download = worldCtx.seedId + '-world-props.json'; a.click();
  setTimeout(() => URL.revokeObjectURL(a.href), 1000);
});

q('wv-open-game-tab')?.addEventListener('click', () => {
  const x = Math.round(controls.target.x), z = Math.round(controls.target.z);
  try {
    if (window.self !== window.top) {
      if (typeof window.parent.__orchOpenGameTab === 'function') return window.parent.__orchOpenGameTab(worldCtx.seedId, x, z);
      return window.parent.postMessage({ type: 'orch.openGameTab', seed: worldCtx.seedId, x, z }, window.location.origin);
    }
  } catch { }
  window.location.href = '/game-sim/index.html?seed=' + encodeURIComponent(worldCtx.seedId) + '&x=' + x + '&z=' + z;
});
(() => {
  const btn = q('wv-close-fulltab');
  let standalone = false; try { standalone = window.self === window.top; } catch { }
  if (!btn || !standalone) return;
  btn.hidden = false;
  btn.addEventListener('click', () => {
    if (propEngine.getSummary().dirty && !window.confirm('You have unsaved prop placements. Close World 3D Viewer anyway?')) return;
    if (window.chrome && window.chrome.webview) return window.location.replace('/#world');
    window.close(); setTimeout(() => window.location.replace('/#world'), 150);
  });
})();
window.addEventListener('message', ev => {
  if (!ev.data || ev.data.type !== 'seedview.focus') return;
  const x = Number(ev.data.x), z = Number(ev.data.z);
  if (Number.isFinite(x) && Number.isFinite(z)) focusXZ(x, z, 360);
});
function resize() {
  const w = Math.max(1, host.clientWidth), h = Math.max(1, host.clientHeight);
  camera.aspect = w / h; camera.updateProjectionMatrix(); renderer.setSize(w, h, false);
}
new ResizeObserver(resize).observe(host); resize();
let lastTs = performance.now(), frames = 0, fpsTs = lastTs;
renderer.setAnimationLoop(() => {
  const now = performance.now(), dt = Math.min((now - lastTs) / 1000, 0.1);
  lastTs = now; tickFly(dt); controls.update(); buildingLod.update(now); renderer.render(scene, camera);
  frames++;
  if (now - fpsTs >= 600) {
    const fps = Math.round((frames * 1000) / (now - fpsTs)), badge = q('wv-fps');
    if (badge) { badge.textContent = fps + ' fps'; badge.className = 'wv-badge ' + (fps >= 45 ? 'ok' : (fps >= 25 ? 'warn' : 'over')); }
    q('wv-stat-calls').textContent = String(renderer.info.render.calls); frames = 0; fpsTs = now;
  }
});
const isRemoteLan = !/^(localhost|127\.0\.0\.1|\[::1\])$/i.test(location.hostname);
const initStep = Number(qs.get('step')) || (isRemoteLan ? 4 : 2);
q('wv-quality-select').value = String(initStep);
loadSeed(worldCtx.seedId, initStep);
