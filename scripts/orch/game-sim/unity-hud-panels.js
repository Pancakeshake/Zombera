/* unity-hud-panels.js - Official Crimson Containment secondary full-bleed panels:
   F4 MapPanel, F5 MissionsPanel, F6 FormationsPanel (inline Crimson SVG icons),
   F7 JobsPanel, F8 FactionsPanel. Zero legacy amber borders or raster sprites. */

import { el } from './unity-hud-chrome.js';
import { crimsonIconEl } from './unity-crimson-icons.js';

const FORMATION_CARDS = [
  ['DefaultMovement', 'DEF', 'form-def', 'Balanced 2-rank patrol grid with clean firing lanes.'],
  ['Line', 'SPR', 'form-spr', 'Wide firing line maximizing crossfire and area coverage.'],
  ['Wedge', 'WDG', 'form-wdg', 'Spearhead assault V-formation led by the squad leader.'],
  ['DefensiveCircle', 'CIR', 'form-cir', '360-degree perimeter defense against horde surrounds.'],
  ['SpearWall', 'SPW', 'form-spw', 'Tight melee front rank backed by ranged shooters.']
];

export function renderUnitySecondaryTab(host, tabId, pCtx) {
  if (tabId === 'Map') return renderMapPanel(host, pCtx);
  if (tabId === 'Missions') return renderMissionsPanel(host, pCtx);
  if (tabId === 'Formations') return renderFormationsPanel(host, pCtx);
  if (tabId === 'Jobs') return renderJobsPanel(host, pCtx);
  if (tabId === 'Factions') return renderFactionsPanel(host, pCtx);
}

/* ── F4 MAP PANEL ───────────────────────────────────────────────────────── */
function renderMapPanel(host, pCtx) {
  if (pCtx && pCtx.worldMap && typeof pCtx.worldMap.renderMapTab === 'function') {
    return pCtx.worldMap.renderMapTab(host, pCtx);
  }
  const { frame, onMapClick } = pCtx;
  const wrap = el('div', 'uh-surface zc-map-wrap');

  const top = el('div', 'uh-inv-ctrl');
  const px = frame ? Math.round(frame.playerX || 0) : 0;
  const pz = frame ? Math.round(frame.playerZ || 0) : 0;
  top.append(
    el('strong', null, `SECTOR TACTICAL ATLAS · PLAYER (${px}, ${pz})`),
    el('span', 'uh-btile-sub', 'Click anywhere on the atlas to issue a waypoint order')
  );
  wrap.appendChild(top);

  const canvas = el('canvas', 'zc-map-canvas');
  canvas.width = 1280;
  canvas.height = 560;

  const ctx = canvas.getContext('2d');
  const cx = frame ? (frame.playerX || 0) : 0;
  const cz = frame ? (frame.playerZ || 0) : 0;
  const range = 220;

  ctx.strokeStyle = 'rgba(255, 255, 255, 0.08)';
  for (let i = 0; i <= 16; i++) {
    const gx = (i / 16) * canvas.width;
    ctx.beginPath(); ctx.moveTo(gx, 0); ctx.lineTo(gx, canvas.height); ctx.stroke();
  }
  for (let j = 0; j <= 8; j++) {
    const gy = (j / 8) * canvas.height;
    ctx.beginPath(); ctx.moveTo(0, gy); ctx.lineTo(canvas.width, gy); ctx.stroke();
  }

  const toScreen = (wx, wz) => [
    canvas.width * 0.5 + ((wx - cx) / range) * (canvas.height * 0.45),
    canvas.height * 0.5 - ((wz - cz) / range) * (canvas.height * 0.45)
  ];

  const drawDots = (arr, color, r) => {
    ctx.fillStyle = color;
    for (const item of (arr || [])) {
      const [sx, sy] = toScreen(item.x, item.z);
      ctx.beginPath(); ctx.arc(sx, sy, r, 0, Math.PI * 2); ctx.fill();
    }
  };
  if (frame) {
    drawDots(frame.vehicles, '#4EA8DE', 4);
    drawDots(frame.pedestrians, '#A5A29C', 3);
    drawDots(frame.zombies, '#D92B3A', 4);
    drawDots(frame.squad, '#39A869', 5);
  }
  ctx.fillStyle = '#F7F5EE';
  ctx.beginPath(); ctx.arc(canvas.width * 0.5, canvas.height * 0.5, 6, 0, Math.PI * 2); ctx.fill();

  canvas.addEventListener('click', ev => {
    const rect = canvas.getBoundingClientRect();
    const u = (ev.clientX - rect.left) / rect.width;
    const v = (ev.clientY - rect.top) / rect.height;
    const wx = cx + ((u * canvas.width - canvas.width * 0.5) / (canvas.height * 0.45)) * range;
    const wz = cz - ((v * canvas.height - canvas.height * 0.5) / (canvas.height * 0.45)) * range;
    onMapClick(wx, wz);
  });

  wrap.appendChild(canvas);
  host.appendChild(wrap);
}

