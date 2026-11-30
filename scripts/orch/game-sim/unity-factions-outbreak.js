/* unity-factions-outbreak.js - Port of Unity Zombera FactionsTabController.cs (F8)
   and OutbreakGate.Progress.cs (continuous outbreak progress, regional telemetry,
   F5 MISSIONS, and HUD outbreak status indicator). Pure DOM via textContent. */
const STYLE_ID = 'uh-factions-outbreak-style';

const OUTBREAK_STAGES = Object.freeze([
  { max: 0.15, stage: 'PRE-OUTBREAK', color: '#34d399', patrols: 'Routine patrols active', supplies: 'Normal market stock', priceMult: 1.0 },
  { max: 0.40, stage: 'CONTAINMENT BREACH', color: '#fbbf24', patrols: 'Checkpoints reinforced', supplies: 'Ammo & medkits tightening', priceMult: 1.15 },
  { max: 0.68, stage: 'WIDE SPREAD', color: '#f97316', patrols: 'Perimeter fallback orders', supplies: 'Depot rationing active', priceMult: 1.35 },
  { max: 0.90, stage: 'COLLAPSE', color: '#ef4444', patrols: 'Scattered defense pockets', supplies: 'Severe regional shortages', priceMult: 1.65 },
  { max: Infinity, stage: 'OVERRUN', color: '#dc2626', patrols: 'Bunker lockdown only', supplies: 'Emergency barter only', priceMult: 2.0 }
]);

const DEFAULT_FACTIONS = Object.freeze([
  ['survivor_coalition', 'Survivor Coalition', 'Civic', '#4d8c4a', 35, true, 'Riverside Town & Civic Shelters',
    'Neighborhood defense councils coordinating barricades, radio relays, and shelter food caches.',
    'Joint zombie sweeps, shelter trade, civilian recruit leads', 'Maintains VHF repeaters and shared ration lockers. High standing unlocks priority supplies.'],
  ['metro_police', 'Metro Police', 'Law Enforcement', '#3b82f6', 10, true, 'City 1 Precincts & Highway Cordons',
    'Remaining municipal officers holding armories and traffic checkpoints under martial directives.',
    'Wanted clearance, 9mm requisitions, anti-raider bounties', 'Tracks vehicle theft and armed crimes tightly. Cordon coverage thins rapidly as outbreak surges.'],
  ['raider_syndicate', 'Raider Syndicate', 'Outlaw', '#dc2626', -60, true, 'Industrial Depot & Rail Yards',
    'Opportunistic salvage gangs seizing fuel depots and ambushing convoys along industrial corridors.',
    'Black-market barter (Neutral+), highway ambush risk', 'Hostile on sight below -20 standing. Exploits Wide Spread chaos to raid abandoned checkpoints.'],
  ['rural_homesteaders', 'Rural Homesteaders', 'Agricultural', '#ca8a04', 25, true, 'Rural Farms & Grain Silos',
    'Fortified farming families defending wells, barns, and crop plots sustaining regional food output.',
    'Seed & food barter, perimeter defense contracts, safe staging', 'Lower initial urban exposure, though wandering hordes drift down county roads after Day 3.'],
  ['red_cross_medics', 'Red Cross Medics', 'Medical', '#10b981', 65, true, 'St. Jude Field Clinic & Triage Posts',
    'Paramedics and trauma volunteers running quarantine triage and mobile medkit drops.',
    'Priority medkit trade, trauma stabilization, escort missions', 'Allied humanitarian network granting discounted trauma kits when triage corridors are cleared.'],
  ['military_remnant', 'Military Remnant', 'Military', '#64748b', 0, false, 'Outer Quarantine Perimeter (Unverified)',
    'Fragmented National Guard detachments operating under sealed evacuation orders on encrypted nets.',
    'Heavy ordnance requisitions once field contact is established', 'Encrypted beacons detected near outer quarantine gates. Assist patrols to verify standing.']
].map(([factionId, name, category, color, standing, discovered, region, lore, interactions, intel]) =>
  Object.freeze({ factionId, name, category, color, standing, discovered, region, lore, interactions, intel })
));

