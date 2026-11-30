/* unity-power-grid-3d.js - Port of Unity Zombera 07_Building Base Power Grid 3D visuals:
   grounded matte insulated power cables hugging terrain, dusk/night volumetric floodlights,
   live auto-turrets with zombie targeting & burst tracers, solar trackers, and battery racks. */
const MAX_CABLE_DIST = 28, GROUND_CABLE_STEP = 1.5, CABLE_GROUND_LIFT = 0.05;
const CABLE_DARK_COLOR = 0x22262c, CABLE_OFFLINE_COLOR = 0x1b1e23, CABLE_OPACITY = 0.85;
const TURRET_RANGE = 26, TURRET_COOLDOWN = 0.85, TRACER_LIFE = 0.14, MAX_TRACERS = 16;
const KIND_RULES = [
  [/solar|pv|panel/, 'solar', 'source'], [/battery|storage|bank/, 'battery', 'source'],
  [/generator|power_?gen/, 'generator', 'source'], [/floodlight|worklight|light|lamp/, 'floodlight', 'consumer'],
  [/turret|sentry/, 'turret', 'consumer'], [/workbench|bench|pump|pole|relay/, 'workbench', 'consumer']
];
const ANCHOR_Y = { generator: 0.72, solar: 0.96, battery: 0.92, floodlight: 3.10, turret: 0.98, workbench: 0.86 };
const clamp01 = v => Math.max(0, Math.min(1, v));

function classifyKind(raw, allowDefault) {
  const tag = String(typeof raw === 'string' ? raw : (raw && (raw.kind || raw.pieceId || raw.defId || raw.type || raw.category || raw.name) || '')).toLowerCase();
  for (const [re, kind, role] of KIND_RULES) if (re.test(tag)) return { kind, role };
  return allowDefault ? { kind: 'workbench', role: 'consumer' } : null;
}
function iterZombies(z) { return !z ? [] : (typeof z.values === 'function' ? z.values() : (Array.isArray(z) ? z : Object.values(z))); }
function addMesh(THREE, grp, geo, mat, x, y, z, rx = 0, ry = 0, rz = 0) {
  const m = new THREE.Mesh(geo, mat); m.position.set(x, y, z);
  if (rx) m.rotation.x = rx; if (ry) m.rotation.y = ry; if (rz) m.rotation.z = rz;
  grp.add(m); return m;
}
function addParts(THREE, grp, specs) { for (const s of specs) addMesh(THREE, grp, s[0], s[1], s[2], s[3], s[4], s[5] || 0, s[6] || 0, s[7] || 0); }
function addTripod(THREE, grp, geo, mat, h, rBot) {
  const tilt = Math.atan2(rBot, h);
  for (let i = 0; i < 3; i++) {
    const a = (i * Math.PI * 2) / 3, leg = new THREE.Mesh(geo, mat);
    leg.position.set(Math.sin(a) * rBot * 0.5, h * 0.5, Math.cos(a) * rBot * 0.5);
    if (leg.rotation) { leg.rotation.order = 'YXZ'; leg.rotation.y = a; leg.rotation.x = -tilt; }
    grp.add(leg);
  }
}

