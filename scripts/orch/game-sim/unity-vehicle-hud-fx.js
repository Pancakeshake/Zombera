/* unity-vehicle-hud-fx.js - Unity Zombera Vehicle Dashboard HUD, manual [L] volumetric
   headlight beams & brake taillights, [E] Vehicle Trunk loot transfer, and high-speed
   Zombie Road-Kill knockback. Pure DOM + SVG NS creation (zero external assets). */

const STYLE_ID = 'uh-vehicle-hud-style', SVG_NS = 'http://www.w3.org/2000/svg';
const MAX_SPEED_KMH = 120, ARC_LEN = 161.3, ROADKILL_MIN_KMH = 15, ROADKILL_RANGE = 2.4, ROADKILL_COOLDOWN = 1.2, ROADKILL_WEAR = 2;

const TRUNK_STASH = [
  { instanceId: 'veh-trunk-gas', itemId: 'gas_can', name: 'Gas Can (5L)', qty: 2, weightKg: 4.5, category: 'Fuel' },
  { instanceId: 'veh-trunk-medkit', itemId: 'trauma_medkit', name: 'Trauma Medkit', qty: 1, weightKg: 1.4, category: 'Medical' },
  { instanceId: 'veh-trunk-ammo', itemId: 'ammo_9mm_box', name: '9mm Ammo Box', qty: 2, weightKg: 0.9, category: 'Ammo' },
  { instanceId: 'veh-trunk-crowbar', itemId: 'crowbar', name: 'Crowbar', qty: 1, weightKg: 2.2, category: 'Melee' },
  { instanceId: 'veh-trunk-beans', itemId: 'canned_beans', name: 'Canned Beans', qty: 3, weightKg: 1.2, category: 'Food' },
  { instanceId: 'veh-trunk-water', itemId: 'bottled_water', name: 'Bottled Water', qty: 4, weightKg: 2.0, category: 'Drink' },
  { instanceId: 'veh-trunk-flares', itemId: 'road_flares', name: 'Road Flares', qty: 3, weightKg: 0.6, category: 'Utility' }
];