const DEFAULT_SETTLEMENTS = Object.freeze([
  { name: 'City 1', kind: 'City', weight: 1.18 }, { name: 'Riverside Town', kind: 'Town', weight: 0.96 },
  { name: 'Industrial Depot', kind: 'Industrial', weight: 1.08 }, { name: 'Rural Farms', kind: 'Rural', weight: 0.72 }
]);
const SCENARIO_BUTTONS = Object.freeze([
  ['day1', 'Day 1 Calm'], ['rush', '08:00 Rush'], ['night', '02:00 Night'], ['outbreak3', 'Outbreak D3'], ['overrun', 'Overrun D7']
]);

const CSS_RULES = [
  '.uh-fo-root{flex:1 1 auto;min-height:0;display:flex;flex-direction:column;gap:8px;color:#ede6c8;}',
  '.uh-fo-cols{flex:1 1 auto;min-height:0;display:grid;grid-template-columns:240px minmax(0,1fr) 260px;gap:8px;}@media (max-width:980px){.uh-fo-cols{grid-template-columns:200px minmax(0,1fr);}}',
  '.uh-fo-col{background:rgba(28,28,26,.96);border:1px solid rgba(242,185,56,.26);border-radius:4px;padding:10px;display:flex;flex-direction:column;gap:8px;min-height:0;overflow:auto;}.uh-fo-col.mid{background:rgba(21,21,19,.98);}',
  '.uh-fo-hdr{font-size:13px;font-weight:800;letter-spacing:.08em;color:#f2d48c;border-bottom:1px solid rgba(242,185,56,.22);padding-bottom:6px;}.uh-fo-list{display:flex;flex-direction:column;gap:6px;overflow:auto;min-height:0;}',
  '.uh-fo-row{position:relative;display:flex;align-items:center;gap:8px;width:100%;text-align:left;padding:8px 8px 8px 14px;border:1px solid rgba(242,185,56,.18);border-radius:3px;background:rgba(46,46,42,.95);color:#ede6c8;cursor:pointer;}',
  '.uh-fo-row:hover{border-color:rgba(242,185,56,.5);background:rgba(58,60,50,.96);}.uh-fo-row.sel{background:rgba(76,87,61,.96);border-color:#f2b938;}.uh-fo-swatch{position:absolute;left:4px;top:5px;bottom:5px;width:5px;border-radius:2px;}',
  '.uh-fo-row-meta{flex:1 1 auto;min-width:0;display:flex;flex-direction:column;gap:2px;}.uh-fo-row-name{font-size:12px;font-weight:700;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;}.uh-fo-row-sub{font-size:10px;color:#aba694;}',
  '.uh-fo-badge{font-size:10px;font-weight:800;letter-spacing:.05em;padding:2px 6px;border-radius:3px;border:1px solid currentColor;text-transform:uppercase;white-space:nowrap;}.uh-fo-title-row{display:flex;align-items:center;justify-content:space-between;gap:8px;flex-wrap:wrap;}',
  '.uh-fo-title{font-size:19px;font-weight:800;color:#f5efd8;}.uh-fo-cat{font-size:11px;letter-spacing:.08em;text-transform:uppercase;color:#aba694;}.uh-fo-bar{height:12px;border-radius:3px;background:rgba(46,46,43,.95);border:1px solid rgba(255,255,255,.1);overflow:hidden;}',
  '.uh-fo-bar-fill{height:100%;transition:width .2s ease;}.uh-fo-note{font-size:12px;line-height:1.45;color:#cfc9b4;}.uh-fo-kv{display:flex;justify-content:space-between;gap:8px;font-size:11px;padding:4px 0;border-bottom:1px solid rgba(255,255,255,.06);}',
  '.uh-fo-kv-k{color:#aba694;}.uh-fo-kv-v{color:#f5efd8;font-weight:600;text-align:right;}.uh-fo-acts{display:flex;flex-wrap:wrap;gap:6px;margin-top:4px;}.uh-fo-footer{background:rgba(16,16,14,.98);border:1px solid rgba(242,185,56,.24);border-radius:4px;padding:8px 12px;font-size:12px;color:#cfc9b4;}',
  '.uh-fo-banner{background:rgba(18,20,24,.96);border:1px solid rgba(242,185,56,.32);border-radius:4px;padding:10px 12px;display:flex;flex-direction:column;gap:8px;}.uh-fo-grid{display:grid;grid-template-columns:repeat(auto-fill,minmax(185px,1fr));gap:8px;}',
  '.uh-fo-card{background:rgba(24,25,28,.94);border:1px solid rgba(242,185,56,.2);border-radius:4px;padding:8px 10px;display:flex;flex-direction:column;gap:5px;}',
  '.uh-fo-hud-pill{display:inline-flex;align-items:center;gap:6px;padding:4px 10px;border-radius:4px;background:rgba(10,12,16,.88);border:1px solid rgba(242,185,56,.38);font-size:11px;font-weight:700;color:#ede6c8;}.uh-fo-dot{width:7px;height:7px;border-radius:50%;flex:0 0 auto;}'
].join('');

