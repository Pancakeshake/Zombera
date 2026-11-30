/* unity-combat-gore-fx.js - Standalone Three.js combat & gore VFX porting Unity Zombera's
   CombatSwingAnimator.cs, CombatAttackPresentationRegistry.cs, zombie archetypes
   (Walker/Runner/Brute/Spitter/Armored), slash arcs, brass casings, blood decals, waves & ragdolls. */

const MAX_SLASHES = 12, MAX_CASINGS = 24, MAX_DROPLETS = 72, MAX_SPLATTERS = 32, MAX_WAVES = 10, MAX_RAGDOLLS = 16;
const SLASH_DUR = 0.22, SLASH_SWEEP = (120 * Math.PI) / 180, SLASH_Y = 1.15;
const SPLATTER_LIFE = 45, WAVE_DUR = 0.72, RAGDOLL_FALL = 0.38, RAGDOLL_LIFE = 12, GRAVITY = 9.81;

const ARCHETYPES = [
  { name: 'Walker',  cutoff: 55,  scale: [1.0, 1.0, 1.0],    crouch: 0,    tint: 0x7f1d1d, emissive: 0x000000, aura: null },
  { name: 'Runner',  cutoff: 75,  scale: [0.9, 0.94, 0.9],   crouch: 0.14, tint: 0xb45309, emissive: 0x000000, aura: null },
  { name: 'Brute',   cutoff: 87,  scale: [1.28, 1.28, 1.28], crouch: 0,    tint: 0x6b1116, emissive: 0x3b070a, aura: 'brute' },
  { name: 'Spitter', cutoff: 95,  scale: [0.96, 1.02, 0.96], crouch: 0.06, tint: 0x2f6e49, emissive: 0x4ade80, aura: 'spitter' },
  { name: 'Armored', cutoff: 100, scale: [1.06, 1.04, 1.06], crouch: 0,    tint: 0x5b7c99, emissive: 0x0f172a, aura: 'armored' }
];
const AURA_SPECS = {
  brute:   [['auraOrb', 'bruteAura', -0.32, 1.38, 0, 1.15, 1.0, 1.15], ['auraOrb', 'bruteAura', 0.32, 1.38, 0, 1.15, 1.0, 1.15]],
  spitter: [['auraOrb', 'spitterGlow', 0, 1.18, 0.14, 1.05, 1.25, 0.85], ['auraOrb', 'spitterGlow', 0, 1.62, 0.06, 0.92, 0.92, 0.92]],
  armored: [['plate', 'armorPlate', 0, 1.2, 0, 1.0, 1.0, 1.0]]
};
const BLOOD_HEX = [0x8f1116, 0x6b0b10, 0xb91c1c, 0x7f1d1d];
const LOBE_SPEC = [[0, 0, 1.0, 0.86], [0.28, 0.14, 0.56, 0.48], [-0.25, 0.18, 0.46, 0.52], [0.06, -0.27, 0.42, 0.36]];
const RAG_PARTS = [[0, 0, 1.05, 0], [1, 0, 1.5, 0], [2, -0.28, 1.02, 0], [2, 0.28, 1.02, 0], [2, -0.13, 0.42, 0], [2, 0.13, 0.42, 0]];

const clamp01 = v => (v < 0 ? 0 : v > 1 ? 1 : v);
const makePool = (n, fn) => Array.from({ length: n }, (_, i) => fn(i));

function pickArchetype(id) {
  let h = 2166136261;
  const s = String(id ?? 0);
  for (let i = 0; i < s.length; i++) h = Math.imul(h ^ s.charCodeAt(i), 16777619);
  const roll = (h >>> 0) % 100;
  for (const arch of ARCHETYPES) if (roll < arch.cutoff) return arch;
  return ARCHETYPES[0];
}

function acquireSlot(pool) {
  let oldest = pool[0];
  for (const slot of pool) {
    if (!slot.active) return slot;
    if (slot.age > oldest.age) oldest = slot;
  }
  return oldest;
}

