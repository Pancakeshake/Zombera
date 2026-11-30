/* unity-throwables-3d.js - Unity Zombera 3D Throwable Projectiles (05_Combat/Projectiles):
   parabolic 3D aim arc & blast-radius ring preview, physical tumbling flight for Molotov
   Cocktails, Frag Grenades & Road Flares, rich 3D detonations, and pure-DOM Aim Bar HUD. */

const STYLE_ID = 'ut3-throwables-hud-style';
const ARC_POINTS = 22, SPARK_POOL = 64, SMOKE_POOL = 32, FLARE_LIFE = 35, GRAVITY = 12.5;
const TYPES = {
  molotov: { key: 'molotov', label: 'MOLOTOV', radius: 4.2, color: 0xf97316, ammo: 3 },
  grenade: { key: 'grenade', label: 'FRAG GRENADE', radius: 6.5, color: 0xef4444, ammo: 3 },
  flare:   { key: 'flare',   label: 'ROAD FLARE', radius: 3.5, color: 0xf43f5e, ammo: 4 }
};
const TYPE_KEYS = ['molotov', 'grenade', 'flare'];

const HUD_CSS = [
  '.ut3-bar{position:fixed;bottom:162px;left:50%;transform:translateX(-50%);z-index:44;display:flex;align-items:center;gap:7px;padding:7px 11px;max-width:94vw;background:linear-gradient(180deg,rgba(14,17,24,.96),rgba(8,10,15,.98));border:1px solid rgba(242,185,56,.52);border-radius:6px;box-shadow:0 12px 28px rgba(0,0,0,.78),inset 0 0 14px rgba(242,185,56,.08);color:#f3ebd6;font-family:\'ZomberaMontserrat\',\'Segoe UI\',system-ui,sans-serif;user-select:none}.ut3-bar[hidden]{display:none}',
  '.ut3-btn{display:flex;align-items:center;gap:6px;border:1px solid rgba(242,185,56,.32);background:rgba(20,24,33,.94);color:#e5dcc6;font-family:inherit;font-size:10px;font-weight:800;letter-spacing:.07em;padding:5px 9px;border-radius:4px;cursor:pointer;white-space:nowrap;text-transform:uppercase}.ut3-btn:hover{border-color:#f2b938;color:#fff}',
  '.ut3-btn.on{border-color:#fde68a;background:linear-gradient(180deg,rgba(242,185,56,.34),rgba(180,122,18,.26));color:#fff7d6;box-shadow:0 0 10px rgba(242,185,56,.32)}.ut3-btn.empty{opacity:.45}',
  '.ut3-dot{width:7px;height:7px;border-radius:50%;flex:0 0 auto}.ut3-cnt{padding:1px 5px;border-radius:3px;background:rgba(0,0,0,.45);color:#fde68a;font-variant-numeric:tabular-nums}',
  '.ut3-hint{margin-left:4px;padding-left:8px;border-left:1px solid rgba(242,185,56,.24);font-size:9.5px;font-weight:800;letter-spacing:.08em;color:#bfb59c;white-space:nowrap}'
].join('\n');

const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, Number.isFinite(Number(v)) ? Number(v) : lo));
const isInputEl = t => Boolean(t && (t.tagName === 'INPUT' || t.tagName === 'TEXTAREA' || t.tagName === 'SELECT' || t.isContentEditable));
const iterValues = col => (!col ? [] : (typeof col.values === 'function' ? Array.from(col.values()) : (Array.isArray(col) ? col : Object.values(col))));
const isAlive = e => Boolean(e && e.dead !== true && e.alive !== false && !(typeof e.hp === 'number' && e.hp <= 0) && !(typeof e.health === 'number' && e.health <= 0) && e.state !== 'Dead' && e.state !== 'dead');
const el = (tag, cls, txt) => { const n = document.createElement(tag); if (cls) n.className = cls; if (txt !== undefined && txt !== null) n.textContent = String(txt); return n; };

