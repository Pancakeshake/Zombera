/* unity-build-upgrades.js - Unity Zombera 07_Building/Construction + Placement parity:
   Material Upgrade Tiers (Wood -> Stone -> Concrete -> Steel), Grid Snapping (0.5m/1.0m/FREE),
   3D Ground Snap Grid Overlay, Structural Integrity meter, Repair [R], Upgrade [U], Demolish [X]. */
const STYLE_ID = 'uh-build-upgrades-style', GRID_CELLS = 12, GRID_VERTS = (GRID_CELLS + 1) * GRID_CELLS * 4;
const KEY_TIERS = { Digit1: 'wood', Digit2: 'stone', Digit3: 'concrete', Digit4: 'steel' };
const TIERS = [
  { id: 'wood', label: 'WOOD', hp: 150, hex: 0x8c5a2b, trim: 0x5c3a1a, rough: 0.86, metal: 0.06, accent: '#d97706', cost: '4 Wood' },
  { id: 'stone', label: 'STONE', hp: 350, hex: 0x64748b, trim: 0x475569, rough: 0.88, metal: 0.12, accent: '#94a3b8', cost: '6 Stone' },
  { id: 'concrete', label: 'CONCRETE', hp: 700, hex: 0x9ca3af, trim: 0x6b7280, rough: 0.78, metal: 0.18, accent: '#cbd5e1', cost: '8 Concrete' },
  { id: 'steel', label: 'STEEL', hp: 1400, hex: 0x334155, trim: 0x1e293b, rough: 0.34, metal: 0.78, accent: '#38bdf8', cost: '10 Steel' }
];
const SNAP_MODES = [
  { id: '0.5m', size: 0.5, label: '0.5M', spacing: 0.5, opacity: 0.64 },
  { id: '1.0m', size: 1.0, label: '1.0M', spacing: 1.0, opacity: 0.72 },
  { id: 'FREE', size: 0, label: 'FREE', spacing: 1.0, opacity: 0.24 }
];
const FORTRESS_LAYOUT = [
  { kind: 'pillar', tier: 3, dx: 0, dz: 0, yaw: 0, hpRatio: 1.0 }, { kind: 'wall', tier: 2, dx: 1.5, dz: 0, yaw: 0, hpRatio: 0.94 },
  { kind: 'wall', tier: 1, dx: 4.5, dz: 0, yaw: 0, hpRatio: 0.82 }, { kind: 'pillar', tier: 1, dx: 6.0, dz: 0, yaw: 0, hpRatio: 0.90 },
  { kind: 'wall', tier: 2, dx: 0, dz: 1.5, yaw: Math.PI * 0.5, hpRatio: 0.92 }, { kind: 'wall', tier: 0, dx: 0, dz: 4.5, yaw: Math.PI * 0.5, hpRatio: 0.68 },
  { kind: 'platform', tier: 0, dx: 1.4, dz: 1.4, yaw: 0, hpRatio: 0.78 }
];
const BAR_CSS = [
  '.uh-bu-bar{position:fixed;bottom:162px;left:50%;transform:translateX(-50%);z-index:45;display:flex;flex-direction:column;gap:6px;padding:8px 12px;min-width:600px;max-width:94vw;background:linear-gradient(155deg,rgba(11,14,20,.95),rgba(7,9,13,.95));border:1.5px solid rgba(242,185,56,.74);border-radius:6px;box-shadow:0 14px 36px rgba(0,0,0,.82),inset 0 0 18px rgba(242,185,56,.08);color:#f3ebd7;font-family:\'ZomberaMontserrat\',\'Segoe UI\',system-ui,sans-serif;user-select:none}.uh-bu-bar[hidden]{display:none}',
  '.uh-bu-row{display:flex;align-items:center;justify-content:space-between;gap:8px;flex-wrap:wrap}.uh-bu-pills,.uh-bu-acts{display:flex;align-items:center;gap:5px;flex-wrap:wrap}',
  '.uh-bu-pill{display:inline-flex;align-items:center;gap:5px;padding:4px 8px;border-radius:4px;border:1px solid rgba(242,185,56,.34);background:rgba(20,24,33,.92);color:#d7cfb8;font:800 10.5px/1.1 inherit;letter-spacing:.06em;cursor:pointer;text-transform:uppercase}.uh-bu-pill:hover{border-color:rgba(242,185,56,.82);color:#fff}.uh-bu-pill.active{border-color:#f2b938;background:linear-gradient(180deg,rgba(242,185,56,.26),rgba(138,94,16,.34));color:#fff7de;box-shadow:0 0 10px rgba(242,185,56,.32)}',
  '.uh-bu-dot{width:8px;height:8px;border-radius:50%;flex:0 0 auto;border:1px solid rgba(255,255,255,.35)}.uh-bu-snap{padding:4px 9px;border-radius:4px;border:1px solid rgba(52,211,153,.55);background:rgba(12,38,32,.86);color:#6ee7b7;font:800 10.5px/1.1 inherit;letter-spacing:.07em;cursor:pointer;text-transform:uppercase}.uh-bu-snap:hover{border-color:#34d399;color:#ecfdf5}',
  '.uh-bu-int{display:flex;align-items:center;gap:8px;flex:1 1 210px;min-width:190px}.uh-bu-int-lbl{font-size:10.5px;font-weight:800;letter-spacing:.08em;color:#f3d796;white-space:nowrap;text-transform:uppercase}.uh-bu-track{flex:1;height:7px;border-radius:3px;background:rgba(24,28,36,.96);border:1px solid rgba(242,185,56,.32);overflow:hidden}.uh-bu-fill{height:100%;width:92%;background:linear-gradient(90deg,#059669,#34d399);transition:width .16s ease}',
  '.uh-bu-btn{padding:4px 9px;border-radius:4px;border:1px solid rgba(242,185,56,.5);background:rgba(24,29,39,.94);color:#f3ebd7;font:800 10.5px/1.1 inherit;letter-spacing:.06em;cursor:pointer;text-transform:uppercase}.uh-bu-btn:hover{border-color:#f2b938;background:rgba(56,44,20,.94);color:#fff}.uh-bu-btn.upgrade{background:linear-gradient(180deg,#edc052,#bc8822);color:#121419;border-color:#ffe082}.uh-bu-btn.danger{border-color:rgba(239,68,68,.58);background:rgba(110,24,28,.78);color:#fee2e2}.uh-bu-btn.danger:hover{border-color:#f87171;background:rgba(150,32,38,.92)}'
].join('\n');