const DASH_CSS = [
  '.uh-veh-dash{position:fixed;bottom:158px;left:50%;transform:translateX(-50%);z-index:44;display:flex;align-items:center;gap:14px;padding:10px 14px;min-width:520px;max-width:94vw;background:linear-gradient(180deg,rgba(14,16,22,.96),rgba(7,9,13,.98));border:1.5px solid rgba(242,185,56,.72);border-radius:8px;box-shadow:0 16px 38px rgba(0,0,0,.82),inset 0 0 18px rgba(242,185,56,.09);color:#f3ebd6;font-family:\'ZomberaMontserrat\',\'Segoe UI\',system-ui,sans-serif;user-select:none}.uh-veh-dash[hidden]{display:none}',
  '.uh-veh-dial{position:relative;width:124px;height:88px;flex:0 0 auto;display:flex;align-items:center;justify-content:center;background:radial-gradient(circle at 50% 62%,rgba(242,185,56,.12),rgba(8,10,14,.92) 72%);border:1px solid rgba(242,185,56,.3);border-radius:6px}.uh-veh-svg{width:118px;height:84px;display:block}.uh-veh-tick{stroke:rgba(242,212,140,.35);stroke-width:1.4}',
  '.uh-veh-arc-bg{fill:none;stroke:rgba(255,255,255,.12);stroke-width:8;stroke-linecap:round}.uh-veh-arc-fg{fill:none;stroke:#f2b938;stroke-width:8;stroke-linecap:round;transition:stroke-dashoffset .08s linear,stroke .15s ease}.uh-veh-arc-fg.fast{stroke:#fb923c}.uh-veh-arc-fg.redline{stroke:#ef4444}',
  '.uh-veh-readout{position:absolute;inset:0;display:flex;flex-direction:column;align-items:center;justify-content:center;padding-top:16px;pointer-events:none}.uh-veh-spd{font-size:24px;font-weight:900;line-height:1;letter-spacing:-.02em;color:#fff6dc;text-shadow:0 0 10px rgba(242,185,56,.35)}.uh-veh-unit{font-size:8.5px;font-weight:800;letter-spacing:.14em;color:#c9b482;margin-top:2px}.uh-veh-gear{position:absolute;bottom:5px;right:6px;padding:1px 6px;border-radius:3px;font-size:10px;font-weight:900;letter-spacing:.08em;background:rgba(242,185,56,.2);border:1px solid rgba(242,185,56,.68);color:#fde68a}',
  '.uh-veh-body{flex:1 1 auto;display:flex;flex-direction:column;gap:7px;min-width:340px}.uh-veh-top{display:flex;align-items:center;justify-content:space-between;gap:8px;padding-bottom:4px;border-bottom:1px solid rgba(242,185,56,.22)}.uh-veh-title{font-size:11px;font-weight:800;letter-spacing:.11em;color:#f2d48c;text-transform:uppercase}',
  '.uh-veh-rk{padding:2px 7px;border-radius:3px;font-size:10px;font-weight:800;letter-spacing:.06em;background:rgba(24,27,34,.92);border:1px solid rgba(255,255,255,.14);color:#b7becc;transition:all .15s ease}.uh-veh-rk.active{background:rgba(127,29,29,.55);border-color:rgba(239,68,68,.75);color:#fecaca}.uh-veh-rk.flash{background:rgba(220,38,38,.9);border-color:#fef08a;color:#fff;box-shadow:0 0 12px rgba(239,68,68,.8)}',
  '.uh-veh-meters{display:flex;flex-direction:column;gap:5px}.uh-veh-mrow{display:grid;grid-template-columns:56px 1fr 38px 56px;align-items:center;gap:7px}.uh-veh-mlbl{font-size:10px;font-weight:800;letter-spacing:.08em;color:#d6cdb6}.uh-veh-mval{font-size:10.5px;font-weight:800;color:#f6e6be;text-align:right}',
  '.uh-veh-track{height:8px;border-radius:3px;background:rgba(20,24,32,.96);border:1px solid rgba(242,185,56,.28);overflow:hidden}.uh-veh-fill{height:100%;transition:width .14s ease}.uh-veh-fill.fuel{background:linear-gradient(90deg,#d97706,#f2b938)}.uh-veh-fill.eng{background:linear-gradient(90deg,#16a34a,#4ade80)}.uh-veh-fill.warn{background:linear-gradient(90deg,#ca8a04,#facc15)}.uh-veh-fill.crit{background:linear-gradient(90deg,#b91c1c,#ef4444)}',
  '.uh-veh-mini{border:1px solid rgba(242,185,56,.5);background:rgba(28,31,40,.95);color:#fde68a;font-family:inherit;font-size:9.5px;font-weight:800;letter-spacing:.05em;padding:3px 5px;border-radius:3px;cursor:pointer;text-transform:uppercase}.uh-veh-mini:hover{border-color:#f2b938;background:rgba(66,52,20,.95);color:#fff}',
  '.uh-veh-pills{display:grid;grid-template-columns:repeat(4,1fr);gap:6px;padding-top:2px}.uh-veh-pill{border:1px solid rgba(242,185,56,.42);background:rgba(20,23,31,.94);color:#ece3cd;font-family:inherit;font-size:10px;font-weight:800;letter-spacing:.05em;padding:5px 6px;border-radius:4px;cursor:pointer;text-transform:uppercase;white-space:nowrap}.uh-veh-pill:hover{border-color:#f2b938;background:rgba(50,40,18,.95);color:#fff}.uh-veh-pill.lit{border-color:#fef08a;background:linear-gradient(180deg,rgba(242,185,56,.34),rgba(180,122,18,.28));color:#fff7d6;box-shadow:0 0 10px rgba(242,185,56,.32)}.uh-veh-pill.exit{border-color:rgba(239,68,68,.55);background:rgba(92,22,26,.65);color:#fecaca}.uh-veh-pill.exit:hover{border-color:#f87171;background:rgba(135,30,35,.88)}'
].join('\n');

const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, Number.isFinite(v) ? v : lo));
const isTyping = t => Boolean(t && (t.tagName === 'INPUT' || t.tagName === 'TEXTAREA' || t.tagName === 'SELECT' || t.isContentEditable));
const hasNum = v => v !== undefined && v !== null && v !== '' && Number.isFinite(Number(v));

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

function mkBtn(cls, txt, onClick) {
  const b = el('button', cls, txt);
  b.type = 'button';
  b.addEventListener('click', onClick);
  return b;
}

function ensureStyles() {
  if (typeof document === 'undefined' || !document.head || document.getElementById(STYLE_ID)) return;
  const s = document.createElement('style');
  s.id = STYLE_ID; s.textContent = DASH_CSS;
  document.head.appendChild(s);
}