function createSharedAssets(THREE) {
  const std = (c, r, m) => new THREE.MeshStandardMaterial({ color: c, roughness: r, metalness: m });
  const bx = (w, h, d) => new THREE.BoxGeometry(w, h, d), cy = (rt, rb, h, s) => new THREE.CylinderGeometry(rt, rb, h, s);
  return {
    steel: std(0x475569, 0.44, 0.72), dark: std(0x1f2937, 0.42, 0.76), olive: std(0x4d5d3b, 0.74, 0.22),
    yellow: std(0xd4a017, 0.54, 0.32), pvBlue: std(0x132c57, 0.24, 0.62), silver: std(0x94a3b8, 0.34, 0.78),
    cellMat: std(0x283546, 0.56, 0.58), redCap: std(0xdc2626, 0.45, 0.35),
    leg: cy(0.032, 0.044, 1.15, 6), mast: cy(0.04, 0.052, 3.15, 8), barrel: cy(0.034, 0.04, 0.88, 8),
    led: new THREE.SphereGeometry(0.05, 6, 6),
    flash: new THREE.SphereGeometry(0.16, 8, 8), cone: new THREE.ConeGeometry(3.35, 4.35, 14, 1, true),
    genBase: bx(1.32, 0.14, 0.86), genBody: bx(1.04, 0.5, 0.62), genTank: bx(0.88, 0.22, 0.56), genPipe: cy(0.048, 0.058, 0.6, 8),
    solBase: bx(0.74, 0.16, 0.74), solPost: cy(0.06, 0.08, 1.12, 8), solFrame: bx(1.9, 0.06, 1.18), solPv: bx(1.78, 0.04, 1.06), solRib: bx(0.025, 0.046, 1.06),
    batBase: bx(1.34, 0.12, 0.78), batRack: bx(1.24, 1.56, 0.68), batPost: cy(0.045, 0.045, 0.18, 6), cell: bx(1.06, 0.26, 0.56), ledBar: bx(0.24, 0.09, 0.04),
    flBar: bx(0.96, 0.07, 0.07), flHead: bx(0.32, 0.22, 0.18), flBulb: bx(0.26, 0.16, 0.04),
    turHub: cy(0.18, 0.22, 0.22, 8), turHead: bx(0.46, 0.32, 0.56), turAmmo: bx(0.24, 0.26, 0.34), wbTop: bx(1.5, 0.12, 0.82), wbBody: bx(1.38, 0.78, 0.7)
  };
}

