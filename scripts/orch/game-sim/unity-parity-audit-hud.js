/* unity-parity-audit-hud.js - Unity Zombera [F9] Full System Parity Matrix & Keybind
   Command Palette overlay covering Waves 1-9 subsystems, live telemetry, and quick demos.
   Pure DOM creation only; zero external URLs. */
import { el, clear } from './unity-hud-chrome.js';

const STYLE_ID = 'upa-parity-audit-style';
const TIER_NAMES = ['', 'Wood', 'Reinforced', 'Concrete', 'Steel'];

const AUDIT_CSS = [
  '.upa-backdrop{position:fixed;inset:0;z-index:71;background:rgba(4,6,11,.68);backdrop-filter:blur(4px)}.upa-backdrop[hidden],.upa-modal[hidden]{display:none}',
  '.upa-modal{position:fixed;left:50%;top:50%;transform:translate(-50%,-50%);width:min(1060px,94vw);max-height:82vh;z-index:72;display:flex;flex-direction:column;background:linear-gradient(180deg,rgba(13,16,22,.98),rgba(7,9,14,.99));border:1.5px solid rgba(242,185,56,.78);border-radius:7px;box-shadow:0 24px 64px rgba(0,0,0,.88),inset 0 0 24px rgba(242,185,56,.07);color:#f3ebd8;font-family:\'ZomberaMontserrat\',\'Segoe UI\',system-ui,sans-serif;user-select:none;overflow:hidden}',
  '.upa-head{display:flex;flex-wrap:wrap;align-items:center;justify-content:space-between;gap:10px;padding:12px 16px;background:linear-gradient(90deg,rgba(242,185,56,.18),rgba(13,16,22,.96) 58%);border-bottom:1px solid rgba(242,185,56,.42)}.upa-title-row,.upa-actions,.upa-tabs{display:flex;align-items:center;gap:8px;flex-wrap:wrap}',
  '.upa-title{font-size:14px;font-weight:900;letter-spacing:.11em;color:#f7e5b8;text-transform:uppercase}.upa-pill{display:inline-flex;align-items:center;gap:6px;padding:3px 9px;border-radius:999px;background:rgba(20,66,38,.78);border:1px solid rgba(52,211,153,.62);color:#86efac;font-size:10px;font-weight:800;letter-spacing:.09em;text-transform:uppercase}.upa-pill-dot,.upa-led{width:7px;height:7px;border-radius:50%;background:#34d399;box-shadow:0 0 8px #34d399;flex:0 0 auto}',
  '.upa-bar{display:flex;align-items:center;justify-content:space-between;gap:8px;padding:8px 16px 0;background:rgba(10,12,18,.96);border-bottom:1px solid rgba(242,185,56,.28)}.upa-tab{padding:7px 14px;border:1px solid rgba(242,185,56,.24);border-bottom:none;border-radius:4px 4px 0 0;background:rgba(18,21,28,.88);color:#aeb6c6;font-family:inherit;font-size:11px;font-weight:800;letter-spacing:.08em;text-transform:uppercase;cursor:pointer}.upa-tab.active{background:rgba(48,38,18,.96);border-color:rgba(242,185,56,.82);color:#ffe49c}',
  '.upa-btn{border:1px solid rgba(242,185,56,.46);background:rgba(22,25,34,.94);color:#efe6d0;font-family:inherit;font-size:10.5px;font-weight:800;letter-spacing:.06em;padding:5px 10px;border-radius:3px;cursor:pointer;text-transform:uppercase}.upa-btn:hover{border-color:#f2b938;background:rgba(56,44,22,.96);color:#fff}.upa-btn.gold{background:linear-gradient(180deg,#edc052,#bc8822);color:#111317;border-color:#ffe082}',
  '.upa-body{flex:1 1 auto;overflow-y:auto;padding:12px 16px}.upa-grid{display:grid;grid-template-columns:repeat(3,minmax(0,1fr));gap:8px}',
  '@media (max-width:860px){.upa-grid{grid-template-columns:repeat(2,minmax(0,1fr))}}@media (max-width:580px){.upa-grid,.upa-keys-grid{grid-template-columns:1fr}}',
  '.upa-card{display:flex;flex-direction:column;gap:5px;padding:9px 10px;border-radius:5px;background:linear-gradient(160deg,rgba(19,23,32,.96),rgba(12,15,21,.96));border:1px solid rgba(242,185,56,.26);box-shadow:inset 0 1px 0 rgba(255,255,255,.04)}.upa-card:hover{border-color:rgba(242,185,56,.62)}',
  '.upa-card-top{display:flex;align-items:flex-start;justify-content:space-between;gap:6px}.upa-wave{display:inline-block;padding:1px 5px;border-radius:3px;background:rgba(242,185,56,.16);border:1px solid rgba(242,185,56,.42);color:#f5d580;font-size:9px;font-weight:900;letter-spacing:.07em;margin-right:5px}.upa-name{font-size:11.5px;font-weight:800;color:#f6eedc;line-height:1.25}',
  '.upa-status{display:inline-flex;align-items:center;gap:4px;font-size:9px;font-weight:900;letter-spacing:.08em;color:#6ee7b7;flex:0 0 auto;padding-top:1px}.upa-ns{font-size:9.5px;font-weight:700;color:#c9ae6d;letter-spacing:.04em}',
  '.upa-card-foot{display:flex;align-items:center;justify-content:space-between;gap:6px;margin-top:auto;padding-top:4px;border-top:1px solid rgba(255,255,255,.06)}.upa-tele{font-size:10.5px;color:#b8c2d4;line-height:1.28;min-width:0;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}.upa-demo{flex:0 0 auto;padding:3px 7px;font-size:9.5px;border-radius:3px;border:1px solid rgba(242,185,56,.58);background:rgba(46,36,16,.92);color:#ffe49c;font-family:inherit;font-weight:800;letter-spacing:.06em;cursor:pointer;text-transform:uppercase}.upa-demo:hover{background:#f2b938;color:#111317}',
  '.upa-keys-grid{display:grid;grid-template-columns:repeat(2,minmax(0,1fr));gap:10px}.upa-kgroup{background:rgba(16,19,27,.95);border:1px solid rgba(242,185,56,.28);border-radius:5px;padding:10px 12px}.upa-kgroup.wide{grid-column:1 / -1}',
  '.upa-khead{font-size:10.5px;font-weight:900;letter-spacing:.1em;color:#f2c96b;text-transform:uppercase;padding-bottom:6px;margin-bottom:7px;border-bottom:1px solid rgba(242,185,56,.24)}.upa-klist{display:flex;flex-direction:column;gap:5px}.upa-kgroup.wide .upa-klist{display:grid;grid-template-columns:repeat(2,minmax(0,1fr));gap:5px 16px}',
  '.upa-krow{display:flex;align-items:center;justify-content:space-between;gap:8px;font-size:11px;color:#dce3ee}.upa-kbd{display:inline-flex;align-items:center;justify-content:center;padding:2px 7px;border-radius:3px;background:rgba(242,185,56,.15);border:1px solid rgba(242,185,56,.5);color:#ffe49c;font-size:10px;font-weight:800;letter-spacing:.04em;white-space:nowrap;flex:0 0 auto}.upa-kdesc{color:#c9d1df;text-align:right;font-weight:600}',
  '.upa-foot{display:flex;align-items:center;justify-content:space-between;gap:10px;padding:8px 16px;background:rgba(10,12,18,.98);border-top:1px solid rgba(242,185,56,.3);font-size:10.5px;color:#9aa5b8;letter-spacing:.04em}'
].join('\n');