const clamp01 = v => Math.max(0, Math.min(1, Number(v) || 0));
const isEditableTarget = t => Boolean(t && (t.tagName === 'INPUT' || t.tagName === 'TEXTAREA' || t.tagName === 'SELECT' || t.isContentEditable));
const mkEl = (tag, cls, txt) => { const n = document.createElement(tag); if (cls) n.className = cls; if (txt !== undefined) n.textContent = txt; return n; };
const ringColorFor = (hpRatio, pct) => { const s = Math.min(hpRatio, pct / 100); return s >= 0.72 ? 0x10b981 : (s >= 0.42 ? 0xf59e0b : 0xef4444); };

function ensureStyles() {
  if (typeof document === 'undefined' || !document.head || document.getElementById(STYLE_ID)) return;
  const s = mkEl('style', null, BAR_CSS); s.id = STYLE_ID; document.head.appendChild(s);
}
function resolveTierIdx(val) {
  if (typeof val === 'number' && Number.isFinite(val)) return Math.max(0, Math.min(TIERS.length - 1, Math.floor(val)));
  const key = String(val || '').trim().toLowerCase();
  return TIERS.findIndex(t => t.id === key || t.label.toLowerCase() === key);
}
function pieceSupport(piece, pillars) {
  if (piece.kind === 'pillar') return 1.0;
  for (const pil of pillars) if (Math.hypot(piece.x - pil.x, piece.z - pil.z) <= 4.9) return 0.96;
  return 0.70;
}