/* ── F5 MISSIONS & STAGE OBJECTIVES PANEL ───────────────────────────────── */
function renderMissionsPanel(host, pCtx) {
  if (pCtx && pCtx.factionsOutbreakCtrl && typeof pCtx.factionsOutbreakCtrl.renderMissionsAndOutbreakTab === 'function') {
    return pCtx.factionsOutbreakCtrl.renderMissionsAndOutbreakTab(host, pCtx);
  }
  const { frame, state, setScenario } = pCtx;
  const wrap = el('div', 'uh-surface uh-scroll');
  wrap.style.flex = '1 1 auto';
  const day = frame ? frame.dayNumber : 1;
  const zCount = frame && frame.zombies ? frame.zombies.length : 0;
  const built = (state && state.building && state.building.pieceCount) || 0;

  const missions = [
    ['HOLD THE CONTAINMENT SECTOR', `Day ${day} active · Clear nearby infected (${zCount} tracked in district).`, 'ACTIVE'],
    ['FORTIFY SAFEHOUSE', `Placed structures: ${built}. Press [B] to enter Build Mode and reinforce defenses.`, built > 0 ? 'IN PROGRESS' : 'OPEN'],
    ['EQUIP & SUPPLY SQUAD', 'Open F2 Inventory & F3 Crafting to outfit squadmates with firearms and armor.', 'ACTIVE']
  ];
  for (const [title, desc, status] of missions) {
    const card = el('div', 'uh-surface zc-mission-card');
    const top = el('div', 'uh-stat-row');
    top.append(el('strong', null, title), el('span', 'uh-stat-val', status));
    card.append(top, el('div', 'uh-set-cat-sub', desc));
    wrap.appendChild(card);
  }

  wrap.appendChild(el('div', 'uh-sec-title', 'WORLD STAGE JUMP (PLAYTEST)'));
  const scBar = el('div', 'uh-inv-ctrl');
  for (const [id, lbl] of [['day1', 'Day 1 Calm'], ['rush', '08:00 Rush'], ['night', '02:00 Night'], ['outbreak3', 'Stage II · D3'], ['overrun', 'Stage IV · D7']]) {
    const b = el('button', 'uh-btn', lbl); b.type = 'button';
    b.addEventListener('click', () => setScenario(id));
    scBar.appendChild(b);
  }
  wrap.appendChild(scBar);
  host.appendChild(wrap);
}

/* ── F6 FORMATIONS PANEL ────────────────────────────────────────────────── */
function renderFormationsPanel(host, pCtx) {
  const { issueSquadOrder, ui } = pCtx;
  const grid = el('div', 'uh-surface uh-scroll zc-formations-grid');

  for (const [fKey, code, iconName, desc] of FORMATION_CARDS) {
    const active = ui.activeFormation === fKey;
    const card = el('div', 'uh-surface zc-formation-card' + (active ? ' zc-formation-card--active' : ''));
    const row = el('div', 'uh-inv-ctrl');
    const iconBox = el('div', 'zc-formation-iconbox');
    iconBox.appendChild(crimsonIconEl(iconName, 'zc-icon zc-icon--lg' + (active ? ' zc-icon--crimson' : ' zc-icon--bone')));
    row.append(iconBox, el('div', 'uh-sec-title', `${code} · ${fKey.toUpperCase()}`));
    card.append(row, el('p', 'uh-set-cat-sub', desc));
    const btn = el('button', active ? 'uh-btn green' : 'uh-btn gold', active ? 'ACTIVE FORMATION' : 'APPLY FORMATION');
    btn.type = 'button';
    btn.addEventListener('click', () => issueSquadOrder('Follow', fKey));
    card.appendChild(btn);
    grid.appendChild(card);
  }
  host.appendChild(grid);
}

