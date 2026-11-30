/* unity-rts-ghosts.js - Standalone ES module porting Unity Zombera's
   RightClickMoveGhostPreviewController.cs, RightClickMoveGhostPool.cs, and
   SquadCommandVisualizer.cs for Three.js WebGL Game Sim. Zero external URLs. */

const HOLD_THRESHOLD_MS = 120, DRAG_THRESHOLD_PX = 10, ROTATE_DEADZONE_M = 0.6;
const MAX_GHOSTS = 12, MAX_ORDER_LINES = 12, LINE_SEGMENTS = 10;
const LINE_ARRIVE_DIST = 1.1, LINE_LIFETIME_S = 6.5, LINE_FADE_S = 0.85, COMMIT_WINDOW_MS = 250;
const GHOST_EMERALD = 0x34d399, GHOST_ACCENT = 0x6ee7b7, DEFAULT_ORDER_COLOR = 0x4ade80;
const STATE_IDLE = 0, STATE_PRESSED = 1, STATE_PREVIEW = 2;
const STATE_NAMES = ['Idle', 'PressedPending', 'PreviewActive'];

function lerpAngle(a, b, t) {
  let d = b - a;
  while (d > Math.PI) d -= Math.PI * 2;
  while (d < -Math.PI) d += Math.PI * 2;
  return a + d * t;
}
function rankOffset(i, count, frontSpace, rearSpace, halfDepth) {
  const front = Math.ceil(count / 2), isFront = i < front;
  const rowCount = isFront ? front : count - front, col = isFront ? i : i - front;
  return [(col - (rowCount - 1) * 0.5) * (isFront ? frontSpace : rearSpace), isFront ? halfDepth : -halfDepth];
}
function slotLocalOffset(formation, i, count) {
  if (formation === 'Line') return [(i - (count - 1) * 0.5) * 2.1, 0];
  if (formation === 'Wedge') {
    if (i === 0) return [0, 0];
    const rank = Math.ceil(i / 2);
    return [(i % 2 === 1 ? -1 : 1) * rank * 1.8, -rank * 1.7];
  }
  if (formation === 'SpearWall') return count <= 1 ? [0, 0] : rankOffset(i, count, 1.3, 1.7, 1.2);
  return count <= 2 ? [(i - (count - 1) * 0.5) * 2.2, 0] : rankOffset(i, count, 2.2, 2.2, 1.1);
}
export function computeFormationSlots(formation, count, cx, cz, yaw) {
  const n = Math.max(0, Math.floor(Number(count) || 0));
  if (n === 0) return [];
  const baseYaw = Number.isFinite(yaw) ? yaw : 0, slots = [];
  if (formation === 'DefensiveCircle') {
    if (n === 1) return [{ x: cx, z: cz, yaw: baseYaw }];
    const radius = Math.max(2.2, n * 0.65);
    for (let i = 0; i < n; i++) {
      const ang = baseYaw + (i / n) * Math.PI * 2;
      slots.push({ x: cx + Math.sin(ang) * radius, z: cz + Math.cos(ang) * radius, yaw: ang });
    }
    return slots;
  }
  const fx = Math.sin(baseYaw), fz = Math.cos(baseYaw), rx = Math.cos(baseYaw), rz = -Math.sin(baseYaw);
  for (let i = 0; i < n; i++) {
    const [lx, lz] = slotLocalOffset(formation, i, n);
    slots.push({ x: cx + lx * rx + lz * fx, z: cz + lx * rz + lz * fz, yaw: baseYaw });
  }
  return slots;
}