function buildGenerator(THREE, a, skipBody) {
  const g = new THREE.Group(), ledMat = new THREE.MeshBasicMaterial({ color: 0x22c55e });
  if (!skipBody) addParts(THREE, g, [[a.genBase, a.dark, 0, 0.07, 0], [a.genBody, a.olive, 0, 0.39, 0], [a.genTank, a.yellow, -0.04, 0.75, 0], [a.genPipe, a.dark, 0.42, 1.02, -0.16]]);
  addMesh(THREE, g, a.led, ledMat, -0.54, 0.72, 0.32); return { group: g, ledMat, ownedMats: [ledMat] };
}
function buildSolar(THREE, a) {
  const g = new THREE.Group(), tiltGroup = new THREE.Group(), pivot = new THREE.Group(), ledMat = new THREE.MeshBasicMaterial({ color: 0x22c55e });
  addParts(THREE, g, [[a.solBase, a.dark, 0, 0.08, 0], [a.solPost, a.steel, 0, 0.68, 0], [a.led, ledMat, 0.12, 0.96, 0.08]]);
  tiltGroup.position.set(0, 1.24, 0); pivot.rotation.x = 0.46;
  addParts(THREE, pivot, [[a.solFrame, a.silver, 0, 0, 0], [a.solPv, a.pvBlue, 0, 0.032, 0], [a.solRib, a.silver, -0.58, 0.036, 0], [a.solRib, a.silver, 0, 0.036, 0], [a.solRib, a.silver, 0.58, 0.036, 0]]);
  tiltGroup.add(pivot); g.add(tiltGroup); return { group: g, ledMat, tiltGroup, pivot, ownedMats: [ledMat] };
}
function buildBattery(THREE, a) {
  const g = new THREE.Group(), chargeMats = [];
  addParts(THREE, g, [[a.batBase, a.dark, 0, 0.06, 0], [a.batRack, a.steel, 0, 0.86, 0], [a.batPost, a.redCap, -0.34, 1.72, 0], [a.batPost, a.dark, 0.34, 1.72, 0]]);
  for (let i = 0; i < 4; i++) {
    const y = 0.32 + i * 0.34, mat = new THREE.MeshBasicMaterial({ color: 0x22c55e });
    addParts(THREE, g, [[a.cell, a.cellMat, 0, y, 0.07], [a.ledBar, mat, 0.38, y, 0.37]]); chargeMats.push(mat);
  }
  return { group: g, chargeMats, ownedMats: chargeMats };
}
function buildFloodlight(THREE, a, skipBody) {
  const g = new THREE.Group(), bulbMat = new THREE.MeshBasicMaterial({ color: 0x475569 });
  const coneMat = new THREE.MeshBasicMaterial({ color: 0xfff1c4, transparent: true, opacity: 0, blending: THREE.AdditiveBlending, depthWrite: false, side: THREE.DoubleSide });
  if (!skipBody) {
    addTripod(THREE, g, a.leg, a.steel, 1.04, 0.62);
    addParts(THREE, g, [[a.mast, a.steel, 0, 1.62, 0], [a.flBar, a.steel, 0, 3.22, 0], [a.flHead, a.dark, -0.3, 3.34, 0.04, 0.36], [a.flHead, a.dark, 0.3, 3.34, 0.04, 0.36], [a.flBulb, bulbMat, -0.3, 3.32, 0.13, 0.36], [a.flBulb, bulbMat, 0.3, 3.32, 0.13, 0.36]]);
  }
  const cone = addMesh(THREE, g, a.cone, coneMat, 0, 1.28, 0.56, -0.22); cone.visible = false;
  const light = new THREE.PointLight(0xffe4a8, 0, 24, 1.45); light.position.set(0, 3.05, 0.45); light.visible = false; g.add(light);
  return { group: g, bulbMat, cone, coneMat, light, ownedMats: [bulbMat, coneMat] };
}
function buildTurret(THREE, a, skipBody) {
  const g = new THREE.Group(), headGroup = new THREE.Group(), ledMat = new THREE.MeshBasicMaterial({ color: 0x22c55e });
  const flashMat = new THREE.MeshBasicMaterial({ color: 0xffe58a, transparent: true, opacity: 0.92, blending: THREE.AdditiveBlending, depthWrite: false });
  if (!skipBody) { addTripod(THREE, g, a.leg, a.steel, 0.92, 0.58); addMesh(THREE, g, a.turHub, a.dark, 0, 0.98, 0); }
  headGroup.position.set(0, 1.24, 0);
  addParts(THREE, headGroup, [[a.turHead, a.steel, 0, 0, 0], [a.barrel, a.dark, -0.1, 0.03, 0.58, Math.PI * 0.5], [a.barrel, a.dark, 0.1, 0.03, 0.58, Math.PI * 0.5], [a.turAmmo, a.olive, 0.34, -0.04, -0.02], [a.led, ledMat, 0, 0.2, 0.2]]);
  const muzzleFlash = addMesh(THREE, headGroup, a.flash, flashMat, 0, 0.03, 1.04); muzzleFlash.visible = false; g.add(headGroup);
  return { group: g, headGroup, ledMat, muzzleFlash, flashMat, ownedMats: [ledMat, flashMat] };
}
function buildWorkbench(THREE, a, skipBody) {
  const g = new THREE.Group(), ledMat = new THREE.MeshBasicMaterial({ color: 0x22c55e });
  if (!skipBody) addParts(THREE, g, [[a.wbTop, a.steel, 0, 0.88, 0], [a.wbBody, a.dark, 0, 0.42, 0]]);
  addMesh(THREE, g, a.led, ledMat, 0.58, 0.98, 0.32); return { group: g, ledMat, ownedMats: [ledMat] };
}
const NODE_BUILDERS = { solar: buildSolar, battery: buildBattery, generator: buildGenerator, floodlight: buildFloodlight, turret: buildTurret, workbench: buildWorkbench };

