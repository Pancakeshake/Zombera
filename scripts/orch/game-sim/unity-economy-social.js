/* unity-economy-social.js - Unity Zombera NPC Trader & Economy Shop Modal (02_World/Economy)
   with Faction Standing price modifiers and Squadmate Morale & Social Traits (03_Characters/Social).
   Pure DOM creation (document.createElement / textContent); zero external URLs. */
import { el, clear } from './unity-hud-chrome.js';

const STYLE_ID = 'ues-economy-social-style';
const DEFAULT_VENDOR = 'MARA CHEN · RIVERFRONT TRADERS';
const CATEGORIES = Object.freeze(['ALL', 'WEAPONS', 'MEDICAL', 'FOOD', 'BASE']);
const FACTION_DEFAULTS = Object.freeze({
  red_cross_medics: 65, survivor_coalition: 35, rural_homesteaders: 25, metro_police: 10, military_remnant: 0, raider_syndicate: -60
});
const VENDOR_CATALOG = Object.freeze([
  ['m4_carbine', 'M4 Carbine', 'WEAPONS', 260, 2], ['ammo_9mm', '9mm Ammo x30', 'WEAPONS', 45, 8],
  ['ammo_556', '5.56mm NATO x30', 'WEAPONS', 65, 6], ['trauma_medkit', 'Trauma Medkit', 'MEDICAL', 85, 4],
  ['field_bandage', 'Field Bandage x3', 'MEDICAL', 30, 10], ['antibiotics', 'Antibiotics', 'MEDICAL', 70, 5],
  ['military_mre', 'Military MRE', 'FOOD', 35, 9], ['clean_water', 'Clean Water x2', 'FOOD', 24, 12],
  ['gas_can', 'Gas Can (5L)', 'BASE', 55, 4], ['steel_plates', 'Steel Plates x4', 'BASE', 90, 5],
  ['molotov', 'Molotov Cocktail', 'WEAPONS', 40, 6], ['frag_grenade', 'Frag Grenade', 'WEAPONS', 75, 4]
].map(([itemId, name, cat, basePrice, initStock]) => Object.freeze({ itemId, name, cat, basePrice, initStock })));
const STARTER_SALVAGE = Object.freeze([
  ['scrap_electronics', 'Scrap Electronics', 'BASE', 48, 2], ['copper_wiring', 'Copper Wiring', 'BASE', 30, 3],
  ['gold_watch', 'Gold Watch', 'BASE', 105, 1], ['canned_peaches', 'Canned Peaches', 'FOOD', 22, 2],
  ['spare_pistol_mag', 'Spare Pistol Mag', 'WEAPONS', 36, 2]
].map(([itemId, name, cat, baseValue, qty]) => Object.freeze({ itemId, name, cat, baseValue, qty })));
const DEFAULT_SQUAD = Object.freeze([
  { slot: 0, name: 'Survivor', morale: 84, traits: ['Squad Leader', 'Iron Nerves'], bond: 'Trusted Ally' },
  { slot: 1, name: 'Elena', morale: 88, traits: ['Field Medic', 'Empath'], bond: 'Trusted Ally' },
  { slot: 2, name: 'Marcus', morale: 76, traits: ['Sharpshooter', 'Stoic'], bond: 'Trusted Ally' },
  { slot: 3, name: 'Devon', morale: 72, traits: ['Scavenger', 'Resourceful'], bond: 'Trusted Ally' }
]);

