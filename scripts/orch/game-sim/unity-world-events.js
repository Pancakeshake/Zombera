/* unity-world-events.js - Unity Zombera Dynamic World Events (02_World/Events):
   3D Military Supply Airdrop (parachute, crate, pulsing crimson flare & rising smoke plume, loot),
   Roaming Horde migration terrain alert beacons, and EBS 104.7 FM Emergency Broadcast Ticker. */

const STYLE_ID = 'uwe-ebs-ticker-style';
const PUFF_COUNT = 14, DROP_ALT = 34, DROP_SPEED = 4.6, TICKER_TTL = 12, AMBIENT_INTERVAL = 95, HORDE_TTL = 45;
const SMOKE_COLORS = [0xd93838, 0xe85d68, 0xf28b95];
const CORNERS = [[-0.73, -0.53], [0.73, -0.53], [-0.73, 0.53], [0.73, 0.53]];
const SHROUDS = [[-0.68, -0.48, -1.68, -1.68], [0.68, -0.48, 1.68, -1.68], [-0.68, 0.48, -1.68, 1.68], [0.68, 0.48, 1.68, 1.68]];

const TICKER_CSS = [
  '@keyframes uwe-pulse{0%,100%{opacity:1;transform:scale(1)}50%{opacity:.38;transform:scale(.82)}}@keyframes uwe-in{from{opacity:0;transform:translate(-50%,-8px)}to{opacity:1;transform:translate(-50%,0)}}',
  '.uwe-ebs-bar{position:fixed;top:86px;left:50%;transform:translateX(-50%);z-index:46;max-width:min(720px,calc(100vw - 24px));display:flex;align-items:center;gap:9px;padding:7px 11px 7px 12px;border-radius:5px;background:linear-gradient(180deg,rgba(14,17,22,.94),rgba(8,10,14,.95));border:1px solid rgba(148,163,184,.28);border-left:3px solid #eab308;box-shadow:0 10px 28px rgba(0,0,0,.68);color:#eef2f6;font-family:\'ZomberaMontserrat\',\'Segoe UI\',system-ui,sans-serif;font-size:12px;line-height:1.35;letter-spacing:.02em;backdrop-filter:blur(5px);animation:uwe-in .2s ease-out;pointer-events:auto}',
  '.uwe-ebs-bar[hidden]{display:none}.uwe-ebs-bar.sev-warn{border-left-color:#eab308}.uwe-ebs-bar.sev-danger{border-left-color:#ef4444}.uwe-ebs-bar.sev-info{border-left-color:#22d3ee}',
  '.uwe-ebs-dot{width:8px;height:8px;border-radius:50%;background:#ef4444;box-shadow:0 0 8px rgba(239,68,68,.9);flex:0 0 auto;animation:uwe-pulse 1.2s ease-in-out infinite}',
  '.uwe-ebs-freq{padding:2px 7px;border-radius:3px;background:rgba(239,68,68,.16);border:1px solid rgba(239,68,68,.46);color:#fca5a5;font-family:ui-monospace,Consolas,monospace;font-size:10px;font-weight:800;letter-spacing:.08em;white-space:nowrap;flex:0 0 auto}',
  '.uwe-ebs-tag{padding:2px 7px;border-radius:3px;font-size:10px;font-weight:800;letter-spacing:.09em;text-transform:uppercase;white-space:nowrap;flex:0 0 auto}.uwe-ebs-tag.sev-warn{background:rgba(234,179,8,.18);border:1px solid rgba(234,179,8,.55);color:#fde047}.uwe-ebs-tag.sev-danger{background:rgba(239,68,68,.2);border:1px solid rgba(239,68,68,.6);color:#fca5a5}.uwe-ebs-tag.sev-info{background:rgba(34,211,238,.16);border:1px solid rgba(34,211,238,.52);color:#67e8f9}',
  '.uwe-ebs-text{flex:1 1 auto;min-width:0;color:#e5ebf3;font-weight:500;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}.uwe-ebs-close{appearance:none;border:0;background:transparent;color:#94a3b8;font-size:16px;line-height:1;padding:2px 5px;border-radius:3px;cursor:pointer;flex:0 0 auto}.uwe-ebs-close:hover{background:rgba(255,255,255,.1);color:#fff}'
].join('\n');