const clamp = (v, lo, hi) => (v < lo ? lo : v > hi ? hi : v);
const clamp01 = v => clamp(Number.isFinite(v) ? v : 0, 0, 1);
const clearNode = node => { while (node && node.firstChild) node.removeChild(node.firstChild); };
function el(tag, cls, txt) {
  const n = document.createElement(tag);
  if (cls) n.className = cls;
  if (txt !== undefined && txt !== null) n.textContent = String(txt);
  return n;
}
function ensureStyle() {
  if (typeof document === 'undefined' || !document.head || document.getElementById(STYLE_ID)) return;
  const st = document.createElement('style');
  st.id = STYLE_ID; st.textContent = CSS_RULES;
  document.head.appendChild(st);
}
function formatClock(hour) {
  const h = clamp(Number.isFinite(Number(hour)) ? Number(hour) : 8.5, 0, 23.99);
  return `${String(Math.floor(h) % 24).padStart(2, '0')}:${String(Math.floor((h - Math.floor(h)) * 60)).padStart(2, '0')}`;
}

export function resolveOutbreakProgress(day = 1, hourOfDay = 0, startDay = 1, rampDays = 7) {
  const d = Number.isFinite(Number(day)) ? Number(day) : 1;
  const h = Number.isFinite(Number(hourOfDay)) ? Number(hourOfDay) : 0;
  const s = Math.max(1, Number.isFinite(Number(startDay)) ? Number(startDay) : 1);
  const r = Math.max(1, Number.isFinite(Number(rampDays)) ? Number(rampDays) : 7);
  const dayFrac = clamp01(h / 24);
  const progress01 = d < s ? 0 : clamp01(((d - s) + dayFrac) / Math.max(1, r));
  const meta = OUTBREAK_STAGES.find(item => progress01 < item.max) || OUTBREAK_STAGES[OUTBREAK_STAGES.length - 1];
  const unityPhase = progress01 <= 0 ? 'Dormant' : progress01 < 0.5 ? 'Incipient' : progress01 < 1 ? 'Escalating' : 'Saturated';
  return {
    day: d, hourOfDay: clamp(h, 0, 24), startDay: s, rampDays: r, dayFrac,
    progress01, progressPct: Math.round(progress01 * 100), stageIndex: OUTBREAK_STAGES.indexOf(meta),
    stage: meta.stage, label: meta.stage, color: meta.color,
    spawnMultiplier: Number((1 + progress01 * 3).toFixed(2)),
    patrols: meta.patrols, supplies: meta.supplies, priceMult: meta.priceMult, unityPhase
  };
}

function extractOutbreakParams(frame, state) {
  const env = typeof window !== 'undefined' && window.__GAME_SIM__?.envBridge?.enviro?.getState?.();
  const day = frame?.dayNumber ?? state?.world?.dayNumber ?? state?.time?.day ?? 1;
  const hour = (env && typeof env.hour === 'number') ? env.hour : (frame?.timeOfDayHours ?? frame?.hourOfDay ?? frame?.hour ?? state?.time?.hour ?? 8.5);
  return { day, hour, startDay: state?.outbreak?.startDay ?? frame?.outbreakStartDay ?? 1, rampDays: state?.outbreak?.rampDays ?? frame?.outbreakRampDays ?? 7 };
}
function classifyStanding(standing, discovered) {
  if (discovered === false) return { label: 'Unknown', color: '#939aa6', discount: 1.0 };
  const v = Number(standing) || 0;
  if (v >= 60) return { label: 'Allied', color: '#34d399', discount: 0.85 };
  if (v >= 20) return { label: 'Friendly', color: '#86efac', discount: 0.95 };
  if (v >= -20) return { label: 'Neutral', color: '#fbbf24', discount: 1.0 };
  return { label: 'Hostile', color: '#ef4444', discount: 1.25 };
}
function resolveTradeTier(badge) {
  if (badge.label === 'Allied') return { tier: 'Tier III · Allied', note: 'Full armory & trauma stock (-15% standing discount).' };
  if (badge.label === 'Friendly') return { tier: 'Tier II · Friendly', note: 'Ammo, medkits & camp supplies unlocked (-5% discount).' };
  if (badge.label === 'Neutral') return { tier: 'Tier I · Standard', note: 'Basic barter open at standard outbreak market rates.' };
  if (badge.label === 'Hostile') return { tier: 'Locked · Embargo', note: 'Hostile patrols refuse trade. Clear zombies to rebuild standing.' };
  return { tier: 'Unverified', note: 'Establish field contact to unlock diplomatic trade tiers.' };
}

