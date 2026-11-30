/* unity-radial-vignettes.js - Unity Zombera 8-Slice Tactical Radial Quick-Action Wheel ([Tab]),
   Dynamic Physiological Survival Vignettes, Active Status Warning Pills, and Squad Auto-Engage
   Tactical Radio Callouts (SquadAutoEngage.cs). Pure DOM + SVG; zero external URLs. */
import { el, clear } from './unity-hud-chrome.js';

const STYLE_ID = 'urv-radial-vignettes-style', SVG_NS = 'http://www.w3.org/2000/svg';
const WHEEL_SIZE = 292, WHEEL_HALF = 146, R_OUTER = 138, R_INNER = 54;
const CALLOUT_TTL = 6.5, CALLOUT_FADE_AT = 5.8, MAX_CALLOUTS = 3;

const SLICES = [
  { id: 'follow', label: 'FOLLOW', lines: ['FOLLOW'], hint: 'SQUAD FORM UP', key: '1' },
  { id: 'hold', label: 'HOLD', lines: ['HOLD'], hint: 'HOLD SECTORS', key: '2' },
  { id: 'campfire', label: 'CAMPFIRE', lines: ['CAMPFIRE'], hint: 'LIGHT WARMTH', key: '3' },
  { id: 'dig', label: 'DIG PLOT', lines: ['DIG', 'PLOT'], hint: 'TILL CROP SOIL', key: '4' },
  { id: 'bandage', label: 'BANDAGE', lines: ['BANDAGE'], hint: 'HEAL & STANCH', key: '5' },
  { id: 'horse', label: 'HORSE', lines: ['HORSE'], hint: 'MOUNT / DISMOUNT', key: '6' },
  { id: 'map', label: 'WORLD MAP', lines: ['WORLD', 'MAP'], hint: 'TACTICAL SECTOR', key: '7' },
  { id: 'build', label: 'BUILD MODE', lines: ['BUILD', 'MODE'], hint: 'TOGGLE BUILDER', key: '8' }
];
const TONES = {
  combat: { color: '#f59e0b', badge: 'COMBAT' }, danger: { color: '#ef4444', badge: 'ALERT' },
  cmd: { color: '#38bdf8', badge: 'ORDER' }, ok: { color: '#34d399', badge: 'STATUS' }
};
const COMBAT_LINES = [
  'Contact! Engaging infected in sector.', 'Target acquired — laying down covering fire!',
  'Hostile spotted ahead, taking the shot!', 'Suppressing runner approaching flank!'
];
const URV_CSS = [
  '.urv-vignette{position:fixed;inset:0;pointer-events:none;z-index:32;overflow:hidden}.urv-vig-layer{position:absolute;inset:0;opacity:0;transition:opacity .18s linear;will-change:opacity}.urv-vig-blood{background:radial-gradient(ellipse at center,rgba(155,12,18,0) 44%,rgba(168,14,22,.46) 76%,rgba(118,5,12,.90) 100%)}.urv-vig-frost{background:radial-gradient(ellipse at center,rgba(110,196,248,0) 46%,rgba(84,176,238,.34) 78%,rgba(176,232,255,.74) 100%)}',
  '.urv-pills{position:fixed;right:18px;bottom:194px;z-index:42;pointer-events:none;display:flex;flex-wrap:wrap;justify-content:flex-end;gap:6px;max-width:380px;font-family:\'ZomberaMontserrat\',\'Segoe UI\',system-ui,sans-serif}.urv-pill{display:inline-flex;align-items:center;gap:6px;padding:4px 9px;border-radius:3px;background:rgba(10,12,18,.92);border:1px solid rgba(255,255,255,.18);font-size:10px;font-weight:800;letter-spacing:.09em;text-transform:uppercase;color:#f5efe0;box-shadow:0 4px 14px rgba(0,0,0,.55)}.urv-pill-dot{width:6px;height:6px;border-radius:50%;flex:0 0 auto}',
  '.urv-pill.crit{border-color:rgba(239,68,68,.82);color:#fecaca;background:rgba(36,10,14,.94)}.urv-pill.crit .urv-pill-dot{background:#ef4444;box-shadow:0 0 8px #ef4444}.urv-pill.warn{border-color:rgba(245,158,11,.78);color:#fde68a;background:rgba(32,22,10,.94)}.urv-pill.warn .urv-pill-dot{background:#f59e0b;box-shadow:0 0 8px #f59e0b}.urv-pill.thirst{border-color:rgba(56,189,248,.78);color:#bae6fd;background:rgba(10,24,34,.94)}.urv-pill.thirst .urv-pill-dot{background:#38bdf8;box-shadow:0 0 8px #38bdf8}.urv-pill.cold{border-color:rgba(147,197,253,.85);color:#e0f2fe;background:rgba(12,24,40,.94)}.urv-pill.cold .urv-pill-dot{background:#93c5fd;box-shadow:0 0 8px #93c5fd}.urv-pill.heavy{border-color:rgba(249,115,22,.82);color:#fed7aa;background:rgba(34,18,10,.94)}.urv-pill.heavy .urv-pill-dot{background:#f97316;box-shadow:0 0 8px #f97316}',
  '.urv-radio{position:fixed;left:18px;bottom:158px;z-index:42;max-width:340px;width:min(340px,calc(100vw - 36px));display:flex;flex-direction:column;gap:6px;pointer-events:none;font-family:\'ZomberaMontserrat\',\'Segoe UI\',system-ui,sans-serif}.urv-callout{background:linear-gradient(90deg,rgba(14,17,24,.95),rgba(9,11,16,.91));border:1px solid rgba(242,185,56,.24);border-left:3px solid var(--urv-accent,#f59e0b);border-radius:3px;padding:7px 10px;box-shadow:0 6px 18px rgba(0,0,0,.62);transition:opacity .65s ease,transform .65s ease;opacity:1;transform:translateX(0)}.urv-callout.fading{opacity:0;transform:translateX(-10px)}',
  '.urv-callout-head{display:flex;align-items:center;justify-content:space-between;gap:8px;margin-bottom:2px;font-size:9.5px;font-weight:800;letter-spacing:.1em;text-transform:uppercase}.urv-callout-spk{display:inline-flex;align-items:center;gap:5px;color:var(--urv-accent,#f59e0b)}.urv-callout-led{width:5px;height:5px;border-radius:50%;background:var(--urv-accent,#f59e0b);box-shadow:0 0 6px var(--urv-accent,#f59e0b)}.urv-callout-tag{color:#8f9bb0;font-size:8.5px;letter-spacing:.12em}.urv-callout-txt{font-size:11.5px;font-weight:600;line-height:1.3;color:#f3ebd8}',
  '.urv-backdrop{position:fixed;inset:0;z-index:55;background:rgba(5,7,12,.36)}.urv-backdrop[hidden],.urv-wheel[hidden]{display:none}.urv-wheel{position:fixed;left:50%;top:50%;width:292px;height:292px;transform:translate(-50%,-50%);z-index:56;user-select:none;filter:drop-shadow(0 14px 36px rgba(0,0,0,.78));font-family:\'ZomberaMontserrat\',\'Segoe UI\',system-ui,sans-serif}.urv-svg{width:292px;height:292px;display:block;overflow:visible}',
  '.urv-slice{cursor:pointer;outline:none}.urv-wedge{fill:url(#urv-wedge-base);stroke:rgba(242,185,56,.54);stroke-width:1.5;transition:fill .12s ease,stroke .12s ease,filter .12s ease}.urv-slice:hover .urv-wedge,.urv-slice.active .urv-wedge{fill:url(#urv-wedge-hover);stroke:#ffe082;stroke-width:2.1;filter:drop-shadow(0 0 8px rgba(242,185,56,.58))}',
  '.urv-slice-key{fill:#d9b153;font-size:9px;font-weight:800;text-anchor:middle;dominant-baseline:central;pointer-events:none;letter-spacing:.05em}.urv-slice-lbl{fill:#f3ebd8;font-size:9px;font-weight:800;text-anchor:middle;dominant-baseline:central;pointer-events:none;letter-spacing:.05em}.urv-slice:hover .urv-slice-lbl,.urv-slice.active .urv-slice-lbl{fill:#fff8e1}.urv-slice:hover .urv-slice-key,.urv-slice.active .urv-slice-key{fill:#ffe082}',
  '.urv-hub-title{fill:#f8e6b5;font-size:11.5px;font-weight:800;text-anchor:middle;dominant-baseline:central;letter-spacing:.09em;pointer-events:none}.urv-hub-sub{fill:#c7a85c;font-size:8px;font-weight:700;text-anchor:middle;dominant-baseline:central;letter-spacing:.08em;pointer-events:none}'
].join('\n');

