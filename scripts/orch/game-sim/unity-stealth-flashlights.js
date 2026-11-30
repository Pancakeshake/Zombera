/* unity-stealth-flashlights.js - Unity Zombera 3D Tactical Flashlights ([L] on foot,
   auto-on at dusk/night), Zombie/Police Ground Stealth Vision Cones, and Live Stealth Eye
   + Acoustic Noise dB Meter (01_Core/Vision + StealthWitnessSource.cs). Pure DOM + SVG. */

const STYLE_ID = 'usf-stealth-hud-style', SVG_NS = 'http://www.w3.org/2000/svg';
const FLASH_POOL = 4, CONE_POOL = 12, VISION_RANGE = 9.2, VISION_HALF_ANGLE = 0.58;
const VISION_COS_MIN = Math.cos(VISION_HALF_ANGLE), BASE_NOISE_DB = 18;

const EYE_SPEC = {
  HIDDEN: { d: 'M 3 12 Q 20 8.2 37 12 Q 20 15.8 3 12 Z', ir: 2.2, pr: 1.2, cls: 'hidden' },
  CAUTION: { d: 'M 3 12 Q 20 4.8 37 12 Q 20 19.2 3 12 Z', ir: 4.3, pr: 2.1, cls: 'caution' },
  DETECTED: { d: 'M 3 12 Q 20 1.6 37 12 Q 20 22.4 3 12 Z', ir: 6.0, pr: 2.9, cls: 'detected' }
};

const SCOUT_DEFS = [
  { role: 'POLICE', ox: -6.2, oz: 6.4, r: 2.6, spd: 0.58, phase: 0.3, visor: 0x38bdf8 },
  { role: 'ZOMBIE', ox: 6.6, oz: 5.8, r: 2.4, spd: 0.48, phase: 2.1, visor: 0xf59e0b },
  { role: 'POLICE', ox: 0.6, oz: 10.4, r: 3.0, spd: 0.52, phase: 4.0, visor: 0xef4444 }
];

const USF_CSS = [
  '@keyframes usf-pulse{0%,100%{filter:drop-shadow(0 0 3px rgba(239,68,68,.65));opacity:1}50%{filter:drop-shadow(0 0 11px rgba(239,68,68,1));opacity:.72}}',
  '.usf-hud{position:fixed;bottom:162px;left:50%;transform:translateX(-50%);z-index:43;display:flex;align-items:center;gap:12px;padding:7px 12px;max-width:94vw;background:linear-gradient(180deg,rgba(14,17,24,.95),rgba(8,10,15,.97));border:1px solid rgba(242,185,56,.46);border-radius:6px;box-shadow:0 12px 28px rgba(0,0,0,.76),inset 0 0 14px rgba(242,185,56,.07);color:#f3ebd6;font-family:\'ZomberaMontserrat\',\'Segoe UI\',system-ui,sans-serif;user-select:none}.usf-hud[hidden]{display:none}',
  '.usf-eye-box{display:flex;align-items:center;gap:8px;padding-right:10px;border-right:1px solid rgba(242,185,56,.22)}.usf-eye-svg{width:40px;height:24px;display:block;flex:0 0 auto}',
  '.usf-lid{fill:rgba(12,16,24,.92);stroke-width:1.8;transition:stroke .16s ease}.usf-iris{transition:fill .16s ease}.usf-pupil{fill:#090b10}',
  '.usf-eye-box.hidden .usf-lid{stroke:#34d399}.usf-eye-box.hidden .usf-iris{fill:#34d399}.usf-eye-box.hidden .usf-status{color:#6ee7b7}',
  '.usf-eye-box.caution .usf-lid{stroke:#f59e0b}.usf-eye-box.caution .usf-iris{fill:#f59e0b}.usf-eye-box.caution .usf-status{color:#fde68a}',
  '.usf-eye-box.detected .usf-lid{stroke:#ef4444}.usf-eye-box.detected .usf-iris{fill:#ef4444}.usf-eye-box.detected .usf-status{color:#fca5a5}.usf-eye-box.detected .usf-eye-svg{animation:usf-pulse .72s ease-in-out infinite}',
  '.usf-status{font-size:10.5px;font-weight:900;letter-spacing:.11em;min-width:68px;text-transform:uppercase}',
  '.usf-noise{display:flex;flex-direction:column;gap:3px;min-width:146px}.usf-noise-head{display:flex;align-items:center;justify-content:space-between;gap:8px;font-size:9.5px;font-weight:800;letter-spacing:.08em;color:#d6cdb6;font-variant-numeric:tabular-nums}',
  '.usf-track{height:6px;border-radius:3px;background:rgba(20,24,33,.96);border:1px solid rgba(255,255,255,.14);overflow:hidden}.usf-fill{height:100%;width:8%;transition:width .1s linear,background .15s ease;background:linear-gradient(90deg,#059669,#34d399)}.usf-fill.mid{background:linear-gradient(90deg,#d97706,#fbbf24)}.usf-fill.loud{background:linear-gradient(90deg,#b91c1c,#ef4444)}',
  '.usf-btns{display:flex;align-items:center;gap:5px}.usf-btn{border:1px solid rgba(242,185,56,.36);background:rgba(20,24,33,.94);color:#e5dcc6;font-family:inherit;font-size:9.5px;font-weight:800;letter-spacing:.06em;padding:4px 7px;border-radius:4px;cursor:pointer;white-space:nowrap;text-transform:uppercase}.usf-btn:hover{border-color:#f2b938;color:#fff}',
  '.usf-btn.on{border-color:#fde68a;background:linear-gradient(180deg,rgba(242,185,56,.34),rgba(180,122,18,.26));color:#fff7d6;box-shadow:0 0 8px rgba(242,185,56,.28)}'
].join('\n');