function mergeFactions(state) {
  const live = Array.isArray(state?.factions?.standings) ? state.factions.standings : [];
  const byKey = new Map();
  for (const item of live) {
    if (!item) continue;
    const k = String(item.factionId || item.id || item.name || '').toLowerCase();
    if (k) byKey.set(k, item);
  }
  const merged = DEFAULT_FACTIONS.map(base => {
    const hit = byKey.get(base.factionId) || byKey.get(base.name.toLowerCase());
    if (!hit) return { ...base };
    byKey.delete(base.factionId); byKey.delete(base.name.toLowerCase());
    return {
      ...base, name: hit.name || base.name, standing: clamp(Number(hit.standing ?? base.standing) || 0, -100, 100),
      discovered: hit.discovered !== undefined ? Boolean(hit.discovered) : hit.rank !== 'Unknown',
      region: hit.region || base.region, interactions: hit.lastInteraction || base.interactions
    };
  });
  for (const extra of byKey.values()) {
    merged.push({
      factionId: extra.factionId || String(extra.name || 'faction').toLowerCase().replace(/\s+/g, '_'),
      name: extra.name || extra.factionId || 'Unknown Faction', category: extra.category || 'Civic',
      color: extra.color || '#94a3b8', standing: clamp(Number(extra.standing ?? 0) || 0, -100, 100),
      discovered: extra.discovered !== false && extra.rank !== 'Unknown', region: extra.region || 'Contested Sector',
      lore: extra.description || 'Regional survivor group.', interactions: 'Diplomacy & local barter', intel: 'Field contact recorded in live ledger.'
    });
  }
  return merged;
}
function summarizeFactions(list) {
  let discovered = 0, hostile = 0, allied = 0, unknown = 0;
  for (const f of list) {
    if (f.discovered === false) { unknown++; continue; }
    discovered++;
    if (f.standing < -20) hostile++; else if (f.standing >= 60) allied++;
  }
  return { discovered, hostile, allied, unknown };
}

function makeBadge(text, color) { const b = el('span', 'uh-fo-badge', text); b.style.color = color; return b; }
function makeKvRow(label, value) { const r = el('div', 'uh-fo-kv'); r.append(el('span', 'uh-fo-kv-k', label), el('span', 'uh-fo-kv-v', value)); return r; }
function makeProgressBar(pct, color, role) {
  const track = el('div', 'uh-fo-bar'), fill = el('div', 'uh-fo-bar-fill');
  if (role) fill.dataset.role = role;
  fill.style.width = `${clamp(Math.round(pct), 0, 100)}%`; fill.style.background = color;
  track.appendChild(fill);
  return track;
}
function buildFactionRow(fac, selected, onSelect) {
  const badge = classifyStanding(fac.standing, fac.discovered), btn = el('button', 'uh-fo-row' + (selected ? ' sel' : ''));
  btn.type = 'button';
  const swatch = el('span', 'uh-fo-swatch'); swatch.style.background = fac.color;
  const meta = el('span', 'uh-fo-row-meta');
  meta.append(el('span', 'uh-fo-row-name', fac.name), el('span', 'uh-fo-row-sub', fac.category));
  btn.append(swatch, meta, makeBadge(badge.label, badge.color));
  btn.addEventListener('click', onSelect);
  return btn;
}