const clamp01 = v => Math.max(0, Math.min(1, Number.isFinite(Number(v)) ? Number(v) : 0));

function ensureStyles() {
  if (typeof document === 'undefined' || document.getElementById(STYLE_ID)) return;
  const style = document.createElement('style');
  style.id = STYLE_ID; style.textContent = URV_CSS;
  document.head.appendChild(style);
}

function svgEl(tag, attrs, text) {
  const n = document.createElementNS(SVG_NS, tag);
  if (attrs) for (const [k, v] of Object.entries(attrs)) n.setAttribute(k, String(v));
  if (text !== undefined && text !== null) n.textContent = String(text);
  return n;
}

function wedgePath(cx, cy, rIn, rOut, a0, a1) {
  const ox0 = cx + rOut * Math.cos(a0), oy0 = cy + rOut * Math.sin(a0);
  const ox1 = cx + rOut * Math.cos(a1), oy1 = cy + rOut * Math.sin(a1);
  const ix1 = cx + rIn * Math.cos(a1), iy1 = cy + rIn * Math.sin(a1);
  const ix0 = cx + rIn * Math.cos(a0), iy0 = cy + rIn * Math.sin(a0);
  return `M${ox0.toFixed(2)},${oy0.toFixed(2)} A${rOut},${rOut} 0 0,1 ${ox1.toFixed(2)},${oy1.toFixed(2)} L${ix1.toFixed(2)},${iy1.toFixed(2)} A${rIn},${rIn} 0 0,0 ${ix0.toFixed(2)},${iy0.toFixed(2)} Z`;
}