function createAssets(THREE) {
  const bx = (w, h, d) => new THREE.BoxGeometry(w, h, d);
  const tierMats = TIERS.map(t => ({
    body: new THREE.MeshStandardMaterial({ color: t.hex, roughness: t.rough, metalness: t.metal }),
    trim: new THREE.MeshStandardMaterial({ color: t.trim, roughness: Math.min(1, t.rough + 0.06), metalness: t.metal * 0.85 })
  }));
  const g = {
    wallBody: bx(2.74, 2.48, 0.30), wallPost: bx(0.22, 2.66, 0.42), wallCap: bx(2.94, 0.20, 0.44), wallBrace: bx(2.1, 0.14, 0.36),
    pilBody: bx(0.56, 3.06, 0.56), pilBase: bx(0.84, 0.28, 0.84), pilCap: bx(0.76, 0.22, 0.76),
    platDeck: bx(2.26, 0.22, 2.26), platLeg: bx(0.20, 2.20, 0.20), platRail: bx(2.26, 0.74, 0.16),
    ringWall: new THREE.RingGeometry(1.12, 1.36, 28), ringPil: new THREE.RingGeometry(0.68, 0.88, 24),
    ringPlat: new THREE.RingGeometry(1.36, 1.62, 32), fxRing: new THREE.RingGeometry(0.55, 0.86, 24)
  };
  return { g, tierMats };
}

function addParts(THREE, grp, specs) {
  for (const s of specs) {
    const m = new THREE.Mesh(s[0], s[1]); m.position.set(s[2], s[3], s[4]);
    if (s[5]) m.rotation.y = s[5]; if (s[6]) m.rotation.z = s[6];
    m.castShadow = true; m.receiveShadow = true; grp.add(m); if (s[7]) s[7].push(m);
  }
}

function buildPieceMeshes(THREE, g, tm, kind, group, body, trim) {
  if (kind === 'pillar') {
    addParts(THREE, group, [[g.pilBody, tm.body, 0, 1.56, 0, 0, 0, body], [g.pilBase, tm.trim, 0, 0.14, 0, 0, 0, trim], [g.pilCap, tm.trim, 0, 3.12, 0, 0, 0, trim]]);
    return g.ringPil;
  }
  if (kind === 'platform') {
    addParts(THREE, group, [
      [g.platDeck, tm.body, 0, 2.22, 0, 0, 0, body], [g.platRail, tm.body, 0, 2.68, -1.04, 0, 0, body], [g.platRail, tm.body, -1.04, 2.68, 0, Math.PI * 0.5, 0, body],
      [g.platLeg, tm.trim, -0.95, 1.1, -0.95, 0, 0, trim], [g.platLeg, tm.trim, 0.95, 1.1, -0.95, 0, 0, trim], [g.platLeg, tm.trim, -0.95, 1.1, 0.95, 0, 0, trim], [g.platLeg, tm.trim, 0.95, 1.1, 0.95, 0, 0, trim]
    ]);
    return g.ringPlat;
  }
  addParts(THREE, group, [
    [g.wallBody, tm.body, 0, 1.34, 0, 0, 0, body], [g.wallPost, tm.trim, -1.36, 1.34, 0, 0, 0, trim], [g.wallPost, tm.trim, 1.36, 1.34, 0, 0, 0, trim],
    [g.wallCap, tm.trim, 0, 2.62, 0, 0, 0, trim], [g.wallCap, tm.trim, 0, 0.10, 0, 0, 0, trim], [g.wallBrace, tm.trim, 0, 1.34, 0, 0, 0.62, trim]
  ]);
  return g.ringWall;
}

function buildPieceVisual(THREE, assets, kind, tierIdx) {
  const group = new THREE.Group(), body = [], trim = [];
  const rGeo = buildPieceMeshes(THREE, assets.g, assets.tierMats[tierIdx], kind, group, body, trim);
  const ringMat = new THREE.MeshBasicMaterial({ color: 0x10b981, transparent: true, opacity: 0.72, side: THREE.DoubleSide, depthWrite: false });
  const ring = new THREE.Mesh(rGeo, ringMat); ring.rotation.x = -Math.PI * 0.5; ring.position.y = 0.08; group.add(ring);
  return { group, body, trim, ring, ringMat };
}

function createSnapGrid(THREE) {
  const pos = new Float32Array(GRID_VERTS * 3), col = new Float32Array(GRID_VERTS * 3), geo = new THREE.BufferGeometry();
  geo.setAttribute('position', new THREE.BufferAttribute(pos, 3)); geo.setAttribute('color', new THREE.BufferAttribute(col, 3));
  const mat = new THREE.LineBasicMaterial({ vertexColors: true, transparent: true, opacity: 0.65, depthWrite: false });
  const lines = new THREE.LineSegments(geo, mat); lines.frustumCulled = false; lines.visible = false;
  return { lines, geo, mat, pos, col, heights: new Float32Array((GRID_CELLS + 1) * (GRID_CELLS + 1)), lastKey: '' };
}

