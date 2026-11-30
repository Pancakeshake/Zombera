/* unity-body-needs.js - Faithful port of Unity Zombera SquadBodyService.cs /
   SquadBodyService.Data.cs / SquadBodyService.Eat.cs + BodyPart anatomical health
   & physiological needs panel for Game Sim F1 SQUAD. Pure DOM + SVG NS creation. */

const STYLE_ID = 'uh-body-needs-style';
const SVG_NS = 'http://www.w3.org/2000/svg';
const MAX_KCAL = 2400;
const RATION_POLICIES = ['Full', 'Normal', 'Half', 'Minimal'];
const HEALTHY_KG_PRESETS = [74.5, 71.0, 78.2, 67.8, 76.4, 72.6, 80.1, 69.5];

const ZONES = [
  { key: 'Head', label: 'HEAD', short: 'HD', tag: 'ellipse', attrs: { cx: '70', cy: '25', rx: '13', ry: '16' }, tx: '70', ty: '29', w: 0.18, wear: 0.55, limb: false },
  { key: 'Torso', label: 'TORSO', short: 'TR', tag: 'path', attrs: { d: 'M48,47 Q70,42 92,47 L88,111 Q70,117 52,111 Z' }, tx: '70', ty: '82', w: 0.30, wear: 1.05, limb: false },
  { key: 'RightArm', label: 'RIGHT ARM', short: 'RA', tag: 'path', attrs: { d: 'M43,49 L27,56 L19,113 Q25,118 32,114 L42,68 Z' }, tx: '31', ty: '86', w: 0.12, wear: 1.15, limb: true },
  { key: 'LeftArm', label: 'LEFT ARM', short: 'LA', tag: 'path', attrs: { d: 'M97,49 L113,56 L121,113 Q115,118 108,114 L98,68 Z' }, tx: '109', ty: '86', w: 0.12, wear: 1.25, limb: true },
  { key: 'RightLeg', label: 'RIGHT LEG', short: 'RL', tag: 'path', attrs: { d: 'M52,116 L68,118 L65,197 Q56,201 48,196 L46,136 Z' }, tx: '57', ty: '159', w: 0.14, wear: 0.95, limb: true },
  { key: 'LeftLeg', label: 'LEFT LEG', short: 'LL', tag: 'path', attrs: { d: 'M72,118 L88,116 L94,136 L92,196 Q84,201 75,197 Z' }, tx: '83', ty: '159', w: 0.14, wear: 1.05, limb: true }
];
const ZONE_MAP = Object.fromEntries(ZONES.map(z => [z.key, z]));