function addSvgGradient(defs, id, stops) {
  const g = svgEl('radialGradient', { id, cx: '50%', cy: '50%', r: '58%' });
  for (const [offset, color, opacity] of stops) g.appendChild(svgEl('stop', { offset, 'stop-color': color, 'stop-opacity': opacity }));
  defs.appendChild(g);
}

function buildRadialDom(onSelect, onHover, onClose) {
  const backdrop = el('div', 'urv-backdrop'), wheel = el('div', 'urv-wheel');
  backdrop.hidden = true; wheel.hidden = true;
  backdrop.addEventListener('click', onClose);
  const svg = svgEl('svg', { class: 'urv-svg', viewBox: `0 0 ${WHEEL_SIZE} ${WHEEL_SIZE}`, role: 'menu', 'aria-label': 'Tactical Quick Actions' });
  const defs = svgEl('defs');
  addSvgGradient(defs, 'urv-wedge-base', [['0%', '#151923', '0.96'], ['100%', '#090b10', '0.97']]);
  addSvgGradient(defs, 'urv-wedge-hover', [['0%', '#f2b938', '0.46'], ['100%', '#785414', '0.92']]);
  addSvgGradient(defs, 'urv-hub-bg', [['0%', '#161a24', '0.98'], ['100%', '#080a0f', '0.99']]);
  svg.append(defs, svgEl('circle', { cx: WHEEL_HALF, cy: WHEEL_HALF, r: R_OUTER + 4, fill: 'none', stroke: 'rgba(242,185,56,0.34)', 'stroke-width': 1.2 }));

  const step = (Math.PI * 2) / SLICES.length, startOffset = -Math.PI / 2 - step / 2, sliceNodes = [];
  SLICES.forEach((spec, idx) => {
    const a0 = startOffset + idx * step, a1 = a0 + step, mid = (a0 + a1) * 0.5;
    const g = svgEl('g', { class: 'urv-slice', 'data-action': spec.id, 'data-key': spec.key, role: 'menuitem' });
    const kx = WHEEL_HALF + 71 * Math.cos(mid), ky = WHEEL_HALF + 71 * Math.sin(mid);
    const lx = WHEEL_HALF + 104 * Math.cos(mid), ly = WHEEL_HALF + 104 * Math.sin(mid);
    const txt = svgEl('text', { class: 'urv-slice-lbl', x: lx.toFixed(1), y: ly.toFixed(1) });
    const y0 = ly - ((spec.lines.length - 1) * 10.5) * 0.5;
    spec.lines.forEach((ln, li) => txt.appendChild(svgEl('tspan', { x: lx.toFixed(1), y: (y0 + li * 10.5).toFixed(1) }, ln)));
    g.append(svgEl('path', { class: 'urv-wedge', d: wedgePath(WHEEL_HALF, WHEEL_HALF, R_INNER, R_OUTER, a0, a1) }), svgEl('text', { class: 'urv-slice-key', x: kx.toFixed(1), y: ky.toFixed(1) }, spec.key), txt);
    g.addEventListener('mouseenter', () => onHover(idx));
    g.addEventListener('mouseleave', () => onHover(-1));
    g.addEventListener('click', ev => { ev.stopPropagation(); onSelect(idx); });
    svg.appendChild(g); sliceNodes.push(g);
  });

  const hubTitle = svgEl('text', { class: 'urv-hub-title', x: WHEEL_HALF, y: WHEEL_HALF - 7 }, 'TACTICAL');
  const hubSub = svgEl('text', { class: 'urv-hub-sub', x: WHEEL_HALF, y: WHEEL_HALF + 11 }, 'TAB · 1-8 · ESC');
  svg.append(
    svgEl('circle', { cx: WHEEL_HALF, cy: WHEEL_HALF, r: R_INNER - 2, fill: 'url(#urv-hub-bg)', stroke: 'rgba(242,185,56,0.82)', 'stroke-width': 1.8 }),
    svgEl('circle', { cx: WHEEL_HALF, cy: WHEEL_HALF, r: R_INNER - 7, fill: 'none', stroke: 'rgba(242,185,56,0.28)', 'stroke-width': 1 }),
    hubTitle, hubSub
  );
  wheel.appendChild(svg);
  return { backdrop, wheel, sliceNodes, hubTitle, hubSub };
}