function writeSeg(pos, col, idx, ax, ay, az, bx, by, bz, major) {
  const o = idx * 6, r = major ? 0.95 : 0.06, g = 0.73, b = major ? 0.22 : 0.51;
  pos[o] = ax; pos[o + 1] = ay; pos[o + 2] = az; pos[o + 3] = bx; pos[o + 4] = by; pos[o + 5] = bz;
  col[o] = r; col[o + 1] = g; col[o + 2] = b; col[o + 3] = r; col[o + 4] = g; col[o + 5] = b;
}

function writeGridAxis(grid, ox, oz, spacing, alongX, segStart) {
  const n = GRID_CELLS + 1, half = GRID_CELLS * 0.5; let seg = segStart;
  for (let a = 0; a < n; a++) {
    const maj = (a - half) % 2 === 0;
    for (let b = 0; b < GRID_CELLS; b++) {
      const i0 = alongX ? a * n + b : b * n + a, i1 = alongX ? i0 + 1 : i0 + n;
      const x0 = ox + ((alongX ? b : a) - half) * spacing, z0 = oz + ((alongX ? a : b) - half) * spacing;
      writeSeg(grid.pos, grid.col, seg++, x0, grid.heights[i0], z0, alongX ? x0 + spacing : x0, grid.heights[i1], alongX ? z0 : z0 + spacing, maj);
    }
  }
  return seg;
}

function updateSnapGrid(grid, cx, cz, spacing, opacity, sampleY) {
  const ox = Math.round(cx / spacing) * spacing, oz = Math.round(cz / spacing) * spacing, key = `${ox.toFixed(2)}:${oz.toFixed(2)}:${spacing}`;
  grid.mat.opacity = opacity;
  if (key === grid.lastKey) return;
  grid.lastKey = key;
  const n = GRID_CELLS + 1, half = GRID_CELLS * 0.5;
  for (let gz = 0; gz < n; gz++) {
    const wz = oz + (gz - half) * spacing;
    for (let gx = 0; gx < n; gx++) grid.heights[gz * n + gx] = sampleY(ox + (gx - half) * spacing, wz) + 0.09;
  }
  const seg = writeGridAxis(grid, ox, oz, spacing, true, 0);
  writeGridAxis(grid, ox, oz, spacing, false, seg);
  grid.geo.attributes.position.needsUpdate = true; grid.geo.attributes.color.needsUpdate = true;
}

function createInspectorDom(handlers) {
  if (typeof document === 'undefined' || !document.body) return null;
  ensureStyles();
  const root = mkEl('section', 'uh-bu-bar'); root.setAttribute('aria-label', 'Build Construction Inspector'); root.hidden = true;
  const mkBtn = (cls, txt, fn) => { const b = mkEl('button', cls, txt); b.type = 'button'; b.addEventListener('click', fn); return b; };
  const rowTop = mkEl('div', 'uh-bu-row'), pillsWrap = mkEl('div', 'uh-bu-pills');
  const pills = TIERS.map((t, i) => {
    const btn = mkBtn('uh-bu-pill', '', () => handlers.onTier(t.id)); btn.title = `Tier ${i + 1}: ${t.label} (${t.hp} HP · ${t.cost})`;
    const dot = mkEl('span', 'uh-bu-dot'); dot.style.backgroundColor = t.accent;
    btn.append(dot, mkEl('span', null, `[${i + 1}] ${t.label} ${t.hp}`)); pillsWrap.appendChild(btn); return btn;
  });
  const snapBtn = mkBtn('uh-bu-snap', 'SNAP: 0.5M', handlers.onSnap); rowTop.append(pillsWrap, snapBtn);
  const rowBot = mkEl('div', 'uh-bu-row'), intBox = mkEl('div', 'uh-bu-int');
  const intLbl = mkEl('span', 'uh-bu-int-lbl', 'INTEGRITY: 92% · SUPPORTED'), track = mkEl('div', 'uh-bu-track'), fill = mkEl('div', 'uh-bu-fill');
  track.appendChild(fill); intBox.append(intLbl, track);
  const acts = mkEl('div', 'uh-bu-acts');
  acts.append(mkBtn('uh-bu-btn', '[R] REPAIR', handlers.onRepair), mkBtn('uh-bu-btn upgrade', '[U] UPGRADE', handlers.onUpgrade), mkBtn('uh-bu-btn danger', '[X] DEMOLISH (+50%)', handlers.onDemolish));
  rowBot.append(intBox, acts); root.append(rowTop, rowBot); document.body.appendChild(root);
  return { root, pills, snapBtn, intLbl, fill };
}