function buildSharedAssets(THREE) {
  const dbl = THREE.DoubleSide ?? 2, add = THREE.AdditiveBlending ?? 2, span = Math.PI * 0.42;
  const mkB = (color, opt) => new THREE.MeshBasicMaterial({ color, transparent: true, ...opt });
  const mkS = (color, roughness, metalness) => new THREE.MeshStandardMaterial({ color, roughness, metalness });
  const g = {
    slashMain: new THREE.RingGeometry(0.58, 1.42, 18, 1, -Math.PI * 0.5 - span * 0.5, span),
    slashEdge: new THREE.RingGeometry(1.30, 1.48, 18, 1, -Math.PI * 0.5 - span * 0.45, span * 0.9),
    casing: new THREE.CylinderGeometry(0.012, 0.013, 0.048, 6), droplet: new THREE.SphereGeometry(0.055, 6, 5),
    lobe: new THREE.CircleGeometry(0.46, 10), wave: new THREE.RingGeometry(0.94, 1.0, 48),
    pool: new THREE.CircleGeometry(0.72, 14), torso: new THREE.BoxGeometry(0.42, 0.58, 0.22),
    head: new THREE.SphereGeometry(0.145, 8, 7), limb: new THREE.BoxGeometry(0.12, 0.56, 0.12),
    auraOrb: new THREE.SphereGeometry(0.19, 8, 7), plate: new THREE.BoxGeometry(0.46, 0.34, 0.28)
  };
  const m = {
    brass: mkS(0xd4a63a, 0.28, 0.85), armorPlate: mkS(0x475569, 0.36, 0.75),
    ragBody: mkS(0x3b2c2a, 0.9, 0.05), ragHead: mkS(0x5d6654, 0.86, 0.04),
    bloodDrop: BLOOD_HEX.map(c => mkB(c, { opacity: 0.92 })),
    bruteAura: mkB(0x991b1b, { opacity: 0.48, depthWrite: false, blending: add }),
    spitterGlow: mkB(0x4ade80, { opacity: 0.72, depthWrite: false, blending: add })
  };
  return { g, m, dbl, add, mkB, extraMats: [] };
}

function createSlashPool(THREE, parent, a) {
  return makePool(MAX_SLASHES, () => {
    const pivot = new THREE.Group(), opt = { side: a.dbl, opacity: 0, depthWrite: false, blending: a.add };
    const mat = a.mkB(0xe2e8f0, opt), edgeMat = a.mkB(0xffffff, opt);
    const arc = new THREE.Mesh(a.g.slashMain, mat), edge = new THREE.Mesh(a.g.slashEdge, edgeMat);
    pivot.visible = false; arc.rotation.x = -Math.PI * 0.5; edge.rotation.x = -Math.PI * 0.5; edge.position.y = 0.01;
    pivot.add(arc, edge); parent.add(pivot); a.extraMats.push(mat, edgeMat);
    return { pivot, arc, edge, mat, edgeMat, active: false, age: 0, startYaw: 0, sweep: SLASH_SWEEP };
  });
}

