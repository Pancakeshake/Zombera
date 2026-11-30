/* unity-dialogue-ui.js - Unity Zombera NpcDialogueService, DialoguePoliceStopPresenter
   & WantedStars HUD overlay for Game Sim. Pure DOM creation, crimson/gold HUD styling. */
import { el, clear } from './unity-hud-chrome.js';

const STYLE_ID = 'uh-dlg-wanted-style';
const NPC_SCAN_RANGE = 5.5, PURSUIT_HOLD_RANGE = 14, WANTED_DECAY_SEC = 32;
const POLICE_STOP_OPTIONS = [
  { id: 'police_surrender', label: 'Surrender — Comply & hand over stolen goods', tone: 'gold' },
  { id: 'police_bribe', label: 'Bribe Officer — Pay cash to look the other way', tone: '' },
  { id: 'police_talk_down', label: 'Talk Down — Persuade officer it was a misunderstanding', tone: '' },
  { id: 'police_intimidate', label: 'Intimidate — Stand your ground', tone: 'danger' },
  { id: 'police_flee', label: 'Flee — Break away and run (+1 Star)', tone: 'danger' }
];
const CIVILIAN_OPTIONS = [
  { id: 'npc_rumors', label: 'Ask Local Rumors', tone: '' },
  { id: 'npc_trade', label: 'Trade / Share Supplies', tone: 'gold' },
  { id: 'npc_recruit', label: 'Recruit to Squad', tone: '' },
  { id: 'npc_leave', label: 'Leave', tone: '' }
];
const OCCUPATIONS = ['Civilian', 'Mechanic', 'Nurse', 'Police Officer', 'Scavenger'];
const OCC_BADGE = { Civilian: 'CV', Mechanic: '⚙', Nurse: '+', 'Police Officer': '★', Scavenger: '◈' };
const SURVIVOR_NAMES = ['Marcus Vance', 'Elena Morales', 'Caleb Boone', 'Hannah Brooks', 'Devon Shaw', 'Nadia Patel', 'Owen Mercer', 'Tessa Quinn', 'Gabe Holloway', 'Claire Sato', 'Cole Donovan', 'Mina Alvarez'];
const OFFICER_NAMES = ['Officer R. Hayes', 'Officer K. Delgado', 'Deputy M. Grant', 'Sgt. D. Kowalski', 'Officer T. Reid', 'Officer L. Navarro'];