const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, Number.isFinite(Number(v)) ? Number(v) : lo));
const hasNum = v => v !== null && v !== undefined && v !== '' && Number.isFinite(Number(v));
const lerpAngle = (a, b, t) => a + Math.atan2(Math.sin(b - a), Math.cos(b - a)) * t;
const isInputFocused = t => Boolean(t && (t.tagName === 'INPUT' || t.tagName === 'TEXTAREA' || t.tagName === 'SELECT' || t.isContentEditable));
const iterValues = col => (!col ? [] : (typeof col.values === 'function' ? Array.from(col.values()) : (Array.isArray(col) ? col : Object.values(col))));

function isAlive(ent) {
  if (!ent || ent.dead === true || ent.alive === false) return false;
  if ((typeof ent.hp === 'number' && ent.hp <= 0) || (typeof ent.health === 'number' && ent.health <= 0)) return false;
  return ent.state !== 'Dead' && ent.state !== 'dead';
}
function noiseLabelFor(db) {
  if (db < 26) return 'SILENT';
  if (db < 42) return 'QUIET';
  if (db < 60) return 'WALK';
  return db < 80 ? 'SPRINT' : 'GUNFIRE';
}
function readNightFactor(envState, fallback) {
  if (typeof envState?.nightFactor === 'number') return clamp(envState.nightFactor, 0, 1);
  if (typeof envState?.day01 === 'number') return clamp(1 - envState.day01 * 1.45, 0, 1);
  return fallback;
}
function el(tag, cls, txt) {
  const n = document.createElement(tag);
  if (cls) n.className = cls;
  if (txt !== undefined && txt !== null) n.textContent = String(txt);
  return n;
}
function svgEl(tag, attrs, cls) {
  const n = document.createElementNS(SVG_NS, tag);
  if (cls) n.setAttribute('class', cls);
  if (attrs) for (const [k, v] of Object.entries(attrs)) n.setAttribute(k, String(v));
  return n;
}
function mkBtn(txt, onClick) {
  const b = el('button', 'usf-btn', txt); b.type = 'button'; b.addEventListener('click', onClick); return b;
}
function ensureStyles() {
  if (typeof document === 'undefined' || !document.head || document.getElementById(STYLE_ID)) return;
  const s = document.createElement('style'); s.id = STYLE_ID; s.textContent = USF_CSS; document.head.appendChild(s);
}