const PANEL_CSS = [
  '@keyframes uh-bn-bleed{0%,100%{stroke-opacity:1;stroke-width:2.6}50%{stroke-opacity:.35;stroke-width:3.8}}',
  '.uh-bn-wrap{display:flex;flex-direction:column;gap:8px;margin-top:8px;padding:9px;background:linear-gradient(180deg,rgba(14,16,22,.96),rgba(9,11,15,.98));border:1px solid rgba(242,185,56,.32);border-radius:4px;color:#e7e1cc;font-family:\'ZomberaMontserrat\',\'Segoe UI\',system-ui,sans-serif}',
  '.uh-bn-head{display:flex;align-items:center;justify-content:space-between;gap:6px;padding-bottom:6px;border-bottom:1px solid rgba(242,185,56,.22)}.uh-bn-title{font-size:12px;font-weight:800;letter-spacing:.08em;color:#f2d48c;text-transform:uppercase}.uh-bn-pills{display:flex;align-items:center;gap:5px}',
  '.uh-bn-pill{padding:2px 6px;border-radius:3px;font-size:10px;font-weight:800;letter-spacing:.06em;background:rgba(22,25,33,.92);border:1px solid rgba(242,185,56,.35);color:#f2d48c;text-transform:uppercase}.uh-bn-pill.ok{border-color:rgba(34,197,94,.55);color:#86efac;background:rgba(20,58,34,.45)}.uh-bn-pill.warn{border-color:rgba(234,179,8,.6);color:#fde047;background:rgba(78,56,12,.45)}.uh-bn-pill.crit{border-color:#ef4444;color:#fecaca;background:rgba(127,29,29,.62)}',
  '.uh-bn-top{display:flex;align-items:center;justify-content:center;gap:8px;flex-wrap:wrap}.uh-bn-svg{width:140px;height:210px;flex:0 0 auto;background:radial-gradient(circle at 50% 42%,rgba(242,185,56,.09),rgba(8,10,14,.94) 72%);border:1px solid rgba(242,185,56,.24);border-radius:4px;display:block}',
  '.uh-bn-zone{cursor:pointer;fill-opacity:.78;stroke:rgba(242,232,205,.38);stroke-width:1.4;transition:fill-opacity .12s ease,stroke-width .12s ease}.uh-bn-zone:hover,.uh-bn-zone.selected{fill-opacity:.96;stroke:#f2b938;stroke-width:2.4}.uh-bn-zone.bandaged{stroke:#2dd4bf;stroke-width:2.3}.uh-bn-zone.bleeding{stroke:#ef4444;animation:uh-bn-bleed 1s ease-in-out infinite}.uh-bn-ztxt{font-size:9px;font-weight:800;fill:#090b0f;text-anchor:middle;pointer-events:none}',
  '.uh-bn-zlist{flex:1 1 110px;display:flex;flex-direction:column;gap:4px;min-width:104px}.uh-bn-zrow{display:flex;align-items:center;justify-content:space-between;gap:4px;padding:4px 6px;border-radius:3px;border:1px solid rgba(255,255,255,.08);background:rgba(16,19,26,.9);color:#e4dec8;font-family:inherit;font-size:10.5px;font-weight:700;cursor:pointer}.uh-bn-zrow:hover,.uh-bn-zrow.active{border-color:#f2b938;background:rgba(242,185,56,.14)}.uh-bn-zdot{width:7px;height:7px;border-radius:50%;flex:0 0 auto}',
  '.uh-bn-readout{padding:6px 8px;border-radius:3px;background:rgba(18,20,27,.95);border:1px solid rgba(242,185,56,.34);font-size:11px;font-weight:800;letter-spacing:.05em;color:#f6e7be;text-transform:uppercase}.uh-bn-readout.crit{border-color:rgba(239,68,68,.75);background:rgba(82,18,22,.55);color:#fecaca}',
  '.uh-bn-actions{display:grid;grid-template-columns:1fr 1fr;gap:5px}.uh-bn-btn{border:1px solid rgba(242,185,56,.42);background:rgba(23,26,34,.94);color:#efe6d0;font-family:inherit;font-size:10px;font-weight:800;letter-spacing:.05em;padding:5px 6px;border-radius:3px;cursor:pointer;text-transform:uppercase}.uh-bn-btn:hover{border-color:#f2b938;background:rgba(52,42,20,.94);color:#fff}.uh-bn-btn.med{border-color:rgba(45,212,191,.55);background:rgba(15,52,52,.65);color:#ccfbf1}.uh-bn-btn.gold{border-color:#ffd975;background:linear-gradient(180deg,#e5b74a,#b68826);color:#111}.uh-bn-btn.wide{grid-column:1 / -1}',
  '.uh-bn-meters{display:flex;flex-direction:column;gap:6px;padding-top:4px;border-top:1px solid rgba(255,255,255,.07)}.uh-bn-mrow{display:flex;flex-direction:column;gap:3px}.uh-bn-mhead{display:flex;justify-content:space-between;font-size:10.5px;font-weight:700;color:#d6d0bc}.uh-bn-mval{color:#f2d48c;font-weight:800}',
  '.uh-bn-track{height:7px;border-radius:2px;background:rgba(22,26,35,.96);border:1px solid rgba(242,185,56,.24);overflow:hidden}.uh-bn-fill{height:100%;transition:width .16s ease}.uh-bn-fill.ok{background:linear-gradient(90deg,#16a34a,#22c55e)}.uh-bn-fill.warn{background:linear-gradient(90deg,#ca8a04,#eab308)}.uh-bn-fill.crit{background:linear-gradient(90deg,#b91c1c,#ef4444)}.uh-bn-fill.water{background:linear-gradient(90deg,#0284c7,#38bdf8)}',
  '.uh-bn-ration{display:flex;flex-direction:column;gap:4px;padding-top:4px;border-top:1px solid rgba(255,255,255,.07)}.uh-bn-rlbl{font-size:10px;font-weight:800;letter-spacing:.07em;color:#a9b0bc;text-transform:uppercase}.uh-bn-rrow{display:grid;grid-template-columns:repeat(4,1fr);gap:4px}.uh-bn-rbtn{border:1px solid rgba(242,185,56,.3);background:rgba(16,19,25,.92);color:#c5bfb0;font-family:inherit;font-size:10px;font-weight:800;padding:4px 2px;border-radius:3px;cursor:pointer;text-transform:uppercase}.uh-bn-rbtn.active{border-color:#f2b938;background:rgba(242,185,56,.22);color:#fff2c6}'
].join('\n');