function buildGroundedCablePoints(nodeA, nodeB, sampleY) {
  const ax = nodeA.x, az = nodeA.z, bx = nodeB.x, bz = nodeB.z;
  const ay = nodeA.y + (ANCHOR_Y[nodeA.kind] || 0.95), by = nodeB.y + (ANCHOR_Y[nodeB.kind] || 0.95);
  const dx = bx - ax, dz = bz - az, dist = Math.hypot(dx, dz);
  const ux = dist > 1e-4 ? dx / dist : 1, uz = dist > 1e-4 ? dz / dist : 0;
  const offA = Math.min(dist * 0.25, nodeA.kind === 'floodlight' ? 0.14 : 0.34);
  const offB = Math.min(dist * 0.25, nodeB.kind === 'floodlight' ? 0.14 : 0.34);
  const gx0 = ax + ux * offA, gz0 = az + uz * offA, gx1 = bx - ux * offB, gz1 = bz - uz * offB;
  const runDist = Math.hypot(gx1 - gx0, gz1 - gz0), steps = Math.max(1, Math.ceil(runDist / GROUND_CABLE_STEP));
  const pts = [ax, ay, az, ax, nodeA.y + CABLE_GROUND_LIFT, az, gx0, sampleY(gx0, gz0, nodeA.y) + CABLE_GROUND_LIFT, gz0];
  for (let i = 1; i <= steps; i++) {
    const t = i / steps, px = gx0 + (gx1 - gx0) * t, pz = gz0 + (gz1 - gz0) * t;
    pts.push(px, sampleY(px, pz, nodeA.y + (nodeB.y - nodeA.y) * t) + CABLE_GROUND_LIFT, pz);
  }
  pts.push(bx, nodeB.y + CABLE_GROUND_LIFT, bz, bx, by, bz);
  return new Float32Array(pts);
}
function createCable(THREE, nodeA, nodeB, sampleY) {
  const geo = new THREE.BufferGeometry();
  geo.setAttribute('position', new THREE.BufferAttribute(buildGroundedCablePoints(nodeA, nodeB, sampleY), 3));
  const lineMat = new THREE.LineBasicMaterial({ color: CABLE_DARK_COLOR, transparent: true, opacity: CABLE_OPACITY });
  return { a: nodeA, b: nodeB, energized: false, reserve: false, geo, lineMat, line: new THREE.Line(geo, lineMat) };
}
function pickNearest(node, pool, maxDist, limit) {
  const hits = [];
  for (const o of pool) if (o.id !== node.id) { const d = Math.hypot(o.x - node.x, o.z - node.z); if (d <= maxDist) hits.push({ o, d }); }
  hits.sort((u, v) => u.d - v.d); return hits.slice(0, limit).map(h => h.o);
}
function buildCablePairs(nodeList) {
  const sources = nodeList.filter(n => n.role === 'source'), consumers = nodeList.filter(n => n.role === 'consumer');
  const connected = new Set(sources.map(s => s.id)), seen = new Set(), pairs = [];
  const link = (u, v) => { const k = u.id < v.id ? u.id + '|' + v.id : v.id + '|' + u.id; if (!seen.has(k)) { seen.add(k); pairs.push([u, v]); } };
  for (const s of sources) for (const peer of pickNearest(s, sources, MAX_CABLE_DIST, 2)) link(s, peer);
  for (const c of consumers) { const s = pickNearest(c, sources, MAX_CABLE_DIST, 1)[0]; if (s) { link(s, c); connected.add(c.id); } }
  const connNodes = nodeList.filter(n => connected.has(n.id));
  for (const c of consumers) if (!connected.has(c.id)) { const r = pickNearest(c, connNodes, MAX_CABLE_DIST, 1)[0]; if (r) { link(r, c); connected.add(c.id); } }
  return pairs;
}
function floodEnergized(sources, cables) {
  const adj = new Map(), energized = new Set(), queue = [];
  for (const c of cables) { (adj.get(c.a.id) || adj.set(c.a.id, []).get(c.a.id)).push(c.b.id); (adj.get(c.b.id) || adj.set(c.b.id, []).get(c.b.id)).push(c.a.id); }
  for (const s of sources) if (s.online) { energized.add(s.id); queue.push(s.id); }
  while (queue.length) for (const nxt of (adj.get(queue.shift()) || [])) if (!energized.has(nxt)) { energized.add(nxt); queue.push(nxt); }
  return energized;
}