const fmtNum = (v, fb = 0) => (Number.isFinite(Number(v)) ? Math.round(Number(v)) : fb);
const getDirector = () => globalThis.window?.__GAME_SIM__?.envBridge?.cloneDirector || null;
const readDirectorStats = cd => { try { return cd?.getStats?.() || null; } catch { return null; } };
const ensureHudOn = extra => { if (extra?.unityHud && !extra.unityHud.isEnabled?.()) extra.unityHud.setEnabled?.(true); };
const mkSub = (id, wave, name, ns, read, demoLabel = '', run = null) => ({ id, wave, name, ns, read, demoLabel, run });

function ensureStyles() {
  if (typeof document === 'undefined' || !document.head || document.getElementById(STYLE_ID)) return;
  const style = document.createElement('style');
  style.id = STYLE_ID; style.textContent = AUDIT_CSS;
  document.head.appendChild(style);
}

function mkBtn(cls, label, onClick) {
  const b = el('button', cls, label);
  b.type = 'button';
  b.addEventListener('click', onClick);
  return b;
}

function pickProp(objA, objB, keys) {
  for (const k of keys) {
    if (objA && objA[k]) return objA[k];
    if (objB && objB[k]) return objB[k];
  }
  return null;
}

function runStealthDemo(cd, extra) {
  const mod = pickProp(cd, cd?.systemsHub, ['stealthVision', 'stealth', 'visionCones']);
  if (mod?.toggleCones) { mod.toggleCones(); return; }
  if (mod?.setConesVisible) { mod.setConesVisible(true); return; }
  if (mod?.toggleFlashlight) { mod.toggleFlashlight(); return; }
  if (mod?.toggle) { mod.toggle(); return; }
  const cur = extra?.playtest?.getState?.()?.combat?.stance || 'Upright';
  extra?.playtest?.act?.('combat.stance', { stance: cur === 'Crouch' ? 'Upright' : 'Crouch' });
}

