/* sim-client.js - Drives Zombera's exact C# Traffic/Crowd/Population/Indoor simulation
   from the World 3D Viewer with smooth 60fps interpolation and distance-driven LOD swaps:
   - Far cars -> InstancedMesh placeholder; Close cars (<=carRealDist) -> real Zombera FBX vehicles
   - Far pedestrians -> InstancedMesh placeholder; Close peds (<=pedRealDist) -> real UMA humans
   - Far buildings -> pure data states; Close/pinned buildings -> cutaway interior + live UMA people. */

import { hAt } from './world-loaders.js';
import { createSimAssetBank, vehicleSpec, OUTFIT_COLORS } from './sim-assets.js';
import { createInteriorMaterializer } from './sim-interior.js';
import { createSimPanel } from './sim-panel.js';

const MAX_CARS_POOL = 96;
const MAX_PEDS_POOL = 80;

function lerpAngle(a, b, t) {
  let d = b - a;
  while (d > Math.PI) d -= Math.PI * 2;
  while (d < -Math.PI) d += Math.PI * 2;
  return a + d * t;
}

export function initWorldSim(ctx) {
  const { THREE, worldGroup, camera, controls, worldCtx, buildingLod, resolveCsrfToken, focusXZ } = ctx;

  const simRoot = new THREE.Group();
  simRoot.name = 'world-sim-root';
  worldGroup.add(simRoot);

  const assets = createSimAssetBank(THREE);
  const { carProxy, pedProxy } = assets.createProxyPools(MAX_CARS_POOL, MAX_PEDS_POOL);
  const realCarsGroup = new THREE.Group(); realCarsGroup.name = 'sim-cars-real';
  const realPedsGroup = new THREE.Group(); realPedsGroup.name = 'sim-peds-real';
  const rings = assets.createLodRings();
  simRoot.add(carProxy, pedProxy, realCarsGroup, realPedsGroup, rings.group);

  const interiors = createInteriorMaterializer(THREE, worldGroup, buildingLod, assets);

  const cfg = {
    enabled: false,
    running: false,
    speed: 1,
    outbreak: 0,
    carRealDist: 95,
    pedRealDist: 55,
    peekDist: 58,
    autoPeek: true,
    showRings: true,
    focusPinned: false,
    pinX: 0,
    pinZ: 0,
    pinnedBuildingIdx: null,
    pendingSetHour: null,
    pendingReset: false,
    maxCars: 48,
    maxPeds: 40
  };

  const carStates = new Map();
  const pedStates = new Map();
  const realCarVisuals = new Map();
  const realPedVisuals = new Map();

  let inFlight = false;
  let pollAccum = 0;
  let lastFrame = null;
  let simTimeSec = 0;
  let csrfCache = '';

  const m4 = new THREE.Matrix4();
  const posV = new THREE.Vector3();
  const quat = new THREE.Quaternion();
  const sclV = new THREE.Vector3();
  const yUp = new THREE.Vector3(0, 1, 0);
  const colTmp = new THREE.Color();
  const fwdV = new THREE.Vector3();

  async function ensureToken() {
    if (csrfCache) return csrfCache;
    csrfCache = await resolveCsrfToken();
    return csrfCache;
  }

  function currentFocus() {
    if (cfg.focusPinned) return { x: cfg.pinX, z: cfg.pinZ };
    return { x: controls.target.x, z: controls.target.z };
  }

  function flyToNearestCity(dist) {
    const sites = (worldCtx.manifest && worldCtx.manifest.sites) || [];
    const pick = sites.find(s => /city/i.test(s.kind || '')) || sites.find(s => /town/i.test(s.kind || '')) || sites[0];
    if (pick) {
      focusXZ(pick.x, pick.z, dist || 190);
      buildingLod.update(performance.now(), true);
    }
  }

  function hasBuildingNearTarget() {
    const bc = worldCtx.buildingCenters;
    if (!bc || bc.length < 4) return false;
    const tx = controls.target.x, tz = controls.target.z;
    for (let i = 0; i < bc.length; i += 4) {
      const dx = bc[i] - tx, dz = bc[i + 2] - tz;
      if (dx * dx + dz * dz <= 240 * 240) return true;
    }
    return false;
  }

  function startIfNeeded() {
    if (!cfg.enabled) {
      cfg.enabled = true;
      cfg.running = true;
      simRoot.visible = true;
      assets.loadUmaBody();
      const tg = document.getElementById('tg-sim');
      if (tg) tg.checked = true;
      if (!hasBuildingNearTarget() || camera.position.distanceTo(controls.target) > 650) {
        flyToNearestCity(195);
      }
      panel.syncControls(cfg);
      pollServer(0.08);
    }
  }

  function setVisible(v) {
    simRoot.visible = Boolean(v) && cfg.enabled;
    interiors.rootGroup.visible = Boolean(v) && cfg.enabled;
    if (!v) interiors.clearAll();
  }

  function clearRuntimeVisuals() {
    carStates.clear();
    pedStates.clear();
    carProxy.count = 0;
    pedProxy.count = 0;
    for (const v of realCarVisuals.values()) realCarsGroup.remove(v.root);
    realCarVisuals.clear();
    for (const v of realPedVisuals.values()) {
      realPedsGroup.remove(v.root);
      if (v.labelObj) v.labelObj.dispose();
    }
    realPedVisuals.clear();
    interiors.clearAll();
    lastFrame = null;
  }

  function onSeedChanged() {
    cfg.pinnedBuildingIdx = null;
    cfg.focusPinned = false;
    cfg.pendingReset = true;
    clearRuntimeVisuals();
    panel.renderInspectBuilding(null);
    if (cfg.enabled) pollServer(0.08);
  }

  async function pollServer(stepDt) {
    if (inFlight || !cfg.enabled || !worldCtx.seedId) return;
    inFlight = true;
    try {
      const tok = await ensureToken();
      const foc = currentFocus();
      const groundY = worldCtx.terrain ? hAt(worldCtx.terrain, camera.position.x, camera.position.z) : 0;
      const camAlt = Math.max(0, camera.position.y - groundY);
      const allowAutoPeek = cfg.autoPeek && camAlt <= cfg.peekDist * 1.25;
      camera.getWorldDirection(fwdV);
      const body = {
        dt: Math.min(0.22, Math.max(0.04, stepDt)),
        focusX: foc.x,
        focusZ: foc.z,
        camX: camera.position.x,
        camY: camera.position.y,
        camZ: camera.position.z,
        facingX: fwdV.x,
        facingZ: fwdV.z,
        simSpeed: cfg.running ? cfg.speed : 0,
        outbreak: cfg.outbreak,
        setHour: cfg.pendingSetHour,
        carRealDist: cfg.carRealDist,
        pedRealDist: cfg.pedRealDist,
        peekDist: cfg.peekDist,
        autoPeek: allowAutoPeek,
        pinnedBuildingIdx: cfg.pinnedBuildingIdx,
        maxCars: cfg.maxCars,
        maxPeds: cfg.maxPeds,
        reset: cfg.pendingReset
      };
      cfg.pendingSetHour = null;
      cfg.pendingReset = false;

      const r = await fetch('/api/world/sim/' + encodeURIComponent(worldCtx.seedId) + '/step', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', 'X-Orch-Token': tok },
        body: JSON.stringify(body)
      });
      if (!r.ok) return;
      const frame = await r.json();
      if (!frame || !frame.ok) return;
      ingestFrame(frame);
    } catch { }
    finally { inFlight = false; }
  }

  function ingestFrame(frame) {
    lastFrame = frame;

    const seenCars = new Set();
    for (const c of frame.cars || []) {
      seenCars.add(c.id);
      let s = carStates.get(c.id);
      if (!s) {
        s = { id: c.id, x: c.x, y: c.y, z: c.z, yaw: c.yaw, tx: c.x, ty: c.y, tz: c.z, tyaw: c.yaw, speed: c.speed, kind: c.kind, state: c.state, lod: c.lod };
        carStates.set(c.id, s);
      } else {
        s.tx = c.x; s.ty = c.y; s.tz = c.z; s.tyaw = c.yaw;
        s.speed = c.speed; s.kind = c.kind; s.state = c.state; s.lod = c.lod;
      }
    }
    for (const id of Array.from(carStates.keys())) if (!seenCars.has(id)) carStates.delete(id);

    const seenPeds = new Set();
    for (const p of frame.pedestrians || []) {
      seenPeds.add(p.id);
      let s = pedStates.get(p.id);
      if (!s) {
        s = { id: p.id, x: p.x, y: p.y, z: p.z, yaw: p.yaw, tx: p.x, ty: p.y, tz: p.z, tyaw: p.yaw, speed: p.speed, gait: p.gait, paused: p.paused, fleeing: p.fleeing, bodyIdx: p.bodyIdx, name: p.name, lod: p.lod };
        pedStates.set(p.id, s);
      } else {
        s.tx = p.x; s.ty = p.y; s.tz = p.z; s.tyaw = p.yaw;
        s.speed = p.speed; s.gait = p.gait; s.paused = p.paused; s.fleeing = p.fleeing; s.lod = p.lod;
      }
    }
    for (const id of Array.from(pedStates.keys())) if (!seenPeds.has(id)) pedStates.delete(id);

    panel.renderFrame(frame, cfg);
  }

  function tick(dt) {
    if (!cfg.enabled) return;
    simTimeSec += dt;
    pollAccum += dt;
    if (pollAccum >= 0.11 && !inFlight) {
      const stepDt = pollAccum;
      pollAccum = 0;
      pollServer(stepDt);
    }

    const foc = currentFocus();
    const fy = worldCtx.terrain ? hAt(worldCtx.terrain, foc.x, foc.z) : 0;
    rings.group.visible = cfg.showRings && simRoot.visible;
    if (rings.group.visible) rings.update(foc.x, fy, foc.z, cfg.pedRealDist, cfg.carRealDist, 260, cfg.focusPinned);

    if (!simRoot.visible) return;
    const alpha = Math.min(1, dt * 11);
    renderCars(alpha);
    renderPedestrians(alpha);
    if (lastFrame) interiors.sync(lastFrame.peekBuildings, dt, simTimeSec);
  }

  function renderCars(alpha) {
    let proxyCount = 0;
    const activeRealIds = new Set();
    const cam = camera.position;

    for (const c of carStates.values()) {
      c.x += (c.tx - c.x) * alpha;
      c.y += (c.ty - c.y) * alpha;
      c.z += (c.tz - c.z) * alpha;
      c.yaw = lerpAngle(c.yaw, c.tyaw, alpha);

      const dist = Math.hypot(c.x - cam.x, c.y - cam.y, c.z - cam.z);
      const isReal = dist <= cfg.carRealDist;
      const spec = vehicleSpec(c.kind);

      if (isReal) {
        activeRealIds.add(c.id);
        let vis = realCarVisuals.get(c.id);
        if (!vis) {
          vis = assets.createDetailedVehicleGroup(c.kind);
          realCarsGroup.add(vis.root);
          realCarVisuals.set(c.id, vis);
        }
        vis.root.position.set(c.x, c.y + 0.06, c.z);
        vis.root.rotation.y = c.yaw;
        const braking = c.state !== 'Running' || c.speed < 1.2;
        vis.brakeMat.opacity = braking ? 0.95 : 0.2;
      } else if (proxyCount < MAX_CARS_POOL) {
        posV.set(c.x, c.y + spec.h * 0.45 + 0.08, c.z);
        quat.setFromAxisAngle(yUp, c.yaw);
        sclV.set(spec.wid, spec.h * 0.85, spec.len);
        m4.compose(posV, quat, sclV);
        carProxy.setMatrixAt(proxyCount, m4);
        colTmp.setHex(spec.color);
        carProxy.setColorAt(proxyCount, colTmp);
        proxyCount++;
      }
    }

    carProxy.count = proxyCount;
    carProxy.instanceMatrix.needsUpdate = true;
    if (carProxy.instanceColor) carProxy.instanceColor.needsUpdate = true;

    for (const [id, vis] of realCarVisuals) {
      if (!activeRealIds.has(id)) { realCarsGroup.remove(vis.root); realCarVisuals.delete(id); }
    }
  }

  function renderPedestrians(alpha) {
    let proxyCount = 0;
    const activeRealIds = new Set();
    const cam = camera.position;

    for (const p of pedStates.values()) {
      p.x += (p.tx - p.x) * alpha;
      p.y += (p.ty - p.y) * alpha;
      p.z += (p.tz - p.z) * alpha;
      p.yaw = lerpAngle(p.yaw, p.tyaw, alpha);

      const dist = Math.hypot(p.x - cam.x, p.y - cam.y, p.z - cam.z);
      const isReal = dist <= cfg.pedRealDist;
      const walkBob = (!p.paused && p.speed > 0.15) ? Math.abs(Math.sin(simTimeSec * (p.fleeing ? 11 : 7) + p.id)) * 0.08 : 0;

      if (isReal) {
        activeRealIds.add(p.id);
        let vis = realPedVisuals.get(p.id);
        if (!vis) {
          vis = assets.createRealHumanGroup(p.bodyIdx, false);
          realPedsGroup.add(vis.root);
          realPedVisuals.set(p.id, vis);
        }
        vis.root.position.set(p.x, p.y + walkBob, p.z);
        vis.root.rotation.y = p.yaw;
        vis.bodyPivot.rotation.z = (!p.paused && p.speed > 0.15) ? Math.sin(simTimeSec * 7 + p.id) * 0.05 : 0;
      } else if (proxyCount < MAX_PEDS_POOL) {
        posV.set(p.x, p.y + walkBob, p.z);
        quat.setFromAxisAngle(yUp, p.yaw);
        sclV.set(1, 1, 1);
        m4.compose(posV, quat, sclV);
        pedProxy.setMatrixAt(proxyCount, m4);
        colTmp.setHex(p.fleeing ? 0xf87171 : OUTFIT_COLORS[Math.abs(p.bodyIdx) % OUTFIT_COLORS.length]);
        pedProxy.setColorAt(proxyCount, colTmp);
        proxyCount++;
      }
    }

    pedProxy.count = proxyCount;
    pedProxy.instanceMatrix.needsUpdate = true;
    if (pedProxy.instanceColor) pedProxy.instanceColor.needsUpdate = true;

    for (const [id, vis] of realPedVisuals) {
      if (!activeRealIds.has(id)) { realPedsGroup.remove(vis.root); realPedVisuals.delete(id); }
    }
  }

  async function inspectBuilding(buildingIdx) {
    if (!worldCtx.seedId || buildingIdx < 0) return;
    startIfNeeded();
    try {
      const r = await fetch('/api/world/sim/' + encodeURIComponent(worldCtx.seedId) + '/building/' + buildingIdx
        + '?camX=' + camera.position.x.toFixed(1) + '&camZ=' + camera.position.z.toFixed(1));
      if (!r.ok) return;
      const j = await r.json();
      if (j && j.ok && j.building) {
        panel.openSimTab();
        panel.renderInspectBuilding(j.building);
      }
    } catch { }
  }

  function peekBuilding(b) {
    if (!b) return;
    startIfNeeded();
    cfg.pinnedBuildingIdx = b.buildingIdx;
    focusXZ(b.x, b.z, 26);
    buildingLod.update(performance.now(), true);
    pollServer(0.06);
  }

  const panel = createSimPanel({
    onTabOpened: () => startIfNeeded(),
    onToggleRun: () => {
      if (!cfg.enabled) { startIfNeeded(); return; }
      cfg.running = !cfg.running;
      panel.syncControls(cfg);
      pollServer(0.06);
    },
    onReset: () => {
      cfg.enabled = true;
      cfg.running = true;
      cfg.pinnedBuildingIdx = null;
      cfg.pendingReset = true;
      clearRuntimeVisuals();
      panel.syncControls(cfg);
      pollServer(0.08);
    },
    onSpeed: v => { cfg.speed = v; panel.syncControls(cfg); },
    onHour: h => { cfg.pendingSetHour = h; startIfNeeded(); pollServer(0.06); },
    onOutbreak: v => { cfg.outbreak = v; if (cfg.enabled) pollServer(0.06); },
    onPinFocus: pin => {
      cfg.focusPinned = Boolean(pin);
      if (cfg.focusPinned) { cfg.pinX = controls.target.x; cfg.pinZ = controls.target.z; }
      panel.syncControls(cfg);
      if (cfg.enabled) pollServer(0.06);
    },
    onShowRings: v => { cfg.showRings = Boolean(v); },
    onAutoPeek: v => { cfg.autoPeek = Boolean(v); if (!v && cfg.pinnedBuildingIdx === null) interiors.clearAll(); },
    onCarRealDist: v => { cfg.carRealDist = v; },
    onPedRealDist: v => { cfg.pedRealDist = v; },
    onPeekBuilding: b => peekBuilding(b),
    onFlyCity: () => { startIfNeeded(); flyToNearestCity(170); pollServer(0.06); },
    onClearPeek: () => { cfg.pinnedBuildingIdx = null; interiors.clearAll(); pollServer(0.06); }
  });

  return {
    simRoot,
    interiorsRoot: interiors.rootGroup,
    tick,
    onSeedChanged,
    setVisible,
    inspectBuilding,
    openSimTab: () => { panel.openSimTab(); startIfNeeded(); },
    isEnabled: () => cfg.enabled
  };
}