const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, Number.isFinite(v) ? v : lo));
const round1 = v => Math.round(v * 10) / 10;
const toPct = (v, fb) => (typeof v === 'number' && Number.isFinite(v) ? clamp(v <= 1.5 ? v * 100 : v, 0, 100) : fb);
const normPolicy = p => (p === 'Plenty' ? 'Full' : RATION_POLICIES.includes(p) ? p : null);
const meterTone = (pct, ok = 'ok') => (pct >= 55 ? ok : pct >= 25 ? 'warn' : 'crit');
const zoneColor = limb => (limb.bleeding || limb.hp < 50 ? '#ef4444' : limb.hp < 80 ? '#eab308' : '#22c55e');
const clearNode = node => { while (node && node.firstChild) node.removeChild(node.firstChild); };

function el(tag, cls, txt) {
  const n = document.createElement(tag);
  if (cls) n.className = cls;
  if (txt != null) n.textContent = String(txt);
  return n;
}
function svgEl(tag, attrs, cls, txt) {
  const n = document.createElementNS(SVG_NS, tag);
  if (cls) n.setAttribute('class', cls);
  if (attrs) for (const [k, v] of Object.entries(attrs)) n.setAttribute(k, String(v));
  if (txt != null) n.textContent = String(txt);
  return n;
}
function ensureStyles() {
  if (typeof document === 'undefined' || !document.head || document.getElementById(STYLE_ID)) return;
  const s = document.createElement('style'); s.id = STYLE_ID; s.textContent = PANEL_CSS; document.head.appendChild(s);
}
function zoneFlags(limb) {
  const f = [];
  if (limb.bleeding) f.push('BLEEDING');
  if (limb.fractured) f.push('FRACTURED');
  if (limb.bandaged && !limb.bleeding) f.push('BANDAGED');
  return f.length ? f.join(' · ') : (limb.hp >= 80 ? 'HEALTHY' : limb.hp >= 50 ? 'BRUISED' : 'CRITICAL');
}
function weightBandOf(cur, healthy) {
  const r = healthy > 0 ? cur / healthy : 1;
  return r < 0.72 ? 'Starving' : r < 0.90 ? 'Underweight' : r > 1.10 ? 'Heavy' : 'Healthy';
}
const computeOverallHp = zones => Math.round(clamp(ZONES.reduce((s, z) => s + zones[z.key].hp * z.w, 0), 0, 100));
function computeBodyTemp(unit) {
  const bleed = ZONES.filter(z => unit.zones[z.key].bleeding).length;
  const drop = bleed * 0.35 + (unit.hydrationPct < 30 ? 0.25 : 0) + (unit.foodKcal < 400 ? 0.2 : 0);
  return round1(clamp(36.8 - drop, 34.8, 38.2));
}
function makeDefaultUnit(idx, defaultRation) {
  const healthyKg = HEALTHY_KG_PRESETS[idx % HEALTHY_KG_PRESETS.length];
  const zones = Object.fromEntries(ZONES.map(z => [z.key, { hp: 100, bleeding: false, fractured: false, bandaged: false }]));
  return { unitIdx: idx, healthyKg, currentKg: healthyKg, foodKcal: 1680, hydrationPct: 86, fatiguePct: 12, rationPolicy: defaultRation, bodyTempC: 36.8, selectedZone: 'Torso', zones, _synced: false, _src: {} };
}
function applyLimbWear(unit, hpPct, bleedRate, crippled) {
  const damage = clamp(100 - hpPct, 0, 100);
  const cripSet = new Set(Array.isArray(crippled) ? crippled : []);
  let worstKey = 'LeftArm', worstHp = 101;
  for (const z of ZONES) {
    const limb = unit.zones[z.key];
    limb.hp = Math.round(clamp(100 - damage * z.wear, 5, 100));
    if (cripSet.has(z.key)) { limb.fractured = true; limb.hp = Math.min(limb.hp, 38); }
    else if (hpPct >= 96) { limb.fractured = false; limb.bleeding = false; }
    if (limb.hp < worstHp) { worstHp = limb.hp; worstKey = z.key; }
  }
  if ((bleedRate > 0 || hpPct < 55) && !unit.zones[worstKey].bandaged) unit.zones[worstKey].bleeding = true;
}
function safeAct(act, name, payload) {
  if (typeof act !== 'function') return;
  try { Promise.resolve(act(name, payload || {})).catch(() => {}); } catch (_) { /* graceful */ }
}
function syncSrcNum(u, key, val, onUpdate) {
  if (typeof val !== 'number' || !Number.isFinite(val)) return;
  if (u._synced && val === u._src[key]) return;
  onUpdate(val);
  u._src[key] = val;
}