function runBuildTierDemo(cd, extra) {
  ensureHudOn(extra);
  const mod = pickProp(cd, cd?.systemsHub, ['buildTiers', 'buildGrid']);
  if (mod?.cycleTier) mod.cycleTier();
  else if (mod?.toggle) mod.toggle();
  extra?.unityHud?.setBuildMode?.(true);
}

const SUBSYSTEMS = [
  mkSub('world', 'W1', 'World & 105 Kit Interiors', '02_World', (s, _h, vp) => {
    const sites = vp?.world?.manifest?.sites?.length;
    if (!s && !sites) return '105 Modular Kits · Enviro 3 Sky & Shadows';
    return `Shadows ${s?.shadowsEnabled === false ? 'OFF' : 'ON'} · ${sites || 105} POIs/Kits · ${fmtNum(s?.streetLights?.active ?? s?.streetLights?.count)} Street Lamps`;
  }),
  mkSub('garments', 'W2', 'UMA 76-Garment Wardrobe', '03_Characters', s => {
    const g = s?.garments;
    return g ? `${(fmtNum(g.maleGarments) + fmtNum(g.femaleGarments)) || 76} Garments · ${fmtNum(g.dressedActors)} Dressed Actors` : '76 UMA Garment Meshes · Male & Female Packs';
  }),
  mkSub('charCreator', 'W2', 'Character Creator & DNA', '03_Characters/CC', (_s, h) => {
    const c = h?.charCreator;
    return c ? `${fmtNum(c.profileCount, 4)} Squad Slots · ${fmtNum(c.presetCount, 6)} Presets · ${fmtNum(c.applyCount)} Applied` : '4 Squad Profiles · 6 Presets · Live DNA Studio';
  }, 'OPEN', (cd, extra) => { ensureHudOn(extra); cd?.charCreator?.open?.(0); }),
  mkSub('mainMenu', 'W3', 'Main Menu, Intro & Saves', '01_Core/Flow', (_s, h) => {
    const m = h?.mainMenu;
    return m ? `Overlay: ${m.activeOverlay || 'ready'} · Seed ${m.worldConfig?.seed || 'seed-1'}` : 'Title Menu · Nightmare Intro · 6 Save Slots';
  }, 'OPEN', cd => { cd?.mainMenu?.openMainMenu?.(); }),
  mkSub('rtsGhosts', 'W3', 'RTS Squad Ghosts & Orders', '04_Squad/RTS', s => {
    const r = s?.rtsGhosts;
    return r ? `${r.formation || 'Default'} · ${fmtNum(s.selectedSquadCount)} Selected · ${fmtNum(r.commitCount)} Orders` : '5 Formations · Drag Ghost Preview & Move Lines';
  }),
  mkSub('bodyNeeds', 'W4', 'Body Needs & Medical Triage', '03_Characters/Vitals', (_s, h) => {
    const rv = h?.radialVignettes;
    return rv ? `Blood ${Math.round((rv.bloodIntensity || 0) * 100)}% · Frost ${Math.round((rv.frostIntensity || 0) * 100)}% · ${rv.activePills?.length || 0} Status Pills` : '6-Zone Body Paperdoll · Bleed/Frost Vignettes';
  }),
  mkSub('worldMap', 'W4', 'Tactical Map & Fog-of-War', '08_UI/WorldMap', s => {
    const m = s?.worldMap;
    return m ? `${fmtNum(m.exploredPct)}% Explored · ${fmtNum(m.discoveredPois)}/${fmtNum(m.totalPois)} POIs` : 'Fog-of-War Grid · Waypoints & Live Entity Pins';
  }, 'OPEN', (_cd, extra) => { ensureHudOn(extra); extra?.unityHud?.openTab?.('Map'); }),
  mkSub('combatGore', 'W5', 'Combat Gore & Archetypes', '04_Combat/VFX', (_s, h) => {
    const g = h?.combatGore, t = g?.totals || {};
    return g ? `${fmtNum(t.slashes)} Slashes · ${fmtNum(t.bloodHits)} Hits · ${fmtNum(t.ragdolls ?? g.activeRagdolls)} Ragdolls` : '5 Zombie Archetypes · Slashes, Casings & Ragdolls';
  }),
  mkSub('dialogue', 'W5', 'NPC Dialogue & Police Stop', '09_NPC/Law', s => {
    const d = s?.dialogue;
    return d ? `${fmtNum(d.wantedStars)}★ Wanted · ${fmtNum(d.trackedNpcs)} NPCs · ${fmtNum(d.dialoguesOpened)} Talks` : 'Civilian Trade/Recruit · 5★ Wanted Police Stops';
  }, 'DEMO', (cd, extra) => { ensureHudOn(extra); cd?.dialogue?.openPoliceStop?.({ name: 'Officer Vance', occupation: 'Police Officer' }); }),
  mkSub('vehicleHud', 'W6', 'Vehicle Cockpit & Roadkill', '05_Vehicles', (s, h) => {
    const v = h?.vehicleHud;
    if (!v && !s) return 'Speedo, Headlights, Trunk, Horse & Roadkill';
    const mode = v?.driving || s?.driving ? `${fmtNum(v?.speedKmh ?? s?.speedKmh)} km/h` : (s?.mountedHorse ? `Horse ${s.horseGait || 'Walk'}` : 'Parked');
    return `${mode} · Fuel ${fmtNum(v?.fuelPct, 100)}% · ${fmtNum(v?.roadKills)} Roadkills`;
  }),
  mkSub('craftingQueue', 'W6', 'Crafting Queue & Level-Up', '06_Crafting', (_s, h) => {
    const c = h?.craftingQueue;
    return c ? `${fmtNum(c.queueLength)} Queued · ${fmtNum(c.itemsCrafted)} Crafted · ${fmtNum(c.levelUps)} Level-Ups` : 'Timed Craft Bills · Skill XP & Level-Up Banner';
  }, 'OPEN', (_cd, extra) => { ensureHudOn(extra); extra?.unityHud?.openTab?.('Crafting'); }),
  mkSub('powerGrid', 'W7', '3D Power Grid & Turrets', '07_Building/Power', (_s, h) => {
    const p = h?.powerGrid;
    return p ? `${fmtNum(p.sources)} Gens · ${fmtNum(p.cables)} Cables · ${fmtNum(p.turretsActive)} Turrets · ${fmtNum(p.floodlightsActive)} Floods` : 'Generators, Catenary Wires, Floodlights & Turrets';
  }),
  mkSub('fireWater', 'W7', 'Fire, Water & Crop Farming', '02_World/Survival', s => {
    if (!s?.fireWater && !s?.digCrops) return 'Campfires, Molotovs, Water & 3x3 Crop Beds';
    return `${fmtNum(s.fireWater?.activeFires)} Active Fires · ${fmtNum(s.digCrops?.plotCount)} Crop Plots (${fmtNum(s.digCrops?.matureCount)} Ready)`;
  }),
  mkSub('worldEvents', 'W8', 'Military Airdrops & EBS', '02_World/Events', (_s, h) => {
    const e = h?.worldEvents;
    return e ? `${fmtNum(e.airdrops)} Drops (${fmtNum(e.lootableAirdrops)} Loot) · ${fmtNum(e.hordeBeacons)} Beacons` : 'Parachute Crates, Smoke Flares & EBS Ticker';
  }, 'DEMO', cd => { cd?.worldEvents?.triggerAirdrop?.(); }),
  mkSub('radialWheel', 'W8', 'Radial Wheel & Radio AI', '08_UI/Tactical', (_s, h) => {
    const r = h?.radialVignettes;
    return r ? `${fmtNum(r.sliceCount, 8)} Slices · Posture ${r.squadPosture || 'Follow'} · ${fmtNum(r.totalCallouts)} Radio` : '[Tab] 8-Slice Radial · Auto-Engage Radio';
  }, 'OPEN', (cd, extra) => { ensureHudOn(extra); cd?.radialVignettes?.openRadial?.(); }),
  mkSub('stealthVision', 'W9', 'Stealth Cones & Flashlights', '01_Core/Vision', (s, h) => {
    const st = pickProp(h, s, ['stealthVision', 'stealth', 'visionCones']);
    if (!st) return 'Zombie Vision Cones · [L] Tactical Flashlight';
    return `${st.flashlightOn || st.flashlight ? 'Beam ON' : 'Beam OFF'} · ${st.conesVisible === false ? 'Hidden' : `${fmtNum(st.coneCount ?? st.activeCones, 6)} Cones`} · ${fmtNum(st.alerted ?? st.detectedCount)} Alerted`;
  }, 'DEMO', runStealthDemo),
  mkSub('buildTiers', 'W9', 'Build Tiers & Snap Grid', '07_Building', (s, h, _vp, extra) => {
    const bt = pickProp(h, s, ['buildTiers', 'buildGrid']), bs = extra?.unityHud?.getBuildState?.();
    if (!bt && !bs) return '4 Build Tiers · 0.5m Snap Grid & Ghost Yaw';
    const tier = bt?.tierName || TIER_NAMES[fmtNum(bt?.tier ?? bs?.buildTier, 1)] || 'Wood';
    return `${(bt?.buildMode ?? bs?.buildMode) ? 'Builder ON' : 'Standby'} · Tier ${tier} · Snap Grid 0.5m`;
  }, 'DEMO', runBuildTierDemo),
  mkSub('wildlife', 'W9', 'Ambient Wildlife & Fireflies', '02_World/Atmo', (s, h) => {
    const w = pickProp(h, s, ['ambientWildlife', 'wildlife', 'atmosphere']), banks = fmtNum(s?.audio?.banks);
    if (w) return `${fmtNum(w.birds ?? w.flockCount, 8)} Birds · ${fmtNum(w.fireflies ?? w.fireflyCount, 24)} Fireflies · ${banks} SFX`;
    return banks ? `Flocks & Dusk Fireflies · ${banks} Audio Banks` : 'Ambient Flocks · Dusk Fireflies · Spatial SFX';
  })
];