function createCasingPool(THREE, parent, a) {
  return makePool(MAX_CASINGS, () => {
    const mesh = new THREE.Mesh(a.g.casing, a.m.brass); mesh.visible = false; parent.add(mesh);
    return { mesh, active: false, age: 0, life: 4.5, vx: 0, vy: 0, vz: 0, rx: 0, ry: 0, rz: 0, bounces: 0, rested: false };
  });
}
function createDropletPool(THREE, parent, a) {
  return makePool(MAX_DROPLETS, i => {
    const mesh = new THREE.Mesh(a.g.droplet, a.m.bloodDrop[i % a.m.bloodDrop.length]); mesh.visible = false; parent.add(mesh);
    return { mesh, active: false, age: 0, life: 0.55, vx: 0, vy: 0, vz: 0 };
  });
}
function createSplatterPool(THREE, parent, a) {
  return makePool(MAX_SPLATTERS, () => {
    const group = new THREE.Group(); group.visible = false;
    const mat = a.mkB(0x5c0a10, { opacity: 0.82, depthWrite: false, side: a.dbl, polygonOffset: true, polygonOffsetFactor: -1 });
    for (const [ox, oz, sx, sz] of LOBE_SPEC) {
      const d = new THREE.Mesh(a.g.lobe, mat); d.rotation.x = -Math.PI * 0.5; d.position.set(ox, 0, oz); d.scale.set(sx, sz, 1); group.add(d);
    }
    parent.add(group); a.extraMats.push(mat);
    return { group, mat, active: false, age: 0, baseOpacity: 0.82 };
  });
}
function createWavePool(THREE, parent, a) {
  return makePool(MAX_WAVES, () => {
    const mat = a.mkB(0xfbbf24, { side: a.dbl, opacity: 0, depthWrite: false, blending: a.add });
    const mesh = new THREE.Mesh(a.g.wave, mat); mesh.rotation.x = -Math.PI * 0.5; mesh.visible = false;
    parent.add(mesh); a.extraMats.push(mat);
    return { mesh, mat, active: false, age: 0, maxRadius: 22 };
  });
}
function createRagdollPool(THREE, parent, a) {
  const geos = [a.g.torso, a.g.head, a.g.limb], mats = [a.m.ragBody, a.m.ragHead, a.m.ragBody];
  return makePool(MAX_RAGDOLLS, () => {
    const pivot = new THREE.Group(), body = new THREE.Group(); pivot.visible = false;
    const poolMat = a.mkB(0x56090e, { opacity: 0.8, depthWrite: false, side: a.dbl });
    const bloodPool = new THREE.Mesh(a.g.pool, poolMat); bloodPool.rotation.x = -Math.PI * 0.5; bloodPool.position.y = 0.045;
    for (const [k, px, py, pz] of RAG_PARTS) { const p = new THREE.Mesh(geos[k], mats[k]); p.position.set(px, py, pz); body.add(p); }
    pivot.add(bloodPool, body); parent.add(pivot); a.extraMats.push(poolMat);
    return { pivot, body, bloodPool, poolMat, active: false, age: 0, startX: 0, startZ: 0, dx: 0, dz: 0, groundY: 0 };
  });
}

function applyArchetypeTint(vis, root, arch) {
  const hasSetColor = Boolean(vis && typeof vis.setColor === 'function');
  if (hasSetColor) vis.setColor(arch.tint);
  if (typeof root.traverse !== 'function') return;
  root.traverse(node => {
    if (!node || !node.isMesh || !node.material || (node.userData && node.userData._archFx)) return;
    for (const mat of (Array.isArray(node.material) ? node.material : [node.material])) {
      if (!mat) continue;
      if (!hasSetColor && mat.color && mat.color.setHex) mat.color.setHex(arch.tint);
      if (arch.emissive && mat.emissive && mat.emissive.setHex) {
        mat.emissive.setHex(arch.emissive);
        if ('emissiveIntensity' in mat) mat.emissiveIntensity = arch.name === 'Spitter' ? 0.85 : 0.35;
      }
    }
  });
}
function attachArchetypeFx(THREE, host, arch, a) {
  const spec = arch.aura && AURA_SPECS[arch.aura];
  if (!spec || !host || typeof host.add !== 'function') return;
  const fx = new THREE.Group(); fx.name = 'zombie-arch-fx';
  for (const [gk, mk, x, y, z, sx, sy, sz] of spec) {
    const m = new THREE.Mesh(a.g[gk], a.m[mk]); m.position.set(x, y, z); m.scale.set(sx, sy, sz); m.userData._archFx = true; fx.add(m);
  }
  host.add(fx);
}
function resolveZombieEntries(vp) {
  const src = vp && vp.realZombies;
  if (!src) return [];
  if (typeof src.entries === 'function') return Array.from(src.entries());
  return Array.isArray(src) ? src.map((v, i) => [v && v.id !== undefined ? v.id : i, v]) : Object.entries(src);
}