function isModalOrInputActive(target, unityHud) {
  if (target && (target.tagName === 'INPUT' || target.tagName === 'TEXTAREA' || target.tagName === 'SELECT' || target.isContentEditable)) return true;
  if (unityHud?.hasOpenModal?.()) return true;
  return Boolean(document.querySelector('.uh-dlg-card:not([hidden]), .uh-loot-overlay:not([hidden]), .uh-cc-drawer:not([hidden]), .uh-mm-overlay:not([hidden])'));
}

function getPlayerPosSafe(vp) {
  const p = vp?.getPlayerPos?.();
  return { x: Number(p?.x) || 0, y: Number(p?.y) || 0, z: Number(p?.z) || 0 };
}

function readLiveVitals(vp, extra, envState) {
  const ps = extra?.playtest?.getState?.() || null, body = extra?.unityHud?.bodyNeedsCtrl?.getUnitBody?.(0) || null;
  const p = getPlayerPosSafe(vp), fireWarm = Boolean(extra?.fireWater?.getFireHazardAt?.(p.x, p.z)?.warm);
  const rain = clamp01(Number(envState?.rainIntensity ?? envState?.rain01 ?? 0) || 0);
  const day01 = typeof envState?.day01 === 'number' ? clamp01(envState.day01) : 0.78;
  const hpPct = Number(ps?.player?.hpPct ?? ps?.health?.pct ?? body?.overallHpPct ?? 100);
  const bleeding = Boolean(ps?.health?.bleeding || ps?.player?.bleeding || (body?.bleedingCount || 0) > 0);
  const hungerPct = Number(ps?.needs?.hungerPct ?? ps?.needs?.hunger ?? (body ? (body.foodKcal / 2400) * 100 : 82));
  const thirstPct = Number(ps?.needs?.thirstPct ?? ps?.needs?.thirst ?? body?.hydrationPct ?? 86);
  const bodyTempC = Number(ps?.needs?.bodyTempC ?? body?.bodyTempC ?? 36.8);
  const nightStorm = (day01 < 0.35 && rain > 0.25) || rain > 0.65;
  const cold = bodyTempC < 35.6 || (!fireWarm && nightStorm);
  const inv = ps?.inventory;
  const overencumbered = Boolean(inv?.overencumbered || ps?.player?.overencumbered || (inv?.maxWeightKg > 0 && inv?.weightKg > inv.maxWeightKg));
  return { hpPct, bleeding, hungerPct, thirstPct, bodyTempC, cold, overencumbered, rain, day01, nightStorm };
}