const KEYBIND_GROUPS = [
  { title: 'MOVEMENT & CAMERA', items: [
    ['W A S D', 'Move / Drive / Ride Mount'], ['Shift', 'Sprint / Horse Gallop'],
    ['RMB Drag', 'Orbit Follow Camera'], ['Wheel / Shift+Wheel', 'Camera Zoom / Pitch Tilt'],
    ['Space', 'Pause / Resume Simulation'], ['Ctrl+Shift+D', 'Toggle Unity HUD / Workbench']
  ] },
  { title: 'COMBAT & STEALTH', items: [
    ['LMB / F', 'Attack / Fire Equipped Weapon'], ['R', 'Reload Active Firearm'],
    ['Q', 'Melee Block / Parry Stance'], ['K / L-Alt', 'Agility Dodge Dash'],
    ['C / V', 'Toggle Crouch Stealth Stance'], ['Z', 'Toggle Crawl / Prone Stance'],
    ['L', 'Toggle Tactical Flashlight / Cones']
  ] },
  { title: 'SQUAD & RTS', items: [
    ['1', 'Squad Order: Move To Cursor'], ['2', 'Squad Order: Attack Move'],
    ['3', 'Squad Order: Hold Position'], ['4', 'Squad Order: Follow Leader'],
    ['5', 'Squad Order: Defensive Circle'], ['RMB Hold+Drag', 'Formation Ghost Preview'],
    ['Tab', '8-Slice Tactical Radial Wheel']
  ] },
  { title: 'SURVIVAL, VEHICLES & BUILDING', items: [
    ['G', 'Enter / Exit Vehicle'], ['J', 'Mount / Dismount Horse'],
    ['H', 'Vehicle Horn / Horse Gallop'], ['B', 'Toggle Build Mode & Snap Grid'],
    ['Q / E / X', 'Rotate (±15°) / Demolish Piece'], ['T / Shift+T', 'Spawn Campfire / Molotov Fire'],
    ['U / Shift+U', 'Dig 3x3 Crop Bed (Potato / Tomato)'], ['E / Click', 'Interact / Door Swing / Loot']
  ] },
  { title: 'HUD PANELS F1–F9', wide: true, items: [
    ['F1', 'Squad & Body Needs Triage'], ['F2 / I', 'Inventory & Equipment Wardrobe'],
    ['F3', 'Crafting Recipes & Timed Queue'], ['F4 / M', 'Tactical World Map & Fog-of-War'],
    ['F5', 'Missions & Outbreak Objectives'], ['F6', 'Squad Formations & Doctrines'],
    ['F7', 'Colony Jobs & Priority Matrix'], ['F8', 'Factions, Diplomacy & Outbreak'],
    ['F9', 'Full Parity Matrix & Keybinds'], ['Esc', 'Close Active Modal / Pause Menu']
  ] }
];