const LOOT_SPEC = [
  ['m4_carbine', 'M4 Carbine', 1, 3.2, 'Weapon'], ['ammo_556', '5.56mm NATO', 60, 0.7, 'Ammo'],
  ['tactical_plate_vest', 'Tactical Plate Vest', 1, 4.5, 'Armor'], ['combat_helmet', 'Combat Helmet', 1, 1.4, 'Armor'],
  ['military_mre', 'Military MRE', 3, 1.8, 'Food'], ['trauma_medkit', 'Trauma Medkit', 2, 1.2, 'Medical'],
  ['frag_grenade', 'Frag Grenade', 2, 0.8, 'Explosive'], ['emergency_flare', 'Emergency Flare', 3, 0.6, 'Gear']
];

const AMBIENT_ALERTS = [
  ['WEATHER ALERT', 'Barometric drop across the valley. Expect low fog and reduced road visibility.', 'info'],
  ['WEATHER ALERT', 'High-altitude wind shear over county grid. Keep campfires sheltered.', 'info'],
  ['EBS ADVISORY', 'National Guard repeater active on 104.7 FM. Track crimson flares for supply drops.', 'warn'],
  ['HORDE MIGRATION', 'Acoustic sensors picked up distant infected movement along outer highway corridors.', 'danger'],
  ['WEATHER ALERT', 'Cold front sweeping eastbound. Maintain dry clothing and reserve generator fuel.', 'info']
];

const domEl = (tag, cls, text) => {
  const n = document.createElement(tag);
  if (cls) n.className = cls;
  if (text !== undefined && text !== null) n.textContent = String(text);
  return n;
};

function ensureTickerStyle() {
  if (typeof document === 'undefined' || !document.head || document.getElementById(STYLE_ID)) return;
  const s = document.createElement('style'); s.id = STYLE_ID; s.textContent = TICKER_CSS;
  document.head.appendChild(s);
}

function resolveSeverity(tag, severity) {
  const t = String(tag || '').toUpperCase(), s = String(severity || '').toLowerCase();
  if (t.includes('WEATHER') || s === 'info' || s === 'cyan') return 'info';
  if (t.includes('HORDE') || s === 'danger' || s === 'critical' || s === 'crimson') return 'danger';
  return 'warn';
}

const buildLootItems = id => LOOT_SPEC.map(([itemId, name, qty, weightKg, category], i) => ({
  instanceId: `${id}-item-${i}`, itemId, name, qty, weightKg, category
}));

function createSharedAssets(THREE) {
  return {
    geos: {
      crate: new THREE.BoxGeometry(1.55, 1.05, 1.15), lid: new THREE.BoxGeometry(1.61, 0.14, 1.21),
      bandA: new THREE.BoxGeometry(1.63, 0.036, 0.24), bandB: new THREE.BoxGeometry(0.30, 0.038, 1.23),
      corner: new THREE.BoxGeometry(0.13, 1.08, 0.13), skid: new THREE.BoxGeometry(1.58, 0.09, 0.16),
      canister: new THREE.CylinderGeometry(0.055, 0.06, 0.28, 10), tip: new THREE.SphereGeometry(0.058, 8, 8),
      canopy: new THREE.SphereGeometry(2.4, 18, 10, 0, Math.PI * 2, 0, Math.PI * 0.5),
      shroud: new THREE.CylinderGeometry(0.018, 0.018, 1, 5), smoke: new THREE.SphereGeometry(0.42, 8, 7),
      ring: new THREE.RingGeometry(0.87, 1.0, 48)
    },
    mats: {
      olive: new THREE.MeshStandardMaterial({ color: 0x465239, roughness: 0.78, metalness: 0.14 }),
      lid: new THREE.MeshStandardMaterial({ color: 0x3b4630, roughness: 0.74, metalness: 0.18 }),
      steel: new THREE.MeshStandardMaterial({ color: 0x20252a, roughness: 0.44, metalness: 0.78 }),
      yellow: new THREE.MeshStandardMaterial({ color: 0xeab308, roughness: 0.48, metalness: 0.12 }),
      canister: new THREE.MeshStandardMaterial({ color: 0xb91c1c, roughness: 0.45, metalness: 0.25 }),
      shroud: new THREE.MeshBasicMaterial({ color: 0x3b4036 })
    }
  };
}

function addMesh(THREE, parent, geo, mat, x, y, z) {
  const m = new THREE.Mesh(geo, mat); m.position.set(x, y, z); parent.add(m); return m;
}