function buildHudDom(h) {
  if (typeof document === 'undefined' || !document.body) return null;
  ensureStyles();
  const root = el('section', 'usf-hud'); root.hidden = true; root.setAttribute('aria-label', 'Stealth and Acoustic Noise');
  const eyeBox = el('div', 'usf-eye-box hidden'), svg = svgEl('svg', { viewBox: '0 0 40 24', 'aria-hidden': 'true' }, 'usf-eye-svg');
  const eyeLid = svgEl('path', { d: EYE_SPEC.HIDDEN.d }, 'usf-lid');
  const eyeIris = svgEl('circle', { cx: 20, cy: 12, r: EYE_SPEC.HIDDEN.ir }, 'usf-iris');
  const eyePupil = svgEl('circle', { cx: 20, cy: 12, r: EYE_SPEC.HIDDEN.pr }, 'usf-pupil');
  const statusEl = el('span', 'usf-status', 'HIDDEN');
  svg.append(eyeLid, eyeIris, eyePupil); eyeBox.append(svg, statusEl);
  const noiseWrap = el('div', 'usf-noise'), noiseHead = el('div', 'usf-noise-head'), noiseVal = el('span', '', '18 dB · SILENT');
  const track = el('div', 'usf-track'), noiseFill = el('div', 'usf-fill');
  noiseHead.append(el('span', '', 'NOISE'), noiseVal); track.appendChild(noiseFill); noiseWrap.append(noiseHead, track);
  const btns = el('div', 'usf-btns'), crouchBtn = mkBtn('[C] CROUCH', h.onCrouch), flashBtn = mkBtn('[L] FLASHLIGHT', h.onFlashlight), conesBtn = mkBtn('[V] CONES', h.onCones);
  btns.append(crouchBtn, flashBtn, conesBtn); root.append(eyeBox, noiseWrap, btns); document.body.appendChild(root);
  return { root, eyeBox, eyeLid, eyeIris, eyePupil, statusEl, noiseVal, noiseFill, crouchBtn, flashBtn, conesBtn };
}
function createFlashlightPool(THREE, parent) {
  const coneGeo = new THREE.ConeGeometry(2.0, 9.5, 16, 1, true); coneGeo.translate(0, -4.75, 0); coneGeo.rotateX(-Math.PI * 0.5 + 0.06);
  const coneMat = new THREE.MeshBasicMaterial({ color: 0xfff4d6, transparent: true, opacity: 0.24, blending: THREE.AdditiveBlending, depthWrite: false, side: THREE.DoubleSide });
  const bulbGeo = new THREE.SphereGeometry(0.07, 8, 6), bulbMat = new THREE.MeshBasicMaterial({ color: 0xfff8e1, transparent: true, opacity: 0.85, blending: THREE.AdditiveBlending, depthWrite: false });
  const slots = [];
  for (let i = 0; i < FLASH_POOL; i++) {
    const group = new THREE.Group(); group.visible = false;
    const cone = new THREE.Mesh(coneGeo, coneMat); cone.position.set(0, 0, 0.18); cone.renderOrder = 8;
    const bulb = new THREE.Mesh(bulbGeo, bulbMat); bulb.position.set(0, 0, 0.18); group.add(cone, bulb);
    let light = null;
    if (i === 0) { light = new THREE.PointLight(0xfff0c8, 2.8, 16, 1.5); light.position.set(0, 0.08, 3.2); light.visible = false; group.add(light); }
    parent.add(group); slots.push({ group, cone, light, x: 0, y: 0, z: 0, yaw: 0, init: false });
  }
  return { slots, disposables: [coneGeo, coneMat, bulbGeo, bulbMat] };
}
function createConePool(THREE, parent) {
  const geo = new THREE.CircleGeometry(VISION_RANGE, 16, -VISION_HALF_ANGLE, VISION_HALF_ANGLE * 2); geo.rotateX(-Math.PI * 0.5); geo.rotateY(-Math.PI * 0.5);
  const slots = [];
  for (let i = 0; i < CONE_POOL; i++) {
    const mat = new THREE.MeshBasicMaterial({ color: 0xf59e0b, transparent: true, opacity: 0.3, depthWrite: false, side: THREE.DoubleSide, polygonOffset: true, polygonOffsetFactor: -1 });
    const mesh = new THREE.Mesh(geo, mat); mesh.visible = false; mesh.renderOrder = 6; parent.add(mesh); slots.push({ mesh, mat });
  }
  return { slots, geo };
}
function createScoutAssets(THREE) {
  const std = (c, r, m) => new THREE.MeshStandardMaterial({ color: c, roughness: r, metalness: m });
  return {
    legGeo: new THREE.BoxGeometry(0.18, 0.78, 0.2), torsoGeo: new THREE.BoxGeometry(0.52, 0.66, 0.28),
    headGeo: new THREE.SphereGeometry(0.18, 10, 8), capGeo: new THREE.CylinderGeometry(0.19, 0.2, 0.11, 10),
    visorGeo: new THREE.BoxGeometry(0.24, 0.06, 0.08), darkMat: std(0x161b24, 0.78, 0.18),
    skinMat: std(0x9ca38c, 0.82, 0.08), policeMat: std(0x1e3a5f, 0.62, 0.24), zombieMat: std(0x4b5336, 0.85, 0.1)
  };
}
function buildScoutMesh(THREE, a, def) {
  const g = new THREE.Group(), visorMat = new THREE.MeshBasicMaterial({ color: def.visor });
  const coatMat = def.role === 'POLICE' ? a.policeMat : a.zombieMat;
  const parts = [[a.legGeo, a.darkMat, -0.13, 0.39, 0], [a.legGeo, a.darkMat, 0.13, 0.39, 0], [a.torsoGeo, coatMat, 0, 1.09, 0], [a.headGeo, a.skinMat, 0, 1.58, 0], [a.capGeo, a.darkMat, 0, 1.72, 0], [a.visorGeo, visorMat, 0, 1.6, 0.16]];
  for (const [geo, mat, x, y, z] of parts) { const m = new THREE.Mesh(geo, mat); m.position.set(x, y, z); g.add(m); }
  return { group: g, visorMat };
}