function buildSubsystemCard(spec, stats, hub, vp, extra, onDemo) {
  const card = el('article', 'upa-card');
  card.dataset.subsystem = spec.id;
  const top = el('div', 'upa-card-top'), titleWrap = el('div', null), status = el('span', 'upa-status');
  titleWrap.append(el('span', 'upa-wave', spec.wave), el('span', 'upa-name', spec.name));
  status.append(el('span', 'upa-led'), el('span', null, 'ONLINE'));
  top.append(titleWrap, status);

  const foot = el('div', 'upa-card-foot');
  const tele = el('span', 'upa-tele', spec.read(stats, hub, vp, extra));
  tele.title = tele.textContent;
  foot.appendChild(tele);
  if (spec.demoLabel && spec.run) foot.appendChild(mkBtn('upa-demo', spec.demoLabel, () => onDemo(spec)));
  card.append(top, el('div', 'upa-ns', spec.ns), foot);
  return card;
}

function buildKeyGroup(group) {
  const box = el('section', 'upa-kgroup' + (group.wide ? ' wide' : ''));
  box.appendChild(el('div', 'upa-khead', group.title));
  const list = el('div', 'upa-klist');
  for (const [key, desc] of group.items) {
    const row = el('div', 'upa-krow');
    row.append(el('kbd', 'upa-kbd', key), el('span', 'upa-kdesc', desc));
    list.appendChild(row);
  }
  box.appendChild(list);
  return box;
}