function buildSilhouetteSvg(unit, onSelect) {
  const svg = svgEl('svg', { viewBox: '0 0 140 210', width: '140', height: '210', role: 'img', 'aria-label': 'Body health silhouette' }, 'uh-bn-svg');
  svg.appendChild(svgEl('line', { x1: '70', y1: '8', x2: '70', y2: '202', stroke: 'rgba(242,185,56,0.12)', 'stroke-dasharray': '3 3' }));
  svg.appendChild(svgEl('rect', { x: '64', y: '39', width: '12', height: '8', rx: '3', fill: 'rgba(148,163,184,0.32)' }));
  for (const z of ZONES) {
    const limb = unit.zones[z.key];
    const cls = ['uh-bn-zone'];
    if (unit.selectedZone === z.key) cls.push('selected');
    if (limb.bleeding) cls.push('bleeding');
    else if (limb.bandaged) cls.push('bandaged');
    const shape = svgEl(z.tag, { ...z.attrs, fill: zoneColor(limb), 'data-zone': z.key }, cls.join(' '));
    shape.appendChild(svgEl('title', null, null, `${z.label}: ${Math.round(limb.hp)}% (${zoneFlags(limb)})`));
    shape.addEventListener('click', () => onSelect(z.key));
    svg.appendChild(shape);
    svg.appendChild(svgEl('text', { x: z.tx, y: z.ty }, 'uh-bn-ztxt', `${Math.round(limb.hp)}`));
  }
  return svg;
}
function buildZoneList(unit, onSelect) {
  const list = el('div', 'uh-bn-zlist');
  for (const z of ZONES) {
    const limb = unit.zones[z.key], row = el('button', 'uh-bn-zrow' + (unit.selectedZone === z.key ? ' active' : '')), dot = el('span', 'uh-bn-zdot');
    row.type = 'button'; dot.style.background = zoneColor(limb);
    row.append(dot, el('span', null, z.short), el('span', 'uh-bn-mval', `${Math.round(limb.hp)}%`));
    row.addEventListener('click', () => onSelect(z.key));
    list.appendChild(row);
  }
  return list;
}
function buildMeterRow(label, valueText, pct, tone) {
  const row = el('div', 'uh-bn-mrow'), head = el('div', 'uh-bn-mhead'), track = el('div', 'uh-bn-track'), fill = el('div', `uh-bn-fill ${tone}`);
  head.append(el('span', null, label), el('span', 'uh-bn-mval', valueText));
  fill.style.width = `${clamp(pct, 0, 100).toFixed(1)}%`;
  track.appendChild(fill); row.append(head, track);
  return row;
}
function buildMeters(u) {
  const meters = el('div', 'uh-bn-meters'), kcalPct = (u.foodKcal / MAX_KCAL) * 100, energyPct = 100 - u.fatiguePct;
  const wtPct = clamp(((u.currentKg / u.healthyKg - 0.6) / 0.5) * 100, 0, 100), band = weightBandOf(u.currentKg, u.healthyKg);
  meters.append(
    buildMeterRow('NUTRITION', `${Math.round(u.foodKcal)} / ${MAX_KCAL} kcal`, kcalPct, meterTone(kcalPct)),
    buildMeterRow('HYDRATION', `${Math.round(u.hydrationPct)}%`, u.hydrationPct, meterTone(u.hydrationPct, 'water')),
    buildMeterRow('ENERGY / FATIGUE', `${Math.round(energyPct)}% · ${Math.round(u.fatiguePct)}% Fat.`, energyPct, meterTone(energyPct)),
    buildMeterRow('BODY WEIGHT', `${u.currentKg.toFixed(1)} / ${u.healthyKg.toFixed(1)} kg (${band})`, wtPct, band === 'Healthy' ? 'ok' : band === 'Starving' ? 'crit' : 'warn')
  );
  return meters;
}
function buildRationBar(activePolicy, onPick) {
  const ration = el('div', 'uh-bn-ration'), row = el('div', 'uh-bn-rrow');
  ration.appendChild(el('div', 'uh-bn-rlbl', 'RATION POLICY'));
  for (const pol of RATION_POLICIES) {
    const b = el('button', 'uh-bn-rbtn' + (activePolicy === pol ? ' active' : ''), pol);
    b.type = 'button'; b.addEventListener('click', () => onPick(pol)); row.appendChild(b);
  }
  ration.appendChild(row);
  return ration;
}