function buildDetailColumn(sel, state, act) {
  const col = el('div', 'uh-fo-col mid'), badge = classifyStanding(sel.standing, sel.discovered), head = el('div', 'uh-fo-title-row');
  head.append(el('div', 'uh-fo-title', sel.name), makeBadge(badge.label, badge.color));
  const fillPct = sel.discovered ? ((clamp(sel.standing, -100, 100) + 100) / 2) : 0;
  const standingTxt = sel.discovered ? `Standing: ${sel.standing > 0 ? '+' : ''}${sel.standing} (-100 .. +100)` : 'Standing: Unknown (-100 .. +100)';
  col.append(head, el('div', 'uh-fo-cat', sel.category), makeProgressBar(fillPct, badge.color, 'standing-bar-fill'),
    el('div', 'uh-fo-row-sub', standingTxt), el('div', 'uh-fo-note', sel.lore),
    makeKvRow('Controlled Region', sel.region), makeKvRow('Available Interactions', sel.interactions));
  const actions = [
    ['ASSIST / CLEAR ZOMBIES (+STANDING)', 'factions.event', { eventKind: 'ZombiesCleared', factionId: sel.factionId }, 'gold'],
    ['TRADE AMMO ($40)', 'economy.trade', { buy: true, itemId: 'ammo_9mm', qty: 20 }, ''],
    ['TRADE MEDKIT ($35)', 'economy.trade', { buy: true, itemId: 'medkit', qty: 1 }, 'green'],
    ['REPORT CRIME (+WANTED)', 'wanted.crime', { crime: 'VehicleTheft' }, ''],
    ['CLEAR WANTED', 'wanted.clear', {}, '']
  ];
  const bar = el('div', 'uh-fo-acts');
  for (const [label, cmd, args, tone] of actions) {
    const b = el('button', tone ? `uh-btn ${tone}` : 'uh-btn', label); b.type = 'button';
    b.addEventListener('click', () => { if (typeof act === 'function') act(cmd, args); });
    bar.appendChild(b);
  }
  const w = state?.wanted || {};
  col.append(bar, el('div', 'uh-fo-row-sub', `Wanted Status: ${w.stars ?? 0} Stars · ${w.phase || 'Clear'} · Police ${w.policePresence || 'None'}`));
  return col;
}
function buildIntelColumn(sel, outbreak) {
  const col = el('div', 'uh-fo-col'), badge = classifyStanding(sel.standing, sel.discovered), tier = resolveTradeTier(badge);
  const stageRow = el('div', 'uh-fo-title-row');
  stageRow.append(el('span', 'uh-fo-row-sub', 'OUTBREAK STAGE'), makeBadge(`${outbreak.stage} ${outbreak.progressPct}%`, outbreak.color));
  col.append(el('div', 'uh-fo-hdr', 'INTEL & OUTBREAK IMPACT'), el('div', 'uh-fo-note', sel.intel), stageRow,
    makeKvRow('Patrol Posture', outbreak.patrols), makeKvRow('Supply Lines', outbreak.supplies),
    makeKvRow('Effective Prices', `${(outbreak.priceMult * badge.discount).toFixed(2)}x`),
    el('div', 'uh-fo-hdr', 'TRADE TIER UNLOCKED'), el('div', 'uh-fo-row-name', tier.tier), el('div', 'uh-fo-note', tier.note));
  return col;
}