function buildCrateMesh(THREE, { geos, mats }) {
  const cratePivot = new THREE.Group();
  const body = addMesh(THREE, cratePivot, geos.crate, mats.olive, 0, 0.525, 0);
  body.castShadow = true; body.receiveShadow = true;
  addMesh(THREE, cratePivot, geos.lid, mats.lid, 0, 1.01, 0);
  addMesh(THREE, cratePivot, geos.bandA, mats.yellow, 0, 1.088, 0);
  addMesh(THREE, cratePivot, geos.bandB, mats.yellow, 0, 1.09, 0);
  for (const [cx, cz] of CORNERS) addMesh(THREE, cratePivot, geos.corner, mats.steel, cx, 0.54, cz);
  addMesh(THREE, cratePivot, geos.skid, mats.steel, 0, 0.045, -0.44);
  addMesh(THREE, cratePivot, geos.skid, mats.steel, 0, 0.045, 0.44);
  addMesh(THREE, cratePivot, geos.canister, mats.canister, 0.52, 1.20, 0.32);
  const flareTipMat = new THREE.MeshStandardMaterial({ color: 0xff4d4d, emissive: 0xff2d2d, emissiveIntensity: 0.1, roughness: 0.3 });
  addMesh(THREE, cratePivot, geos.tip, flareTipMat, 0.52, 1.35, 0.32);
  const flareLight = new THREE.PointLight(0xff2d2d, 0, 18, 1.6);
  flareLight.position.set(0.52, 1.6, 0.32); cratePivot.add(flareLight);
  return { cratePivot, flareLight, flareTipMat };
}

function buildParachute(THREE, assets) {
  const chuteGroup = new THREE.Group();
  const canopyMat = new THREE.MeshStandardMaterial({
    color: 0x6b705c, roughness: 0.85, metalness: 0.04, side: THREE.DoubleSide, transparent: true, opacity: 0.96
  });
  addMesh(THREE, chuteGroup, assets.geos.canopy, canopyMat, 0, 5.1, 0);
  const up = new THREE.Vector3(0, 1, 0), a = new THREE.Vector3(), b = new THREE.Vector3(), dir = new THREE.Vector3();
  for (const [cx, cz, rx, rz] of SHROUDS) {
    a.set(cx, 1.05, cz); b.set(rx, 5.14, rz); dir.subVectors(b, a);
    const line = new THREE.Mesh(assets.geos.shroud, assets.mats.shroud);
    line.position.copy(a).addScaledVector(dir, 0.5); line.scale.set(1, dir.length(), 1);
    line.quaternion.setFromUnitVectors(up, dir.normalize()); chuteGroup.add(line);
  }
  return { chuteGroup, canopyMat };
}

function buildSmokePlume(THREE, assets, landed) {
  const smokeGroup = new THREE.Group(), puffs = [];
  for (let i = 0; i < PUFF_COUNT; i++) {
    const mat = new THREE.MeshBasicMaterial({ color: SMOKE_COLORS[i % SMOKE_COLORS.length], transparent: true, opacity: 0, depthWrite: false });
    const mesh = new THREE.Mesh(assets.geos.smoke, mat); mesh.visible = false; smokeGroup.add(mesh);
    puffs.push({ mesh, mat, phase: landed ? i / PUFF_COUNT : -(i / PUFF_COUNT), driftX: ((i % 3) - 1) * 0.45, driftZ: ((i % 4) - 1.5) * 0.35, wobble: i * 1.17 });
  }
  return { smokeGroup, puffs };
}

function updateSmokePuffs(crate, dt) {
  for (const puff of crate.puffs) {
    puff.phase += dt * 0.16;
    if (puff.phase < 0) { puff.mesh.visible = false; continue; }
    if (puff.phase >= 1) puff.phase -= Math.floor(puff.phase);
    const p = puff.phase;
    const x = p * 2.8 + Math.sin(p * 5 + puff.wobble) * (0.24 + p * 0.65) + puff.driftX * p;
    const z = p * 1.6 + Math.cos(p * 4.2 + puff.wobble) * (0.24 + p * 0.55) + puff.driftZ * p;
    const alpha = Math.sin(Math.min(p / 0.12, 1) * Math.PI * 0.5) * Math.pow(1 - p, 1.25) * 0.62;
    puff.mesh.position.set(x, p * 18, z); puff.mesh.scale.setScalar(0.28 + p * 2.15);
    puff.mat.opacity = alpha; puff.mesh.visible = alpha > 0.01;
  }
}