const UI_CSS = [
  '@keyframes uh-w-pulse{0%,100%{box-shadow:0 8px 24px rgba(0,0,0,.8),0 0 12px rgba(229,72,77,.38);border-color:rgba(229,72,77,.84)}50%{box-shadow:0 8px 24px rgba(0,0,0,.8),0 0 14px rgba(59,130,246,.44);border-color:rgba(96,165,250,.85)}}@keyframes uh-w-sos{0%,100%{box-shadow:0 8px 28px rgba(0,0,0,.86),0 0 18px rgba(239,68,68,.64);border-color:#ef4444}50%{box-shadow:0 8px 28px rgba(0,0,0,.86),0 0 12px rgba(242,185,56,.46);border-color:#f2b938}}',
  '.uh-wanted-hud{position:fixed;top:64px;right:18px;z-index:88;min-width:198px;padding:9px 13px;border-radius:5px;background:linear-gradient(180deg,rgba(26,10,14,.96),rgba(10,11,16,.97));border:1.5px solid rgba(229,72,77,.8);color:#f4ead6;font-family:\'ZomberaMontserrat\',\'Segoe UI\',system-ui,sans-serif;user-select:none;pointer-events:none;animation:uh-w-pulse 1.9s ease-in-out infinite}.uh-wanted-hud.shoot{animation:uh-w-sos .95s ease-in-out infinite;background:linear-gradient(180deg,rgba(56,12,16,.97),rgba(14,10,14,.98))}.uh-wanted-hud[hidden],.uh-dlg-wrap[hidden],.uh-dlg-notice[hidden]{display:none}',
  '.uh-wanted-top{display:flex;align-items:center;justify-content:space-between;gap:10px}.uh-wanted-stars{display:flex;gap:3px;font-size:18px;line-height:1}.uh-w-star{color:rgba(242,234,216,.24)}.uh-w-star.on{color:#f5c651;text-shadow:0 0 8px rgba(229,72,77,.85)}.uh-w-star.hot{color:#ff5a5f;text-shadow:0 0 10px rgba(245,198,81,.9)}.uh-w-status{font-size:10.5px;font-weight:900;letter-spacing:.1em;text-transform:uppercase;padding:2px 6px;border-radius:3px;background:rgba(185,28,28,.36);border:1px solid rgba(242,185,56,.5);color:#fde68a}.uh-wanted-hud.shoot .uh-w-status{background:rgba(220,38,38,.58);border-color:#fca5a5;color:#fff}.uh-w-sub{margin-top:5px;font-size:10.5px;font-weight:700;color:#d6cbb7;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;max-width:250px}',
  '.uh-dlg-wrap{position:fixed;left:50%;bottom:136px;transform:translateX(-50%);width:min(680px,94vw);z-index:92;font-family:\'ZomberaMontserrat\',\'Segoe UI\',system-ui,sans-serif;color:#f2ead8;user-select:none}.uh-dlg-card{background:linear-gradient(180deg,rgba(20,13,17,.97),rgba(9,10,15,.98));border:1.5px solid rgba(242,185,56,.78);border-radius:6px;box-shadow:0 22px 54px rgba(0,0,0,.86),inset 0 0 24px rgba(185,28,28,.14);overflow:hidden}.uh-dlg-card.police{border-color:rgba(229,72,77,.88);box-shadow:0 22px 54px rgba(0,0,0,.88),0 0 22px rgba(229,72,77,.28),inset 0 0 24px rgba(59,130,246,.14)}.uh-dlg-head{display:flex;align-items:center;justify-content:space-between;padding:8px 13px;background:linear-gradient(90deg,rgba(153,27,27,.4),rgba(242,185,56,.14) 55%,rgba(14,16,22,.94));border-bottom:1px solid rgba(242,185,56,.38)}.uh-dlg-card.police .uh-dlg-head{background:linear-gradient(90deg,rgba(185,28,28,.55),rgba(30,58,138,.42) 60%,rgba(14,16,22,.95));border-bottom-color:rgba(229,72,77,.5)}',
  '.uh-dlg-tag{font-size:11px;font-weight:900;letter-spacing:.12em;text-transform:uppercase;color:#f6d98c}.uh-dlg-close{border:1px solid rgba(242,185,56,.45);background:rgba(20,22,29,.9);color:#f2ead8;font:800 10px/1 inherit;letter-spacing:.08em;padding:5px 9px;border-radius:3px;cursor:pointer;text-transform:uppercase}.uh-dlg-close:hover{border-color:#f2b938;background:rgba(56,36,22,.95)}.uh-dlg-body{display:grid;grid-template-columns:152px 1fr;gap:14px;padding:12px 14px}.uh-dlg-spk{display:flex;flex-direction:column;align-items:center;text-align:center;gap:6px;padding-right:12px;border-right:1px solid rgba(242,185,56,.2)}.uh-dlg-avatar{width:62px;height:62px;border-radius:5px;border:1.5px solid rgba(242,185,56,.72);background:linear-gradient(180deg,rgba(127,29,29,.8),rgba(18,20,27,.95));display:flex;align-items:center;justify-content:center;font-size:21px;font-weight:900;color:#fae09a;overflow:hidden}.uh-dlg-avatar img{width:100%;height:100%;object-fit:cover;display:block}',
  '.uh-dlg-name{font-size:13px;font-weight:800;color:#f8eed5;line-height:1.2}.uh-dlg-occ{font-size:9.5px;font-weight:800;letter-spacing:.08em;text-transform:uppercase;padding:2px 7px;border-radius:3px;background:rgba(242,185,56,.16);border:1px solid rgba(242,185,56,.45);color:#f3cf72}.uh-dlg-occ.officer{background:rgba(30,64,175,.36);border-color:rgba(147,197,253,.65);color:#dbeafe}.uh-dlg-trust{width:100%;margin-top:2px}.uh-dlg-trust-row{display:flex;justify-content:space-between;font-size:9.5px;font-weight:800;text-transform:uppercase;color:#c9bfa9;margin-bottom:3px}.uh-dlg-trust-track{height:6px;border-radius:2px;background:rgba(24,26,34,.95);border:1px solid rgba(242,185,56,.3);overflow:hidden}.uh-dlg-trust-fill{height:100%;transition:width .18s ease}.uh-dlg-trust-fill.hostile{background:#dc2626}.uh-dlg-trust-fill.wary{background:#d97706}.uh-dlg-trust-fill.neutral{background:#eab308}.uh-dlg-trust-fill.friendly{background:#22c55e}',
  '.uh-dlg-main{display:flex;flex-direction:column;gap:8px;min-width:0}.uh-dlg-speech{margin:0;padding:10px 12px;min-height:64px;border-radius:4px;background:rgba(12,14,20,.88);border:1px solid rgba(255,255,255,.08);font-size:13px;line-height:1.45;color:#f5efe0}.uh-dlg-notice{padding:5px 9px;border-radius:3px;font-size:11px;font-weight:700;color:#f7d98a;background:rgba(242,185,56,.12);border-left:2.5px solid #f2b938}.uh-dlg-choices{display:flex;flex-direction:column;gap:5px;padding:0 14px 12px}.uh-dlg-choice{display:flex;align-items:center;gap:9px;width:100%;text-align:left;padding:7px 10px;border-radius:4px;border:1px solid rgba(242,185,56,.34);background:rgba(20,22,30,.92);color:#f3ebd8;font:700 12px/1.25 inherit;cursor:pointer}.uh-dlg-choice:hover{border-color:#f2b938;background:rgba(52,36,22,.94);color:#fff}.uh-dlg-choice.gold{border-color:rgba(242,185,56,.62);background:rgba(48,37,16,.88)}.uh-dlg-choice.danger{border-color:rgba(229,72,77,.58);background:rgba(86,20,26,.68);color:#ffe4e6}.uh-dlg-choice.danger:hover{border-color:#f87171;background:rgba(130,28,35,.86)}.uh-dlg-key{display:inline-flex;align-items:center;justify-content:center;min-width:22px;height:20px;padding:0 4px;border-radius:3px;background:rgba(242,185,56,.2);border:1px solid rgba(242,185,56,.58);color:#f9de8e;font-size:10.5px;font-weight:900;flex:0 0 auto}'
].join('\n');