function buildSpeedometerSvg() {
  const svg = svgEl('svg', { viewBox: '0 0 116 82', 'aria-hidden': 'true' }, 'uh-veh-svg');
  const d = 'M 18.5 70.4 A 42 42 0 1 1 97.5 70.4';
  const fgArc = svgEl('path', { d, 'stroke-dasharray': String(ARC_LEN), 'stroke-dashoffset': String(ARC_LEN) }, 'uh-veh-arc-fg');
  svg.append(svgEl('path', { d }, 'uh-veh-arc-bg'), fgArc);
  for (let i = 0; i <= 6; i++) {
    const a = (160 + i * (220 / 6)) * (Math.PI / 180);
    svg.appendChild(svgEl('line', {
      x1: (58 + Math.cos(a) * 32).toFixed(1), y1: (56 + Math.sin(a) * 32).toFixed(1),
      x2: (58 + Math.cos(a) * 36.5).toFixed(1), y2: (56 + Math.sin(a) * 36.5).toFixed(1)
    }, 'uh-veh-tick'));
  }
  return { svg, fgArc };
}

function buildMeterRow(label, fillCls, btnLabel, onAction) {
  const row = el('div', 'uh-veh-mrow'), track = el('div', 'uh-veh-track'), fill = el('div', 'uh-veh-fill ' + fillCls);
  fill.style.width = '100%'; track.appendChild(fill);
  const val = el('span', 'uh-veh-mval', '100%');
  row.append(el('span', 'uh-veh-mlbl', label), track, val, mkBtn('uh-veh-mini', btnLabel, onAction));
  return { row, fill, val };
}

function buildDashboardDom(h) {
  if (typeof document === 'undefined' || !document.body) return null;
  ensureStyles();
  const root = el('section', 'uh-veh-dash');
  root.hidden = true; root.setAttribute('aria-label', 'Vehicle Dashboard');
  const dial = el('div', 'uh-veh-dial'), { svg, fgArc } = buildSpeedometerSvg();
  const readout = el('div', 'uh-veh-readout'), speedEl = el('div', 'uh-veh-spd', '0'), gearEl = el('div', 'uh-veh-gear', 'P');
  readout.append(speedEl, el('div', 'uh-veh-unit', 'KM/H'));
  dial.append(svg, readout, gearEl);
  const top = el('div', 'uh-veh-top'), roadKillEl = el('span', 'uh-veh-rk', 'ROADKILLS: 0');
  top.append(el('span', 'uh-veh-title', 'VEHICLE COCKPIT'), roadKillEl);
  const fuelMeter = buildMeterRow('FUEL', 'fuel', '+FUEL', h.onRefuel);
  const engMeter = buildMeterRow('ENGINE', 'eng', 'REPAIR', h.onRepair);
  const meters = el('div', 'uh-veh-meters'); meters.append(fuelMeter.row, engMeter.row);
  const lightsBtn = mkBtn('uh-veh-pill', '[L] LIGHTS OFF', h.onLights);
  const pills = el('div', 'uh-veh-pills');
  pills.append(lightsBtn, mkBtn('uh-veh-pill', '[H] HORN', h.onHorn), mkBtn('uh-veh-pill', '[E] TRUNK', h.onTrunk), mkBtn('uh-veh-pill exit', '[G] EXIT', h.onExit));
  const body = el('div', 'uh-veh-body'); body.append(top, meters, pills);
  root.append(dial, body); document.body.appendChild(root);
  return { root, fgArc, speedEl, gearEl, roadKillEl, fuelMeter, engMeter, lightsBtn };
}

function buildBeamCone(THREE, r, len, tilt, opacity) {
  const geo = new THREE.ConeGeometry(r, len, 16, 1, true);
  geo.translate(0, -len * 0.5, 0); geo.rotateX(-Math.PI * 0.5 + tilt);
  const mat = new THREE.MeshBasicMaterial({ color: 0xfff0c2, transparent: true, opacity, blending: THREE.AdditiveBlending, depthWrite: false, side: THREE.DoubleSide });
  return { geo, mat };
}