function computeActivePills(v) {
  const pills = [];
  if (v.bleeding) pills.push(['BLEEDING', 'crit']);
  if (v.criticalHp || v.hpPct < 35) pills.push(['CRITICAL HP', 'crit']);
  if (v.hungry || v.hungerPct < 30) pills.push(['HUNGRY', 'warn']);
  if (v.thirsty || v.thirstPct < 30) pills.push(['THIRSTY', 'thirst']);
  if (v.cold || v.bodyTempC < 35.6) pills.push(['HYPOTHERMIA', 'cold']);
  if (v.overencumbered) pills.push(['OVERENCUMBERED', 'heavy']);
  return pills;
}

function issueSquadPosture(order, vp, extra) {
  const p = getPlayerPosSafe(vp);
  extra?.issueSquadOrder?.(order);
  if (extra?.st) extra.st.pendingSquadOrder = { order, x: p.x, z: p.z };
  extra?.playtest?.act?.('squad.order', { order, x: p.x, z: p.z });
}

function triggerCampfire(vp, extra) {
  const p = getPlayerPosSafe(vp), fx = p.x + 2.4, fy = p.y, fz = p.z + 2.0;
  if (extra?.fireWater?.spawnCampfire) extra.fireWater.spawnCampfire(fx, fy, fz);
  else if (extra?.fireWater?.spawnFire) extra.fireWater.spawnFire(fx, fy, fz, 'campfire');
  else extra?.fireWater?.ensureCampfireNear?.(p.x, p.z);
}

function triggerDigPlot(vp, extra) {
  const p = getPlayerPosSafe(vp), dx = p.x + 2.2, dy = p.y, dz = p.z + 1.5;
  if (extra?.digCrops?.startDig) extra.digCrops.startDig(dx, dy, dz, 'potato');
  else extra?.digCrops?.spawnPlot?.(dx, dy, dz);
}

function triggerBuildMode(extra) {
  const uh = extra?.unityHud;
  if (uh?.toggleBuildMode) uh.toggleBuildMode();
  else if (uh?.setBuildMode) uh.setBuildMode(!uh.getBuildState?.()?.buildMode);
  else document.querySelector('.uh-build-toggle, [data-uhbuild]')?.click();
}

function pollSquadAutoEngage(vp, extra, auto, pushCallout) {
  const activeEv = extra?.worldEvents?.getActiveEvent?.();
  if (activeEv?.id && activeEv.id !== auto.lastEventId) {
    auto.lastEventId = activeEv.id;
    pushCallout('RADIO', activeEv.title || activeEv.label || 'Sector event detected!', 'danger');
    return;
  }
  if (!vp?.squadStates?.size || !vp?.zStates?.size) return;
  for (const [sid, sq] of vp.squadStates) {
    let near = 0;
    for (const z of vp.zStates.values()) if (Math.hypot((z.x || 0) - (sq.x || 0), (z.z || 0) - (sq.z || 0)) <= 24) near++;
    if (!near) continue;
    const line = near >= 4 ? `Multiple infected (${near}) closing in — opening fire!` : COMBAT_LINES[auto.lineIdx++ % COMBAT_LINES.length];
    pushCallout(String(sq.name || `UNIT ${sid}`).toUpperCase(), line, near >= 4 ? 'danger' : 'combat');
    return;
  }
}