const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));
const isTyping = t => Boolean(t && (t.tagName === 'INPUT' || t.tagName === 'TEXTAREA' || t.tagName === 'SELECT'));
const wantedStatusLabel = s => (s >= 4 ? 'SHOOT ON SIGHT' : (s >= 2 ? 'POLICE PURSUIT' : (s === 1 ? 'WANTED' : 'CLEAR')));
const trustInfo = v => (v < 25 ? { label: 'Hostile', cls: 'hostile' } : v < 45 ? { label: 'Wary', cls: 'wary' } : v < 70 ? { label: 'Neutral', cls: 'neutral' } : { label: 'Friendly', cls: 'friendly' });
const initialsOf = name => { const p = String(name || 'SV').trim().split(/\s+/).filter(Boolean); return ((p[0]?.[0] || 'S') + (p[1]?.[0] || p[0]?.[1] || '')).toUpperCase(); };
function hashStr(s) {
  let h = 2166136261;
  for (let i = 0, str = String(s || ''); i < str.length; i++) h = Math.imul(h ^ str.charCodeAt(i), 16777619);
  return h >>> 0;
}
function ensureStyles() {
  if (typeof document === 'undefined' || !document.head || document.getElementById(STYLE_ID)) return;
  const s = document.createElement('style'); s.id = STYLE_ID; s.textContent = UI_CSS; document.head.appendChild(s);
}
function normalizeNpc(raw, fallbackOfficer) {
  const src = raw || {}, id = String(src.id ?? src.pedId ?? src.name ?? (fallbackOfficer ? 'officer_1' : 'npc_1')), h = hashStr(id);
  const rawOcc = String(src.occupation || src.role || src.job || src.kind || '').trim();
  const isOfficer = Boolean(fallbackOfficer || src.isOfficer || src.isPolice || /police|officer|cop|deputy|sheriff/i.test(rawOcc) || (!rawOcc && h % 6 === 0));
  const occupation = isOfficer ? 'Police Officer' : (OCCUPATIONS.includes(rawOcc) ? rawOcc : OCCUPATIONS[h % OCCUPATIONS.length === 3 ? 0 : h % OCCUPATIONS.length]);
  const name = String(src.name || (isOfficer ? OFFICER_NAMES[h % OFFICER_NAMES.length] : SURVIVOR_NAMES[h % SURVIVOR_NAMES.length]));
  return { id, name, occupation, isOfficer, portraitUrl: src.portraitUrl || src.customPortraitUrl || '', x: Number(src.x ?? 0), y: Number(src.y ?? 0), z: Number(src.z ?? 0), dist: Number(src.dist ?? 0) };
}
function* iterEntries(src) {
  if (!src) return;
  if (typeof src.entries === 'function') { for (const pair of src.entries()) yield pair; return; }
  if (Array.isArray(src)) for (let i = 0; i < src.length; i++) yield [src[i]?.id ?? i, src[i]];
}
function countNearbyZombies(vp, p) {
  if (!vp?.zStates || !p) return 0;
  let n = 0;
  for (const [, z] of iterEntries(vp.zStates)) if (z && Math.hypot((z.x || 0) - p.x, (z.z || 0) - p.z) <= 28) n++;
  return n;
}
function readWorldContext(extra, frame, p) {
  const ps = extra?.playtest?.getState?.() || {}, wm = ps.worldMeta || {};
  return { day: Number(frame?.day ?? wm.day ?? extra?.st?.day ?? 1), weather: String(frame?.weather ?? wm.weather ?? extra?.st?.weather ?? 'Overcast'), nearbyZombies: countNearbyZombies(extra?.vp, p), squadCount: Array.isArray(ps.squad?.members) ? ps.squad.members.length : (extra?.vp?.squadStates?.size || 1) };
}
function buildGreeting(npc, mode, stars, ctx) {
  if (mode === 'police_stop') {
    return stars >= 4
      ? `"Hands where I can see them! Dispatch flagged you SHOOT ON SIGHT (${stars}★). One wrong move and I open fire!"`
      : `"Hold it right there! You're carrying ${stars}★ wanted heat on Day ${ctx.day}. Keep your hands visible and explain yourself."`;
  }
  if (ctx.nearbyZombies >= 2) return `"Keep your voice down — I counted ${ctx.nearbyZombies} infected moving nearby in this ${ctx.weather.toLowerCase()} haze. What do you need?"`;
  return `"Day ${ctx.day} and this ${ctx.weather.toLowerCase()} sky isn't helping. ${npc.occupation} trying to stay breathing — what's on your mind?"`;
}
function scanPeds(peds, p, best) {
  let cur = best;
  for (const [key, ped] of iterEntries(peds)) {
    if (!ped || typeof ped.x !== 'number' || typeof ped.z !== 'number') continue;
    const d = Math.hypot(ped.x - p.x, ped.z - p.z);
    if (d <= NPC_SCAN_RANGE && (!cur || d < cur.dist)) cur = normalizeNpc({ ...ped, id: ped.id ?? key, y: ped.y ?? p.y ?? 0, dist: d }, false);
  }
  return cur;
}
function scanBuildingResidents(b, p, cur) {
  const bx = Number(b?.x ?? b?.centerX ?? b?.cx), bz = Number(b?.z ?? b?.centerZ ?? b?.cz);
  if (!Number.isFinite(bx) || !Number.isFinite(bz) || !Array.isArray(b.residents)) return cur;
  for (let i = 0; i < b.residents.length; i++) {
    const r = b.residents[i], rx = typeof r?.x === 'number' ? r.x : bx, rz = typeof r?.z === 'number' ? r.z : bz;
    const d = Math.hypot(rx - p.x, rz - p.z);
    if (d <= NPC_SCAN_RANGE && (!cur || d < cur.dist)) cur = normalizeNpc({ ...r, id: r?.id ?? `res_${b.id || 0}_${i}`, x: rx, y: Number(r?.y ?? b.y ?? p.y ?? 0), z: rz, dist: d }, false);
  }
  return cur;
}
function buildDom(onClose) {
  const wantedRoot = el('aside', 'uh-wanted-hud');
  wantedRoot.style.cssText = 'position:fixed;top:64px;right:18px;z-index:88;background:rgba(20,10,14,.96);color:#f4ead6;';
  wantedRoot.hidden = true;
  const wStarsEl = el('div', 'uh-wanted-stars'), wStatusEl = el('span', 'uh-w-status', 'WANTED'), wSubEl = el('div', 'uh-w-sub', ''), wTop = el('div', 'uh-wanted-top');
  wTop.append(wStarsEl, wStatusEl); wantedRoot.append(wTop, wSubEl);
  const dlgWrap = el('section', 'uh-dlg-wrap');
  dlgWrap.style.cssText = 'position:fixed;left:50%;bottom:136px;transform:translateX(-50%);z-index:92;max-width:680px;';
  dlgWrap.setAttribute('role', 'dialog'); dlgWrap.setAttribute('aria-label', 'NPC Dialogue'); dlgWrap.hidden = true;
  const dlgCard = el('div', 'uh-dlg-card'), dlgTag = el('span', 'uh-dlg-tag', 'NPC DIALOGUE'), closeBtn = el('button', 'uh-dlg-close', 'CLOSE [ESC]');
  closeBtn.type = 'button'; closeBtn.addEventListener('click', onClose);
  const dlgHead = el('header', 'uh-dlg-head'); dlgHead.append(dlgTag, closeBtn);
  const avatarEl = el('div', 'uh-dlg-avatar', 'SV'), nameEl = el('div', 'uh-dlg-name', 'Survivor'), occEl = el('span', 'uh-dlg-occ', 'Civilian');
  const trustLblEl = el('span', null, 'Neutral'), trustNumEl = el('span', null, '50%'), trustFill = el('div', 'uh-dlg-trust-fill neutral');
  const trustRow = el('div', 'uh-dlg-trust-row'), trustTrack = el('div', 'uh-dlg-trust-track'), trustBox = el('div', 'uh-dlg-trust'), spkCol = el('div', 'uh-dlg-spk');
  trustRow.append(trustLblEl, trustNumEl); trustTrack.appendChild(trustFill); trustBox.append(trustRow, trustTrack); spkCol.append(avatarEl, nameEl, occEl, trustBox);
  const speechEl = el('p', 'uh-dlg-speech', ''), noticeEl = el('div', 'uh-dlg-notice', ''), mainCol = el('div', 'uh-dlg-main'), dlgBody = el('div', 'uh-dlg-body'), choicesEl = el('div', 'uh-dlg-choices');
  noticeEl.hidden = true; mainCol.append(speechEl, noticeEl); dlgBody.append(spkCol, mainCol); dlgCard.append(dlgHead, dlgBody, choicesEl); dlgWrap.appendChild(dlgCard);
  if (typeof document !== 'undefined' && document.body) document.body.append(wantedRoot, dlgWrap);
  return { wantedRoot, wStarsEl, wStatusEl, wSubEl, dlgWrap, dlgCard, dlgTag, avatarEl, nameEl, occEl, trustLblEl, trustNumEl, trustFill, speechEl, noticeEl, choicesEl };
}