function buildVehicleFxGroup(THREE) {
  const root = new THREE.Group(), beamGroup = new THREE.Group(), tailGroup = new THREE.Group();
  root.name = 'unity-vehicle-hud-fx'; root.visible = false;
  const outer = buildBeamCone(THREE, 1.75, 14.0, 0.06, 0.22), inner = buildBeamCone(THREE, 0.85, 9.5, 0.05, 0.18);
  for (const sx of [-0.66, 0.66]) {
    const m1 = new THREE.Mesh(outer.geo, outer.mat), m2 = new THREE.Mesh(inner.geo, inner.mat);
    m1.position.set(sx, 0.86, 2.04); m1.renderOrder = 8;
    m2.position.set(sx, 0.86, 2.04); m2.renderOrder = 9;
    beamGroup.add(m1, m2);
  }
  const bulbGeo = new THREE.SphereGeometry(0.16, 12, 10), haloGeo = new THREE.SphereGeometry(0.30, 12, 10);
  const bulbMat = new THREE.MeshBasicMaterial({ color: 0xff2626 });
  const haloMat = new THREE.MeshBasicMaterial({ color: 0xff2626, transparent: true, opacity: 0.34, blending: THREE.AdditiveBlending, depthWrite: false });
  const halos = [];
  for (const sx of [-0.64, 0.64]) {
    const bulb = new THREE.Mesh(bulbGeo, bulbMat), halo = new THREE.Mesh(haloGeo, haloMat);
    bulb.position.set(sx, 0.84, -2.06); halo.position.set(sx, 0.84, -2.08); halo.renderOrder = 8;
    halos.push(halo); tailGroup.add(bulb, halo);
  }
  root.add(beamGroup, tailGroup);
  return { root, beamGroup, tailGroup, haloMat, halos };
}

function iterZombies(zStates) {
  if (!zStates) return [];
  if (zStates instanceof Map) return Array.from(zStates.entries());
  return Array.isArray(zStates) ? zStates.map((z, i) => [z?.id ?? i, z]) : Object.entries(zStates);
}

function isZombieAlive(z) {
  if (!z || z.dead === true || z.alive === false) return false;
  if ((typeof z.health === 'number' && z.health <= 0) || (typeof z.hp === 'number' && z.hp <= 0)) return false;
  return z.state !== 'Dead' && z.state !== 'dead';
}

function computeGear(speedKmh, reversing) {
  if (reversing && speedKmh >= 1) return 'R';
  if (speedKmh < 1) return 'P';
  if (speedKmh < 24) return '1';
  if (speedKmh < 48) return '2';
  return speedKmh < 74 ? '3' : '4';
}