export function createUnityBuildUpgrades(THREE, vp, extra, audio) {
  const rootGroup = new THREE.Group(); rootGroup.name = 'unity-build-upgrades-3d';
  const piecesGroup = new THREE.Group(), fxGroup = new THREE.Group(), assets = createAssets(THREE), grid = createSnapGrid(THREE);
  rootGroup.add(grid.lines, piecesGroup, fxGroup);
  const pieces = [], pulses = [];
  let tierIdx = 0, snapIdx = 0, forceVisible = false, simTime = 0, nextId = 0, lastVis = false;
  let upgradesCount = 0, repairsCount = 0, demolishCount = 0, demoAnchor = null;

  const ensureAttached = () => { if (vp && vp.scene && rootGroup.parent !== vp.scene) vp.scene.add(rootGroup); };
  const sampleY = (x, z, fb = 0) => { const y = Number(extra?.terrainYAt?.(x, z)); return Number.isFinite(y) ? y : fb; };
  const playSfx = (bank, opts) => { if (audio && typeof audio.playBank === 'function') { try { audio.playBank(bank, opts); } catch {} } };
  const isBuildActive = () => Boolean(extra?.unityHud?.getBuildState?.()?.buildMode);
  const isVisible = () => forceVisible || isBuildActive();
  const getAnchor = () => {
    const p = vp?.getPlayerPos?.();
    return (p && Number.isFinite(Number(p.x)) && Number.isFinite(Number(p.z))) ? { x: Number(p.x), z: Number(p.z) } : (demoAnchor || { x: 0, z: 0 });
  };
  ensureAttached();

  const dom = createInspectorDom({ onTier: id => setTier(id), onSnap: () => cycleSnap(), onRepair: () => repairNearby(), onUpgrade: () => upgradeNearest(), onDemolish: () => demolishNearest() });

  function spawnPulse(x, y, z, color) {
    const mat = new THREE.MeshBasicMaterial({ color, transparent: true, opacity: 0.9, side: THREE.DoubleSide, depthWrite: false });
    const mesh = new THREE.Mesh(assets.g.fxRing, mat); mesh.rotation.x = -Math.PI * 0.5; mesh.position.set(x, y + 0.14, z);
    fxGroup.add(mesh); pulses.push({ mesh, mat, age: 0, life: 0.55 });
  }
  function recomputeIntegrity() {
    if (!pieces.length) return { pct: 100, status: 'SUPPORTED' };
    const pillars = pieces.filter(p => p.kind === 'pillar'); let sum = 0;
    for (const p of pieces) {
      const hpRatio = clamp01(p.hp / p.maxHp);
      p.integrity = Math.round(Math.min(100, (pieceSupport(p, pillars) * 0.65 + hpRatio * 0.35) * 100));
      p.vis.ringMat.color.setHex(ringColorFor(hpRatio, p.integrity)); sum += p.integrity;
    }
    const pct = Math.round(sum / pieces.length);
    return { pct, status: pct >= 75 ? 'SUPPORTED' : (pct >= 45 ? 'STRAINED' : 'CRITICAL') };
  }
  function syncDom() {
    if (!dom) return;
    const vis = isVisible(); lastVis = vis; dom.root.hidden = !vis;
    if (!vis) return;
    const snap = SNAP_MODES[snapIdx], integ = recomputeIntegrity();
    dom.pills.forEach((btn, i) => btn.classList.toggle('active', i === tierIdx));
    dom.snapBtn.textContent = `SNAP: ${snap.label}`; dom.intLbl.textContent = `INTEGRITY: ${integ.pct}% · ${integ.status}`;
    dom.fill.style.width = `${integ.pct}%`;
    dom.fill.style.background = integ.pct >= 75 ? 'linear-gradient(90deg,#059669,#34d399)'
      : (integ.pct >= 45 ? 'linear-gradient(90deg,#b45309,#f59e0b)' : 'linear-gradient(90deg,#991b1b,#ef4444)');
  }
  function clearPieces() { for (const p of pieces) { piecesGroup.remove(p.vis.group); p.vis.ringMat.dispose(); } pieces.length = 0; }

  function spawnDemoFortress(x = 0, z = 0) {
    ensureAttached(); clearPieces();
    const sx = Number(x) || 0, sz = Number(z) || 0; demoAnchor = { x: sx, z: sz };
    for (const spec of FORTRESS_LAYOUT) {
      const px = sx + spec.dx, pz = sz + spec.dz, py = sampleY(px, pz, 0), t = TIERS[spec.tier];
      const vis = buildPieceVisual(THREE, assets, spec.kind, spec.tier);
      vis.group.position.set(px, py, pz); vis.group.rotation.y = spec.yaw; piecesGroup.add(vis.group);
      pieces.push({ id: 'fort_' + (++nextId), kind: spec.kind, tierIndex: spec.tier, x: px, y: py, z: pz, hp: Math.round(t.hp * spec.hpRatio), maxHp: t.hp, integrity: 92, vis });
    }
    const integ = recomputeIntegrity(); syncDom();
    return { anchor: { x: sx, y: sampleY(sx, sz, 0), z: sz }, count: pieces.length, integrityPct: integ.pct };
  }
  function getTier() { const t = TIERS[tierIdx]; return { id: t.id, label: t.label, hp: t.hp, hex: t.hex, accent: t.accent, cost: t.cost, index: tierIdx }; }
  function getSnap() { const s = SNAP_MODES[snapIdx]; return { id: s.id, size: s.size, label: s.label, spacing: s.spacing, index: snapIdx }; }
  function setTier(tier) { const idx = resolveTierIdx(tier); if (idx >= 0) { tierIdx = idx; playSfx('ui.click', { volume: 0.35, pitchJitter: 0.05 }); syncDom(); } return getTier(); }
  function cycleSnap() { snapIdx = (snapIdx + 1) % SNAP_MODES.length; playSfx('ui.click', { volume: 0.35, pitchJitter: 0.06 }); syncDom(); return getSnap(); }
  function setForceVisible(flag) { forceVisible = Boolean(flag); grid.lines.visible = isVisible(); syncDom(); return forceVisible; }

  function findNearestPiece(predicate) {
    const a = getAnchor(); let best = null, bestD = Infinity;
    for (const p of pieces) {
      if (predicate && !predicate(p)) continue;
      const d = Math.hypot(p.x - a.x, p.z - a.z);
      if (d < bestD) { bestD = d; best = p; }
    }
    return best;
  }
  function upgradeNearest(targetTier) {
    const forced = targetTier !== undefined ? resolveTierIdx(targetTier) : -1;
    const p = findNearestPiece(item => forced > item.tierIndex || (forced < 0 && item.tierIndex < TIERS.length - 1));
    if (!p) return null;
    const fromTier = TIERS[p.tierIndex].id, nextIdx = forced > p.tierIndex ? forced : Math.min(TIERS.length - 1, p.tierIndex + 1);
    const nextDef = TIERS[nextIdx], tm = assets.tierMats[nextIdx];
    p.tierIndex = nextIdx; p.maxHp = nextDef.hp; p.hp = nextDef.hp;
    for (const m of p.vis.body) m.material = tm.body;
    for (const m of p.vis.trim) m.material = tm.trim;
    upgradesCount += 1; spawnPulse(p.x, p.y, p.z, 0xf2b938);
    playSfx('ui.confirm', { volume: 0.55, pitchJitter: 0.06 }); recomputeIntegrity(); syncDom();
    return { id: p.id, kind: p.kind, fromTier, toTier: nextDef.id, hp: p.hp, maxHp: p.maxHp };
  }
  function repairNearby(radius = 20) {
    const a = getAnchor(), r = Number(radius) || 20;
    let list = pieces.filter(p => p.hp < p.maxHp && Math.hypot(p.x - a.x, p.z - a.z) <= r);
    if (!list.length) list = pieces.filter(p => p.hp < p.maxHp);
    let restoredHp = 0;
    for (const p of list) { restoredHp += p.maxHp - p.hp; p.hp = p.maxHp; spawnPulse(p.x, p.y, p.z, 0x10b981); }
    if (list.length) { repairsCount += list.length; playSfx('ui.confirm', { volume: 0.48, pitchJitter: 0.08 }); }
    recomputeIntegrity(); syncDom();
    return { repairedCount: list.length, restoredHp };
  }
  function demolishNearest() {
    const p = findNearestPiece();
    if (!p) return null;
    const idx = pieces.indexOf(p), tierDef = TIERS[p.tierIndex];
    piecesGroup.remove(p.vis.group); p.vis.ringMat.dispose();
    if (idx >= 0) pieces.splice(idx, 1);
    demolishCount += 1; spawnPulse(p.x, p.y, p.z, 0xef4444);
    playSfx('ui.cancel', { volume: 0.52, pitchJitter: 0.08 }); recomputeIntegrity(); syncDom();
    return { id: p.id, kind: p.kind, tier: tierDef.id, refund: '50% ' + tierDef.label };
  }
  function stepPulses(step) {
    for (let i = pulses.length - 1; i >= 0; i--) {
      const fx = pulses[i]; fx.age += step;
      if (fx.age >= fx.life) { fxGroup.remove(fx.mesh); fx.mat.dispose(); pulses.splice(i, 1); continue; }
      const u = fx.age / fx.life; fx.mesh.scale.setScalar(1 + u * 2.1); fx.mat.opacity = (1 - u) * 0.85;
    }
  }
  function tick(dt) {
    ensureAttached();
    const step = Math.min(0.25, Math.max(0, Number(dt) || 0)); simTime += step;
    const vis = isVisible(); grid.lines.visible = vis;
    if (vis) { const a = getAnchor(), s = SNAP_MODES[snapIdx]; updateSnapGrid(grid, a.x, a.z, s.spacing, s.opacity, sampleY); }
    const pulse = 0.56 + 0.22 * Math.sin(simTime * 3.4);
    for (const p of pieces) p.vis.ringMat.opacity = pulse;
    stepPulses(step);
    if (vis !== lastVis) syncDom();
  }
  function onKeyDown(ev) {
    if (!isVisible() || ev.ctrlKey || ev.altKey || ev.metaKey || isEditableTarget(ev.target)) return;
    if (KEY_TIERS[ev.code]) { setTier(KEY_TIERS[ev.code]); return; }
    if (ev.code === 'KeyU') upgradeNearest(); else if (ev.code === 'KeyR') repairNearby(); else if (ev.code === 'KeyX') demolishNearest();
  }
  if (typeof window !== 'undefined') window.addEventListener('keydown', onKeyDown);

  function getStats() {
    const t = TIERS[tierIdx], s = SNAP_MODES[snapIdx], integ = recomputeIntegrity();
    const tierCounts = { wood: 0, stone: 0, concrete: 0, steel: 0 };
    for (const p of pieces) tierCounts[TIERS[p.tierIndex].id] += 1;
    return {
      visible: isVisible(), forceVisible, buildMode: isBuildActive(), gridVisible: grid.lines.visible,
      tier: t.id, tierLabel: t.label, tierHp: t.hp, snap: s.id, snapSize: s.size,
      pieceCount: pieces.length, tierCounts, integrityPct: integ.pct, integrityStatus: integ.status,
      upgradesCount, repairsCount, demolishCount
    };
  }
  function dispose() {
    if (typeof window !== 'undefined') window.removeEventListener('keydown', onKeyDown);
    clearPieces();
    for (const fx of pulses) { fxGroup.remove(fx.mesh); fx.mat.dispose(); }
    pulses.length = 0; grid.geo.dispose(); grid.mat.dispose();
    for (const geo of Object.values(assets.g)) geo.dispose();
    for (const tm of assets.tierMats) { tm.body.dispose(); tm.trim.dispose(); }
    if (rootGroup.parent) rootGroup.parent.remove(rootGroup);
    if (dom && dom.root.parentNode) dom.root.parentNode.removeChild(dom.root);
    const st = typeof document !== 'undefined' ? document.getElementById(STYLE_ID) : null;
    if (st && st.parentNode) st.parentNode.removeChild(st);
  }
  return { tick, setTier, getTier, cycleSnap, getSnap, repairNearby, upgradeNearest, demolishNearest, spawnDemoFortress, setForceVisible, getStats, dispose };
}