const mkMat = (THREE, color, opacity, dbl) => new THREE.MeshBasicMaterial(
  dbl ? { color, transparent: true, opacity, depthWrite: false, side: THREE.DoubleSide } : { color, transparent: true, opacity, depthWrite: false }
);
function mkRingGeo(THREE, inner, outer, segs) {
  const geo = new THREE.RingGeometry(inner, outer, segs);
  geo.rotateX(-Math.PI * 0.5);
  return geo;
}
function createChevronGeometry(THREE) {
  const geo = new THREE.BufferGeometry();
  geo.setAttribute('position', new THREE.BufferAttribute(new Float32Array([0, 0, 0.42, -0.30, 0, -0.14, 0, 0, 0.04, 0, 0, 0.42, 0, 0, 0.04, 0.30, 0, -0.14]), 3));
  geo.computeVertexNormals();
  return geo;
}
function createGhostPool(THREE, parent) {
  const ringGeo = mkRingGeo(THREE, 0.42, 0.62, 24);
  const bodyGeo = THREE.CapsuleGeometry ? new THREE.CapsuleGeometry(0.28, 0.94, 6, 12) : new THREE.CylinderGeometry(0.28, 0.28, 1.5, 12);
  const chevGeo = createChevronGeometry(THREE);
  const mats = { ringMat: mkMat(THREE, GHOST_EMERALD, 0.84, true), bodyMat: mkMat(THREE, GHOST_EMERALD, 0.40, false), chevMat: mkMat(THREE, GHOST_ACCENT, 0.94, true) };
  const items = [];
  for (let i = 0; i < MAX_GHOSTS; i++) {
    const group = new THREE.Group(); group.visible = false;
    const ring = new THREE.Mesh(ringGeo, mats.ringMat); ring.position.y = 0.12; ring.renderOrder = 7;
    const body = new THREE.Mesh(bodyGeo, mats.bodyMat); body.position.y = 0.88; body.renderOrder = 8;
    const chev = new THREE.Mesh(chevGeo, mats.chevMat); chev.position.set(0, 0.14, 0.72); chev.renderOrder = 8;
    group.add(ring, body, chev); parent.add(group); items.push(group);
  }
  return { items, geos: [ringGeo, bodyGeo, chevGeo], mats };
}
function createFacingArrow(THREE, parent, chevGeo) {
  const group = new THREE.Group(); group.visible = false;
  const ringGeo = mkRingGeo(THREE, 0.28, 0.46, 24);
  const shaftGeo = new THREE.PlaneGeometry(0.22, 1.0); shaftGeo.rotateX(-Math.PI * 0.5);
  const mat = mkMat(THREE, GHOST_ACCENT, 0.90, true);
  const anchorRing = new THREE.Mesh(ringGeo, mat); anchorRing.position.y = 0.15; anchorRing.renderOrder = 8;
  const shaft = new THREE.Mesh(shaftGeo, mat); shaft.position.set(0, 0.15, 1.2); shaft.renderOrder = 8;
  const tip = new THREE.Mesh(chevGeo, mat); tip.scale.set(1.65, 1, 1.65); tip.position.set(0, 0.16, 2.2); tip.renderOrder = 9;
  group.add(anchorRing, shaft, tip); parent.add(group);
  return { group, shaft, tip, mat, geos: [ringGeo, shaftGeo] };
}
function createOrderLinePool(THREE, parent) {
  const wpGeo = mkRingGeo(THREE, 0.32, 0.48, 20), entries = [];
  for (let i = 0; i < MAX_ORDER_LINES; i++) {
    const geo = new THREE.BufferGeometry();
    const posAttr = new THREE.BufferAttribute(new Float32Array(LINE_SEGMENTS * 3), 3);
    geo.setAttribute('position', posAttr);
    const matLine = new THREE.LineDashedMaterial({ color: DEFAULT_ORDER_COLOR, dashSize: 0.65, gapSize: 0.35, transparent: true, opacity: 0.9, depthWrite: false });
    const line = new THREE.Line(geo, matLine); line.visible = false; line.frustumCulled = false; line.renderOrder = 7;
    const matRing = mkMat(THREE, DEFAULT_ORDER_COLOR, 0.85, true);
    const ring = new THREE.Mesh(wpGeo, matRing); ring.visible = false; ring.renderOrder = 7;
    parent.add(line, ring);
    entries.push({ line, ring, geo, posAttr, matLine, matRing, active: false, unit: null, tx: 0, ty: 0, tz: 0, age: 0, arrived: false, fade: 0 });
  }
  return { entries, wpGeo };
}