function tickSlashes(pool, step) {
  for (const s of pool) {
    if (!s.active) continue;
    s.age += step;
    if (s.age >= SLASH_DUR) { s.active = false; s.pivot.visible = false; continue; }
    const t = clamp01(s.age / SLASH_DUR), alpha = (1 - t) * (1 - t * 0.35);
    s.pivot.rotation.y = s.startYaw + s.sweep * (1 - (1 - t) * (1 - t));
    s.mat.opacity = 0.88 * alpha; s.edgeMat.opacity = 0.96 * alpha;
  }
}
function tickCasings(pool, step, groundFn) {
  const dt = Math.min(0.05, step);
  for (const c of pool) {
    if (!c.active) continue;
    c.age += step;
    if (c.age >= c.life) { c.active = false; c.mesh.visible = false; continue; }
    if (c.rested) continue;
    c.vy -= GRAVITY * dt;
    const p = c.mesh.position;
    p.x += c.vx * dt; p.y += c.vy * dt; p.z += c.vz * dt;
    c.mesh.rotation.x += c.rx * dt; c.mesh.rotation.y += c.ry * dt; c.mesh.rotation.z += c.rz * dt;
    const floorY = groundFn(p.x, 0, p.z) + 0.015;
    if (p.y <= floorY && c.vy < 0) {
      p.y = floorY; c.bounces += 1;
      if (c.bounces >= 3 || Math.abs(c.vy) < 0.32) { c.rested = true; c.vx = c.vy = c.vz = 0; c.mesh.rotation.x = Math.PI * 0.5; }
      else { c.vy = -c.vy * 0.42; c.vx *= 0.62; c.vz *= 0.62; c.rx *= 0.55; c.rz *= 0.55; }
    }
  }
}
function tickDroplets(pool, step, groundFn) {
  const dt = Math.min(0.05, step);
  for (const d of pool) {
    if (!d.active) continue;
    d.age += step;
    if (d.age >= d.life) { d.active = false; d.mesh.visible = false; continue; }
    d.vy -= GRAVITY * 1.15 * dt;
    const p = d.mesh.position, sc = Math.max(0.25, 1 - d.age / d.life);
    p.x += d.vx * dt; p.y += d.vy * dt; p.z += d.vz * dt; d.mesh.scale.set(sc, sc, sc);
    if (p.y <= groundFn(p.x, 0, p.z) + 0.02 && d.vy < 0) { d.active = false; d.mesh.visible = false; }
  }
}
function tickSplatters(pool, step) {
  for (const s of pool) {
    if (!s.active) continue;
    s.age += step;
    if (s.age >= SPLATTER_LIFE) { s.active = false; s.group.visible = false; continue; }
    s.mat.opacity = s.baseOpacity * (1 - Math.pow(clamp01(s.age / SPLATTER_LIFE), 1.35));
  }
}
function tickWaves(pool, step) {
  for (const w of pool) {
    if (!w.active) continue;
    w.age += step;
    if (w.age >= WAVE_DUR) { w.active = false; w.mesh.visible = false; continue; }
    const t = clamp01(w.age / WAVE_DUR), r = 0.8 + (w.maxRadius - 0.8) * (1 - (1 - t) * (1 - t));
    w.mesh.scale.set(r, r, 1); w.mat.opacity = 0.64 * (1 - t);
  }
}
function tickRagdolls(pool, step) {
  for (const r of pool) {
    if (!r.active) continue;
    r.age += step;
    if (r.age >= RAGDOLL_LIFE) { r.active = false; r.pivot.visible = false; continue; }
    const t = clamp01(r.age / RAGDOLL_FALL), ease = t * t * (3 - 2 * t), ps = 0.25 + 0.75 * ease;
    r.body.rotation.x = Math.PI * 0.48 * ease; r.bloodPool.scale.set(ps, ps, 1);
    r.pivot.position.set(r.startX + r.dx * ease, r.groundY, r.startZ + r.dz * ease);
    r.poolMat.opacity = 0.78 * (r.age > RAGDOLL_LIFE - 3 ? 1 - clamp01((r.age - (RAGDOLL_LIFE - 3)) / 3) : 1);
  }
}