const UES_CSS = [
  '.ues-backdrop{position:fixed;inset:0;z-index:68;background:rgba(4,6,10,.76);backdrop-filter:blur(3px);display:flex;align-items:center;justify-content:center;font-family:\'ZomberaMontserrat\',\'Segoe UI\',system-ui,sans-serif;color:#f2ead8;user-select:none}.ues-backdrop[hidden],.ues-notice[hidden]{display:none}',
  '.ues-modal{width:min(880px,94vw);max-height:82vh;z-index:68;display:flex;flex-direction:column;background:linear-gradient(180deg,rgba(14,16,22,.98),rgba(8,10,14,.98));border:1.5px solid rgba(242,185,56,.78);border-radius:6px;box-shadow:0 24px 56px rgba(0,0,0,.86),inset 0 0 24px rgba(242,185,56,.08);overflow:hidden}',
  '.ues-head{display:flex;align-items:center;justify-content:space-between;gap:12px;flex-wrap:wrap;padding:12px 16px;background:linear-gradient(90deg,rgba(242,185,56,.16),rgba(14,16,22,.94) 58%);border-bottom:1px solid rgba(242,185,56,.42)}.ues-flex{display:flex;align-items:center;gap:8px;flex-wrap:wrap;min-width:0}.ues-title{font-size:15px;font-weight:800;letter-spacing:.09em;color:#f6e6be;text-transform:uppercase}',
  '.ues-standing{font-size:10px;font-weight:800;letter-spacing:.07em;padding:3px 8px;border-radius:3px;border:1px solid currentColor;background:rgba(12,15,22,.88);text-transform:uppercase}.ues-cash-pill{font-size:11.5px;font-weight:800;letter-spacing:.05em;padding:4px 9px;border-radius:3px;background:rgba(20,24,33,.94);border:1px solid rgba(242,185,56,.36);color:#f6e6be}.ues-cash-pill.vendor{border-color:rgba(148,163,184,.36);color:#cbd5e1}',
  '.ues-cats{display:flex;align-items:center;gap:6px;flex-wrap:wrap;padding:8px 16px;background:rgba(12,14,20,.94);border-bottom:1px solid rgba(255,255,255,.07)}.ues-pill{border:1px solid rgba(242,185,56,.32);background:rgba(22,25,33,.92);color:#cfc7b2;font-family:inherit;font-size:10.5px;font-weight:800;letter-spacing:.07em;padding:4px 10px;border-radius:3px;cursor:pointer;text-transform:uppercase}.ues-pill:hover{border-color:#f2b938;color:#fff}.ues-pill.active{background:linear-gradient(180deg,#edc052,#bc8822);color:#111317;border-color:#ffe082}',
  '.ues-notice{padding:7px 16px;font-size:11.5px;font-weight:700;letter-spacing:.04em;color:#bbf7d0;background:rgba(34,122,68,.24);border-bottom:1px solid rgba(52,211,153,.42)}.ues-notice.err{color:#fecaca;background:rgba(153,27,27,.28);border-bottom-color:rgba(248,113,113,.45)}.ues-grid{display:grid;grid-template-columns:1fr 1fr;gap:1px;background:rgba(242,185,56,.26);min-height:320px;flex:1 1 auto;overflow:hidden}@media (max-width:720px){.ues-grid{grid-template-columns:1fr}}',
  '.ues-pane{display:flex;flex-direction:column;background:rgba(10,12,17,.96);min-height:0}.ues-pane-hd{display:flex;align-items:center;justify-content:space-between;padding:9px 14px;background:rgba(18,21,28,.9);border-bottom:1px solid rgba(255,255,255,.07)}.ues-pane-ttl{font-size:11.5px;font-weight:800;letter-spacing:.09em;color:#f2b938;text-transform:uppercase}.ues-pane-cnt{font-size:11px;font-weight:700;color:#9aa2b0}',
  '.ues-list{flex:1 1 auto;overflow-y:auto;padding:10px 12px;display:flex;flex-direction:column;gap:7px}.ues-row{display:flex;align-items:center;justify-content:space-between;gap:10px;padding:8px 10px;background:rgba(18,21,28,.92);border:1px solid rgba(242,185,56,.2);border-radius:4px}.ues-row:hover{border-color:rgba(242,185,56,.52);background:rgba(27,31,40,.96)}.ues-row-info{min-width:0;display:flex;flex-direction:column;gap:3px}',
  '.ues-item-name{font-size:12.5px;font-weight:700;color:#f4eedf}.ues-item-meta{font-size:11px;color:#9ea6b3}.ues-cat-tag{font-size:9px;font-weight:800;letter-spacing:.07em;padding:1px 5px;border-radius:2px;background:rgba(242,185,56,.14);border:1px solid rgba(242,185,56,.34);color:#f2d48c;text-transform:uppercase}.ues-row-act{display:flex;align-items:center;gap:8px;flex:0 0 auto}.ues-price{font-size:12.5px;font-weight:800;color:#f6d476;min-width:44px;text-align:right}.ues-price.sell{color:#6ee7b7}.ues-empty{margin:auto;padding:22px 14px;text-align:center;font-size:12px;color:#9aa2b0;border:1px dashed rgba(242,185,56,.24);border-radius:4px}',
  '.ues-btn{border:1px solid rgba(242,185,56,.48);background:rgba(22,25,32,.94);color:#efe6d0;font-family:inherit;font-size:10.5px;font-weight:800;letter-spacing:.06em;padding:5px 10px;border-radius:3px;cursor:pointer;text-transform:uppercase}.ues-btn:hover:not(:disabled){border-color:#f2b938;background:rgba(52,42,22,.95);color:#fff}.ues-btn:disabled{opacity:.4;cursor:not-allowed}.ues-btn.gold{background:linear-gradient(180deg,#edc052,#bc8822);color:#111317;border-color:#ffe082}.ues-btn.green{background:rgba(30,96,58,.82);border-color:rgba(52,211,153,.65);color:#d1fae5}',
  '.ues-morale-strip{margin-top:10px;padding:10px 12px;background:linear-gradient(180deg,rgba(16,19,26,.96),rgba(10,12,17,.96));border:1px solid rgba(242,185,56,.34);border-radius:5px;display:flex;flex-direction:column;gap:8px;font-family:\'ZomberaMontserrat\',\'Segoe UI\',system-ui,sans-serif;color:#f2ead8}.ues-morale-hd{display:flex;align-items:center;justify-content:space-between;gap:8px;flex-wrap:wrap}.ues-morale-ttl{font-size:11.5px;font-weight:800;letter-spacing:.09em;color:#f2b938;text-transform:uppercase}.ues-morale-avg{font-size:11px;font-weight:700;color:#b8c0cc}',
  '.ues-morale-grid{display:grid;grid-template-columns:repeat(auto-fit,minmax(148px,1fr));gap:8px}.ues-mcard{padding:8px 9px;background:rgba(21,25,34,.94);border:1px solid rgba(242,185,56,.22);border-radius:4px;display:flex;flex-direction:column;gap:5px}.ues-mcard-top{display:flex;align-items:center;justify-content:space-between;gap:6px}.ues-mcard-name{font-size:12px;font-weight:800;color:#f6f0df}.ues-mood{font-size:9px;font-weight:800;letter-spacing:.06em;padding:1px 6px;border-radius:3px;border:1px solid currentColor;text-transform:uppercase}',
  '.ues-mbar{height:6px;border-radius:2px;background:rgba(10,12,18,.95);border:1px solid rgba(255,255,255,.1);overflow:hidden}.ues-mbar-fill{height:100%;transition:width .18s ease}.ues-mcard-sub{display:flex;justify-content:space-between;font-size:10px;color:#9ea6b3}.ues-trait{font-size:9px;font-weight:700;padding:1px 5px;border-radius:2px;background:rgba(255,255,255,.06);border:1px solid rgba(242,185,56,.24);color:#ded4bc}'
].join('\n');