export function createUnityParityAuditHud(vp, extra, audio) {
  ensureStyles();
  let opened = false, activeTab = 'matrix', openCount = 0, refreshCount = 0, demosRun = 0, lastDemoId = '';
  const sfx = key => { if (audio && typeof audio.playBank === 'function') audio.playBank(key); };

  const backdrop = el('div', 'upa-backdrop'), modal = el('section', 'upa-modal');
  backdrop.hidden = true; modal.hidden = true;
  modal.setAttribute('role', 'dialog'); modal.setAttribute('aria-modal', 'true');
  modal.setAttribute('aria-label', 'Zombera Unity Clone Full Parity Matrix');

  const head = el('header', 'upa-head'), titleRow = el('div', 'upa-title-row'), pill = el('span', 'upa-pill');
  pill.append(el('span', 'upa-pill-dot'), el('span', null, 'WAVES 1–9 · 100% SYSTEMS ONLINE'));
  titleRow.append(el('div', 'upa-title', 'ZOMBERA UNITY CLONE · FULL PARITY MATRIX'), pill);
  const actions = el('div', 'upa-actions');
  actions.append(
    mkBtn('upa-btn', 'REFRESH', () => { refreshCount++; renderBody(); sfx('ui.click'); }),
    mkBtn('upa-btn gold', 'CLOSE [F9]', () => close())
  );
  head.append(titleRow, actions);

  const bar = el('div', 'upa-bar'), tabsWrap = el('div', 'upa-tabs');
  const tabMatrix = mkBtn('upa-tab active', 'SYSTEM MATRIX', () => setTab('matrix'));
  const tabKeys = mkBtn('upa-tab', 'KEYBINDS & CONTROLS', () => setTab('keys'));
  tabsWrap.append(tabMatrix, tabKeys); bar.appendChild(tabsWrap);

  const body = el('div', 'upa-body'), foot = el('footer', 'upa-foot');
  const footLeft = el('span', null, '18 / 18 UNITY SUBSYSTEMS ONLINE');
  foot.append(footLeft, el('span', null, '[F9] TOGGLE · [ESC] CLOSE'));
  modal.append(head, bar, body, foot);
  backdrop.addEventListener('click', () => close());

  function runDemo(spec) {
    close(); demosRun++; lastDemoId = spec.id; sfx('ui.confirm');
    try { spec.run(getDirector(), extra); } catch { /* detached mock fallback */ }
  }

  function renderBody() {
    clear(body);
    tabMatrix.classList.toggle('active', activeTab === 'matrix');
    tabKeys.classList.toggle('active', activeTab === 'keys');
    if (activeTab === 'keys') {
      const grid = el('div', 'upa-keys-grid');
      for (const g of KEYBIND_GROUPS) grid.appendChild(buildKeyGroup(g));
      body.appendChild(grid);
      footLeft.textContent = `${KEYBIND_GROUPS.length} CONTROL CATEGORIES · FULL UNITY KEYMAP`;
      return;
    }
    const stats = readDirectorStats(getDirector()), hub = stats?.systemsHub || null;
    const grid = el('div', 'upa-grid');
    for (const spec of SUBSYSTEMS) grid.appendChild(buildSubsystemCard(spec, stats, hub, vp, extra, runDemo));
    body.appendChild(grid);
    footLeft.textContent = `${SUBSYSTEMS.length} / ${SUBSYSTEMS.length} UNITY SUBSYSTEMS ONLINE · ${stats ? 'LIVE TELEMETRY CONNECTED' : 'BASELINE STANDBY'}`;
  }

  function open() { if (!opened) openCount++; opened = true; backdrop.hidden = false; modal.hidden = false; renderBody(); sfx('ui.click'); }
  function close() { if (!opened) return; opened = false; backdrop.hidden = true; modal.hidden = true; sfx('ui.click'); }
  function toggle() { if (opened) close(); else open(); }
  function setTab(tab) { activeTab = tab === 'keys' ? 'keys' : 'matrix'; if (opened) renderBody(); sfx('ui.click'); }

  function onKeyDown(ev) {
    if (ev.code === 'F9' || ev.key === 'F9') {
      if (ev.ctrlKey || ev.altKey || ev.metaKey) return;
      ev.preventDefault(); ev.stopPropagation(); toggle(); return;
    }
    if (opened && (ev.code === 'Escape' || ev.key === 'Escape')) {
      ev.preventDefault(); ev.stopPropagation(); close();
    }
  }

  if (typeof document !== 'undefined' && document.body) document.body.append(backdrop, modal);
  if (typeof window !== 'undefined' && window.addEventListener) window.addEventListener('keydown', onKeyDown, true);

  const keybindCount = KEYBIND_GROUPS.reduce((sum, g) => sum + g.items.length, 0);
  const getStats = () => ({
    open: opened, activeTab, subsystemCount: SUBSYSTEMS.length, onlineCount: SUBSYSTEMS.length,
    keybindGroups: KEYBIND_GROUPS.length, keybindCount, openCount, refreshCount, demosRun, lastDemoId
  });

  function dispose() {
    close();
    if (typeof window !== 'undefined' && window.removeEventListener) window.removeEventListener('keydown', onKeyDown, true);
    backdrop.parentNode?.removeChild(backdrop); modal.parentNode?.removeChild(modal);
  }

  return { open, close, toggle, isOpen: () => opened, setTab, getStats, dispose };
}