export function createUnityCombatGoreFx(THREE, vp, terrainYFn) {
  const rootGroup = new THREE.Group(); rootGroup.name = 'unity-combat-gore-fx';
  const ensureAttached = () => {
    const parent = vp && (vp.scene || vp.worldGroup);
    if (parent && rootGroup.parent !== parent) parent.add(rootGroup);
  };
  ensureAttached();

  const assets = buildSharedAssets(THREE);
  const slashes = createSlashPool(THREE, rootGroup, assets), casings = createCasingPool(THREE, rootGroup, assets);
  const droplets = createDropletPool(THREE, rootGroup, assets), splatters = createSplatterPool(THREE, rootGroup, assets);
  const waves = createWavePool(THREE, rootGroup, assets), ragdolls = createRagdollPool(THREE, rootGroup, assets);
  const archCounts = { Walker: 0, Runner: 0, Brute: 0, Spitter: 0, Armored: 0 };
  let archSyncAccum = 0, slashTotal = 0, casingTotal = 0, bloodTotal = 0, waveTotal = 0, ragdollTotal = 0;

  const sampleGroundY = (x, fallbackY, z) => {
    if (typeof terrainYFn === 'function') { const ty = Number(terrainYFn(x, z)); if (Number.isFinite(ty)) return ty; }
    return Number.isFinite(fallbackY) ? fallbackY : 0;
  };
  function spawnMeleeSlash(x, y, z, yaw, isHeavy = false) {
    ensureAttached();
    const s = acquireSlot(slashes), heavy = Boolean(isHeavy), sc = heavy ? 1.24 : 1.0, tilt = heavy ? 0.24 : 0.12;
    s.active = true; s.age = 0; s.startYaw = (Number(yaw) || 0) - SLASH_SWEEP * 0.5; s.sweep = SLASH_SWEEP;
    s.pivot.position.set(Number(x) || 0, (Number(y) || 0) + SLASH_Y, Number(z) || 0);
    s.pivot.rotation.y = s.startYaw; s.pivot.scale.set(sc, sc, sc); s.arc.rotation.z = tilt; s.edge.rotation.z = tilt;
    s.mat.color.setHex(heavy ? 0xfbbf24 : 0xe2e8f0); s.edgeMat.color.setHex(heavy ? 0xdc2626 : 0xffffff);
    s.mat.opacity = 0.88; s.edgeMat.opacity = 0.96; s.pivot.visible = true; slashTotal += 1;
  }
  function spawnShellCasing(x, y, z, yaw) {
    ensureAttached();
    const c = acquireSlot(casings), a = Number(yaw) || 0, side = 1.65 + Math.random() * 1.1;
    const rx = -Math.cos(a), rz = Math.sin(a), fx = Math.sin(a), fz = Math.cos(a);
    c.active = true; c.age = 0; c.bounces = 0; c.rested = false; c.life = 4.2 + Math.random() * 1.2;
    c.mesh.position.set((Number(x) || 0) + rx * 0.22 + fx * 0.25, (Number(y) || 0) + 1.32, (Number(z) || 0) + rz * 0.22 + fz * 0.25);
    c.mesh.rotation.set(Math.random() * 6, a, Math.random() * 6);
    c.vx = rx * side - fx * (0.25 + Math.random() * 0.4); c.vy = 2.0 + Math.random(); c.vz = rz * side - fz * (0.25 + Math.random() * 0.4);
    c.rx = 11 + Math.random() * 9; c.ry = 7 + Math.random() * 7; c.rz = 10 + Math.random() * 9; c.mesh.visible = true; casingTotal += 1;
  }
  function spawnBloodHit(x, y, z, hitYaw, heavy = false) {
    ensureAttached();
    const bx = Number(x) || 0, by = Number(y) || 0, bz = Number(z) || 0, yaw = Number(hitYaw) || 0, h = Boolean(heavy);
    for (let i = 0; i < 8; i++) {
      const d = acquireSlot(droplets), ang = yaw + ((i / 8) - 0.5) * 2.1 + (Math.random() - 0.5) * 0.45;
      const spd = (h ? 2.5 : 1.7) + Math.random() * (h ? 2.4 : 1.8), sc = h ? 1.25 : 0.95;
      d.active = true; d.age = 0; d.life = 0.42 + Math.random() * 0.22; d.mesh.position.set(bx, by + 1.05, bz); d.mesh.scale.set(sc, sc, sc);
      d.vx = Math.sin(ang) * spd; d.vy = (h ? 2.1 : 1.5) + Math.random() * 1.9; d.vz = Math.cos(ang) * spd; d.mesh.visible = true;
    }
    const sp = acquireSlot(splatters), spScale = (h ? 1.32 : 0.92) + Math.random() * 0.24;
    sp.active = true; sp.age = 0; sp.baseOpacity = h ? 0.88 : 0.78; sp.group.position.set(bx, sampleGroundY(bx, by, bz) + 0.04, bz);
    sp.group.rotation.y = yaw + Math.random() * Math.PI * 2; sp.group.scale.set(spScale, 1, spScale);
    sp.mat.opacity = sp.baseOpacity; sp.group.visible = true; bloodTotal += 1;
  }
  function spawnSoundWave(x, y, z, radius = 22, colorHex = 0xfbbf24) {
    ensureAttached();
    const w = acquireSlot(waves), wx = Number(x) || 0, wy = Number(y) || 0, wz = Number(z) || 0;
    w.active = true; w.age = 0; w.maxRadius = Math.max(2, Number(radius) || 22);
    w.mesh.position.set(wx, sampleGroundY(wx, wy, wz) + 0.08, wz); w.mesh.scale.set(0.8, 0.8, 1);
    w.mat.color.setHex(Number.isFinite(colorHex) ? colorHex : 0xfbbf24); w.mat.opacity = 0.64; w.mesh.visible = true; waveTotal += 1;
  }
  function spawnDeathRagdoll(x, y, z, knockYaw) {
    ensureAttached();
    const r = acquireSlot(ragdolls), rx = Number(x) || 0, ry = Number(y) || 0, rz = Number(z) || 0, yaw = Number(knockYaw) || 0;
    r.active = true; r.age = 0; r.startX = rx; r.startZ = rz; r.dx = Math.sin(yaw) * 0.58; r.dz = Math.cos(yaw) * 0.58;
    r.groundY = sampleGroundY(rx, ry, rz); r.pivot.position.set(rx, r.groundY, rz); r.pivot.rotation.y = yaw;
    r.body.rotation.x = 0; r.bloodPool.scale.set(0.25, 0.25, 1); r.poolMat.opacity = 0.78; r.pivot.visible = true; ragdollTotal += 1;
  }
  function syncZombieArchetypes(targetVp) {
    const entries = resolveZombieEntries(targetVp || vp); let tagged = 0;
    for (const [id, vis] of entries) {
      const root = vis && vis.root ? vis.root : vis;
      if (!root) continue;
      if (!root.userData) root.userData = {};
      if (root.userData._archApplied) continue;
      const arch = pickArchetype(id);
      root.userData._archApplied = arch.name; root.userData.zombieArchetype = arch.name;
      if (root.scale && root.scale.set) root.scale.set(arch.scale[0], arch.scale[1], arch.scale[2]);
      if (arch.crouch && vis && vis.bodyPivot && vis.bodyPivot.rotation) vis.bodyPivot.rotation.x = arch.crouch;
      applyArchetypeTint(vis, root, arch); attachArchetypeFx(THREE, (vis && vis.bodyPivot) || root, arch, assets);
      archCounts[arch.name] += 1; tagged += 1;
    }
    return { tagged, total: entries.length, counts: { ...archCounts } };
  }
  function tick(dt) {
    ensureAttached();
    const step = Math.max(0, Number.isFinite(dt) ? dt : 0);
    if (step <= 0) return;
    tickSlashes(slashes, step); tickCasings(casings, step, sampleGroundY); tickDroplets(droplets, step, sampleGroundY);
    tickSplatters(splatters, step); tickWaves(waves, step); tickRagdolls(ragdolls, step);
    archSyncAccum += step;
    if (archSyncAccum >= 0.5) { archSyncAccum = 0; syncZombieArchetypes(vp); }
  }
  function getStats() {
    const active = p => p.reduce((n, o) => n + (o.active ? 1 : 0), 0);
    return {
      attached: Boolean(rootGroup.parent), activeSlashes: active(slashes), activeCasings: active(casings),
      activeDroplets: active(droplets), activeSplatters: active(splatters), activeWaves: active(waves), activeRagdolls: active(ragdolls),
      totals: { slashes: slashTotal, casings: casingTotal, bloodHits: bloodTotal, waves: waveTotal, ragdolls: ragdollTotal },
      archetypes: { ...archCounts }
    };
  }
  function dispose() {
    if (rootGroup.parent && rootGroup.parent.remove) rootGroup.parent.remove(rootGroup);
    const items = [...Object.values(assets.g), ...assets.m.bloodDrop, ...Object.values(assets.m), ...assets.extraMats];
    for (const r of items) if (r && typeof r.dispose === 'function') r.dispose();
  }
  return { spawnMeleeSlash, spawnShellCasing, spawnBloodHit, spawnSoundWave, spawnDeathRagdoll, syncZombieArchetypes, tick, getStats, dispose };
}