export function createUnityRtsGhosts(THREE, vp, st, extra, opts) {
  const cfg = opts || {};
  const dom = vp && vp.renderer ? vp.renderer.domElement : null;
  const win = typeof window !== 'undefined' ? window : null;
  const root = new THREE.Group(); root.name = 'unity-rts-ghosts';
  if (vp && vp.scene) vp.scene.add(root);

  const ghosts = createGhostPool(THREE, root);
  const arrow = createFacingArrow(THREE, root, ghosts.geos[2]);
  const orderPool = createOrderLinePool(THREE, root);

  let state = STATE_IDLE, programmatic = false, pressStartMs = 0, pressX = 0, pressY = 0;
  let anchorX = 0, anchorZ = 0, facingYaw = 0, targetFacingYaw = 0, dragLen = 2.0;
  let lastCommitMs = -1e9, commitCount = 0, pulseTime = 0, visibleGhosts = 0, activeOrderLines = 0;

  const isBlocked = () => Boolean(typeof cfg.isBlocked === 'function' && cfg.isBlocked());
  const sampleY = (x, z) => (typeof cfg.getTerrainY === 'function' ? cfg.getTerrainY(x, z) : 0);
  const getFormation = () => (typeof cfg.getActiveFormation === 'function' && cfg.getActiveFormation()) || (st && st.squadFormation) || 'DefaultMovement';
  const deactivateLine = e => { e.active = false; e.line.visible = false; e.ring.visible = false; };
  const hidePreviewVisuals = () => { for (const g of ghosts.items) g.visible = false; arrow.group.visible = false; visibleGhosts = 0; };
  const cancelPreview = () => { state = STATE_IDLE; programmatic = false; hidePreviewVisuals(); };

  function getUnitPos(unit) {
    if (!unit || !vp) return null;
    const src = unit.isPlayer ? (vp.getPlayerPos ? vp.getPlayerPos() : vp.playerState) : (vp.squadStates && vp.squadStates.get ? vp.squadStates.get(unit.id) : null);
    return src ? { x: src.x || 0, y: src.y || 0, z: src.z || 0, yaw: src.yaw || 0 } : null;
  }
  function resolveUnits() {
    const sel = typeof cfg.getSelectedSquadIds === 'function' ? cfg.getSelectedSquadIds() : [], units = [];
    if (Array.isArray(sel) && sel.length > 0 && vp && vp.squadStates) {
      for (const id of sel) {
        if (units.length >= MAX_GHOSTS) break;
        if (vp.squadStates.has(id)) units.push({ id, isPlayer: false });
      }
      if (units.length > 0) return units;
    }
    if (vp && (!vp.playerState || vp.playerState.active !== false)) units.push({ id: -1, isPlayer: true });
    if (vp && vp.squadStates) {
      for (const [id] of vp.squadStates) {
        if (units.length >= MAX_GHOSTS) break;
        units.push({ id, isPlayer: false });
      }
    }
    return units.length ? units : [{ id: -1, isPlayer: true }];
  }
  function computeDefaultYaw(tx, tz) {
    const units = resolveUnits();
    let sx = 0, sz = 0, n = 0;
    for (const u of units) { const p = getUnitPos(u); if (p) { sx += p.x; sz += p.z; n++; } }
    if (n === 0) return 0;
    const dx = tx - sx / n, dz = tz - sz / n;
    if (Math.hypot(dx, dz) >= 0.25) return Math.atan2(dx, dz);
    const p = getUnitPos(units[0]);
    return p ? p.yaw : 0;
  }
  function buildSlots(cx, cz, yaw) {
    const units = resolveUnits();
    return computeFormationSlots(getFormation(), units.length, cx, cz, yaw).map((s, i) => ({ x: s.x, y: sampleY(s.x, s.z), z: s.z, yaw: s.yaw, unit: units[i] }));
  }
  function refreshPreviewVisuals() {
    const slots = buildSlots(anchorX, anchorZ, facingYaw);
    visibleGhosts = Math.min(slots.length, MAX_GHOSTS);
    for (let i = 0; i < MAX_GHOSTS; i++) {
      const g = ghosts.items[i];
      if (i >= visibleGhosts) { g.visible = false; continue; }
      const s = slots[i];
      g.position.set(s.x, s.y, s.z); g.rotation.y = s.yaw; g.visible = true;
    }
    const len = Math.max(1.4, Math.min(4.2, dragLen));
    arrow.group.position.set(anchorX, sampleY(anchorX, anchorZ), anchorZ); arrow.group.rotation.y = facingYaw;
    arrow.shaft.scale.set(1, 1, len); arrow.shaft.position.z = 0.45 + len * 0.5; arrow.tip.position.z = 0.48 + len;
    arrow.group.visible = true;
    return slots;
  }
  function writeLinePoints(e, ux, uz) {
    const arr = e.posAttr.array, last = LINE_SEGMENTS - 1;
    for (let k = 0; k < LINE_SEGMENTS; k++) {
      const t = k / last, x = ux + (e.tx - ux) * t, z = uz + (e.tz - uz) * t;
      arr[k * 3] = x; arr[k * 3 + 1] = (k === last ? e.ty : sampleY(x, z)) + 0.16 + (1 - t) * 0.08; arr[k * 3 + 2] = z;
    }
    e.posAttr.needsUpdate = true; e.line.computeLineDistances();
  }
  function activateOrderLinesFromSlots(slots, colorHex) {
    const col = typeof colorHex === 'number' ? colorHex : DEFAULT_ORDER_COLOR;
    const fallback = resolveUnits(), count = Math.min(slots.length, MAX_ORDER_LINES);
    activeOrderLines = 0;
    for (let i = 0; i < MAX_ORDER_LINES; i++) {
      const e = orderPool.entries[i];
      if (i >= count) { deactivateLine(e); continue; }
      const s = slots[i], unit = s.unit || fallback[i] || fallback[0], pos = getUnitPos(unit);
      if (!pos) { deactivateLine(e); continue; }
      e.active = true; e.unit = unit; e.tx = s.x; e.tz = s.z; e.ty = typeof s.y === 'number' ? s.y : sampleY(s.x, s.z);
      e.age = 0; e.arrived = false; e.fade = 1;
      e.matLine.color.setHex(col); e.matLine.opacity = 0.88; e.matRing.color.setHex(col); e.matRing.opacity = 0.84;
      e.ring.position.set(e.tx, e.ty + 0.16, e.tz); e.ring.scale.setScalar(1);
      writeLinePoints(e, pos.x, pos.z); e.line.visible = true; e.ring.visible = true; activeOrderLines++;
    }
  }
  function showOrderLines(a, b, c, d) {
    if (Array.isArray(a)) { activateOrderLinesFromSlots(a, b); return; }
    const dx = Number(a) || 0, dz = Number(b) || 0;
    activateOrderLinesFromSlots(buildSlots(dx, dz, typeof c === 'number' ? c : computeDefaultYaw(dx, dz)), d);
  }
  function commitCurrentPreview() {
    facingYaw = targetFacingYaw;
    const slots = buildSlots(anchorX, anchorZ, facingYaw);
    state = STATE_IDLE; programmatic = false; hidePreviewVisuals();
    lastCommitMs = performance.now(); commitCount++;
    if (typeof cfg.onCommitMove === 'function') cfg.onCommitMove(anchorX, anchorZ, facingYaw, slots);
    activateOrderLinesFromSlots(slots, DEFAULT_ORDER_COLOR);
    return slots;
  }
  function tickOrderLines(step) {
    let count = 0;
    for (const e of orderPool.entries) {
      if (!e.active) continue;
      e.age += step;
      const pos = getUnitPos(e.unit);
      if (!pos || e.age >= LINE_LIFETIME_S) { deactivateLine(e); continue; }
      if (Math.hypot(pos.x - e.tx, pos.z - e.tz) <= LINE_ARRIVE_DIST) e.arrived = true;
      if (e.arrived) e.fade = Math.max(0, e.fade - step * 2.8);
      else if (e.age > LINE_LIFETIME_S - LINE_FADE_S) e.fade = Math.max(0, (LINE_LIFETIME_S - e.age) / LINE_FADE_S);
      if (e.fade <= 0.002) { deactivateLine(e); continue; }
      writeLinePoints(e, pos.x, pos.z);
      e.matLine.opacity = 0.88 * e.fade; e.matRing.opacity = 0.84 * e.fade;
      const norm = Math.min(1, e.age / LINE_LIFETIME_S);
      e.ring.scale.setScalar(1 + Math.sin(norm * 11) * 0.12 * (1 - norm));
      count++;
    }
    activeOrderLines = count;
  }

  function onMouseDown(ev) {
    if (ev.button !== 2 || isBlocked()) return;
    const hit = typeof cfg.raycastTerrainAtClient === 'function' ? cfg.raycastTerrainAtClient(ev.clientX, ev.clientY) : null;
    if (!hit) return;
    state = STATE_PRESSED; programmatic = false; pressStartMs = performance.now();
    pressX = ev.clientX; pressY = ev.clientY; anchorX = hit.x; anchorZ = hit.z;
    facingYaw = targetFacingYaw = computeDefaultYaw(anchorX, anchorZ); dragLen = 1.8;
  }
  function onMouseMove(ev) {
    if (state === STATE_IDLE || programmatic) return;
    if (state === STATE_PRESSED && Math.hypot(ev.clientX - pressX, ev.clientY - pressY) > DRAG_THRESHOLD_PX) { state = STATE_PREVIEW; refreshPreviewVisuals(); }
    if (state !== STATE_PREVIEW) return;
    const hit = typeof cfg.raycastTerrainAtClient === 'function' ? cfg.raycastTerrainAtClient(ev.clientX, ev.clientY) : null;
    if (!hit) return;
    const dist = Math.hypot(hit.x - anchorX, hit.z - anchorZ);
    if (dist > ROTATE_DEADZONE_M) { targetFacingYaw = Math.atan2(hit.x - anchorX, hit.z - anchorZ); dragLen = dist; }
  }
  function onMouseUp(ev) {
    if (ev.button !== 2 || state === STATE_IDLE || programmatic) return;
    if (state === STATE_PREVIEW) { commitCurrentPreview(); return; }
    state = STATE_IDLE; hidePreviewVisuals();
  }
  const onWinMove = ev => { if (ev.target !== dom) onMouseMove(ev); };
  const onWinUp = ev => { if (ev.target !== dom) onMouseUp(ev); };
  const onKeyDown = ev => { if (ev.key === 'Escape' && state !== STATE_IDLE) cancelPreview(); };
  const onBlur = () => { if (state !== STATE_IDLE) cancelPreview(); };
  const onContextMenu = ev => { if (state === STATE_PREVIEW || justCommittedPreview()) ev.preventDefault(); };
  function setListeners(bind) {
    const fn = bind ? 'addEventListener' : 'removeEventListener';
    if (dom) { dom[fn]('mousedown', onMouseDown); dom[fn]('mousemove', onMouseMove); dom[fn]('mouseup', onMouseUp); dom[fn]('contextmenu', onContextMenu); }
    if (win) { win[fn]('mousemove', onWinMove); win[fn]('mouseup', onWinUp); win[fn]('keydown', onKeyDown); win[fn]('blur', onBlur); }
  }

  function tick(dt) {
    const step = (typeof dt === 'number' && dt >= 0 && Number.isFinite(dt)) ? Math.min(dt, 0.25) : 0.016;
    if (state !== STATE_IDLE && !programmatic && isBlocked()) cancelPreview();
    if (state === STATE_PRESSED && (performance.now() - pressStartMs) >= HOLD_THRESHOLD_MS) { state = STATE_PREVIEW; refreshPreviewVisuals(); }
    if (state === STATE_PREVIEW) {
      pulseTime += step;
      facingYaw = lerpAngle(facingYaw, targetFacingYaw, Math.min(1, step * 18));
      const pulse = 0.9 + 0.1 * Math.sin(pulseTime * 5.2);
      ghosts.mats.bodyMat.opacity = 0.40 * pulse; ghosts.mats.ringMat.opacity = 0.84 * pulse; arrow.mat.opacity = 0.90 * pulse;
      refreshPreviewVisuals();
    }
    tickOrderLines(step);
  }
  const isPreviewActive = () => state === STATE_PREVIEW;
  const justCommittedPreview = () => (performance.now() - lastCommitMs) <= COMMIT_WINDOW_MS;
  function startProgrammaticPreview(destX, destZ, yaw) {
    anchorX = Number(destX) || 0; anchorZ = Number(destZ) || 0;
    facingYaw = targetFacingYaw = typeof yaw === 'number' ? yaw : computeDefaultYaw(anchorX, anchorZ);
    dragLen = 2.2; programmatic = true; state = STATE_PREVIEW;
    return refreshPreviewVisuals();
  }
  const commitProgrammaticPreview = () => (state === STATE_PREVIEW ? commitCurrentPreview() : null);
  const getStats = () => ({ state: STATE_NAMES[state], previewActive: state === STATE_PREVIEW, visibleGhosts, activeOrderLines, formation: getFormation(), commitCount, facingYaw });
  function dispose() {
    cancelPreview(); setListeners(false); activeOrderLines = 0;
    for (const e of orderPool.entries) { deactivateLine(e); e.geo.dispose(); e.matLine.dispose(); e.matRing.dispose(); }
    for (const g of ghosts.geos) g.dispose();
    for (const m of Object.values(ghosts.mats)) m.dispose();
    for (const g of arrow.geos) g.dispose();
    arrow.mat.dispose(); orderPool.wpGeo.dispose();
    if (root.parent) root.parent.remove(root);
  }

  setListeners(true);
  return {
    tick, isPreviewActive, justCommittedPreview, wasPreviewCommit: justCommittedPreview,
    showOrderLines, startProgrammaticPreview, commitProgrammaticPreview, cancelPreview, getStats, dispose
  };
}