const clamp = (v, lo, hi) => (v < lo ? lo : v > hi ? hi : v);
const fmtCash = n => '$' + Math.max(0, Math.round(Number(n) || 0)).toLocaleString('en-US');
const isTyping = t => Boolean(t && (t.tagName === 'INPUT' || t.tagName === 'TEXTAREA' || t.tagName === 'SELECT' || t.isContentEditable));
const resolveMood = m => (m >= 80 ? 'Inspired' : m >= 55 ? 'Steady' : m >= 30 ? 'Stressed' : 'Shaken');
const moodColor = mood => (mood === 'Inspired' ? '#34d399' : mood === 'Steady' ? '#60a5fa' : mood === 'Stressed' ? '#f59e0b' : '#ef4444');

function ensureStyles() {
  if (typeof document === 'undefined' || !document.head || document.getElementById(STYLE_ID)) return;
  const s = document.createElement('style'); s.id = STYLE_ID; s.textContent = UES_CSS;
  document.head.appendChild(s);
}
function mkBtn(cls, txt, onClick) {
  const b = el('button', cls, txt); b.type = 'button'; b.addEventListener('click', onClick); return b;
}
function classifyStanding(score) {
  const v = clamp(Number(score) || 0, -100, 100);
  if (v >= 60) return { label: 'ALLIED', buyMod: 0.82, sellMod: 1.12, badge: 'ALLIED · -18% BUY / +12% SELL', color: '#34d399' };
  if (v >= 20) return { label: 'FRIENDLY', buyMod: 0.90, sellMod: 1.06, badge: 'FRIENDLY · -10% BUY / +6% SELL', color: '#86efac' };
  if (v >= -20) return { label: 'NEUTRAL', buyMod: 1.00, sellMod: 1.00, badge: 'NEUTRAL · 0% BUY / 0% SELL', color: '#fbbf24' };
  return { label: 'HOSTILE', buyMod: 1.25, sellMod: 0.78, badge: 'HOSTILE · +25% BUY / -22% SELL', color: '#f87171' };
}
function lookupLiveStanding(extra, factionId) {
  const list = extra?.playtest?.getState?.()?.factions?.standings;
  if (!Array.isArray(list) || !factionId) return null;
  const key = String(factionId).toLowerCase();
  const hit = list.find(f => f && String(f.factionId || f.id || f.name || '').toLowerCase() === key);
  return hit && Number.isFinite(Number(hit.standing)) ? Number(hit.standing) : null;
}
function resolveStandingScore(opts, extra) {
  if (opts && opts.standing !== undefined && Number.isFinite(Number(opts.standing))) return Number(opts.standing);
  const ctrl = extra?.unityHud?.factionsOutbreakCtrl;
  if (typeof ctrl?.getStanding === 'function') { const val = Number(ctrl.getStanding(opts?.factionId)); if (Number.isFinite(val)) return val; }
  if (typeof ctrl?.standing === 'number' && Number.isFinite(ctrl.standing)) return ctrl.standing;
  const stats = ctrl?.getStats?.() || null;
  const targetId = opts?.factionId || (stats && stats.renderCount !== 0 ? stats.selectedFactionId : '');
  const live = lookupLiveStanding(extra, targetId);
  if (live !== null) return live;
  if (targetId && Object.prototype.hasOwnProperty.call(FACTION_DEFAULTS, targetId)) return FACTION_DEFAULTS[targetId];
  return stats && stats.factionSummary && !stats.factionSummary.allied ? 35 : 65;
}
function firePlaytestAct(extra, action, payload) {
  try { const r = extra?.playtest?.act?.(action, payload); if (r && typeof r.catch === 'function') r.catch(() => {}); } catch { /* noop */ }
}
function buildLivePackEntries(extra, soldCounts) {
  const items = extra?.playtest?.getState?.()?.inventory?.items;
  if (!Array.isArray(items)) return [];
  const out = [];
  items.forEach((it, idx) => {
    if (!it) return;
    const itemId = String(it.itemId || it.id || `item_${idx}`), key = `live:${it.instanceId || itemId}:${idx}`;
    const rem = Math.max(1, Math.floor(Number(it.qty ?? it.quantity ?? 1) || 1)) - (soldCounts.get(key) || 0);
    if (rem <= 0) return;
    const catHit = VENDOR_CATALOG.find(c => c.itemId === itemId);
    const baseValue = Math.max(5, Math.round(Number(it.sellValue ?? it.value ?? (catHit ? catHit.basePrice * 0.6 : 32))));
    out.push({ key, itemId, instanceId: it.instanceId, name: String(it.name || it.displayName || itemId), cat: String(it.category || catHit?.cat || 'BASE').toUpperCase(), baseValue, qty: rem, source: 'live' });
  });
  return out;
}
function buildTradeRow(item, priceText, priceCls, btnCls, btnText, disabled, onClick) {
  const row = el('div', 'ues-row'), info = el('div', 'ues-row-info'), top = el('div', 'ues-flex');
  top.append(el('span', 'ues-item-name', item.name), el('span', 'ues-cat-tag', item.cat));
  info.append(top, el('div', 'ues-item-meta', item.meta));
  const act = el('div', 'ues-row-act'), btn = mkBtn(btnCls, btnText, onClick);
  btn.disabled = Boolean(disabled); act.append(el('span', priceCls, priceText), btn);
  row.append(info, act);
  return row;
}
function buildMoraleMiniCard(m) {
  const col = moodColor(m.mood), card = el('div', 'ues-mcard'), top = el('div', 'ues-mcard-top');
  const pill = el('span', 'ues-mood', m.mood); pill.style.color = col;
  top.append(el('span', 'ues-mcard-name', m.name), pill);
  const bar = el('div', 'ues-mbar'), fill = el('div', 'ues-mbar-fill');
  fill.style.width = `${m.morale}%`; fill.style.background = col; bar.appendChild(fill);
  const sub = el('div', 'ues-mcard-sub'); sub.append(el('span', null, m.bond), el('span', null, `${m.morale}%`));
  const tags = el('div', 'ues-flex'); for (const tr of m.traits) tags.appendChild(el('span', 'ues-trait', tr));
  card.append(top, bar, sub, tags);
  return card;
}
function buildTraderShell(onCat, onClose) {
  const backdrop = el('div', 'ues-backdrop'); backdrop.hidden = true;
  const modal = el('section', 'ues-modal'); modal.setAttribute('role', 'dialog'); modal.setAttribute('aria-label', 'NPC Trader Economy');
  const titleEl = el('div', 'ues-title', DEFAULT_VENDOR), standingEl = el('span', 'ues-standing');
  const playerCashEl = el('span', 'ues-cash-pill'), vendorCashEl = el('span', 'ues-cash-pill vendor');
  const headLeft = el('div', 'ues-flex'), headRight = el('div', 'ues-flex'), head = el('header', 'ues-head');
  headLeft.append(titleEl, standingEl); headRight.append(playerCashEl, vendorCashEl, mkBtn('ues-btn', 'CLOSE [ESC]', onClose));
  head.append(headLeft, headRight);
  const catBar = el('div', 'ues-cats');
  const catBtns = CATEGORIES.map(cat => { const b = mkBtn('ues-pill', cat, () => onCat(cat)); catBar.appendChild(b); return [cat, b]; });
  const noticeEl = el('div', 'ues-notice'); noticeEl.hidden = true;
  const mkPane = title => {
    const cnt = el('span', 'ues-pane-cnt'), list = el('div', 'ues-list uh-scroll'), pane = el('div', 'ues-pane'), hd = el('div', 'ues-pane-hd');
    hd.append(el('span', 'ues-pane-ttl', title), cnt); pane.append(hd, list); return { pane, cnt, list };
  };
  const buyP = mkPane('VENDOR STOCK (BUY)'), sellP = mkPane('SURVIVOR PACK (SELL)'), grid = el('div', 'ues-grid');
  grid.append(buyP.pane, sellP.pane); modal.append(head, catBar, noticeEl, grid); backdrop.appendChild(modal);
  if (typeof document !== 'undefined' && document.body) document.body.appendChild(backdrop);
  return { backdrop, titleEl, standingEl, playerCashEl, vendorCashEl, catBtns, noticeEl, buyCountEl: buyP.cnt, buyList: buyP.list, sellCountEl: sellP.cnt, sellList: sellP.list };
}
function restoreStock(stock, saved) {
  if (!saved || typeof saved !== 'object') return;
  for (const c of VENDOR_CATALOG) if (Number.isFinite(Number(saved[c.itemId]))) stock[c.itemId] = Math.max(0, Math.floor(Number(saved[c.itemId])));
}
function restoreMorale(squad, saved) {
  if (!Array.isArray(saved)) return;
  saved.forEach((entry, i) => {
    const idx = Number.isInteger(entry?.slot) ? entry.slot : i;
    if (!squad[idx] || !Number.isFinite(Number(entry?.morale))) return;
    squad[idx].morale = clamp(Math.round(Number(entry.morale)), 0, 100);
    squad[idx].mood = resolveMood(squad[idx].morale);
    if (entry.bond) squad[idx].bond = String(entry.bond);
    if (Array.isArray(entry.traits)) squad[idx].traits = entry.traits.map(String);
  });
}