export function createUnityBodyNeedsController() {
  const units = new Map();
  let squadRation = 'Normal', actionsPerformed = 0;

  function ensureUnit(idx) {
    const key = Math.max(0, Number(idx) || 0);
    if (!units.has(key)) units.set(key, makeDefaultUnit(key, squadRation));
    return units.get(key);
  }
  function syncUnitNeeds(u, n) {
    if (!n) return;
    if (typeof n.healthyKg === 'number' && n.healthyKg > 30) u.healthyKg = round1(n.healthyKg);
    syncSrcNum(u, 'foodKcal', n.fedKcal ?? n.foodKcal, v => { u.foodKcal = clamp(v, 0, MAX_KCAL); });
    syncSrcNum(u, 'hydration', n.hydrationPct ?? n.hydration, v => { u.hydrationPct = toPct(v, u.hydrationPct); });
    syncSrcNum(u, 'fatigue', n.fatiguePct ?? n.fatigue, v => { u.fatiguePct = toPct(v, u.fatiguePct); });
    syncSrcNum(u, 'currentKg', n.bodyKg ?? n.currentKg, v => { u.currentKg = round1(clamp(v, 35, 130)); });
    syncSrcNum(u, 'bodyTempC', n.bodyTempC, v => { u.bodyTempC = round1(clamp(v, 34.8, 38.4)); });
    const pol = normPolicy(n.rationPolicy);
    if (pol && (!u._synced || pol !== u._src.rationPolicy)) {
      u.rationPolicy = pol; squadRation = pol; u._src.rationPolicy = pol;
    }
  }
  function syncFromState(state, roster) {
    const st = state || {}, h = st.health || {}, primary = ensureUnit(0);
    if (typeof h.hp === 'number') {
      const hpPct = clamp((h.hp / Math.max(1, Number(h.maxHp) || 100)) * 100, 0, 100);
      syncSrcNum(primary, 'hpPct', Math.round(hpPct), () => applyLimbWear(primary, hpPct, Number(h.bleedRate) || 0, h.crippledLimbs));
    }
    syncUnitNeeds(primary, st.needs);
    if (typeof st.needs?.bodyTempC !== 'number') primary.bodyTempC = computeBodyTemp(primary);
    primary._synced = true;
    if (!Array.isArray(roster)) return;
    for (let i = 1; i < Math.min(8, roster.length); i++) {
      const u = ensureUnit(i), rHp = Number(roster[i]?.hpPct);
      syncSrcNum(u, 'hpPct', Number.isFinite(rHp) ? Math.round(rHp) : NaN, () => applyLimbWear(u, clamp(rHp, 0, 100), 0, null));
      u.bodyTempC = computeBodyTemp(u); u._synced = true;
    }
  }
  function inflictInjury(unitIdx, zone, dmg, bleed = false) {
    const u = ensureUnit(unitIdx), key = ZONE_MAP[zone] ? zone : 'Torso', limb = u.zones[key];
    const amount = Math.max(0, Number(dmg) || 0);
    limb.hp = Math.round(clamp(limb.hp - amount, 0, 100));
    if (bleed) { limb.bleeding = true; limb.bandaged = false; }
    if (ZONE_MAP[key].limb && (limb.hp <= 35 || amount >= 35)) limb.fractured = true;
    u.selectedZone = key; u.bodyTempC = computeBodyTemp(u); actionsPerformed++;
    return getUnitBody(u.unitIdx);
  }
  function applyMedical(unitIdx, zone, kind) {
    const u = ensureUnit(unitIdx), key = ZONE_MAP[zone] ? zone : u.selectedZone, limb = u.zones[key];
    if (kind === 'bandage') { limb.bleeding = false; limb.bandaged = true; limb.hp = Math.min(100, limb.hp + 18); }
    else if (kind === 'splint') { limb.fractured = false; limb.bandaged = true; limb.hp = Math.min(100, limb.hp + 12); }
    else if (kind === 'medkit') { limb.bleeding = false; limb.fractured = false; limb.bandaged = true; limb.hp = Math.min(100, limb.hp + 35); }
    else return { applied: false, unitIdx: u.unitIdx, zone: key, kind };
    u.bodyTempC = computeBodyTemp(u); actionsPerformed++;
    return { applied: true, unitIdx: u.unitIdx, zone: key, kind, limb: { ...limb }, overallHpPct: computeOverallHp(u.zones) };
  }
  function setRationPolicy(unitIdx, policy) {
    const isSingle = typeof unitIdx === 'string' && policy === undefined;
    const pol = normPolicy(isSingle ? unitIdx : policy);
    if (!pol) return squadRation;
    squadRation = pol;
    if (isSingle) { for (const u of units.values()) u.rationPolicy = pol; }
    else ensureUnit(unitIdx).rationPolicy = pol;
    actionsPerformed++;
    return pol;
  }
  function getUnitBody(unitIdx) {
    const u = ensureUnit(unitIdx);
    const zones = Object.fromEntries(ZONES.map(z => [z.key, { ...u.zones[z.key] }]));
    const bleedingCount = ZONES.filter(z => u.zones[z.key].bleeding).length;
    const fracturedCount = ZONES.filter(z => u.zones[z.key].fractured).length;
    return {
      unitIdx: u.unitIdx, healthyKg: u.healthyKg, currentKg: u.currentKg, foodKcal: Math.round(u.foodKcal),
      hydrationPct: Math.round(u.hydrationPct), fatiguePct: Math.round(u.fatiguePct), rationPolicy: u.rationPolicy,
      bodyTempC: u.bodyTempC, selectedZone: u.selectedZone, overallHpPct: computeOverallHp(u.zones),
      weightBand: weightBandOf(u.currentKg, u.healthyKg), bleedingCount, fracturedCount, zones
    };
  }
  function getStats() {
    if (!units.size) ensureUnit(0);
    let hpSum = 0, kcalSum = 0, hydSum = 0, fatSum = 0, bleed = 0, frac = 0, band = 0;
    for (const u of units.values()) {
      hpSum += computeOverallHp(u.zones); kcalSum += u.foodKcal; hydSum += u.hydrationPct; fatSum += u.fatiguePct;
      for (const z of ZONES) {
        const l = u.zones[z.key];
        bleed += l.bleeding ? 1 : 0; frac += l.fractured ? 1 : 0; band += l.bandaged ? 1 : 0;
      }
    }
    const n = units.size;
    return { trackedUnits: n, totalBleeding: bleed, totalFractured: frac, totalBandaged: band, avgHpPct: Math.round(hpSum / n), avgFoodKcal: Math.round(kcalSum / n), avgHydrationPct: Math.round(hydSum / n), avgFatiguePct: Math.round(fatSum / n), rationPolicy: squadRation, actionsPerformed };
  }
  function applyCareAction(u, kind, act) {
    if (kind === 'eat') { u.foodKcal = clamp(u.foodKcal + 550, 0, MAX_KCAL); if (u.currentKg < u.healthyKg) u.currentKg = round1(Math.min(u.healthyKg, u.currentKg + 0.3)); }
    else if (kind === 'drink') { u.hydrationPct = clamp(u.hydrationPct + 30, 0, 100); }
    else if (kind === 'rest') { u.fatiguePct = clamp(u.fatiguePct - 35, 0, 100); }
    else return;
    u.bodyTempC = computeBodyTemp(u); actionsPerformed++; safeAct(act, `survival.${kind}`, {});
  }
  function buildActions(u, unitIdx, act, rerender) {
    const grid = el('div', 'uh-bn-actions');
    const mk = (cls, txt, fn) => { const b = el('button', `uh-bn-btn ${cls}`.trim(), txt); b.type = 'button'; b.addEventListener('click', () => { fn(); rerender(); }); return b; };
    grid.append(
      mk('med', 'BANDAGE LIMB', () => { applyMedical(unitIdx, u.selectedZone, 'bandage'); safeAct(act, 'survival.bandage', { unitIdx, part: u.selectedZone }); }),
      mk('gold', 'USE MEDKIT', () => { applyMedical(unitIdx, u.selectedZone, 'medkit'); safeAct(act, 'survival.medkit', { unitIdx, part: u.selectedZone }); }),
      mk('', 'EAT RATIONS', () => applyCareAction(u, 'eat', act)),
      mk('', 'DRINK WATER', () => applyCareAction(u, 'drink', act)),
      mk('wide', 'REST', () => applyCareAction(u, 'rest', act))
    );
    return grid;
  }
  function renderBodyNeedsPanel(container, pCtx) {
    if (!container) return;
    ensureStyles();
    const ctx = pCtx || {};
    if (ctx.state || ctx.roster) syncFromState(ctx.state, ctx.roster);
    const unitIdx = Math.max(0, Number(ctx.ui?.selectedUnitIdx) || 0), u = ensureUnit(unitIdx);
    const sel = u.zones[u.selectedZone] || u.zones.Torso, selSpec = ZONE_MAP[u.selectedZone] || ZONE_MAP.Torso;
    const overallHp = computeOverallHp(u.zones), anyBleed = ZONES.some(z => u.zones[z.key].bleeding);
    const rerender = () => renderBodyNeedsPanel(container, ctx);

    clearNode(container);
    const wrap = el('section', 'uh-bn-wrap'), head = el('div', 'uh-bn-head'), pills = el('div', 'uh-bn-pills');
    const stCls = anyBleed || overallHp < 50 ? 'crit' : overallHp < 80 ? 'warn' : 'ok';
    pills.append(el('span', 'uh-bn-pill', `${u.bodyTempC.toFixed(1)}°C`), el('span', `uh-bn-pill ${stCls}`, anyBleed ? 'BLEEDING' : `${overallHp}% HP`));
    head.append(el('span', 'uh-bn-title', 'BODY & NEEDS'), pills);
    const onSelectZone = key => { u.selectedZone = key; rerender(); };
    const top = el('div', 'uh-bn-top');
    top.append(buildSilhouetteSvg(u, onSelectZone), buildZoneList(u, onSelectZone));
    const readout = el('div', 'uh-bn-readout' + (sel.bleeding || sel.hp < 50 ? ' crit' : ''), `${selSpec.label} · ${Math.round(sel.hp)}% · ${zoneFlags(sel)}`);
    const ration = buildRationBar(u.rationPolicy, pol => {
      setRationPolicy(unitIdx, pol); safeAct(ctx.act, 'survival.ration', { policy: pol, unitIdx }); rerender();
    });
    wrap.append(head, top, readout, buildActions(u, unitIdx, ctx.act, rerender), buildMeters(u), ration);
    container.appendChild(wrap);
  }

  return { renderBodyNeedsPanel, syncFromState, inflictInjury, applyMedical, setRationPolicy, getUnitBody, getStats };
}