export function createUnityRadialVignettes(vp, extra, audio) {
  ensureStyles();
  const vigWrap = el('div', 'urv-vignette'), bloodLayer = el('div', 'urv-vig-layer urv-vig-blood'), frostLayer = el('div', 'urv-vig-layer urv-vig-frost');
  vigWrap.append(bloodLayer, frostLayer);
  const pillsWrap = el('div', 'urv-pills'), radioWrap = el('div', 'urv-radio');

  let radialOpen = false, squadPosture = 'Follow', radialOpens = 0, actionsExecuted = 0, lastActionId = null, totalCallouts = 0;
  let simTime = 0, lastBlood = 0, lastFrost = 0, lastPillSig = '', lastPillKeys = [], previewOverrides = null, lastEnv = null;
  const callouts = [], autoState = { accum: 0, lineIdx: 0, lastEventId: null };

  const pushCallout = (speaker, text, tone = 'combat') => {
    const spec = TONES[tone] || TONES.combat;
    while (callouts.length >= MAX_CALLOUTS) { const old = callouts.shift(); old.el.parentNode?.removeChild(old.el); }
    const card = el('div', 'urv-callout');
    card.style.setProperty('--urv-accent', spec.color);
    const head = el('div', 'urv-callout-head'), spk = el('span', 'urv-callout-spk');
    spk.append(el('span', 'urv-callout-led'), el('span', null, String(speaker || 'RADIO').toUpperCase()));
    head.append(spk, el('span', 'urv-callout-tag', spec.badge));
    card.append(head, el('div', 'urv-callout-txt', String(text || '')));
    radioWrap.appendChild(card);
    callouts.push({ el: card, age: 0, fading: false });
    totalCallouts++;
  };

  const actionHandlers = {
    follow: () => { squadPosture = 'Follow'; issueSquadPosture('Follow', vp, extra); pushCallout('SURVIVOR', 'Squad, form up on me!', 'cmd'); },
    hold: () => { squadPosture = 'Hold'; issueSquadPosture('Hold', vp, extra); pushCallout('SURVIVOR', 'Hold position and watch sectors!', 'cmd'); },
    campfire: () => { triggerCampfire(vp, extra); pushCallout('CAMP', 'Campfire lit — warming perimeter.', 'ok'); },
    dig: () => { triggerDigPlot(vp, extra); pushCallout('FARMING', 'Digging crop plot near camp.', 'ok'); },
    bandage: () => {
      extra?.playtest?.act?.('health.heal', { kind: 'bandage' });
      extra?.unityHud?.bodyNeedsCtrl?.applyMedical?.(0, 'Torso', 'bandage');
      pushCallout('MEDIC', 'Applying field bandage — bleeding stabilized.', 'ok');
    },
    horse: () => {
      const mounted = extra?.horse?.toggleMount?.();
      pushCallout('MOUNT', mounted ? 'Mounted horse — moving out.' : 'Dismounted horse.', 'cmd');
    },
    map: () => { extra?.unityHud?.openTab?.(extra.unityHud.worldMap ? 'Map' : 'map'); },
    build: () => { triggerBuildMode(extra); }
  };

  const setHovered = idx => {
    radial.sliceNodes.forEach((n, i) => n.classList.toggle('active', i === idx));
    const s = idx >= 0 ? SLICES[idx] : null;
    radial.hubTitle.textContent = s ? s.label : 'TACTICAL';
    radial.hubSub.textContent = s ? `[${s.key}] ${s.hint}` : 'TAB · 1-8 · ESC';
  };
  const closeRadial = () => {
    if (!radialOpen) return;
    radialOpen = false; radial.backdrop.hidden = true; radial.wheel.hidden = true; setHovered(-1);
  };
  const executeSlice = idx => {
    const spec = SLICES[idx];
    if (!spec) return;
    actionHandlers[spec.id]?.();
    audio?.playBank?.('ui.click', { volume: 0.55 });
    actionsExecuted++; lastActionId = spec.id; closeRadial();
  };
  const radial = buildRadialDom(executeSlice, setHovered, closeRadial);

  const openRadial = (cx, cy) => {
    radialOpen = true; radialOpens++;
    if (Number.isFinite(cx) && Number.isFinite(cy)) {
      const m = WHEEL_HALF + 10;
      radial.wheel.style.left = `${Math.round(Math.max(m, Math.min((window.innerWidth || 1280) - m, cx)))}px`;
      radial.wheel.style.top = `${Math.round(Math.max(m, Math.min((window.innerHeight || 720) - m, cy)))}px`;
    } else {
      radial.wheel.style.left = '50%'; radial.wheel.style.top = '50%';
    }
    setHovered(-1); radial.backdrop.hidden = false; radial.wheel.hidden = false;
    audio?.playBank?.('ui.click', { volume: 0.35 });
  };
  const toggleRadial = (cx, cy) => (radialOpen ? closeRadial() : openRadial(cx, cy));

  const syncPhysiology = envState => {
    const base = readLiveVitals(vp, extra, envState), v = previewOverrides ? { ...base, ...previewOverrides } : base;
    const hpSev = v.hpPct < 45 ? clamp01((45 - v.hpPct) / 45) : 0;
    const bloodBase = Math.max(hpSev * 0.92, v.bleeding ? 0.52 + hpSev * 0.4 : 0);
    const beatRate = v.bleeding || v.hpPct < 25 ? 5.2 : 3.2;
    lastBlood = bloodBase > 0 ? clamp01(bloodBase * (0.84 + 0.16 * (0.5 + 0.5 * Math.sin(simTime * beatRate)))) : 0;
    const frostBase = v.cold ? 0.72 : (v.nightStorm ? clamp01(0.32 + v.rain * 0.46) : 0);
    lastFrost = frostBase > 0 ? clamp01(frostBase * (0.9 + 0.1 * Math.sin(simTime * 1.4))) : 0;
    bloodLayer.style.opacity = lastBlood.toFixed(3); frostLayer.style.opacity = lastFrost.toFixed(3);

    const pills = computeActivePills(v), sig = pills.map(p => p[0]).join('|');
    if (sig === lastPillSig) return;
    lastPillSig = sig; lastPillKeys = pills.map(p => p[0]); clear(pillsWrap);
    for (const [label, cls] of pills) {
      const pEl = el('div', `urv-pill ${cls}`);
      pEl.append(el('span', 'urv-pill-dot'), el('span', null, label));
      pillsWrap.appendChild(pEl);
    }
  };

  const setPreviewState = overrides => { previewOverrides = overrides ? { ...overrides } : null; syncPhysiology(lastEnv); };

  const tick = (dt, envState) => {
    const step = Math.min(0.1, Math.max(0, Number(dt) || 0));
    simTime += step; if (envState !== undefined) lastEnv = envState;
    syncPhysiology(lastEnv);
    for (let i = callouts.length - 1; i >= 0; i--) {
      const c = callouts[i]; c.age += step;
      if (!c.fading && c.age >= CALLOUT_FADE_AT) { c.fading = true; c.el.classList.add('fading'); }
      if (c.age >= CALLOUT_TTL) { c.el.parentNode?.removeChild(c.el); callouts.splice(i, 1); }
    }
    autoState.accum += step;
    if (autoState.accum >= 11.5) { autoState.accum = 0; pollSquadAutoEngage(vp, extra, autoState, pushCallout); }
  };

  const onKeyDown = ev => {
    if (radialOpen && ev.key === 'Escape') { ev.preventDefault(); ev.stopPropagation(); closeRadial(); return; }
    if (radialOpen && ev.code?.startsWith('Digit')) {
      const idx = Number(ev.code.slice(5)) - 1;
      if (idx >= 0 && idx < SLICES.length) { ev.preventDefault(); executeSlice(idx); return; }
    }
    if (ev.key === 'Tab' && !ev.ctrlKey && !ev.altKey && !ev.metaKey) {
      if (!radialOpen && isModalOrInputActive(ev.target, extra?.unityHud)) return;
      ev.preventDefault(); toggleRadial();
    }
  };

  if (typeof document !== 'undefined' && document.body) document.body.append(vigWrap, pillsWrap, radioWrap, radial.backdrop, radial.wheel);
  if (typeof window !== 'undefined' && window.addEventListener) window.addEventListener('keydown', onKeyDown, true);
  syncPhysiology(null);

  const getStats = () => ({
    radialOpen, sliceCount: SLICES.length, squadPosture, radialOpens, actionsExecuted, lastActionId,
    bloodIntensity: Number(lastBlood.toFixed(3)), frostIntensity: Number(lastFrost.toFixed(3)),
    activePills: lastPillKeys.slice(), activeCallouts: callouts.length, totalCallouts, previewActive: previewOverrides !== null
  });
  const dispose = () => {
    closeRadial();
    if (typeof window !== 'undefined') window.removeEventListener?.('keydown', onKeyDown, true);
    for (const n of [vigWrap, pillsWrap, radioWrap, radial.backdrop, radial.wheel]) n.parentNode?.removeChild(n);
    callouts.length = 0;
  };
  return { tick, openRadial, closeRadial, toggleRadial, pushCallout, setPreviewState, getStats, dispose };
}