export function createUnityEconomySocial(vp, extra, audio) {
  ensureStyles();
  let cash = 420, vendorCash = 1850, opened = false, activeCat = 'ALL', vendorTitle = DEFAULT_VENDOR, activeOpts = {}, lastMoraleHost = null;
  let receiptSeq = 0, buys = 0, sells = 0, spent = 0, earned = 0, rallyCount = 0, moraleEvents = 0;
  const stock = Object.fromEntries(VENDOR_CATALOG.map(c => [c.itemId, c.initStock]));
  const localPack = STARTER_SALVAGE.map(s => ({ ...s }));
  const soldLiveCounts = new Map();
  const squad = DEFAULT_SQUAD.map(m => ({ ...m, mood: resolveMood(m.morale), traits: m.traits.slice() }));

  const playSfx = key => { if (audio && typeof audio.playBank === 'function') audio.playBank(key); };
  const standingInfo = () => classifyStanding(resolveStandingScore(activeOpts, extra));
  const buyPriceOf = item => Math.max(1, Math.round(item.basePrice * standingInfo().buyMod));
  const sellPriceOf = baseVal => Math.max(1, Math.round(baseVal * standingInfo().sellMod));
  const dom = buildTraderShell(cat => { activeCat = cat; playSfx('ui.click'); renderTrader(); }, () => closeTrader());
  const setNotice = (msg, isErr) => { dom.noticeEl.textContent = msg || ''; dom.noticeEl.className = isErr ? 'ues-notice err' : 'ues-notice'; dom.noticeEl.hidden = !msg; };
  const getMergedPack = () => buildLivePackEntries(extra, soldLiveCounts).concat(localPack.filter(p => p.qty > 0).map(p => ({ ...p, key: `local:${p.itemId}`, source: 'local' })));

  function renderTrader() {
    const st = standingInfo();
    dom.titleEl.textContent = vendorTitle; dom.standingEl.textContent = st.badge; dom.standingEl.style.color = st.color;
    dom.playerCashEl.textContent = `YOU ${fmtCash(cash)}`; dom.vendorCashEl.textContent = `VENDOR ${fmtCash(vendorCash)}`;
    for (const [cat, btn] of dom.catBtns) btn.classList.toggle('active', cat === activeCat);
    const visibleStock = activeCat === 'ALL' ? VENDOR_CATALOG : VENDOR_CATALOG.filter(c => c.cat === activeCat);
    dom.buyCountEl.textContent = `${visibleStock.length} items`; clear(dom.buyList);
    for (const item of visibleStock) {
      const qty = stock[item.itemId] || 0, price = buyPriceOf(item);
      dom.buyList.appendChild(buildTradeRow({ name: item.name, cat: item.cat, meta: `Stock: ${qty} · Base ${fmtCash(item.basePrice)}` }, fmtCash(price), 'ues-price', 'ues-btn gold', 'BUY', qty <= 0 || cash < price, () => buyItem(item.itemId, 1)));
    }
    const pack = getMergedPack();
    dom.sellCountEl.textContent = `${pack.length} items`; clear(dom.sellList);
    if (!pack.length) { dom.sellList.appendChild(el('div', 'ues-empty', 'No salvage or gear available to sell.')); return; }
    for (const it of pack) {
      const price = sellPriceOf(it.baseValue);
      dom.sellList.appendChild(buildTradeRow({ name: it.name, cat: it.cat, meta: `Qty: ${it.qty} · ${it.source === 'live' ? 'Inventory' : 'Salvage Pack'}` }, `+${fmtCash(price)}`, 'ues-price sell', 'ues-btn green', 'SELL', vendorCash < price, () => sellItem(it.key, 1)));
    }
  }

  function addToLocalPack(item, qty) {
    const hit = localPack.find(p => p.itemId === item.itemId);
    if (hit) { hit.qty += qty; return; }
    localPack.push({ itemId: item.itemId, name: item.name, cat: item.cat, baseValue: Math.max(5, Math.round(item.basePrice * 0.6)), qty });
  }

  function buyItem(itemId, qty = 1) {
    const needle = String(itemId || '').toLowerCase();
    const item = VENDOR_CATALOG.find(c => c.itemId === needle || c.name.toLowerCase() === needle);
    if (!item) return { ok: false, error: 'Unknown catalog item' };
    const n = Math.max(1, Math.floor(Number(qty) || 1));
    if ((stock[item.itemId] || 0) < n) { setNotice(`${item.name} is out of stock.`, true); return { ok: false, error: 'Out of stock' }; }
    const unitPrice = buyPriceOf(item), total = unitPrice * n;
    if (cash < total) { setNotice(`Insufficient cash — need ${fmtCash(total)} for ${item.name}.`, true); return { ok: false, error: 'Insufficient cash' }; }
    cash -= total; vendorCash += total; stock[item.itemId] -= n;
    firePlaytestAct(extra, 'inv.add', { itemId: item.itemId, qty: n });
    addToLocalPack(item, n); playSfx('ui.confirm'); receiptSeq++; buys += n; spent += total;
    setNotice(`RECEIPT #${receiptSeq} · Bought ${item.name} x${n} for ${fmtCash(total)} (Stock left: ${stock[item.itemId]})`, false);
    if (opened) renderTrader();
    return { ok: true, itemId: item.itemId, name: item.name, qty: n, unitPrice, total, cash, vendorCash, stockLeft: stock[item.itemId] };
  }

  function sellItem(itemKey, qty = 1) {
    const keyStr = String(itemKey || ''), lower = keyStr.toLowerCase();
    const entry = getMergedPack().find(p => p.key === keyStr || p.itemId === lower || p.name.toLowerCase() === lower);
    if (!entry) return { ok: false, error: 'Item not found in pack' };
    const n = Math.max(1, Math.min(entry.qty, Math.floor(Number(qty) || 1)));
    const unitPrice = sellPriceOf(entry.baseValue), total = unitPrice * n;
    if (vendorCash < total) { setNotice(`Vendor lacks funds (${fmtCash(vendorCash)} available).`, true); return { ok: false, error: 'Vendor lacks cash' }; }
    cash += total; vendorCash -= total;
    if (entry.source === 'local') {
      const idx = localPack.findIndex(p => p.itemId === entry.itemId);
      if (idx >= 0) { localPack[idx].qty -= n; if (localPack[idx].qty <= 0) localPack.splice(idx, 1); }
    } else {
      soldLiveCounts.set(entry.key, (soldLiveCounts.get(entry.key) || 0) + n);
      firePlaytestAct(extra, 'inv.remove', { itemId: entry.itemId, instanceId: entry.instanceId, qty: n });
    }
    playSfx('ui.confirm'); receiptSeq++; sells += n; earned += total;
    setNotice(`RECEIPT #${receiptSeq} · Sold ${entry.name} x${n} for +${fmtCash(total)}`, false);
    if (opened) renderTrader();
    return { ok: true, itemKey: entry.key, itemId: entry.itemId, name: entry.name, qty: n, unitPrice, total, cash, vendorCash };
  }

  function openTrader(opts = {}) {
    activeOpts = opts && typeof opts === 'object' ? { ...opts } : {};
    vendorTitle = String(activeOpts.vendorTitle || activeOpts.vendor || activeOpts.title || DEFAULT_VENDOR).toUpperCase();
    opened = true; dom.backdrop.hidden = false; setNotice('', false); renderTrader(); playSfx('ui.click');
    return true;
  }
  function closeTrader() { if (!opened) return false; opened = false; dom.backdrop.hidden = true; return true; }

  function adjustMorale(slotIdx, delta, reason) {
    const idx = Number(slotIdx);
    if (!Number.isInteger(idx) || idx < 0 || idx >= squad.length) return null;
    const m = squad[idx], d = Math.round(Number(delta) || 0);
    m.morale = clamp(m.morale + d, 0, 100); m.mood = resolveMood(m.morale); moraleEvents++;
    const note = `${d >= 0 ? '+' : ''}${d} Morale (${m.mood})${reason ? ` · ${reason}` : ''}`;
    extra?.radialVignettes?.pushCallout?.(m.name.toUpperCase(), note, d >= 0 ? 'ok' : (m.morale < 30 ? 'danger' : 'combat'));
    if (lastMoraleHost && lastMoraleHost.isConnected) renderMoraleCard(lastMoraleHost);
    return { ...m, traits: m.traits.slice() };
  }

  function rallySquad() {
    rallyCount++;
    for (const m of squad) { m.morale = clamp(m.morale + 8, 0, 100); m.mood = resolveMood(m.morale); moraleEvents++; }
    extra?.radialVignettes?.pushCallout?.('SURVIVOR', 'Rally Speech (+8 Morale) — Hold the line, stay sharp!', 'ok');
    playSfx('ui.confirm');
    if (lastMoraleHost && lastMoraleHost.isConnected) renderMoraleCard(lastMoraleHost);
  }

  function renderMoraleCard(host) {
    if (!host) return null;
    ensureStyles(); lastMoraleHost = host;
    let strip = host.querySelector ? host.querySelector('.ues-morale-strip') : null;
    if (!strip) { strip = el('section', 'ues-morale-strip'); host.appendChild(strip); }
    clear(strip);
    const avg = Math.round(squad.reduce((acc, m) => acc + m.morale, 0) / squad.length);
    const hd = el('div', 'ues-morale-hd'), hdLeft = el('div', 'ues-flex');
    hdLeft.append(el('span', 'ues-morale-ttl', 'SQUAD MORALE & BONDS'), el('span', 'ues-morale-avg', `AVG ${avg}%`));
    hd.append(hdLeft, mkBtn('ues-btn gold', 'RALLY SPEECH (+8)', rallySquad));
    const cards = el('div', 'ues-morale-grid');
    for (const m of squad) cards.appendChild(buildMoraleMiniCard(m));
    strip.append(hd, cards);
    return strip;
  }

  const getMoraleState = () => squad.map(m => ({ ...m, traits: m.traits.slice() }));
  const exportState = () => ({ cash, vendorCash, stock: { ...stock }, morale: getMoraleState() });
  function importState(data) {
    if (!data || typeof data !== 'object') return false;
    if (Number.isFinite(Number(data.cash))) cash = Math.max(0, Math.round(Number(data.cash)));
    if (Number.isFinite(Number(data.vendorCash))) vendorCash = Math.max(0, Math.round(Number(data.vendorCash)));
    restoreStock(stock, data.stock); restoreMorale(squad, data.morale);
    if (opened) renderTrader();
    if (lastMoraleHost && lastMoraleHost.isConnected) renderMoraleCard(lastMoraleHost);
    return true;
  }

  function onKeyDown(ev) {
    if (opened && ev.key === 'Escape') { ev.preventDefault(); ev.stopPropagation(); closeTrader(); return; }
    if (isTyping(ev.target) || ev.ctrlKey || ev.altKey || ev.metaKey) return;
    if (ev.key === 'n' || ev.key === 'N') { ev.preventDefault(); if (opened) closeTrader(); else openTrader(); }
  }
  dom.backdrop.addEventListener('click', ev => { if (ev.target === dom.backdrop) closeTrader(); });
  if (typeof window !== 'undefined' && window.addEventListener) window.addEventListener('keydown', onKeyDown, true);

  const getCash = () => cash;
  const addCash = delta => { cash = Math.max(0, Math.round(cash + (Number(delta) || 0))); if (opened) renderTrader(); return cash; };
  const getStats = () => ({
    open: opened, vendorTitle, activeCategory: activeCat, cash, vendorCash, standing: standingInfo().label,
    catalogCount: VENDOR_CATALOG.length, buys, sells, spent, earned, rallyCount, moraleEvents,
    avgMorale: Math.round(squad.reduce((acc, m) => acc + m.morale, 0) / squad.length), squad: getMoraleState()
  });
  function dispose() {
    closeTrader();
    if (typeof window !== 'undefined') window.removeEventListener?.('keydown', onKeyDown, true);
    dom.backdrop.parentNode?.removeChild(dom.backdrop); lastMoraleHost = null;
  }

  return {
    openTrader, closeTrader, isOpen: () => opened, buyItem, sellItem, getCash, addCash,
    adjustMorale, renderMoraleCard, getMoraleState, exportState, importState, getStats, dispose
  };
}