function buildHudDom(onSelect) {
  if (typeof document === 'undefined' || !document.body) return null;
  if (document.head && !document.getElementById(STYLE_ID)) {
    const s = document.createElement('style'); s.id = STYLE_ID; s.textContent = HUD_CSS; document.head.appendChild(s);
  }
  const root = el('section', 'ut3-bar'); root.hidden = true; root.setAttribute('aria-label', 'Throwable Aim Bar');
  const buttons = {};
  for (const key of TYPE_KEYS) {
    const spec = TYPES[key], btn = el('button', 'ut3-btn'); btn.type = 'button';
    const dot = el('span', 'ut3-dot'), cnt = el('span', 'ut3-cnt', spec.ammo);
    dot.style.backgroundColor = '#' + spec.color.toString(16).padStart(6, '0');
    btn.append(dot, el('span', '', spec.label), cnt);
    btn.addEventListener('click', ev => { ev.stopPropagation(); onSelect(key); });
    root.appendChild(btn); buttons[key] = { btn, cnt };
  }
  root.appendChild(el('span', 'ut3-hint', 'LMB THROW · [J/ESC] CANCEL'));
  document.body.appendChild(root);
  return { root, buttons };
}
function buildArc(px, py, pz, tx, ty, tz) {
  const dist = Math.hypot(tx - px, tz - pz), y0 = py + 1.45, y1 = ty + 0.14;
  return { px, y0, pz, tx, y1, tz, ty, dist, lift: Math.max(0.6, Math.max(py, ty) + Math.max(3.0, dist * 0.28) - (y0 + y1) * 0.5), flightTime: clamp(dist / 15, 0.55, 1.15) };
}
const sampleArc = (a, u, out) => { out.x = a.px + (a.tx - a.px) * u; out.y = a.y0 + (a.y1 - a.y0) * u + 4 * a.lift * u * (1 - u); out.z = a.pz + (a.tz - a.pz) * u; return out; };
function addParts(THREE, g, specs) {
  for (const [geo, mat, x, y, z, rx = 0, rz = 0] of specs) { const m = new THREE.Mesh(geo, mat); m.position.set(x, y, z); if (rx || rz) m.rotation.set(rx, 0, rz); g.add(m); }
  return g;
}
function createSharedAssets(THREE) {
  const add = THREE.AdditiveBlending ?? 2, dbl = THREE.DoubleSide ?? 2;
  const std = (c, r, m, em = 0, ei = 0) => new THREE.MeshStandardMaterial({ color: c, roughness: r, metalness: m, emissive: em, emissiveIntensity: ei });
  const bas = (c, o, ex = {}) => new THREE.MeshBasicMaterial({ color: c, transparent: true, opacity: o, depthWrite: false, ...ex });
  const flat = g => { g.rotateX(-Math.PI * 0.5); return g; };
  const rings = {};
  for (const k of TYPE_KEYS) { const r = TYPES[k].radius; rings[k] = flat(new THREE.RingGeometry(r - 0.22, r, 32)); }
  const geos = {
    rings, dot: flat(new THREE.CircleGeometry(0.24, 16)), cross: flat(new THREE.RingGeometry(0.32, 0.42, 16)),
    wave: flat(new THREE.RingGeometry(0.84, 1.0, 36)), blast: new THREE.SphereGeometry(1, 14, 10),
    spark: new THREE.SphereGeometry(0.065, 6, 5), smoke: new THREE.SphereGeometry(0.22, 8, 6),
    bottle: new THREE.CylinderGeometry(0.058, 0.068, 0.24, 10), neck: new THREE.CylinderGeometry(0.022, 0.042, 0.10, 8),
    wick: new THREE.CylinderGeometry(0.016, 0.022, 0.07, 6), flame: new THREE.ConeGeometry(0.052, 0.14, 7),
    grenBody: new THREE.CylinderGeometry(0.068, 0.062, 0.17, 10), grenRib: new THREE.TorusGeometry(0.068, 0.011, 6, 12),
    grenCap: new THREE.CylinderGeometry(0.026, 0.032, 0.048, 8), grenLever: new THREE.BoxGeometry(0.018, 0.10, 0.02),
    flareTube: new THREE.CylinderGeometry(0.03, 0.03, 0.28, 9), flareBand: new THREE.CylinderGeometry(0.032, 0.032, 0.05, 9),
    flareTip: new THREE.SphereGeometry(0.044, 8, 6), flareHalo: new THREE.SphereGeometry(0.16, 8, 6)
  };
  const mats = {
    amber: std(0xb45309, 0.22, 0.1, 0x451a03, 0.35), wick: std(0xe7e5e4, 0.9, 0.02), flame: bas(0xffa62b, 0.92, { blending: add }),
    olive: std(0x4d5d3b, 0.72, 0.24), darkMetal: std(0x272b30, 0.42, 0.76), crimson: std(0xbe123c, 0.56, 0.12, 0x4c0519, 0.25),
    silver: std(0xe2e8f0, 0.35, 0.7), flareCore: new THREE.MeshBasicMaterial({ color: 0xff4d6d }),
    flareHalo: bas(0xff2a48, 0.65, { blending: add }), ring: bas(0xf97316, 0.52, { side: dbl }),
    dot: bas(0xf97316, 0.92, { side: dbl }), line: new THREE.LineBasicMaterial({ color: 0xf97316, transparent: true, opacity: 0.92 })
  };
  const disposables = [...Object.values(rings), ...Object.entries(geos).filter(([k]) => k !== 'rings').map(([, v]) => v), ...Object.values(mats)];
  return { geos, mats, add, dbl, disposables };
}
function buildProjectileMesh(THREE, typeKey, { geos: ge, mats: m }) {
  const g = new THREE.Group(), h = Math.PI * 0.5;
  if (typeKey === 'molotov') return addParts(THREE, g, [[ge.bottle, m.amber, 0, 0, 0], [ge.neck, m.amber, 0, 0.16, 0], [ge.wick, m.wick, 0, 0.23, 0], [ge.flame, m.flame, 0, 0.30, 0]]);
  if (typeKey === 'grenade') return addParts(THREE, g, [[ge.grenBody, m.olive, 0, 0, 0], [ge.grenRib, m.darkMetal, 0, 0.032, 0, h], [ge.grenRib, m.darkMetal, 0, -0.032, 0, h], [ge.grenCap, m.darkMetal, 0, 0.105, 0], [ge.grenLever, m.darkMetal, 0.055, 0.06, 0, 0, -0.26]]);
  return addParts(THREE, g, [[ge.flareTube, m.crimson, 0, 0, 0], [ge.flareBand, m.silver, 0, -0.04, 0], [ge.flareTip, m.flareCore, 0, 0.15, 0], [ge.flareHalo, m.flareHalo, 0, 0.15, 0]]);
}
function createPreviewRig(THREE, parent, a) {
  const group = new THREE.Group(); group.visible = false;
  const linePos = new Float32Array(ARC_POINTS * 3), lineGeo = new THREE.BufferGeometry();
  lineGeo.setAttribute('position', new THREE.BufferAttribute(linePos, 3));
  const line = new THREE.Line(lineGeo, a.mats.line), ring = new THREE.Mesh(a.geos.rings.molotov, a.mats.ring);
  const dot = new THREE.Mesh(a.geos.dot, a.mats.dot), cross = new THREE.Mesh(a.geos.cross, a.mats.dot);
  line.frustumCulled = false; ring.renderOrder = 8; line.renderOrder = dot.renderOrder = cross.renderOrder = 9;
  group.add(line, ring, dot, cross); parent.add(group);
  return { group, lineGeo, linePos, ring, dot, cross };
}
function createParticlePool(THREE, parent, count, geo, additive) {
  const blend = additive ? (THREE.AdditiveBlending ?? 2) : (THREE.NormalBlending ?? 1);
  return Array.from({ length: count }, (_, i) => {
    const mat = new THREE.MeshBasicMaterial({ color: 0xffffff, transparent: true, opacity: 0, depthWrite: false, blending: blend });
    const mesh = new THREE.Mesh(geo, mat); mesh.visible = false; parent.add(mesh);
    return { mesh, mat, active: false, age: 0, life: 0.6, vx: 0, vy: 0, vz: 0, grav: 0, s0: 1, s1: 0.2, op0: 0.9, sway: i * 1.37 };
  });
}
function acquireSlot(pool) {
  let old = pool[0]; for (const s of pool) { if (!s.active) return s; if (s.age > old.age) old = s; } return old;
}