function stepFloodlight(n, nightFactor) {
  const v = n.visual, lit = Boolean(n.powered && nightFactor > 0.15), k = lit ? clamp01((nightFactor - 0.15) / 0.85) : 0;
  n.active = lit; v.light.visible = lit; v.light.intensity = lit ? (1.4 + k * 4.2) : 0;
  v.cone.visible = lit; v.coneMat.opacity = lit ? (0.09 + k * 0.21) : 0;
  v.bulbMat.color.setHex(lit ? 0xfff5d1 : (n.powered ? 0x94a3b8 : 0x334155));
}
function stepSolar(n, step, day01, sunAz) {
  const v = n.visual, supplying = Boolean(n.powered && day01 > 0.15); n.active = supplying;
  if (supplying) v.tiltGroup.rotation.y += Math.atan2(Math.sin(sunAz - v.tiltGroup.rotation.y), Math.cos(sunAz - v.tiltGroup.rotation.y)) * Math.min(1, step * 2.5);
  v.pivot.rotation.x = supplying ? (0.34 + (1 - day01) * 0.34) : 0.22;
  v.ledMat.color.setHex(supplying ? 0x22c55e : (n.powered ? 0x334155 : 0x7f1d1d));
}
function stepBattery(n, step, gridOnline, hasPrimary) {
  const v = n.visual;
  if (gridOnline && n.online) n.charge01 = clamp01(n.charge01 + (hasPrimary ? 0.035 : -0.015) * step);
  n.active = Boolean(n.powered && n.charge01 > 0.05);
  for (let i = 0; i < v.chargeMats.length; i++) v.chargeMats[i].color.setHex(n.powered && n.charge01 >= (i + 1) * 0.25 ? (n.charge01 <= 0.35 ? 0xf59e0b : 0x22c55e) : 0x1e293b);
}