/* ── F7 JOBS PRIORITY MATRIX & 24H SCHEDULE PANEL ───────────────────────── */
function renderJobsPanel(host, pCtx) {
  if (pCtx && pCtx.jobsCtrl && typeof pCtx.jobsCtrl.renderJobsTab === 'function') {
    return pCtx.jobsCtrl.renderJobsTab(host, pCtx);
  }
  const { state, act } = pCtx;
  const farm = (state && state.farming) || {};
  const pwr = (state && state.power) || {};
  const jobs = (state && state.jobs) || {};
  const wrap = el('div', 'uh-surface uh-scroll');
  wrap.style.flex = '1 1 auto';

  wrap.appendChild(el('div', 'uh-sec-title', 'SQUAD WORK PRIORITIES & BASE SYSTEMS'));
  const rows = [
    ['FARMING PLOTS', `${farm.plotCount ?? 0} plots (${farm.matureCount ?? 0} mature)`, 'PLANT POTATO', 'farm.plant', { cropId: 'potato' }],
    ['IRRIGATION', 'Water all plots & advance crop growth cycle', 'WATER + GROW', 'farm.water', {}],
    ['HARVESTING', 'Collect mature crops and seeds into inventory', 'HARVEST ALL', 'farm.harvest', {}],
    ['POWER GRID', `${pwr.supplyWatts ?? 0}W supply / ${pwr.demandWatts ?? 0}W demand (${pwr.status || 'Offline'})`, '+ GENERATOR', 'power.add_source', { kind: 'generator' }],
    ['LANDSCAPING / DIGGING', `Active jobs: ${jobs.activeCount ?? 0} · Completed: ${jobs.completedCount ?? 0}`, 'DIG TRENCH', 'jobs.enqueue', { kind: 'dig' }]
  ];
  for (const [name, info, btnLbl, action, args] of rows) {
    const r = el('div', 'uh-stat-row');
    r.style.marginBottom = '6px';
    const left = el('div');
    left.append(el('strong', null, name), el('div', 'uh-btile-sub', info));
    const b = el('button', 'uh-btn gold', btnLbl); b.type = 'button';
    b.addEventListener('click', () => act(action, args));
    r.append(left, b);
    wrap.appendChild(r);
  }
  host.appendChild(wrap);
}

/* ── F8 FACTIONS DIPLOMATIC DOSSIER PANEL ───────────────────────────────── */
function renderFactionsPanel(host, pCtx) {
  if (pCtx && pCtx.factionsOutbreakCtrl && typeof pCtx.factionsOutbreakCtrl.renderFactionsTab === 'function') {
    return pCtx.factionsOutbreakCtrl.renderFactionsTab(host, pCtx);
  }
  const { state, act } = pCtx;
  const f = (state && state.factions) || {};
  const w = (state && state.wanted) || {};
  const inv = (state && state.inventory) || {};
  const wrap = el('div', 'uh-surface uh-scroll');
  wrap.style.flex = '1 1 auto';

  wrap.appendChild(el('div', 'uh-sec-title', `FACTIONS & STANDING · CASH $${inv.cash ?? 0}`));
  const list = f.standings || [
    { factionId: 'survivor_coalition', name: 'Ironhaven Coalition', standing: 35, rank: 'Friendly' },
    { factionId: 'metro_police', name: 'Government Patrol', standing: 10, rank: 'Neutral' },
    { factionId: 'raider_syndicate', name: 'Bandit Syndicate', standing: -60, rank: 'Hostile' }
  ];
  for (const fac of list) {
    const r = el('div', 'uh-stat-row');
    r.style.marginBottom = '6px';
    r.append(
      el('strong', null, `${fac.name || fac.factionId} (${fac.rank || 'Neutral'})`),
      el('span', 'uh-stat-val', String(fac.standing ?? 0))
    );
    wrap.appendChild(r);
  }

  const bar = el('div', 'uh-inv-ctrl');
  bar.style.marginTop = '12px';
  for (const [lbl, action, args] of [
    ['CLEAR INFECTED (+STANDING)', 'factions.event', { eventKind: 'ZombiesCleared' }],
    ['BUY AMMO ($40)', 'economy.trade', { buy: true, itemId: 'ammo_9mm', qty: 20 }],
    ['TEST CRIME (+WANTED)', 'wanted.crime', { crime: 'VehicleTheft' }],
    ['CLEAR WANTED', 'wanted.clear', {}]
  ]) {
    const b = el('button', 'uh-btn', lbl); b.type = 'button';
    b.addEventListener('click', () => act(action, args));
    bar.appendChild(b);
  }
  wrap.append(bar, el('div', 'uh-set-cat-sub', `Wanted Status: ${w.stars ?? 0} Stars · ${w.phase || 'Clear'} · Presence ${w.policePresence || 'None'}`));
  host.appendChild(wrap);
}