export function createUnityStealthFlashlights(THREE, vp, extra, audio) {
  const root = new THREE.Group(); root.name = 'unity-stealth-flashlights-3d';
  const flashPool = createFlashlightPool(THREE, root), conePool = createConePool(THREE, root);
  const scoutAssets = createScoutAssets(THREE), demoGroup = new THREE.Group(), demoScouts = [];
  root.add(demoGroup);

  let manualFlashlight = null, crouching = false, showVisionCones = false, forceVisible = false;
  let lastNight = 0, simTime = 0, noiseDb = BASE_NOISE_DB, playerSpeed = 0, lastPx = 0, lastPz = 0, hasPrevPos = false;
  let activeFlashlights = 0, activeCones = 0, detectedCount = 0, nearCount = 0, stealthState = 'HIDDEN', lastAlertAt = -10;

  const ensureAttached = () => { if (vp?.scene && root.parent !== vp.scene) vp.scene.add(root); };
  const safeSfx = (key, opts) => { try { audio?.playBank?.(key, opts); } catch { } };
  const isDriving = () => Boolean(extra?.driver?.isDriving?.());
  const isFlashlightActive = () => !isDriving() && (manualFlashlight === true || (manualFlashlight === null && lastNight > 0.25));
  const areConesVisible = () => crouching || showVisionCones || forceVisible;
  const isHudVisible = () => forceVisible || (!isDriving() && (crouching || isFlashlightActive() || showVisionCones || noiseDb > 35));
  const resolveY = (x, fb, z) => { const ty = Number(extra?.terrainYAt?.(x, z)); return Number.isFinite(ty) ? ty : (Number.isFinite(Number(fb)) ? Number(fb) : 0); };
  const readPose = () => { const p = vp?.getPlayerPos?.() || {}; return { x: Number(p.x) || 0, y: Number(p.y) || 0, z: Number(p.z) || 0, yaw: Number(p.yaw) || 0 }; };

  function clearDemoScouts() {
    for (const s of demoScouts) { demoGroup.remove(s.group); s.visorMat.dispose(); }
    demoScouts.length = 0;
  }
  function stepSlotPose(slot, a, dt, alpha) {
    const ty = resolveY(a.x, a.y, a.z) + 1.32;
    if (!slot.init || dt <= 0 || Math.hypot(a.x - slot.x, a.z - slot.z) > 10) {
      slot.x = a.x; slot.y = ty; slot.z = a.z; slot.yaw = a.yaw; slot.init = true;
    } else {
      slot.x += (a.x - slot.x) * alpha; slot.y += (ty - slot.y) * alpha; slot.z += (a.z - slot.z) * alpha;
      slot.yaw = lerpAngle(slot.yaw, a.yaw, alpha);
    }
    slot.group.position.set(slot.x, slot.y, slot.z); slot.group.rotation.y = slot.yaw; slot.group.visible = true;
    if (slot.light) slot.light.visible = true;
  }
  function updateFlashlights(pose, dt) {
    const on = isFlashlightActive(), actors = on ? [pose] : [];
    if (on) {
      for (const sq of iterValues(vp?.squadStates)) {
        if (actors.length >= FLASH_POOL) break;
        if (isAlive(sq)) actors.push({ x: Number(sq.x) || 0, y: Number(sq.y) || pose.y, z: Number(sq.z) || 0, yaw: Number(sq.yaw) || 0 });
      }
    }
    activeFlashlights = actors.length;
    const alpha = dt > 0 ? Math.min(1, dt * 14) : 1;
    for (let i = 0; i < FLASH_POOL; i++) {
      const slot = flashPool.slots[i];
      if (i < actors.length) { stepSlotPose(slot, actors[i], dt, alpha); continue; }
      slot.group.visible = false; if (slot.light) slot.light.visible = false; slot.init = false;
    }
  }
  function stepDemoScouts(dt) {
    for (const s of demoScouts) {
      s.t += dt * s.spd;
      const nx = s.ax + Math.cos(s.t) * s.r, nz = s.az + Math.sin(s.t * 0.85) * s.r * 0.72, dx = nx - s.x, dz = nz - s.z;
      if (Math.hypot(dx, dz) > 0.001) {
        const moveYaw = Math.atan2(dx, dz) + Math.sin(s.t * 1.7) * 0.28;
        s.yaw = dt > 0 ? lerpAngle(s.yaw, moveYaw, Math.min(1, dt * 6)) : moveYaw;
      }
      s.x = nx; s.z = nz; s.y = resolveY(nx, s.y, nz);
      s.group.position.set(s.x, s.y, s.z); s.group.rotation.y = s.yaw;
    }
  }
  function gatherThreats(pose) {
    const out = [];
    for (const s of demoScouts) out.push({ x: s.x, y: s.y, z: s.z, yaw: s.yaw, d: Math.hypot(s.x - pose.x, s.z - pose.z), demo: true });
    for (const z of iterValues(vp?.zStates)) {
      if (!isAlive(z)) continue;
      const zx = Number(z.x) || 0, zz = Number(z.z) || 0, d = Math.hypot(zx - pose.x, zz - pose.z);
      if (d <= 48) out.push({ x: zx, y: Number(z.y) || pose.y, z: zz, yaw: Number(z.yaw) || 0, d, demo: false });
    }
    out.sort((a, b) => (a.demo === b.demo ? a.d - b.d : (a.demo ? -1 : 1)));
    return out;
  }
  function isInCone(pose, t) {
    const dx = pose.x - t.x, dz = pose.z - t.z, d = Math.hypot(dx, dz), near = d <= 14 || (noiseDb >= 62 && d <= 20);
    if (d > VISION_RANGE) return { hit: false, near };
    const cosA = d < 0.35 ? 1 : (dx * Math.sin(t.yaw) + dz * Math.cos(t.yaw)) / d;
    return { hit: cosA >= VISION_COS_MIN, near };
  }
  function applyConeSlot(slot, t, hit, show, pulse) {
    if (!show) { slot.mesh.visible = false; return 0; }
    slot.mesh.position.set(t.x, resolveY(t.x, t.y, t.z) + 0.14, t.z);
    slot.mesh.rotation.y = t.yaw; slot.mat.color.setHex(hit ? 0xef4444 : 0xf59e0b);
    slot.mat.opacity = hit ? pulse : 0.28; slot.mesh.visible = true;
    return 1;
  }
  function updateVisionCones(pose) {
    const show = areConesVisible(), threats = gatherThreats(pose), pulse = 0.36 + 0.22 * (0.5 + 0.5 * Math.sin(simTime * 8.5));
    detectedCount = 0; nearCount = 0; activeCones = 0;
    for (let i = 0; i < threats.length; i++) {
      const { hit, near } = isInCone(pose, threats[i]);
      if (near) nearCount += 1; if (hit) detectedCount += 1;
      if (i < CONE_POOL) activeCones += applyConeSlot(conePool.slots[i], threats[i], hit, show, pulse);
    }
    for (let i = Math.min(threats.length, CONE_POOL); i < CONE_POOL; i++) conePool.slots[i].mesh.visible = false;
    const prev = stealthState;
    stealthState = (detectedCount > 0 || (noiseDb >= 85 && nearCount > 0)) ? 'DETECTED' : ((nearCount > 0 || noiseDb >= 60) ? 'CAUTION' : 'HIDDEN');
    if (stealthState === 'DETECTED' && prev !== 'DETECTED' && simTime - lastAlertAt > 2.5) { lastAlertAt = simTime; safeSfx('ui.error', { volume: 0.35 }); }
  }
  function targetMoveDb(spd) {
    if (isDriving() || spd < 0.25) return BASE_NOISE_DB;
    if (crouching) return BASE_NOISE_DB + Math.min(14, spd * 3.5);
    return spd <= 4.2 ? 30 + Math.min(24, spd * 7.2) : Math.min(74, 52 + (spd - 4.2) * 5.5);
  }
  function updateNoise(pose, dt) {
    if (hasPrevPos && dt > 0.001) {
      const rawSpd = Math.hypot(pose.x - lastPx, pose.z - lastPz) / dt;
      playerSpeed += ((rawSpd > 25 ? 0 : rawSpd) - playerSpeed) * Math.min(1, dt * 8);
    }
    lastPx = pose.x; lastPz = pose.z; hasPrevPos = true;
    const tgt = targetMoveDb(playerSpeed);
    noiseDb = tgt > noiseDb ? noiseDb + (tgt - noiseDb) * Math.min(1, dt * 7.5) : Math.max(tgt, noiseDb - dt * 16);
  }
  function syncHud() {
    if (!dom) return;
    const vis = isHudVisible(); dom.root.hidden = !vis;
    if (!vis) return;
    const spec = EYE_SPEC[stealthState] || EYE_SPEC.HIDDEN, dbInt = Math.round(noiseDb);
    dom.eyeBox.className = 'usf-eye-box ' + spec.cls; dom.eyeLid.setAttribute('d', spec.d);
    dom.eyeIris.setAttribute('r', String(spec.ir)); dom.eyePupil.setAttribute('r', String(spec.pr));
    dom.statusEl.textContent = stealthState; dom.noiseVal.textContent = dbInt + ' dB · ' + noiseLabelFor(dbInt);
    dom.noiseFill.style.width = clamp(((noiseDb - 15) / 85) * 100, 5, 100).toFixed(0) + '%';
    dom.noiseFill.className = 'usf-fill' + (dbInt >= 72 ? ' loud' : (dbInt >= 42 ? ' mid' : ''));
    dom.crouchBtn.classList.toggle('on', crouching); dom.flashBtn.classList.toggle('on', isFlashlightActive()); dom.conesBtn.classList.toggle('on', showVisionCones);
  }

  function refreshImmediate() { ensureAttached(); const pose = readPose(); updateFlashlights(pose, 0); updateVisionCones(pose); syncHud(); }
  function setFlashlightOn(on) { manualFlashlight = on === null ? null : Boolean(on); safeSfx('ui.click', { volume: 0.42 }); refreshImmediate(); return isFlashlightActive(); }
  const toggleFlashlight = () => setFlashlightOn(!isFlashlightActive());
  function setCrouching(on) { crouching = Boolean(on); safeSfx('ui.click', { volume: 0.36 }); refreshImmediate(); return crouching; }
  function setShowVisionCones(on) { showVisionCones = Boolean(on); safeSfx('ui.click', { volume: 0.36 }); refreshImmediate(); return showVisionCones; }
  function registerNoise(db) { const val = clamp(db, BASE_NOISE_DB, 120); if (val > noiseDb) noiseDb = val; refreshImmediate(); return Math.round(noiseDb); }
  function setForceVisible(v) { forceVisible = Boolean(v); refreshImmediate(); }

  function spawnDemoScouts(x, z) {
    ensureAttached(); clearDemoScouts();
    const pose = readPose(), cx = hasNum(x) ? Number(x) : pose.x, cz = hasNum(z) ? Number(z) : pose.z;
    for (let i = 0; i < SCOUT_DEFS.length; i++) {
      const def = SCOUT_DEFS[i], ax = cx + def.ox, az = cz + def.oz;
      const sx = ax + Math.cos(def.phase) * def.r, sz = az + Math.sin(def.phase * 0.85) * def.r * 0.72;
      const sy = resolveY(sx, pose.y, sz), yaw = Math.atan2(cx - sx, cz - sz);
      const { group, visorMat } = buildScoutMesh(THREE, scoutAssets, def);
      group.position.set(sx, sy, sz); group.rotation.y = yaw; demoGroup.add(group);
      demoScouts.push({ id: 'scout_' + (i + 1), role: def.role, ax, az, x: sx, y: sy, z: sz, yaw, r: def.r, spd: def.spd, t: def.phase, group, visorMat });
    }
    showVisionCones = true; refreshImmediate();
    return demoScouts.map(s => ({ id: s.id, role: s.role, x: s.x, y: s.y, z: s.z, yaw: s.yaw }));
  }

  const dom = buildHudDom({ onCrouch: () => setCrouching(!crouching), onFlashlight: () => toggleFlashlight(), onCones: () => setShowVisionCones(!showVisionCones) });
  function onKeyDown(ev) {
    if (isInputFocused(ev.target) || ev.ctrlKey || ev.altKey || ev.metaKey || ev.repeat) return;
    if (ev.code === 'KeyL' && !isDriving()) { ev.preventDefault(); toggleFlashlight(); }
    else if (ev.code === 'KeyC') { ev.preventDefault(); setCrouching(!crouching); }
    else if (ev.code === 'KeyV') { ev.preventDefault(); setShowVisionCones(!showVisionCones); }
  }
  if (typeof window !== 'undefined') window.addEventListener('keydown', onKeyDown);
  ensureAttached();

  function tick(dt, envState) {
    ensureAttached();
    const safeDt = clamp(dt, 0, 0.25); simTime += safeDt; lastNight = readNightFactor(envState, lastNight);
    const pose = readPose();
    updateNoise(pose, safeDt); stepDemoScouts(safeDt); updateFlashlights(pose, safeDt); updateVisionCones(pose); syncHud();
  }

  function getStats() {
    return {
      hudVisible: isHudVisible(), forceVisible, flashlightOn: isFlashlightActive(), manualFlashlight,
      activeFlashlights, crouching, showVisionCones, conesVisible: areConesVisible(), activeCones,
      demoScoutCount: demoScouts.length, stealthState, detectedCount, noiseDb: Math.round(noiseDb),
      noiseLabel: noiseLabelFor(Math.round(noiseDb)), nightFactor: Math.round(lastNight * 100) / 100,
      attached: Boolean(vp?.scene && root.parent === vp.scene)
    };
  }

  function dispose() {
    if (typeof window !== 'undefined') window.removeEventListener('keydown', onKeyDown);
    if (dom?.root?.parentNode) dom.root.parentNode.removeChild(dom.root);
    clearDemoScouts(); if (root.parent) root.parent.remove(root);
    for (const d of flashPool.disposables) d.dispose?.();
    conePool.geo.dispose?.(); for (const s of conePool.slots) s.mat.dispose?.();
    for (const a of Object.values(scoutAssets)) a.dispose?.();
  }

  return { tick, toggleFlashlight, setFlashlightOn, setCrouching, setShowVisionCones, registerNoise, spawnDemoScouts, setForceVisible, getStats, dispose };
}