export function createUnityPowerGrid3D(THREE, vp, extra, audio) {
  const rootGroup = new THREE.Group(); rootGroup.name = 'unity-power-grid-3d';
  const nodesGroup = new THREE.Group(), cablesGroup = new THREE.Group(), fxGroup = new THREE.Group();
  rootGroup.add(nodesGroup, cablesGroup, fxGroup);
  const ensureAttached = () => { const p = vp && (vp.scene || vp.worldGroup); if (p && rootGroup.parent !== p) p.add(rootGroup); };
  ensureAttached();

  const assets = createSharedAssets(THREE), nodes = new Map(), manualIds = new Set(), cables = [], tracers = [];
  let gridOnline = true, simTime = 0, nextId = 0, shotsFired = 0, lastDay01 = 0.78, lastNight = 0, baseAnchor = null, lastTerrainYFn = null;

  const playSfx = (b, o) => { if (audio && typeof audio.playBank === 'function') { try { audio.playBank(b, o); } catch {} } };
  const resolveY = (x, y, z, fn) => {
    const s = fn || (extra && (extra.terrainYAt || extra.getTerrainY)), ty = typeof s === 'function' ? Number(s(x, z)) : NaN;
    return Number.isFinite(ty) ? ty : (Number.isFinite(Number(y)) ? Number(y) : 0);
  };
  const pushOffRoad = (x, z) => {
    const ud = vp?.world?.roadsGroup?.userData, segs = ud?.roadSegments || (typeof window !== 'undefined' && window.__zomberaRoadSegs?.segs);
    const st = Math.max(5, Number(ud?.roadSegStride) || (typeof window !== 'undefined' && window.__zomberaRoadSegs?.stride) || 6);
    if (!segs || segs.length < st) return { x, z };
    for (let i = 0; i + st - 1 < segs.length; i += st) {
      const ax = segs[i], az = segs[i + 1], bx = segs[i + 2], bz = segs[i + 3], hw = Number(segs[i + 4]) || 3.5, pad = hw + 3.0;
      if (Math.abs((ax + bx) * 0.5 - x) > pad + 35 || Math.abs((az + bz) * 0.5 - z) > pad + 35) continue;
      const dx = bx - ax, dz = bz - az, l2 = dx * dx + dz * dz;
      if (l2 < 1e-4) continue;
      const t = clamp01(((x - ax) * dx + (z - az) * dz) / l2), rx = ax + dx * t, rz = az + dz * t;
      if ((rx - x) ** 2 + (rz - z) ** 2 < pad * pad) {
        const len = Math.sqrt(l2), nx = -dz / len, nz = dx / len, side = ((x - rx) * nx + (z - rz) * nz) >= 0 ? 1 : -1;
        return { x: rx + nx * side * (pad + 1.2), z: rz + nz * side * (pad + 1.2) };
      }
    }
    return { x, z };
  };
  const resolveCoords = (raw, isPN, fn) => {
    const p = vp && typeof vp.getPlayerPos === 'function' ? vp.getPlayerPos() : null;
    if (p && Math.hypot(p.x || 0, p.z || 0) > 40 && (!baseAnchor || Math.hypot((p.x || 0) - baseAnchor.x, (p.z || 0) - baseAnchor.z) > 120)) {
      baseAnchor = { x: Number(p.x) || 0, z: Number(p.z) || 0 };
    }
    const nx = Number(raw.x) || 0, nz = Number(raw.z) || 0;
    if (raw._worldPlaced) return { x: nx, y: resolveY(nx, raw.y, nz, fn), z: nz };
    const safeA = (typeof window !== 'undefined' && window.__zomberaBaseAnchor) || baseAnchor;
    const shift = isPN && safeA && Math.hypot(nx, nz) < 40;
    let x = shift ? safeA.x + nx : nx, z = shift ? safeA.z + nz : nz;
    if (isPN) { const adj = pushOffRoad(x, z); x = adj.x; z = adj.z; }
    return { x, y: resolveY(x, raw.y, z, fn), z };
  };
  const disposeNode = n => { nodesGroup.remove(n.visual.group); for (const m of n.visual.ownedMats) m.dispose(); };
  const clearCables = () => { for (const c of cables) { cablesGroup.remove(c.line); c.geo.dispose(); c.lineMat.dispose(); } cables.length = 0; };

  function upsertNode(id, info, pos, raw, isManual) {
    const cur = nodes.get(id), skipBody = Boolean(raw.hasProp || raw.externalProp);
    if (cur && cur.kind === info.kind && cur.skipBody === skipBody) {
      Object.assign(cur, { x: pos.x, y: pos.y, z: pos.z, online: raw.online !== false, explicitPowered: raw.powered });
      if (typeof raw.charge01 === 'number') cur.charge01 = clamp01(raw.charge01);
      cur.visual.group.position.set(pos.x, pos.y, pos.z); return cur;
    }
    if (cur) disposeNode(cur);
    const vis = (NODE_BUILDERS[info.kind] || buildWorkbench)(THREE, assets, skipBody);
    vis.group.position.set(pos.x, pos.y, pos.z); nodesGroup.add(vis.group);
    const node = {
      id, kind: info.kind, role: info.role, skipBody, x: pos.x, y: pos.y, z: pos.z, isManual, online: raw.online !== false, explicitPowered: raw.powered,
      powered: false, active: false, charge01: typeof raw.charge01 === 'number' ? clamp01(raw.charge01) : 0.78, yaw: Number(raw.yaw) || 0, cooldown: 0, flashTimer: 0, visual: vis
    };
    nodes.set(id, node); return node;
  }
  function rebuildCables(terrainYFn) {
    if (typeof terrainYFn === 'function') lastTerrainYFn = terrainYFn;
    clearCables();
    const sampleY = (x, z, fb) => resolveY(x, fb, z, lastTerrainYFn);
    const pairs = buildCablePairs(Array.from(nodes.values()));
    for (let i = 0; i < pairs.length; i++) { const c = createCable(THREE, pairs[i][0], pairs[i][1], sampleY); cablesGroup.add(c.line); cables.push(c); }
  }
  function evaluatePowerState(day01) {
    const sources = [];
    for (const n of nodes.values()) { n.powered = false; if (n.role === 'source') sources.push(n); }
    const energized = gridOnline ? floodEnergized(sources, cables) : new Set();
    const hasPrimary = gridOnline && sources.some(s => s.online && (s.kind === 'generator' || (s.kind === 'solar' && day01 > 0.15)));
    if (gridOnline) {
      for (const n of nodes.values()) if (n.online && n.explicitPowered !== false) {
        n.powered = n.role === 'source' ? true : (n.explicitPowered === true || energized.has(n.id) || sources.length === 0);
      }
    }
    for (const c of cables) {
      c.energized = Boolean(gridOnline && c.a.powered && c.b.powered && (energized.has(c.a.id) || energized.has(c.b.id)));
      c.reserve = c.energized && !hasPrimary;
    }
    return hasPrimary;
  }
  function ingestList(list, prefix, isPowerNode, keep, fn) {
    for (let i = 0; i < list.length; i++) {
      const raw = list[i], info = raw ? classifyKind(raw, isPowerNode) : null; if (!info) continue;
      const id = prefix + (raw.id ?? `${info.kind}_${Math.round(raw.x || 0)}_${Math.round(raw.z || 0)}_${i}`);
      keep.add(id); upsertNode(id, info, resolveCoords(raw, isPowerNode, fn), raw, false);
    }
  }
  function syncGrid(powerNodes, structures, terrainYFn) {
    ensureAttached();
    const keep = new Set(manualIds);
    ingestList(powerNodes || [], 'pn_', true, keep, terrainYFn);
    const sList = Array.isArray(structures) ? structures : (structures && (structures.pieces || structures.structures) || []);
    ingestList(sList, 'st_', false, keep, terrainYFn);
    for (const [id, n] of Array.from(nodes.entries())) if (!keep.has(id)) { disposeNode(n); nodes.delete(id); }
    rebuildCables(terrainYFn); evaluatePowerState(lastDay01);
  }
  function spawnNode(x, z, kind = 'floodlight', opts = {}) {
    ensureAttached();
    const info = classifyKind(kind, true), id = opts.id || ('demo_' + info.kind + '_' + (++nextId));
    const gx = Number(x) || 0, gz = Number(z) || 0, gy = resolveY(gx, opts.y, gz, opts.terrainYFn);
    manualIds.add(id);
    const node = upsertNode(id, info, { x: gx, y: gy, z: gz }, opts, true);
    rebuildCables(opts.terrainYFn); evaluatePowerState(lastDay01);
    return { id: node.id, kind: node.kind, role: node.role, x: node.x, y: node.y, z: node.z };
  }
  function setGridOnline(online) { gridOnline = Boolean(online); evaluatePowerState(lastDay01); tick(0, { day01: lastDay01, nightFactor: lastNight }); }
  function spawnTracer(ax, ay, az, bx, by, bz) {
    if (tracers.length >= MAX_TRACERS) { const old = tracers.shift(); fxGroup.remove(old.line); old.geo.dispose(); old.mat.dispose(); }
    const geo = new THREE.BufferGeometry(); geo.setAttribute('position', new THREE.BufferAttribute(new Float32Array([ax, ay, az, bx, by, bz]), 3));
    const mat = new THREE.LineBasicMaterial({ color: 0xffe066, transparent: true, opacity: 1, blending: THREE.AdditiveBlending, depthWrite: false });
    const line = new THREE.Line(geo, mat); fxGroup.add(line); tracers.push({ line, geo, mat, age: 0 });
  }
  function findNearestZombie(n) {
    let near = null, bestD = TURRET_RANGE;
    for (const z of iterZombies(vp && vp.zStates)) {
      if (!z || z.dead || z.alive === false || (typeof z.hp === 'number' && z.hp <= 0)) continue;
      const d = Math.hypot((Number(z.x) || 0) - n.x, (Number(z.z) || 0) - n.z);
      if (d < bestD) { bestD = d; near = z; }
    }
    return near;
  }
  function stepTurret(n, step) {
    const v = n.visual; n.active = Boolean(n.powered); n.cooldown = Math.max(0, n.cooldown - step);
    if (n.flashTimer > 0) {
      n.flashTimer = Math.max(0, n.flashTimer - step); v.muzzleFlash.visible = n.flashTimer > 0;
      if (v.muzzleFlash.visible) v.muzzleFlash.scale.setScalar(0.55 + (n.flashTimer / 0.08) * 0.75);
    }
    if (!n.powered) { v.ledMat.color.setHex(0x7f1d1d); return; }
    const near = findNearestZombie(n); v.ledMat.color.setHex(near ? 0x22d3ee : 0x22c55e);
    if (!near) return;
    const targetYaw = Math.atan2((Number(near.x) || 0) - n.x, (Number(near.z) || 0) - n.z);
    const diff = Math.atan2(Math.sin(targetYaw - n.yaw), Math.cos(targetYaw - n.yaw));
    n.yaw += diff * Math.min(1, step * 9); v.headGroup.rotation.y = n.yaw;
    if (Math.abs(diff) < 0.55 && n.cooldown <= 0) {
      n.cooldown = TURRET_COOLDOWN; n.flashTimer = 0.08; v.muzzleFlash.visible = true; v.muzzleFlash.scale.setScalar(1.25);
      spawnTracer(n.x + Math.sin(n.yaw) * 1.04, n.y + 1.27, n.z + Math.cos(n.yaw) * 1.04, Number(near.x) || 0, (Number(near.y) || n.y) + 1.15, Number(near.z) || 0);
      playSfx('gun.rifle', { volume: 0.25, pitchJitter: 0.08 }); shotsFired += 1;
    }
  }
  function stepCables() {
    for (const c of cables) {
      c.lineMat.color.setHex(c.energized ? CABLE_DARK_COLOR : CABLE_OFFLINE_COLOR);
      c.lineMat.opacity = CABLE_OPACITY;
    }
  }
  function stepTracers(step) {
    for (let i = tracers.length - 1; i >= 0; i--) {
      const tr = tracers[i]; tr.age += step;
      if (tr.age >= TRACER_LIFE) { fxGroup.remove(tr.line); tr.geo.dispose(); tr.mat.dispose(); tracers.splice(i, 1); }
      else tr.mat.opacity = clamp01(1 - tr.age / TRACER_LIFE);
    }
  }
  function tick(dt, envState) {
    ensureAttached();
    const step = Math.min(0.25, Math.max(0, Number(dt) || 0)); simTime += step;
    const day01 = typeof envState?.day01 === 'number' ? clamp01(envState.day01) : (typeof envState?.nightFactor === 'number' ? clamp01(1 - envState.nightFactor) : lastDay01);
    const nightFactor = typeof envState?.nightFactor === 'number' ? clamp01(envState.nightFactor) : clamp01(1 - day01 * 1.45);
    lastDay01 = day01; lastNight = nightFactor;
    const sunAz = (envState?.sunDir && Number.isFinite(envState.sunDir.x)) ? Math.atan2(envState.sunDir.x, envState.sunDir.z) : (day01 - 0.5) * 1.9;
    const hasPrimary = evaluatePowerState(day01);
    for (const n of nodes.values()) {
      if (n.kind === 'floodlight') stepFloodlight(n, nightFactor);
      else if (n.kind === 'turret') stepTurret(n, step);
      else if (n.kind === 'solar') stepSolar(n, step, day01, sunAz);
      else if (n.kind === 'battery') stepBattery(n, step, gridOnline, hasPrimary);
      else { n.active = Boolean(n.powered); if (n.visual.ledMat) n.visual.ledMat.color.setHex(n.powered ? 0x22c55e : 0x7f1d1d); }
    }
    stepCables(); stepTracers(step);
  }
  function getStats() {
    let sources = 0, consumers = 0, floodlightsActive = 0, turretsActive = 0;
    for (const n of nodes.values()) {
      if (n.role === 'source') sources += 1; else consumers += 1;
      if (n.kind === 'floodlight' && n.active) floodlightsActive += 1;
      if (n.kind === 'turret' && n.active) turretsActive += 1;
    }
    return { sources, consumers, cables: cables.length, floodlightsActive, turretsActive, shotsFired, gridOnline };
  }
  function dispose() {
    clearCables(); for (const tr of tracers) { fxGroup.remove(tr.line); tr.geo.dispose(); tr.mat.dispose(); } tracers.length = 0;
    for (const n of nodes.values()) disposeNode(n); nodes.clear(); manualIds.clear();
    if (rootGroup.parent) rootGroup.parent.remove(rootGroup);
    for (const v of Object.values(assets)) if (v && typeof v.dispose === 'function') v.dispose();
  }
  return { syncGrid, spawnNode, setGridOnline, tick, getStats, dispose };
}