export function createUnityThrowables3D(THREE, vp, extra, audio) {
  const rootGroup = new THREE.Group(); rootGroup.name = 'unity-throwables-3d';
  const flightGroup = new THREE.Group(), fxGroup = new THREE.Group(); rootGroup.add(flightGroup, fxGroup);
  const assets = createSharedAssets(THREE), preview = createPreviewRig(THREE, rootGroup, assets);
  const sparks = createParticlePool(THREE, fxGroup, SPARK_POOL, assets.geos.spark, true);
  const smokes = createParticlePool(THREE, fxGroup, SMOKE_POOL, assets.geos.smoke, false);
  const ammo = { molotov: TYPES.molotov.ammo, grenade: TYPES.grenade.ammo, flare: TYPES.flare.ammo };
  const flights = [], blasts = [], flares = [], tmpPos = { x: 0, y: 0, z: 0 };
  const raycaster = new THREE.Raycaster(), ndc = new THREE.Vector2(), plane = new THREE.Plane(new THREE.Vector3(0, 1, 0), 0), hitVec = new THREE.Vector3();
  let selectedType = 'molotov', aimMode = false, simTime = 0, nextId = 0, thrown = 0, detonated = 0, grenadeHits = 0, lastPreview = null;

  const ensureAttached = () => { if (vp?.scene && rootGroup.parent !== vp.scene) vp.scene.add(rootGroup); };
  const resolveY = (x, fb, z) => { const ty = Number(extra?.terrainYAt?.(x, z)); return Number.isFinite(ty) ? ty : (Number.isFinite(Number(fb)) ? Number(fb) : 0); };
  const readPlayer = () => { const p = vp?.getPlayerPos?.() || {}; return { x: Number(p.x) || 0, y: Number(p.y) || 0, z: Number(p.z) || 0, yaw: Number(p.yaw) || 0 }; };
  const safeSfx = (bank, opts) => { if (audio && typeof audio.playBank === 'function') { try { audio.playBank(bank, opts); } catch {} } };
  const resolveSpec = key => TYPES[key] || TYPES[selectedType] || TYPES.molotov;
  const resolveTarget = (p, targetX, targetZ) => {
    const px = Number(p.x) || 0, pz = Number(p.z) || 0, py = resolveY(px, p.y, pz), yaw = Number(p.yaw) || 0;
    const tx = Number.isFinite(Number(targetX)) ? Number(targetX) : px + Math.sin(yaw) * 10;
    const tz = Number.isFinite(Number(targetZ)) ? Number(targetZ) : pz + Math.cos(yaw) * 10;
    return { px, py, pz, tx, ty: resolveY(tx, py, tz), tz };
  };

  function syncHud() {
    if (!dom) return;
    dom.root.hidden = !aimMode;
    for (const k of TYPE_KEYS) { const it = dom.buttons[k], c = ammo[k] || 0; it.cnt.textContent = String(c); it.btn.classList.toggle('on', k === selectedType); it.btn.classList.toggle('empty', c <= 0); }
  }
  function spawnParticle(pool, x, y, z, vx, vy, vz, color, life, s0, s1, grav, op0) {
    const s = acquireSlot(pool);
    Object.assign(s, { active: true, age: 0, life, vx, vy, vz, grav, s0, s1, op0 });
    s.mat.color.setHex(color); s.mat.opacity = op0; s.mesh.position.set(x, y, z); s.mesh.scale.setScalar(s0); s.mesh.visible = true;
  }
  function spawnBlast(x, y, z, color, maxR, dur, ringColor, ringMaxR) {
    const mat = new THREE.MeshBasicMaterial({ color, transparent: true, opacity: 0.9, depthWrite: false, blending: assets.add });
    const sphere = new THREE.Mesh(assets.geos.blast, mat); sphere.position.set(x, y + 0.35, z); sphere.scale.setScalar(0.35); fxGroup.add(sphere);
    const ringMat = ringMaxR > 0 ? new THREE.MeshBasicMaterial({ color: ringColor, transparent: true, opacity: 0.88, depthWrite: false, side: assets.dbl, blending: assets.add }) : null;
    const ring = ringMat ? new THREE.Mesh(assets.geos.wave, ringMat) : null;
    if (ring) { ring.position.set(x, y + 0.14, z); ring.scale.setScalar(0.5); fxGroup.add(ring); }
    blasts.push({ sphere, mat, ring, ringMat, age: 0, dur, maxR, ringMaxR });
  }
  function burstSparks(tx, ty, tz, count, colors, speedBase, upBase) {
    for (let i = 0; i < count; i++) {
      const ang = (i / count) * Math.PI * 2 + (Math.random() - 0.5) * 0.45, spd = speedBase + Math.random() * speedBase * 0.9;
      spawnParticle(sparks, tx, ty + 0.25, tz, Math.cos(ang) * spd, upBase + Math.random() * 4.2, Math.sin(ang) * spd, colors[i % colors.length], 0.55 + Math.random() * 0.45, 1.0, 0.18, GRAVITY, 0.95);
    }
  }
  function detonateMolotov(tx, ty, tz) {
    if (extra?.fireWater?.spawnMolotov) extra.fireWater.spawnMolotov(tx, tz);
    else extra?.fireWater?.spawnFire?.(tx, ty, tz, 'molotov');
    spawnBlast(tx, ty, tz, 0xff7a18, 2.8, 0.48, 0xf97316, 4.2);
    burstSparks(tx, ty, tz, 10, [0xff7a18, 0xfbbf24, 0xff4d1a], 2.6, 3.2);
    extra?.stealthFlashlights?.registerNoise?.(78);
    safeSfx('impact.glass', { volume: 0.72, pitchJitter: 0.08 }); safeSfx('fire.ignite', { volume: 0.82, pitchJitter: 0.08 });
  }
  function detonateGrenade(tx, ty, tz) {
    spawnBlast(tx, ty, tz, 0xff7a18, 5.4, 0.62, 0xfbbf24, TYPES.grenade.radius);
    burstSparks(tx, ty, tz, 16, [0xff9e1b, 0xfef08a, 0xef4444, 0xfbbf24], 5.2, 4.6);
    for (const z of iterValues(vp?.zStates)) {
      if (!isAlive(z)) continue;
      const zx = Number(z.x) || 0, zz = Number(z.z) || 0;
      if (Math.hypot(zx - tx, zz - tz) > TYPES.grenade.radius) continue;
      const zy = resolveY(zx, z.y, zz), yaw = Math.atan2(zx - tx, zz - tz);
      extra?.combatGore?.spawnBloodHit?.(zx, zy, zz, yaw, true); extra?.combatGore?.spawnDeathRagdoll?.(zx, zy, zz, yaw);
      grenadeHits += 1;
    }
    extra?.combatGore?.spawnSoundWave?.(tx, ty, tz, 28, 0xf97316);
    extra?.stealthFlashlights?.registerNoise?.(108); extra?.wildlife?.spookNear?.(tx, tz, 36);
    safeSfx('explosion', { volume: 0.92, pitchJitter: 0.06 }); safeSfx('gun.shotgun', { volume: 0.62, pitchJitter: 0.14 });
  }
  function detonateFlare(tx, ty, tz) {
    const group = new THREE.Group(), mesh = buildProjectileMesh(THREE, 'flare', assets);
    mesh.rotation.set(Math.PI * 0.48, Math.random() * Math.PI * 2, 0.18);
    const light = new THREE.PointLight(0xff2a48, 3.8, 18); light.position.set(0, 0.32, 0);
    group.position.set(tx, ty + 0.05, tz); group.add(mesh, light); fxGroup.add(group);
    flares.push({ group, light, x: tx, y: ty, z: tz, age: 0, life: FLARE_LIFE, smokeAccum: 0, seed: nextId * 1.7 });
    burstSparks(tx, ty, tz, 6, [0xf43f5e, 0xff758f, 0xffe4e6], 1.6, 2.2); safeSfx('fire.ignite', { volume: 0.55, pitchJitter: 0.1 });
  }
  function detonate(typeKey, tx, ty, tz) {
    detonated += 1;
    if (typeKey === 'molotov') detonateMolotov(tx, ty, tz);
    else if (typeKey === 'grenade') detonateGrenade(tx, ty, tz);
    else detonateFlare(tx, ty, tz);
  }

  function setAimPreview(type, targetX, targetZ) {
    ensureAttached();
    const spec = resolveSpec(type), t = resolveTarget(readPlayer(), targetX, targetZ);
    const arc = buildArc(t.px, t.py, t.pz, t.tx, t.ty, t.tz);
    for (let i = 0; i < ARC_POINTS; i++) {
      sampleArc(arc, i / (ARC_POINTS - 1), tmpPos);
      preview.linePos[i * 3] = tmpPos.x; preview.linePos[i * 3 + 1] = tmpPos.y; preview.linePos[i * 3 + 2] = tmpPos.z;
    }
    preview.lineGeo.attributes.position.needsUpdate = true; preview.lineGeo.computeBoundingSphere();
    preview.ring.geometry = assets.geos.rings[spec.key];
    preview.ring.position.set(t.tx, t.ty + 0.12, t.tz); preview.dot.position.set(t.tx, t.ty + 0.12, t.tz); preview.cross.position.set(t.tx, t.ty + 0.13, t.tz);
    assets.mats.line.color.setHex(spec.color); assets.mats.ring.color.setHex(spec.color); assets.mats.dot.color.setHex(spec.color);
    preview.group.visible = true; lastPreview = { type: spec.key, x: t.tx, z: t.tz };
    return { type: spec.key, x: t.tx, y: t.ty, z: t.tz, radius: spec.radius, flightTime: arc.flightTime };
  }
  function clearAimPreview() { preview.group.visible = false; lastPreview = null; }

  function throwAt(type, targetX, targetZ, opts = {}) {
    ensureAttached();
    const spec = resolveSpec(type);
    if (!opts.free && ammo[spec.key] <= 0) { safeSfx('ui.error', { volume: 0.45 }); return null; }
    if (!opts.free) ammo[spec.key] = Math.max(0, ammo[spec.key] - 1);
    const t = resolveTarget(opts.from || readPlayer(), targetX, targetZ);
    const arc = buildArc(t.px, t.py, t.pz, t.tx, t.ty, t.tz), mesh = buildProjectileMesh(THREE, spec.key, assets), id = 'thr_' + (++nextId);
    sampleArc(arc, 0, tmpPos); mesh.position.set(tmpPos.x, tmpPos.y, tmpPos.z); flightGroup.add(mesh);
    flights.push({ id, type: spec.key, color: spec.color, mesh, arc, age: 0, trailAccum: 0, rx: 9 + Math.random() * 5, ry: 6 + Math.random() * 5, rz: 8 + Math.random() * 4 });
    thrown += 1; safeSfx('melee.swing', { volume: 0.45, pitchJitter: 0.14 }); syncHud();
    return { id, type: spec.key, from: { x: t.px, y: t.py, z: t.pz }, to: { x: t.tx, y: t.ty, z: t.tz }, flightTime: arc.flightTime, ammoLeft: ammo[spec.key] };
  }
  function selectType(type) {
    if (!TYPES[type]) return selectedType;
    selectedType = type; safeSfx('ui.click', { volume: 0.38 }); syncHud();
    if (preview.group.visible && lastPreview) setAimPreview(selectedType, lastPreview.x, lastPreview.z);
    return selectedType;
  }
  function toggleAimMode(force) {
    ensureAttached(); aimMode = typeof force === 'boolean' ? force : !aimMode; safeSfx('ui.click', { volume: 0.4 });
    if (aimMode) { const p = readPlayer(); setAimPreview(selectedType, p.x + Math.sin(p.yaw) * 10, p.z + Math.cos(p.yaw) * 10); }
    else clearAimPreview();
    syncHud(); return aimMode;
  }
  function raycastTarget(cx, cy) {
    const elDom = vp?.renderer?.domElement, r = elDom && vp?.camera ? elDom.getBoundingClientRect() : null;
    if (!r || !r.width || !r.height) return null;
    ndc.set(((cx - r.left) / r.width) * 2 - 1, -((cy - r.top) / r.height) * 2 + 1);
    raycaster.setFromCamera(ndc, vp.camera);
    const tMesh = vp.world?.terrainApi?.mesh;
    if (tMesh) { const h = raycaster.intersectObject(tMesh, false); if (h.length) return { x: h[0].point.x, z: h[0].point.z }; }
    const p = readPlayer(); plane.constant = -resolveY(p.x, p.y, p.z);
    return raycaster.ray.intersectPlane(plane, hitVec) ? { x: hitVec.x, z: hitVec.z } : null;
  }
  function tickFlights(dt) {
    for (let i = flights.length - 1; i >= 0; i--) {
      const f = flights[i]; f.age += dt; f.trailAccum += dt;
      sampleArc(f.arc, clamp(f.age / f.arc.flightTime, 0, 1), tmpPos);
      f.mesh.position.set(tmpPos.x, tmpPos.y, tmpPos.z);
      f.mesh.rotation.x += f.rx * dt; f.mesh.rotation.y += f.ry * dt; f.mesh.rotation.z += f.rz * dt;
      if (f.trailAccum >= 0.035) { f.trailAccum = 0; spawnParticle(sparks, tmpPos.x, tmpPos.y, tmpPos.z, (Math.random() - 0.5) * 0.6, 0.5 + Math.random() * 0.5, (Math.random() - 0.5) * 0.6, f.color, 0.28, 0.72, 0.12, 2.2, 0.85); }
      if (f.age >= f.arc.flightTime) { flightGroup.remove(f.mesh); flights.splice(i, 1); detonate(f.type, f.arc.tx, f.arc.ty, f.arc.tz); }
    }
  }
  function tickBlasts(dt) {
    for (let i = blasts.length - 1; i >= 0; i--) {
      const b = blasts[i]; b.age += dt; const t = clamp(b.age / b.dur, 0, 1), ease = 1 - Math.pow(1 - t, 3);
      b.sphere.scale.setScalar(0.35 + (b.maxR - 0.35) * ease); b.mat.opacity = 0.9 * (1 - t);
      if (b.ring) { b.ring.scale.setScalar(0.5 + (b.ringMaxR - 0.5) * ease); b.ringMat.opacity = 0.88 * (1 - t); }
      if (t >= 1) { fxGroup.remove(b.sphere); b.mat.dispose(); if (b.ring) { fxGroup.remove(b.ring); b.ringMat.dispose(); } blasts.splice(i, 1); }
    }
  }
  function tickFlares(dt) {
    for (let i = flares.length - 1; i >= 0; i--) {
      const f = flares[i]; f.age += dt;
      if (f.age >= f.life) { fxGroup.remove(f.group); flares.splice(i, 1); continue; }
      const fade = clamp((f.life - f.age) / 2.2, 0, 1);
      f.light.intensity = 3.8 * (0.82 + 0.18 * Math.sin(simTime * 14 + f.seed)) * fade; f.smokeAccum += dt;
      if (f.smokeAccum >= 0.16) { f.smokeAccum = 0; spawnParticle(smokes, f.x + (Math.random() - 0.5) * 0.16, f.y + 0.24, f.z + (Math.random() - 0.5) * 0.16, (Math.random() - 0.5) * 0.28, 0.95 + Math.random() * 0.55, (Math.random() - 0.5) * 0.28, Math.random() < 0.55 ? 0xf43f5e : 0xff758f, 1.5 + Math.random() * 0.7, 0.55, 2.2, -0.15, 0.52 * fade); }
    }
  }
  function tickParticles(pool, dt, isSmoke) {
    for (const s of pool) {
      if (!s.active) continue;
      s.age += dt;
      if (s.age >= s.life) { s.active = false; s.mesh.visible = false; continue; }
      const t = s.age / s.life, sw = isSmoke ? Math.sin(simTime * 2.6 + s.sway) * 0.22 : 0;
      s.vy -= s.grav * dt; s.mesh.position.x += (s.vx + sw) * dt; s.mesh.position.y += s.vy * dt; s.mesh.position.z += (s.vz - sw) * dt;
      s.mesh.scale.setScalar(s.s0 + (s.s1 - s.s0) * t); s.mat.opacity = s.op0 * (1 - t);
    }
  }
  function tick(dt) {
    ensureAttached(); const step = clamp(dt, 0, 0.2); simTime += step;
    if (preview.group.visible) { assets.mats.ring.opacity = 0.42 + 0.18 * Math.sin(simTime * 5.2); preview.cross.scale.setScalar(0.92 + 0.14 * Math.sin(simTime * 6.5)); }
    tickFlights(step); tickBlasts(step); tickFlares(step); tickParticles(sparks, step, false); tickParticles(smokes, step, true);
  }
  function onKeyDown(ev) {
    if (isInputEl(ev.target) || ev.ctrlKey || ev.altKey || ev.metaKey || ev.repeat) return;
    if (ev.code === 'KeyJ') { ev.preventDefault(); toggleAimMode(); }
    else if (ev.code === 'Escape' && aimMode) { ev.preventDefault(); toggleAimMode(false); }
  }
  const onPointerMove = ev => { if (!aimMode) return; const pt = raycastTarget(ev.clientX, ev.clientY); if (pt) setAimPreview(selectedType, pt.x, pt.z); };
  const onPointerDown = ev => { if (!aimMode || ev.button !== 0) return; const pt = raycastTarget(ev.clientX, ev.clientY); if (!pt) return; ev.stopPropagation(); throwAt(selectedType, pt.x, pt.z); toggleAimMode(false); };

  const dom = buildHudDom(key => selectType(key)), canvasEl = vp?.renderer?.domElement;
  if (typeof window !== 'undefined') window.addEventListener('keydown', onKeyDown);
  if (canvasEl) { canvasEl.addEventListener('pointermove', onPointerMove); canvasEl.addEventListener('pointerdown', onPointerDown, true); }
  ensureAttached(); syncHud();

  const getStats = () => ({ attached: Boolean(vp?.scene && rootGroup.parent === vp.scene), aimMode, previewVisible: preview.group.visible, selectedType, ammo: { ...ammo }, inFlight: flights.length, activeFlares: flares.length, activeBlasts: blasts.length, totals: { thrown, detonated, grenadeHits } });
  function dispose() {
    if (typeof window !== 'undefined') window.removeEventListener('keydown', onKeyDown);
    if (canvasEl) { canvasEl.removeEventListener('pointermove', onPointerMove); canvasEl.removeEventListener('pointerdown', onPointerDown, true); }
    if (dom?.root?.parentNode) dom.root.parentNode.removeChild(dom.root);
    for (const b of blasts) { b.mat.dispose(); b.ringMat?.dispose(); }
    blasts.length = flights.length = flares.length = 0;
    if (rootGroup.parent) rootGroup.parent.remove(rootGroup);
    preview.lineGeo.dispose();
    for (const p of [...sparks, ...smokes]) p.mat.dispose();
    for (const d of assets.disposables) d.dispose?.();
  }
  return { tick, throwAt, setAimPreview, clearAimPreview, toggleAimMode, selectType, getStats, dispose };
}