export function createUnityVehicleHudFx(THREE, vp, extra, audio) {
  const fx = buildVehicleFxGroup(THREE), hitCooldowns = new Map(), heldKeys = new Set();
  let forceVisible = false, manualLights = false, autoSuppressNight = false, lastAutoNight = false;
  let lightsActive = false, fuelPct = 100, engineHp = 100, roadKills = 0, roadKillFlash = 0;
  let lastSpeedKmh = 0, lastGear = 'P', simTime = 10, trunkOpened = 0;

  const ensureAttached = () => { if (vp?.scene && fx.root.parent !== vp.scene) vp.scene.add(fx.root); };
  const safeSfx = (key, opts) => { try { audio?.playBank?.(key, opts); } catch { } };
  const resolveY = (x, fb, z) => { const ty = Number(extra?.terrainYAt?.(x, z)); return Number.isFinite(ty) ? ty : (Number.isFinite(fb) ? fb : 0); };
  const readPose = () => { const p = vp?.getPlayerPos?.() || {}; return { x: Number(p.x) || 0, y: Number(p.y) || 0, z: Number(p.z) || 0, yaw: Number(p.yaw) || 0 }; };
  const isDriving = () => Boolean(extra?.driver?.isDriving?.());
  const isVisible = () => isDriving() || forceVisible;

  function applyLightsState(envState) {
    const isNight = typeof envState?.day01 === 'number' && envState.day01 < 0.45;
    if (isNight && !lastAutoNight) autoSuppressNight = false;
    lastAutoNight = isNight;
    lightsActive = manualLights || (isNight && !autoSuppressNight);
  }

  function syncHud() {
    if (!dom) return;
    const vis = isVisible();
    dom.root.hidden = !vis;
    if (!vis) return;
    const ratio = clamp(lastSpeedKmh / MAX_SPEED_KMH, 0, 1);
    dom.fgArc.setAttribute('stroke-dashoffset', (ARC_LEN * (1 - ratio)).toFixed(1));
    dom.fgArc.setAttribute('class', 'uh-veh-arc-fg' + (ratio > 0.78 ? ' redline' : (ratio > 0.5 ? ' fast' : '')));
    dom.speedEl.textContent = String(Math.round(lastSpeedKmh));
    dom.gearEl.textContent = lastGear;
    const fInt = Math.round(fuelPct), eInt = Math.round(engineHp);
    dom.fuelMeter.val.textContent = fInt + '%'; dom.fuelMeter.fill.style.width = fInt + '%';
    dom.fuelMeter.fill.className = 'uh-veh-fill ' + (fInt < 20 ? 'crit' : (fInt < 45 ? 'warn' : 'fuel'));
    dom.engMeter.val.textContent = eInt + '%'; dom.engMeter.fill.style.width = eInt + '%';
    dom.engMeter.fill.className = 'uh-veh-fill ' + (eInt < 30 ? 'crit' : (eInt < 60 ? 'warn' : 'eng'));
    dom.lightsBtn.textContent = lightsActive ? '[L] LIGHTS ON' : '[L] LIGHTS OFF';
    dom.lightsBtn.classList.toggle('lit', lightsActive);
    dom.roadKillEl.textContent = 'ROADKILLS: ' + roadKills;
    dom.roadKillEl.classList.toggle('active', roadKills > 0);
    dom.roadKillEl.classList.toggle('flash', roadKillFlash > 0);
  }

  function syncFxPose(pose, visible, braking) {
    ensureAttached();
    fx.root.visible = visible;
    if (!visible) return;
    const gy = resolveY(pose.x, pose.y, pose.z);
    fx.root.position.set(pose.x, Math.max(gy, pose.y) + 0.08, pose.z);
    fx.root.rotation.y = pose.yaw;
    fx.beamGroup.visible = lightsActive;
    fx.tailGroup.visible = true;
    const glow = braking ? 1.48 : (lightsActive ? 1.05 : 0.78);
    fx.haloMat.opacity = braking ? 0.72 : (lightsActive ? 0.38 : 0.22);
    for (const h of fx.halos) h.scale.setScalar(glow);
  }

  function applyRoadKillHit(tx, ty, tz, yaw) {
    const gy = resolveY(tx, ty, tz);
    extra?.combatGore?.spawnBloodHit?.(tx, gy, tz, yaw, true);
    extra?.combatGore?.spawnDeathRagdoll?.(tx, gy, tz, yaw);
    engineHp = Math.max(0, engineHp - ROADKILL_WEAR);
    roadKills += 1; roadKillFlash = 1.25;
    safeSfx('impact.metal', { volume: 0.85, pitchJitter: 0.08 });
    return gy;
  }

  function checkRoadKills(pose, speedKmh) {
    if (speedKmh < ROADKILL_MIN_KMH || !vp?.zStates) return;
    const fwdX = Math.sin(pose.yaw), fwdZ = Math.cos(pose.yaw);
    for (const [id, z] of iterZombies(vp.zStates)) {
      if (!isZombieAlive(z)) continue;
      const last = hitCooldowns.get(id);
      if (last !== undefined && simTime - last < ROADKILL_COOLDOWN) continue;
      const dx = (Number(z.x) || 0) - pose.x, dz = (Number(z.z) || 0) - pose.z;
      if (dx * fwdX + dz * fwdZ < -0.2 || Math.hypot(dx, dz) > ROADKILL_RANGE) continue;
      hitCooldowns.set(id, simTime);
      applyRoadKillHit(Number(z.x) || 0, Number(z.y) || pose.y, Number(z.z) || 0, pose.yaw);
    }
  }

  function setLightsOn(on) {
    manualLights = Boolean(on); autoSuppressNight = !manualLights; lightsActive = manualLights;
    ensureAttached(); fx.beamGroup.visible = lightsActive;
    safeSfx('ui.click', { volume: 0.45 }); syncHud();
    return lightsActive;
  }
  const toggleLights = () => setLightsOn(!lightsActive);

  function openTrunk() {
    const items = TRUNK_STASH.map(it => ({ ...it })), ld = extra?.hudFx?.lootDrawer;
    if (typeof ld?.openContainer === 'function') ld.openContainer('VEHICLE TRUNK', items);
    else ld?.open?.('VEHICLE TRUNK');
    trunkOpened += 1; safeSfx('door.open', { volume: 0.58 });
    return items;
  }

  function triggerRoadKillDemo(x, z) {
    ensureAttached();
    const p = readPose();
    const tx = hasNum(x) ? Number(x) : p.x + Math.sin(p.yaw) * 2.5;
    const tz = hasNum(z) ? Number(z) : p.z + Math.cos(p.yaw) * 2.5;
    const gy = applyRoadKillHit(tx, p.y, tz, p.yaw);
    syncHud();
    return { x: tx, y: gy, z: tz, roadKills, engineHp };
  }

  function setForceVisible(v) { forceVisible = Boolean(v); syncFxPose(readPose(), isVisible(), false); syncHud(); }

  const dom = buildDashboardDom({
    onRefuel: () => { fuelPct = 100; safeSfx('ui.confirm', { volume: 0.6 }); syncHud(); },
    onRepair: () => { engineHp = 100; safeSfx('ui.confirm', { volume: 0.6 }); syncHud(); },
    onLights: () => toggleLights(), onHorn: () => extra?.driver?.honk?.(),
    onTrunk: () => openTrunk(), onExit: () => extra?.driver?.exitVehicle?.()
  });

  function onKeyDown(ev) {
    if (isTyping(ev.target)) return;
    if (ev.code === 'Space' || ev.code === 'KeyS') heldKeys.add(ev.code);
    if (!isDriving()) return;
    if (ev.code === 'KeyL') { ev.preventDefault(); toggleLights(); }
    else if (ev.code === 'KeyE' && !extra?.hudFx?.lootDrawer?.isOpen?.()) { ev.preventDefault(); openTrunk(); }
  }
  const onKeyUp = ev => heldKeys.delete(ev.code), onBlur = () => heldKeys.clear();
  if (typeof window !== 'undefined') {
    window.addEventListener('keydown', onKeyDown); window.addEventListener('keyup', onKeyUp); window.addEventListener('blur', onBlur);
  }
  ensureAttached();

  function tick(dt, envState) {
    const safeDt = Math.min(Math.max(Number(dt) || 0, 0), 0.25);
    simTime += safeDt;
    if (roadKillFlash > 0) roadKillFlash = Math.max(0, roadKillFlash - safeDt);
    applyLightsState(envState);
    const driving = isDriving(), visible = driving || forceVisible;
    const speedKmh = driving ? Math.max(0, Number(extra?.driver?.getSpeedKmh?.()) || 0) : 0;
    const braking = driving && (heldKeys.has('Space') || (heldKeys.has('KeyS') && speedKmh < lastSpeedKmh));
    if (driving && speedKmh > 1 && fuelPct > 0) fuelPct = Math.max(0, fuelPct - safeDt * (0.22 + speedKmh * 0.01));
    lastSpeedKmh = speedKmh; lastGear = computeGear(speedKmh, driving && heldKeys.has('KeyS'));
    const pose = readPose();
    syncFxPose(pose, visible, braking);
    if (driving) checkRoadKills(pose, speedKmh);
    syncHud();
  }

  function dispose() {
    if (typeof window !== 'undefined') {
      window.removeEventListener('keydown', onKeyDown); window.removeEventListener('keyup', onKeyUp); window.removeEventListener('blur', onBlur);
    }
    if (dom?.root?.parentNode) dom.root.parentNode.removeChild(dom.root);
    if (fx.root.parent) fx.root.parent.remove(fx.root);
    const seenG = new Set(), seenM = new Set();
    fx.root.traverse(n => {
      if (n.geometry && !seenG.has(n.geometry)) { seenG.add(n.geometry); n.geometry.dispose?.(); }
      if (n.material && !seenM.has(n.material)) { seenM.add(n.material); n.material.dispose?.(); }
    });
  }

  function getStats() {
    return {
      visible: isVisible(), driving: isDriving(), forceVisible, lightsOn: lightsActive,
      speedKmh: Math.round(lastSpeedKmh), gear: lastGear, fuelPct: Math.round(fuelPct * 10) / 10,
      engineHp: Math.round(engineHp * 10) / 10, roadKills, trunkOpened, fxAttached: Boolean(vp?.scene && fx.root.parent === vp.scene)
    };
  }

  return { tick, toggleLights, setLightsOn, openTrunk, triggerRoadKillDemo, setForceVisible, getStats, dispose };
}