function updateAirdrop(crate, dt, simTime, playSfx) {
  if (!crate.landed) {
    crate.y -= DROP_SPEED * dt;
    crate.cratePivot.rotation.set(Math.sin(simTime * 1.9 + crate.swayPhase) * 0.08, crate.yaw, Math.cos(simTime * 1.5 + crate.swayPhase) * 0.11);
    crate.chuteGroup.rotation.copy(crate.cratePivot.rotation);
    if (crate.y <= crate.gy) {
      crate.y = crate.gy; crate.landed = true; crate.chuteFade = 1; crate.flareActive = true;
      crate.cratePivot.rotation.set(0, crate.yaw, 0); crate.flareTipMat.emissiveIntensity = 2.0;
      playSfx('impact.metal', { volume: 0.78 });
    }
    crate.dropRoot.position.set(crate.x, crate.y, crate.z);
    return;
  }
  if (crate.chuteFade > 0) {
    crate.chuteFade = Math.max(0, crate.chuteFade - dt * 0.75);
    crate.canopyMat.opacity = crate.chuteFade * 0.96;
    crate.chuteGroup.position.x += dt * 1.4; crate.chuteGroup.position.y -= dt * 1.8;
    crate.chuteGroup.scale.setScalar(0.55 + crate.chuteFade * 0.45);
    if (crate.chuteFade <= 0.001) crate.chuteGroup.visible = false;
  }
  if (!crate.flareActive) return;
  crate.flareLight.intensity = Math.max(1.8, 3.2 + Math.sin(simTime * 9.5 + crate.swayPhase) * 0.9 + Math.sin(simTime * 23) * 0.45);
  updateSmokePuffs(crate, dt);
}

function buildHordeBeacon(THREE, assets, x, gy, z, duration, id) {
  const group = new THREE.Group(); group.name = `horde-beacon-${id}`; group.position.set(x, gy + 0.16, z);
  const outerMat = new THREE.MeshBasicMaterial({ color: 0xff2b3a, transparent: true, opacity: 0.75, side: THREE.DoubleSide, depthWrite: false });
  const innerMat = new THREE.MeshBasicMaterial({ color: 0xdc2626, transparent: true, opacity: 0.8, side: THREE.DoubleSide, depthWrite: false });
  const outer = new THREE.Mesh(assets.geos.ring, outerMat), inner = new THREE.Mesh(assets.geos.ring, innerMat);
  outer.rotation.x = -Math.PI * 0.5; outer.scale.setScalar(4.5);
  inner.rotation.x = -Math.PI * 0.5; inner.position.y = 0.015; inner.scale.setScalar(4.5);
  group.add(outer, inner);
  return { id, x, y: gy + 0.16, z, group, outer, inner, outerMat, innerMat, age: 0, duration };
}

function updateBeacons(beacons, rootGroup, dt) {
  for (let i = beacons.length - 1; i >= 0; i--) {
    const b = beacons[i]; b.age += dt;
    if (b.age >= b.duration) { rootGroup.remove(b.group); b.outerMat.dispose(); b.innerMat.dispose(); beacons.splice(i, 1); continue; }
    const tailFade = Math.min(1, (b.duration - b.age) / 3), wave = (b.age * 0.55) % 1;
    b.outer.scale.setScalar(4.5 + wave * 4.0); b.outerMat.opacity = (1 - wave) * 0.78 * tailFade;
    const pulse = 0.5 + 0.5 * Math.sin(b.age * 4.2);
    b.inner.scale.setScalar(4.5 + pulse * 0.9); b.innerMat.opacity = (0.42 + pulse * 0.42) * tailFade;
  }
}

function createTickerUi(onDismiss) {
  if (typeof document === 'undefined' || !document.body) return { show() {}, hide() {}, dispose() {} };
  ensureTickerStyle();
  const bar = domEl('aside', 'uwe-ebs-bar sev-warn'); bar.hidden = true;
  bar.setAttribute('role', 'status'); bar.setAttribute('aria-live', 'polite');
  const dot = domEl('span', 'uwe-ebs-dot'), freq = domEl('span', 'uwe-ebs-freq', 'EBS 104.7 FM');
  const badge = domEl('span', 'uwe-ebs-tag sev-warn', 'SUPPLY DROP'), textEl = domEl('span', 'uwe-ebs-text', '');
  const closeBtn = domEl('button', 'uwe-ebs-close', '×');
  closeBtn.type = 'button'; closeBtn.setAttribute('aria-label', 'Dismiss broadcast');
  closeBtn.addEventListener('click', onDismiss);
  bar.append(dot, freq, badge, textEl, closeBtn); document.body.appendChild(bar);
  return {
    show(tag, text, sev) {
      bar.className = `uwe-ebs-bar sev-${sev}`; badge.className = `uwe-ebs-tag sev-${sev}`;
      badge.textContent = tag; textEl.textContent = text; bar.hidden = false;
    },
    hide() { bar.hidden = true; },
    dispose() { closeBtn.removeEventListener('click', onDismiss); if (bar.parentNode) bar.parentNode.removeChild(bar); }
  };
}