function resolveRegionThreats(pCtx, outbreak) {
  const raw = (Array.isArray(pCtx?.worldSites) && pCtx.worldSites.length) ? pCtx.worldSites
    : (Array.isArray(pCtx?.frame?.settlements) && pCtx.frame.settlements.length ? pCtx.frame.settlements : DEFAULT_SETTLEMENTS);
  const zombies = Array.isArray(pCtx?.frame?.zombies) ? pCtx.frame.zombies : [];
  return raw.slice(0, 8).map((site, idx) => {
    const kind = site.kind || site.type || 'Settlement', k = String(kind).toLowerCase();
    const w = Number(site.weight) || (/city|metro|urban/.test(k) ? 1.18 : /industrial|depot|port/.test(k) ? 1.08 : /town|suburb|clinic/.test(k) ? 0.96 : 0.76);
    let localZ = 0;
    if (Number.isFinite(site.x) && Number.isFinite(site.z)) {
      for (const z of zombies) if (Math.hypot((z.x || 0) - site.x, (z.z || 0) - site.z) <= 180) localZ++;
    }
    const threatPct = clamp(Math.round((outbreak.progress01 * w + localZ * 0.035) * 100), 4, 100);
    const tone = threatPct >= 80 ? '#dc2626' : threatPct >= 55 ? '#f97316' : threatPct >= 30 ? '#fbbf24' : '#34d399';
    return { name: site.name || site.label || `Sector ${idx + 1}`, kind, threatPct, localZ, tone };
  });
}
function buildMissionCards(pCtx, outbreak) {
  const frame = pCtx?.frame || {}, state = pCtx?.state || {};
  const zCount = Array.isArray(frame.zombies) ? frame.zombies.length : 0, built = Number(state.building?.pieceCount) || 0;
  const squadN = Array.isArray(pCtx?.roster) ? pCtx.roster.length : (Array.isArray(frame.squad) ? frame.squad.length + 1 : 1);
  const itemsN = Array.isArray(state.inventory?.items) ? state.inventory.items.length : Number(state.inventory?.itemCount || 0);
  const kills = Number(state.combat?.kills || state.combat?.zombiesCleared || 0);
  return [
    { title: 'SURVIVE THE OUTBREAK', status: `DAY ${outbreak.day} / 7`, pct: clamp((outbreak.day / 7) * 100, 10, 100), color: outbreak.color,
      desc: `Phase ${outbreak.stage} (${outbreak.spawnMultiplier.toFixed(2)}x spawn rate) · ${zCount} hostiles tracked.` },
    { title: 'FORTIFY SAFEHOUSE', status: built >= 8 ? 'FORTIFIED' : `${built} / 8 PIECES`, pct: clamp((built / 8) * 100, 0, 100), color: '#f2b938',
      desc: `Placed structures: ${built}. Press B for Build Mode to reinforce walls and gates.` },
    { title: 'SUPPLY & RECRUIT SQUAD', status: `${squadN} UNITS · ${itemsN} GEAR`, pct: clamp((squadN * 18) + (itemsN * 5), 12, 100), color: '#60a5fa',
      desc: 'Outfit squadmates via F2 Inventory, F3 Crafting, and allied faction supply depots.' },
    { title: 'CONTAIN SECTOR HORDE', status: zCount === 0 ? 'SECTOR CLEAR' : `${zCount} ACTIVE`, pct: zCount === 0 ? 100 : clamp(kills * 10, 15, 90), color: '#ef4444',
      desc: `Neutralize cluster outbreaks to stabilize regional threat and earn standing (${kills} cleared).` }
  ];
}