export function createUnityDialogueAndWanted(extra, audio) {
  ensureStyles();
  const wanted = { stars: 0, reason: '', decaySec: 0, forceVisible: false, hasStolenGoods: false, lastBackendStars: null, totalCrimes: 0, stopsResolved: 0 };
  const dlg = { open: false, mode: 'npc', npc: null, speech: '', notice: '', options: [], closeTimer: 0, tradedIds: new Set(), recruitedIds: new Set() };
  const trustByNpc = new Map();
  const stats = { dialoguesOpened: 0, policeStopsOpened: 0, crimesReported: 0, rumorsAsked: 0, tradesDone: 0, recruitsSucceeded: 0, choicesMade: 0, lastResolution: '' };
  let lastFrame = null, lastPlayerPos = null, uiRefreshAccum = 0;

  const dom = buildDom(() => close());
  const playSfx = (key, volume = 0.7) => { if (audio && typeof audio.playBank === 'function') audio.playBank(key, { volume }); };
  const syncWorld = () => { extra?.unityHud?.renderAll?.(); extra?.stepNow?.(1); };
  const getTrust = npc => (trustByNpc.has(npc.id) ? trustByNpc.get(npc.id) : (npc.isOfficer ? 35 : 50));
  const addTrust = (npc, d) => { const v = clamp(getTrust(npc) + d, 0, 100); trustByNpc.set(npc.id, v); return v; };
  const resolvePortraitUrl = npc => npc.portraitUrl || extra?.unityHud?.getPortraitUrl?.(npc) || (extra?.atlas?.portraitUrl ? extra.atlas.portraitUrl(hashStr(npc.id) % 3) : '') || '';
  async function safeAct(action, payload) {
    const pt = extra?.playtest;
    if (!pt || typeof pt.act !== 'function') return null;
    try { return await pt.act(action, payload || {}); } catch { return null; }
  }
  function renderWanted() {
    const show = wanted.stars > 0 || wanted.forceVisible;
    dom.wantedRoot.hidden = !show;
    if (!show) return;
    dom.wantedRoot.classList.toggle('shoot', wanted.stars >= 4);
    clear(dom.wStarsEl);
    for (let i = 1; i <= 5; i++) {
      const on = i <= wanted.stars;
      dom.wStarsEl.appendChild(el('span', on ? (wanted.stars >= 4 ? 'uh-w-star hot' : 'uh-w-star on') : 'uh-w-star', on ? '★' : '☆'));
    }
    dom.wStatusEl.textContent = wantedStatusLabel(wanted.stars);
    const tail = wanted.stars >= 4 ? 'Lethal Force Authorized' : (wanted.stars > 0 ? `Cooling ${Math.ceil(wanted.decaySec)}s` : 'No Active Warrants');
    dom.wSubEl.textContent = wanted.reason ? `${wanted.reason} · ${tail}` : tail;
  }
  function renderDialogue() {
    dom.dlgWrap.hidden = !dlg.open;
    if (!dlg.open || !dlg.npc) return;
    const npc = dlg.npc, isPolice = dlg.mode === 'police_stop', trust = getTrust(npc), ti = trustInfo(trust);
    dom.dlgCard.classList.toggle('police', isPolice);
    dom.dlgTag.textContent = isPolice ? `POLICE STOP · ${wanted.stars}★ ${wantedStatusLabel(wanted.stars)}` : 'NPC DIALOGUE';
    clear(dom.avatarEl);
    const pUrl = resolvePortraitUrl(npc);
    if (pUrl) { const img = el('img'); img.src = pUrl; img.alt = npc.name; dom.avatarEl.appendChild(img); }
    else dom.avatarEl.textContent = npc.isOfficer ? OCC_BADGE['Police Officer'] : initialsOf(npc.name);
    dom.nameEl.textContent = npc.name; dom.occEl.textContent = `${OCC_BADGE[npc.occupation] || '•'} ${npc.occupation}`; dom.occEl.classList.toggle('officer', npc.isOfficer);
    dom.trustLblEl.textContent = ti.label; dom.trustNumEl.textContent = `${trust}%`;
    dom.trustFill.className = `uh-dlg-trust-fill ${ti.cls}`; dom.trustFill.style.width = `${trust}%`;
    dom.speechEl.textContent = dlg.speech; dom.noticeEl.textContent = dlg.notice; dom.noticeEl.hidden = !dlg.notice;
    clear(dom.choicesEl);
    dlg.options.forEach((opt, i) => {
      const btn = el('button', `uh-dlg-choice${opt.tone ? ' ' + opt.tone : ''}`);
      btn.type = 'button'; btn.dataset.optionId = opt.id;
      btn.append(el('span', 'uh-dlg-key', `[${i + 1}]`), el('span', null, opt.label));
      btn.addEventListener('click', () => chooseOption(i));
      dom.choicesEl.appendChild(btn);
    });
  }
  function setWantedStars(n, reason, opts) {
    const next = clamp(Math.round(Number(n) || 0), 0, 5);
    wanted.stars = next; wanted.reason = next > 0 ? String(reason || wanted.reason || 'Disturbance') : ''; wanted.decaySec = next > 0 ? WANTED_DECAY_SEC : 0;
    if (opts && typeof opts.forceVisible === 'boolean') wanted.forceVisible = opts.forceVisible;
    if (next === 0) wanted.hasStolenGoods = false;
    renderWanted();
    return getWantedState();
  }
  function reportCrime(reason, addStars = 1) {
    const why = String(reason || 'Unlawful Conduct');
    if (/stol|loot|theft|shoplift/i.test(why)) wanted.hasStolenGoods = true;
    wanted.totalCrimes++; stats.crimesReported++;
    setWantedStars(wanted.stars + Math.max(1, Math.round(Number(addStars) || 1)), why);
    playSfx('ui.error', 0.72);
    return getWantedState();
  }
  function syncBackendWanted() {
    const sObj = extra?.playtest?.getState?.(), w = sObj?.worldMeta?.wanted || sObj?.wanted, raw = w ? (w.stars ?? w.wantedStars) : null;
    if (raw === null || raw === undefined || !Number.isFinite(Number(raw))) return;
    const s = clamp(Math.round(Number(raw)), 0, 5);
    if (s === wanted.lastBackendStars) return;
    wanted.lastBackendStars = s;
    if (s !== wanted.stars) setWantedStars(s, w.lastCrime || w.phase || wanted.reason);
  }
  function openDialogue(npc, mode, options, sfx) {
    const ctx = readWorldContext(extra, lastFrame, lastPlayerPos);
    dlg.open = true; dlg.mode = mode; dlg.npc = npc; dlg.closeTimer = 0; dlg.notice = '';
    dlg.speech = buildGreeting(npc, mode, wanted.stars, ctx); dlg.options = options.slice();
    playSfx(sfx, 0.65); renderDialogue();
  }
  const openNpcDialogue = raw => { stats.dialoguesOpened++; openDialogue(normalizeNpc(raw, false), 'npc', CIVILIAN_OPTIONS, 'ui.click'); };
  const openPoliceStop = raw => { if (wanted.stars < 1) setWantedStars(1, 'Police Inspection'); stats.policeStopsOpened++; openDialogue(normalizeNpc(raw, true), 'police_stop', POLICE_STOP_OPTIONS, 'ui.error'); };
  const close = () => { if (!dlg.open) return; dlg.open = false; dlg.closeTimer = 0; dom.dlgWrap.hidden = true; };
  function finishPoliceStop(speech, notice, sfx, resolution, delaySec = 2.6) {
    dlg.speech = speech; dlg.notice = notice; dlg.closeTimer = delaySec;
    dlg.options = [{ id: 'npc_leave', label: 'Continue / Close', tone: 'gold' }];
    stats.lastResolution = resolution; wanted.stopsResolved++;
    playSfx(sfx, 0.78); renderWanted(); renderDialogue();
  }
  const policeHandlers = {
    police_surrender(npc) {
      const had = wanted.hasStolenGoods; setWantedStars(0, ''); addTrust(npc, 12); safeAct('wanted.clear', { resolution: 'police_surrender' }).then(syncWorld);
      finishPoliceStop('"Smart choice. Stay calm — stolen items are confiscated and your warrant is cleared."', had ? 'Stolen goods surrendered · Wanted cleared (0★).' : 'Complied with officer · Wanted cleared (0★).', 'ui.confirm', 'police_surrender');
    },
    police_bribe(npc) {
      const cost = Math.max(75, wanted.stars * 75);
      if (wanted.stars >= 4) { addTrust(npc, -15); finishPoliceStop('"Trying to buy off a SHOOT ON SIGHT warrant? Keep your dirty cash and back off!"', `Bribe rejected at ${wanted.stars}★ — too much heat.`, 'ui.error', 'police_bribe_failed'); return; }
      setWantedStars(0, ''); safeAct('wanted.clear', { resolution: 'police_bribe', cost }).then(syncWorld);
      finishPoliceStop(`"Never saw you, citizen. $${cost} buys a short memory — move along."`, `Paid $${cost} bribe · Wanted cleared (0★).`, 'ui.confirm', 'police_bribe');
    },
    police_talk_down(npc) {
      if (wanted.stars > 2 && getTrust(npc) < 45) { finishPoliceStop('"Save the excuses! Dispatch already logged your description — step back!"', `Persuasion failed at ${wanted.stars}★.`, 'ui.error', 'police_talk_down_failed'); return; }
      const next = wanted.stars <= 2 ? 0 : wanted.stars - 1; setWantedStars(next, next ? wanted.reason : ''); addTrust(npc, 10);
      if (next === 0) safeAct('wanted.clear', { resolution: 'police_talk_down' }).then(syncWorld);
      finishPoliceStop('"Alright, sounds like chaos out there got wires crossed. Keep it steady."', next === 0 ? 'Persuaded officer · Wanted cleared (0★).' : `Heat eased to ${next}★ (+10 Trust).`, 'ui.confirm', 'police_talk_down');
    },
    police_intimidate(npc, ctx) {
      if (wanted.stars <= 2 && (ctx.squadCount >= 2 || getTrust(npc) >= 55)) {
        const next = Math.max(0, wanted.stars - 1); setWantedStars(next, next ? wanted.reason : '');
        if (next === 0) safeAct('wanted.clear', { resolution: 'police_intimidate' }).then(syncWorld);
        finishPoliceStop('"Easy... I am not dying over a petty citation today. Get out of my sight."', `Officer backed down · Wanted reduced to ${next}★.`, 'ui.confirm', 'police_intimidate'); return;
      }
      addTrust(npc, -20); reportCrime('Intimidating an Officer', 1);
      finishPoliceStop('"Threatening an officer?! Calling backup — escalating warrant immediately!"', `Intimidation backfired! Escalated to ${wanted.stars}★.`, 'ui.error', 'police_intimidate_failed');
    },
    police_flee(npc) {
      addTrust(npc, -25); reportCrime('Fled Police Stop', 1);
      finishPoliceStop('"Suspect is breaking away on foot! All units converge — +1★ pursuit!"', `Fled stop! Wanted escalated to ${wanted.stars}★.`, 'ui.error', 'police_flee', 1.8);
    }
  };
  const civilianHandlers = {
    npc_rumors(npc, ctx) {
      stats.rumorsAsked++; addTrust(npc, 8);
      const threat = ctx.nearbyZombies > 0 ? `${ctx.nearbyZombies} infected prowling this block` : 'streets look quiet right now';
      dlg.speech = `"Word on Day ${ctx.day}: ${threat}, and scavengers hit the corner clinic before the ${ctx.weather.toLowerCase()} rolled in."`;
      dlg.notice = 'Sector intel updated (+8 Trust).'; playSfx('ui.confirm', 0.65); renderDialogue();
    },
    npc_trade(npc) {
      stats.tradesDone++; const first = !dlg.tradedIds.has(npc.id); dlg.tradedIds.add(npc.id); addTrust(npc, first ? 10 : 4);
      const nearby = extra?.playtest?.getState?.()?.inventory?.nearbyLoot || [];
      (nearby.length ? safeAct('inventory.loot', { instanceId: nearby[0].instanceId }) : safeAct('inventory.refill_loot', { label: `${npc.name} Trade` })).then(syncWorld);
      dlg.speech = first ? '"Here — take a spare med-kit and canned rations. Watch your back out there."' : '"Already shared most of my pack, but take this spare bandage for the road."';
      dlg.notice = first ? 'Exchanged medical/food supplies (+10 Trust).' : 'Shared spare rations (+4 Trust).'; playSfx('ui.confirm', 0.72); renderDialogue();
    },
    npc_recruit(npc, ctx) {
      if (dlg.recruitedIds.has(npc.id)) { dlg.speech = '"Already riding with your squad — point the way, leader."'; dlg.notice = `${npc.name} is already in your squad.`; playSfx('ui.click', 0.5); renderDialogue(); return; }
      const trust = getTrust(npc);
      if (trust >= 40 || (trust + (hashStr(npc.id + ctx.day) % 35)) >= 55) {
        dlg.recruitedIds.add(npc.id); stats.recruitsSucceeded++; addTrust(npc, 15); safeAct('squad.recruit', { name: npc.name, occupation: npc.occupation }).then(syncWorld);
        dlg.speech = `"Count me in. Better odds surviving Day ${ctx.day} together than alone."`; dlg.notice = `${npc.name} (${npc.occupation}) recruited to squad!`; playSfx('ui.confirm', 0.8); renderDialogue(); return;
      }
      dlg.speech = '"I barely know you. Share supplies or talk first before asking me to follow you."'; dlg.notice = `Recruit declined — build Trust to 40%+ (currently ${trust}%).`; playSfx('ui.error', 0.65); renderDialogue();
    }
  };
  function chooseOption(idxOrId) {
    if (!dlg.open || !dlg.npc) return;
    const opt = typeof idxOrId === 'number' ? dlg.options[idxOrId] : dlg.options.find(o => o.id === idxOrId);
    if (!opt) return;
    stats.choicesMade++;
    if (opt.id === 'npc_leave') { playSfx('ui.click', 0.45); close(); return; }
    const handler = (dlg.mode === 'police_stop' ? policeHandlers : civilianHandlers)[opt.id];
    if (handler) handler(dlg.npc, readWorldContext(extra, lastFrame, lastPlayerPos));
  }
  function scanNearestNpc(playerPos, vp, st) {
    if (!playerPos || typeof playerPos.x !== 'number' || typeof playerPos.z !== 'number') return null;
    let best = scanPeds(vp?.pedStates, playerPos, null);
    const bldgs = st?.lastFrame?.peekBuildings || vp?.lastFrame?.peekBuildings;
    if (Array.isArray(bldgs)) for (const b of bldgs) best = scanBuildingResidents(b, playerPos, best);
    if (!best) return null;
    const isStop = wanted.stars > 0 && best.isOfficer;
    return { kind: isStop ? 'police_stop' : 'npc_talk', id: best.id, name: best.name, occupation: best.occupation, isOfficer: best.isOfficer, x: best.x, y: best.y + 1.75, z: best.z, dist: best.dist, label: isStop ? `Police Stop (${best.name})` : `Talk to ${best.name}` };
  }
  function hasOfficerNearby(p) {
    if (!p || !extra?.vp?.pedStates) return false;
    for (const [k, ped] of iterEntries(extra.vp.pedStates)) {
      if (ped && typeof ped.x === 'number' && typeof ped.z === 'number' && Math.hypot(ped.x - p.x, ped.z - p.z) <= PURSUIT_HOLD_RANGE && normalizeNpc({ ...ped, id: ped.id ?? k }, false).isOfficer) return true;
    }
    return false;
  }
  function tick(dt, playerPos, frame) {
    const step = Math.max(0, Number(dt) || 0);
    if (playerPos) lastPlayerPos = playerPos;
    if (frame) lastFrame = frame;
    syncBackendWanted();
    if (dlg.open && dlg.closeTimer > 0 && (dlg.closeTimer -= step) <= 0) close();
    if (wanted.stars <= 0 || dlg.open || hasOfficerNearby(playerPos)) return;
    wanted.decaySec -= step;
    if (wanted.decaySec <= 0) { setWantedStars(wanted.stars - 1, wanted.stars > 1 ? wanted.reason : ''); return; }
    if ((uiRefreshAccum += step) >= 0.5) { uiRefreshAccum = 0; renderWanted(); }
  }
  function onKeyDown(ev) {
    if (!dlg.open || isTyping(ev.target)) return;
    if (ev.key === 'Escape') { ev.preventDefault(); ev.stopPropagation(); close(); return; }
    const d = /^Digit([1-5])$/.exec(ev.code || '') || /^([1-5])$/.exec(ev.key || '');
    if (d) { ev.preventDefault(); ev.stopPropagation(); chooseOption(Number(d[1]) - 1); }
  }
  if (typeof window !== 'undefined') window.addEventListener('keydown', onKeyDown, true);
  const getWantedState = () => ({ stars: wanted.stars, status: wantedStatusLabel(wanted.stars), stoppable: wanted.stars >= 1 && wanted.stars <= 3, shootOnSight: wanted.stars >= 4, reason: wanted.reason, decaySec: Math.max(0, Number(wanted.decaySec.toFixed(1))), hasStolenGoods: wanted.hasStolenGoods, totalCrimes: wanted.totalCrimes, stopsResolved: wanted.stopsResolved });
  const getStats = () => ({ ...stats, open: dlg.open, mode: dlg.mode, wantedStars: wanted.stars, trackedNpcs: trustByNpc.size });
  function dispose() {
    close();
    if (typeof window !== 'undefined') window.removeEventListener('keydown', onKeyDown, true);
    if (dom.wantedRoot.parentNode) dom.wantedRoot.parentNode.removeChild(dom.wantedRoot);
    if (dom.dlgWrap.parentNode) dom.dlgWrap.parentNode.removeChild(dom.dlgWrap);
  }
  return { tick, isOpen: () => dlg.open, close, scanNearestNpc, openNpcDialogue, openPoliceStop, triggerPoliceStop: openPoliceStop, reportCrime, getWantedState, setWantedStars, getStats, dispose };
}