export function createUnityWorldEvents(THREE, vp, extra, audio) {
  const rootGroup = new THREE.Group(); rootGroup.name = 'unity-world-events-3d';
  const ensureAttached = () => { const s = vp?.scene; if (s && rootGroup.parent !== s) s.add(rootGroup); };
  ensureAttached();

  const assets = createSharedAssets(THREE), airdrops = [], beacons = [];
  const ticker = { active: false, tag: '', text: '', severity: 'warn', ttl: 0, persist: false, count: 0 };
  let simTime = 0, nextId = 1, ambientCooldown = AMBIENT_INTERVAL, ambientIdx = 0;

  const terrainY = (x, z) => { const y = extra?.terrainYAt?.(x, z); return Number.isFinite(y) ? y : 0; };
  const playSfx = (bank, opts) => { try { audio?.playBank?.(bank, opts); } catch {} };
  const isLive = () => (extra?.unityHud?.isEnabled ? Boolean(extra.unityHud.isEnabled()) : true);

  function dismissBroadcast() { ticker.active = false; ticker.ttl = 0; ticker.persist = false; tickerUi.hide(); }
  const tickerUi = createTickerUi(dismissBroadcast);

  function broadcast(tag, text, severity = 'warn', opts = {}) {
    const cfg = typeof severity === 'object' && severity ? severity : (opts || {});
    const sev = resolveSeverity(tag, typeof severity === 'string' ? severity : cfg.severity);
    const label = String(tag || 'EBS ALERT').toUpperCase(), msg = String(text || '');
    ticker.active = true; ticker.tag = label; ticker.text = msg; ticker.severity = sev;
    ticker.persist = Boolean(cfg.persist);
    ticker.ttl = ticker.persist ? 0 : Math.max(1, Number(cfg.durationSec ?? TICKER_TTL));
    ticker.count += 1; ambientCooldown = AMBIENT_INTERVAL;
    tickerUi.show(label, msg, sev);
  }

  function triggerAirdrop(x, z, opts = {}) {
    ensureAttached();
    const cx = Number.isFinite(Number(x)) ? Number(x) : 0, cz = Number.isFinite(Number(z)) ? Number(z) : 0;
    const gy = terrainY(cx, cz), landed = Boolean(opts.landed), id = opts.id || `airdrop-${nextId++}`;
    const yaw = Number.isFinite(opts.yaw) ? opts.yaw : ((nextId * 1.1) % (Math.PI * 2));
    const dropRoot = new THREE.Group(); dropRoot.name = `military-airdrop-${id}`;
    const { cratePivot, flareLight, flareTipMat } = buildCrateMesh(THREE, assets);
    const { chuteGroup, canopyMat } = buildParachute(THREE, assets);
    const { smokeGroup, puffs } = buildSmokePlume(THREE, assets, landed);
    smokeGroup.position.set(0.52 * Math.cos(yaw) + 0.32 * Math.sin(yaw), 1.38, -0.52 * Math.sin(yaw) + 0.32 * Math.cos(yaw));
    cratePivot.rotation.y = yaw; dropRoot.add(cratePivot, chuteGroup, smokeGroup);
    const startY = landed ? gy : gy + DROP_ALT;
    dropRoot.position.set(cx, startY, cz); rootGroup.add(dropRoot);
    const crate = {
      id, x: cx, z: cz, gy, y: startY, yaw, landed, looted: false, swayPhase: nextId * 1.37, chuteFade: 0,
      flareActive: landed, dropRoot, cratePivot, chuteGroup, canopyMat, flareLight, flareTipMat, puffs, items: buildLootItems(id)
    };
    if (landed) { chuteGroup.visible = false; flareTipMat.emissiveIntensity = 2.0; flareLight.intensity = 3.8; updateSmokePuffs(crate, 0); }
    airdrops.push(crate);
    broadcast('SUPPLY DROP', opts.message || `Military supply drop ${landed ? 'touchdown confirmed' : 'inbound by parachute'} at (${Math.round(cx)}, ${Math.round(cz)}). Follow red smoke.`, 'warn');
    return { id, x: cx, y: gy, z: cz, landed };
  }

  function triggerHordeAlert(x, z, opts = {}) {
    ensureAttached();
    const cx = Number.isFinite(Number(x)) ? Number(x) : 0, cz = Number.isFinite(Number(z)) ? Number(z) : 0;
    const gy = terrainY(cx, cz), duration = Math.max(4, Number(opts.durationSec ?? opts.duration ?? HORDE_TTL));
    const id = opts.id || `horde-${nextId++}`, beacon = buildHordeBeacon(THREE, assets, cx, gy, cz, duration, id);
    rootGroup.add(beacon.group); beacons.push(beacon);
    broadcast('HORDE MIGRATION', opts.message || `Roaming horde detected crossing sector (${Math.round(cx)}, ${Math.round(cz)}). Fortify perimeter.`, 'danger');
    return { id, x: cx, y: beacon.y, z: cz, duration };
  }

  function interactCrate(crate) {
    if (!crate.landed || crate.looted || !crate.items.length) return;
    const drawer = extra?.hudFx?.lootDrawer;
    if (drawer?.openContainer) { drawer.openContainer(crate.id, 'Military Supply Drop', crate.items); playSfx('ui.confirm', { volume: 0.6 }); return; }
    if (drawer?.open) { drawer.open('Military Supply Drop'); playSfx('ui.confirm', { volume: 0.6 }); return; }
    crate.items.length = 0; crate.looted = true; playSfx('ui.confirm', { volume: 0.65 });
    broadcast('SUPPLY DROP', 'Military Supply Drop cache secured into squad inventory.', 'warn');
  }

  function getInteractables() {
    const out = [];
    for (const c of airdrops) {
      if (!c.landed || c.looted || !c.items.length) continue;
      out.push({ id: c.id, label: 'Loot Military Airdrop', x: c.x, y: c.gy + 0.65, z: c.z, radius: 3.6, onInteract: () => interactCrate(c) });
    }
    return out;
  }

  function tick(dt) {
    ensureAttached();
    const step = Math.max(0, Math.min(Number(dt) || 0, 0.25));
    simTime += step;
    for (const crate of airdrops) updateAirdrop(crate, step, simTime, playSfx);
    updateBeacons(beacons, rootGroup, step);
    if (ticker.active && !ticker.persist) {
      ticker.ttl -= step;
      if (ticker.ttl <= 0) dismissBroadcast();
    } else if (!ticker.active && isLive()) {
      ambientCooldown -= step;
      if (ambientCooldown <= 0) {
        const [tag, msg, sev] = AMBIENT_ALERTS[ambientIdx++ % AMBIENT_ALERTS.length];
        broadcast(tag, msg, sev);
      }
    }
  }

  function getStats() {
    let landed = 0, lootable = 0;
    for (const c of airdrops) { if (c.landed) { landed++; if (!c.looted && c.items.length) lootable++; } }
    return {
      airdrops: airdrops.length, landedAirdrops: landed, descendingAirdrops: airdrops.length - landed,
      lootableAirdrops: lootable, hordeBeacons: beacons.length, broadcastActive: ticker.active,
      broadcastTag: ticker.active ? ticker.tag : '', broadcastCount: ticker.count,
      attached: Boolean(vp?.scene && rootGroup.parent === vp.scene)
    };
  }

  function dispose() {
    dismissBroadcast(); tickerUi.dispose();
    for (const c of airdrops) {
      rootGroup.remove(c.dropRoot); c.canopyMat.dispose(); c.flareTipMat.dispose();
      for (const p of c.puffs) p.mat.dispose();
    }
    airdrops.length = 0;
    for (const b of beacons) { rootGroup.remove(b.group); b.outerMat.dispose(); b.innerMat.dispose(); }
    beacons.length = 0;
    if (rootGroup.parent) rootGroup.parent.remove(rootGroup);
    for (const geo of Object.values(assets.geos)) geo.dispose();
    for (const mat of Object.values(assets.mats)) mat.dispose();
  }

  return { tick, triggerAirdrop, triggerHordeAlert, broadcast, dismissBroadcast, getInteractables, getStats, dispose };
}