export function createUnityFactionsAndOutbreak() {
  let lastFrame = null, lastState = null, lastTab = null, renderCount = 0;
  let fallbackIdx = 0, lastSelectedId = DEFAULT_FACTIONS[0].factionId, lastSummary = summarizeFactions(DEFAULT_FACTIONS);

  function getOutbreakSummary(frame, state) {
    const p = extractOutbreakParams(frame || lastFrame, state || lastState);
    const out = resolveOutbreakProgress(p.day, p.hour, p.startDay, p.rampDays);
    return { ...out, timeText: formatClock(out.hourOfDay), badgeText: `OUTBREAK ${out.progressPct}% · ${out.stage} · ${out.spawnMultiplier.toFixed(1)}x` };
  }
  function renderHudIndicator(host, frame, state) {
    if (!host) return null;
    ensureStyle(); clearNode(host);
    const summary = getOutbreakSummary(frame, state), pill = el('div', 'uh-fo-hud-pill'), dot = el('span', 'uh-fo-dot');
    dot.style.background = summary.color; pill.style.borderColor = summary.color;
    pill.append(dot, el('span', null, summary.badgeText));
    host.appendChild(pill);
    return summary;
  }
  function renderFactionsTab(host, pCtx = {}) {
    if (!host) return;
    ensureStyle(); clearNode(host);
    lastFrame = pCtx.frame || lastFrame; lastState = pCtx.state || lastState; lastTab = 'Factions'; renderCount++;
    const ui = pCtx.ui || {}, factions = mergeFactions(pCtx.state);
    const selIdx = clamp(Number.isInteger(ui.selectedFactionIdx) ? ui.selectedFactionIdx : fallbackIdx, 0, Math.max(0, factions.length - 1));
    ui.selectedFactionIdx = selIdx; fallbackIdx = selIdx;
    const sel = factions[selIdx] || factions[0]; lastSelectedId = sel.factionId;
    const outbreak = getOutbreakSummary(pCtx.frame, pCtx.state), counts = summarizeFactions(factions); lastSummary = counts;
    const root = el('div', 'uh-fo-root'), cols = el('div', 'uh-fo-cols'), leftCol = el('div', 'uh-fo-col'), listWrap = el('div', 'uh-fo-list');
    leftCol.appendChild(el('div', 'uh-fo-hdr', 'FACTIONS'));
    factions.forEach((fac, idx) => listWrap.appendChild(buildFactionRow(fac, idx === selIdx, () => {
      ui.selectedFactionIdx = idx; fallbackIdx = idx; lastSelectedId = fac.factionId;
      if (typeof ui.rerender === 'function') ui.rerender(); else renderFactionsTab(host, pCtx);
    })));
    leftCol.appendChild(listWrap);
    cols.append(leftCol, buildDetailColumn(sel, pCtx.state, pCtx.act), buildIntelColumn(sel, outbreak));
    const cash = Number(pCtx.state?.inventory?.cash ?? 0);
    root.append(cols, el('div', 'uh-fo-footer', `Discovered: ${counts.discovered} | Hostile: ${counts.hostile} | Allied: ${counts.allied} | Unknown: ${counts.unknown} · Cash: $${cash}`));
    host.appendChild(root);
  }
  function renderMissionsAndOutbreakTab(host, pCtx = {}) {
    if (!host) return;
    ensureStyle(); clearNode(host);
    lastFrame = pCtx.frame || lastFrame; lastState = pCtx.state || lastState; lastTab = 'Missions'; renderCount++;
    const outbreak = getOutbreakSummary(pCtx.frame, pCtx.state), root = el('div', 'uh-fo-root uh-scroll');
    const banner = el('div', 'uh-fo-banner'), bTop = el('div', 'uh-fo-title-row'), bSub = el('div', 'uh-fo-title-row');
    bTop.append(el('strong', null, `OUTBREAK PROGRESSION (OutbreakGate) · DAY ${outbreak.day} ${outbreak.timeText}`), makeBadge(outbreak.stage, outbreak.color));
    bSub.append(el('span', 'uh-fo-row-sub', `Continuous Infection Progress: ${outbreak.progressPct}%`), el('span', 'uh-fo-row-sub', `Spawn Rate Multiplier: ${outbreak.spawnMultiplier.toFixed(2)}x`));
    banner.append(bTop, makeProgressBar(outbreak.progressPct, outbreak.color, 'outbreak-bar-fill'), bSub);
    const regGrid = el('div', 'uh-fo-grid');
    for (const r of resolveRegionThreats(pCtx, outbreak)) {
      const card = el('div', 'uh-fo-card'), rTop = el('div', 'uh-fo-title-row');
      rTop.append(el('span', 'uh-fo-row-name', r.name), makeBadge(`${r.threatPct}%`, r.tone));
      card.append(rTop, el('span', 'uh-fo-row-sub', `${r.kind} · Tracked: ${r.localZ}`), makeProgressBar(r.threatPct, r.tone));
      regGrid.appendChild(card);
    }
    const missionGrid = el('div', 'uh-fo-grid');
    for (const m of buildMissionCards(pCtx, outbreak)) {
      const card = el('div', 'uh-fo-card'), mTop = el('div', 'uh-fo-title-row');
      mTop.append(el('strong', null, m.title), makeBadge(m.status, m.color));
      card.append(mTop, makeProgressBar(m.pct, m.color), el('div', 'uh-fo-row-sub', m.desc));
      missionGrid.appendChild(card);
    }
    const scBar = el('div', 'uh-fo-acts');
    for (const [id, lbl] of SCENARIO_BUTTONS) {
      const b = el('button', 'uh-btn', lbl); b.type = 'button';
      b.addEventListener('click', () => { if (typeof pCtx.setScenario === 'function') pCtx.setScenario(id); });
      scBar.appendChild(b);
    }
    root.append(banner, el('div', 'uh-fo-hdr', 'REGIONAL INFECTION TELEMETRY'), regGrid, el('div', 'uh-fo-hdr', 'ACTIVE MISSIONS'), missionGrid, el('div', 'uh-fo-hdr', 'SCENARIO JUMP (PLAYTEST)'), scBar);
    host.appendChild(root);
  }
  function getStats() {
    return { renderCount, selectedFactionIdx: fallbackIdx, selectedFactionId: lastSelectedId, factionSummary: { ...lastSummary }, outbreak: getOutbreakSummary(), lastTab };
  }
  return { renderFactionsTab, renderMissionsAndOutbreakTab, renderHudIndicator, getOutbreakSummary, getStats };
}
