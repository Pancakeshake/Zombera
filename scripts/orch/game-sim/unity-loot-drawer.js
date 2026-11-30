/* unity-loot-drawer.js - Authentic Unity Zombera Two-Pane Container Loot Transfer Drawer.
   Pure DOM creation (zero external URLs) matching dark obsidian & gold WorldHUD styling. */

import { el, clear } from './unity-hud-chrome.js';

const STYLE_ID = 'uh-loot-drawer-style';
const DRAWER_CSS = [
  '.uh-loot-backdrop{position:fixed;inset:0;z-index:95;background:rgba(4,6,10,.74);backdrop-filter:blur(3px);display:flex;align-items:center;justify-content:center;font-family:\'ZomberaMontserrat\',\'Segoe UI\',system-ui,sans-serif;color:#f2ead8;user-select:none}',
  '.uh-loot-backdrop[hidden],.uh-loot-notice[hidden]{display:none}',
  '.uh-loot-drawer{width:min(780px,94vw);max-height:82vh;display:flex;flex-direction:column;background:linear-gradient(180deg,rgba(14,16,22,.98),rgba(8,10,14,.98));border:1.5px solid rgba(242,185,56,.78);border-radius:6px;box-shadow:0 22px 54px rgba(0,0,0,.85),inset 0 0 22px rgba(242,185,56,.08);overflow:hidden}',
  '.uh-loot-head{display:flex;align-items:center;justify-content:space-between;gap:12px;padding:12px 16px;background:linear-gradient(90deg,rgba(242,185,56,.16),rgba(14,16,22,.92) 55%);border-bottom:1px solid rgba(242,185,56,.42)}',
  '.uh-loot-title-wrap,.uh-loot-actions,.uh-loot-item-top{display:flex;align-items:center;gap:8px;min-width:0;flex-wrap:wrap}',
  '.uh-loot-icon{width:28px;height:28px;border-radius:4px;display:inline-flex;align-items:center;justify-content:center;background:linear-gradient(180deg,#f5c651,#b88018);color:#101216;font-size:15px;font-weight:900;box-shadow:0 2px 6px rgba(0,0,0,.6);flex:0 0 auto}',
  '.uh-loot-title{font-size:15px;font-weight:800;letter-spacing:.09em;color:#f6e6be;text-transform:uppercase;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}',
  '.uh-loot-btn{border:1px solid rgba(242,185,56,.48);background:rgba(22,25,32,.94);color:#efe6d0;font-family:inherit;font-size:11px;font-weight:800;letter-spacing:.06em;padding:6px 11px;border-radius:3px;cursor:pointer;text-transform:uppercase}',
  '.uh-loot-btn:hover:not(:disabled){border-color:#f2b938;background:rgba(52,42,22,.95);color:#fff}.uh-loot-btn:disabled{opacity:.42;cursor:not-allowed}',
  '.uh-loot-btn.gold{background:linear-gradient(180deg,#edc052,#bc8822);color:#111317;border-color:#ffe082}.uh-loot-btn.gold:hover:not(:disabled){background:linear-gradient(180deg,#f7cf6a,#cc9529)}',
  '.uh-loot-btn.danger{border-color:rgba(229,72,77,.62);background:rgba(105,26,30,.72);color:#ffdcdc}.uh-loot-btn.danger:hover:not(:disabled){border-color:#f87171;background:rgba(148,34,39,.88)}',
  '.uh-loot-notice{padding:6px 16px;font-size:11.5px;font-weight:700;letter-spacing:.04em;color:#f2d48c;background:rgba(242,185,56,.1);border-bottom:1px solid rgba(242,185,56,.22)}',
  '.uh-loot-grid{display:grid;grid-template-columns:1fr 1fr;gap:1px;background:rgba(242,185,56,.26);min-height:320px;flex:1 1 auto;overflow:hidden}',
  '.uh-loot-pane{display:flex;flex-direction:column;background:rgba(10,12,17,.96);min-height:0}',
  '.uh-loot-pane-hd{display:flex;align-items:center;justify-content:space-between;padding:10px 14px;border-bottom:1px solid rgba(255,255,255,.07);background:rgba(18,21,28,.86)}',
  '.uh-loot-pane-ttl{font-size:12px;font-weight:800;letter-spacing:.09em;color:#f2b938;text-transform:uppercase}.uh-loot-count{font-size:11px;font-weight:700;color:#a5acb8}',
  '.uh-loot-wt{padding:8px 14px 10px;border-bottom:1px solid rgba(255,255,255,.06);background:rgba(14,17,23,.9)}',
  '.uh-loot-wt-row{display:flex;justify-content:space-between;font-size:11px;font-weight:700;color:#ded9c3;margin-bottom:5px}',
  '.uh-loot-wt-track{height:7px;border-radius:2px;background:rgba(26,30,39,.96);border:1px solid rgba(242,185,56,.34);overflow:hidden}',
  '.uh-loot-wt-fill{height:100%;background:linear-gradient(90deg,#39b856,#f2b938);transition:width .14s ease}.uh-loot-wt-fill.heavy{background:linear-gradient(90deg,#d97706,#e5484d)}',
  '.uh-loot-list{flex:1 1 auto;overflow-y:auto;padding:10px 12px;display:flex;flex-direction:column;gap:7px}',
  '.uh-loot-row{display:flex;align-items:center;justify-content:space-between;gap:10px;padding:8px 10px;background:rgba(19,22,29,.9);border:1px solid rgba(242,185,56,.2);border-radius:4px}',
  '.uh-loot-row:hover{border-color:rgba(242,185,56,.52);background:rgba(28,31,40,.95)}',
  '.uh-loot-item-info{min-width:0;display:flex;flex-direction:column;gap:3px}.uh-loot-item-name{font-size:12.5px;font-weight:700;color:#f4eedf}.uh-loot-item-meta{font-size:11px;color:#9ea6b3}',
  '.uh-loot-pill{padding:1px 6px;border-radius:3px;font-size:9.5px;font-weight:800;letter-spacing:.07em;text-transform:uppercase}',
  '.uh-loot-pill.stolen{background:rgba(185,28,28,.3);border:1px solid #ef4444;color:#fecaca}.uh-loot-pill.equipped{background:rgba(45,138,75,.28);border:1px solid #45d15f;color:#bbf7d0}',
  '.uh-loot-empty{margin:auto;padding:24px 16px;text-align:center;font-size:12px;line-height:1.5;color:#9aa2b0;border:1px dashed rgba(242,185,56,.24);border-radius:4px}'
].join('\n');

const isTyping = t => Boolean(t && (t.tagName === 'INPUT' || t.tagName === 'TEXTAREA' || t.tagName === 'SELECT'));
const itemName = it => String((it && (it.name || it.displayName || it.itemId)) || 'Supply Item');
const itemQty = it => Math.max(1, Number((it && (it.qty ?? it.quantity)) ?? 1));
const itemWeight = it => Math.max(0, Number((it && (it.weightKg ?? it.totalWeightKg)) ?? 0));
const isEquipped = it => Boolean(it && (it.equipped || it.equippedSlot));

function ensureStyles() {
  if (typeof document === 'undefined' || !document.head || document.getElementById(STYLE_ID)) return;
  const s = document.createElement('style');
  s.id = STYLE_ID;
  s.textContent = DRAWER_CSS;
  document.head.appendChild(s);
}

function mkBtn(cls, txt, onClick) {
  const b = el('button', cls, txt);
  b.type = 'button';
  b.addEventListener('click', onClick);
  return b;
}

export function createUnityLootDrawer(extra, audio) {
  ensureStyles();
  let opened = false, busy = false, overrideTitle = '';

  const backdrop = el('div', 'uh-loot-backdrop');
  backdrop.hidden = true;
  const drawer = el('section', 'uh-loot-drawer');
  drawer.setAttribute('role', 'dialog');
  drawer.setAttribute('aria-label', 'Container Loot Transfer');

  const titleEl = el('div', 'uh-loot-title', 'HOUSE KITCHEN CABINET');
  const titleWrap = el('div', 'uh-loot-title-wrap');
  titleWrap.append(el('span', 'uh-loot-icon', '⬡'), titleEl);
  const takeAllBtn = mkBtn('uh-loot-btn gold', '[SPACE] TAKE ALL', () => takeAll());
  const restockBtn = mkBtn('uh-loot-btn', 'RESTOCK', () => restock());
  const closeBtn = mkBtn('uh-loot-btn', 'CLOSE [ESC]', () => close());
  const actions = el('div', 'uh-loot-actions');
  actions.append(takeAllBtn, restockBtn, closeBtn);
  const head = el('header', 'uh-loot-head');
  head.append(titleWrap, actions);

  const noticeEl = el('div', 'uh-loot-notice');
  noticeEl.hidden = true;

  const leftCount = el('span', 'uh-loot-count', '0 items');
  const leftHd = el('div', 'uh-loot-pane-hd');
  leftHd.append(el('span', 'uh-loot-pane-ttl', 'CONTAINER CONTENTS'), leftCount);
  const leftList = el('div', 'uh-loot-list uh-scroll');
  const leftPane = el('div', 'uh-loot-pane');
  leftPane.append(leftHd, leftList);

  const rightCount = el('span', 'uh-loot-count', '0 items');
  const rightHd = el('div', 'uh-loot-pane-hd');
  rightHd.append(el('span', 'uh-loot-pane-ttl', 'PLAYER BACKPACK'), rightCount);
  const wtLabel = el('span', null, '0.0 / 40.0 kg');
  const wtRow = el('div', 'uh-loot-wt-row');
  wtRow.append(el('span', null, 'CARRY WEIGHT'), wtLabel);
  const wtFill = el('div', 'uh-loot-wt-fill');
  const wtTrack = el('div', 'uh-loot-wt-track');
  wtTrack.appendChild(wtFill);
  const wtBox = el('div', 'uh-loot-wt');
  wtBox.append(wtRow, wtTrack);
  const rightList = el('div', 'uh-loot-list uh-scroll');
  const rightPane = el('div', 'uh-loot-pane');
  rightPane.append(rightHd, wtBox, rightList);

  const grid = el('div', 'uh-loot-grid');
  grid.append(leftPane, rightPane);
  drawer.append(head, noticeEl, grid);
  backdrop.appendChild(drawer);
  if (typeof document !== 'undefined' && document.body) document.body.appendChild(backdrop);

  const getPlaytest = () => (extra && extra.playtest) || null;
  const getInv = () => ((getPlaytest()?.getState?.())?.inventory) || {};
  const playSfx = key => { if (audio && typeof audio.playBank === 'function') audio.playBank(key); };
  const currentLabel = inv => overrideTitle || inv.nearbyLabel || inv.nearbyContainerLabel || 'HOUSE KITCHEN CABINET';
  const syncWorld = () => { extra?.unityHud?.renderAll?.(); extra?.stepNow?.(1); };
  const setNotice = msg => { noticeEl.textContent = msg || ''; noticeEl.hidden = !msg; };

  async function runAction(action, payload, okMsg, failMsg) {
    const pt = getPlaytest();
    if (busy || !pt || typeof pt.act !== 'function') return;
    busy = true;
    try {
      const res = await pt.act(action, payload);
      if (res && res.ok === false) setNotice(res.error || failMsg);
      else { setNotice(okMsg || ''); playSfx('ui.confirm'); syncWorld(); }
    } finally { busy = false; refresh(); }
  }

  async function takeAll() {
    const pt = getPlaytest();
    if (busy || !pt || typeof pt.act !== 'function') return;
    busy = true;
    let taken = 0, capped = false;
    try {
      for (let i = 0; i < 64; i++) {
        const inv = getInv();
        const nearby = Array.isArray(inv.nearbyLoot) ? inv.nearbyLoot : [];
        if (!nearby.length) break;
        const it = nearby[0];
        const used = Number(inv.usedWeightKg ?? 0);
        const limit = Number(inv.carryLimitKg ?? inv.limitWeightKg ?? 0);
        const w = itemWeight(it);
        if (limit > 0 && (used >= limit || (w > 0 && used + w > limit + 0.001))) { capped = true; break; }
        const res = await pt.act('inventory.loot', { instanceId: it.instanceId });
        if (res && res.ok === false) { capped = true; break; }
        taken++;
        const after = getInv().nearbyLoot || [];
        if (after.length >= nearby.length && after[0] && after[0].instanceId === it.instanceId) { capped = true; break; }
      }
      if (taken > 0) { playSfx('ui.confirm'); syncWorld(); }
      setNotice(capped ? `Carry weight limit reached${taken ? ` (${taken} taken)` : ''}.` : (taken ? `Took ${taken} item${taken > 1 ? 's' : ''}.` : ''));
    } finally { busy = false; refresh(); }
  }

  const restock = () => runAction('inventory.refill_loot', { label: currentLabel(getInv()) }, 'Container restocked with fresh supplies.', 'Restock unavailable.');

  function buildRow(it, badgeCls, badgeText, btnCls, btnText, onClick) {
    const row = el('div', 'uh-loot-row');
    const top = el('div', 'uh-loot-item-top');
    top.appendChild(el('span', 'uh-loot-item-name', itemName(it)));
    if (badgeText) top.appendChild(el('span', 'uh-loot-pill ' + badgeCls, badgeText));
    const info = el('div', 'uh-loot-item-info');
    info.append(top, el('div', 'uh-loot-item-meta', `Qty ${itemQty(it)} · ${itemWeight(it).toFixed(1)} kg`));
    const btn = mkBtn(btnCls, btnText, onClick);
    btn.disabled = busy;
    row.append(info, btn);
    return row;
  }

  function refresh() {
    const inv = getInv();
    const nearby = Array.isArray(inv.nearbyLoot) ? inv.nearbyLoot : [];
    const items = Array.isArray(inv.items) ? inv.items : [];
    const usedKg = Number(inv.usedWeightKg ?? 0);
    const limitKg = Number(inv.carryLimitKg ?? inv.limitWeightKg ?? 40);
    const pct = limitKg > 0 ? Math.max(0, Math.min(100, (usedKg / limitKg) * 100)) : 0;

    titleEl.textContent = currentLabel(inv).toUpperCase();
    takeAllBtn.disabled = busy || nearby.length === 0;
    restockBtn.disabled = busy;
    leftCount.textContent = `${nearby.length} item${nearby.length === 1 ? '' : 's'}`;
    rightCount.textContent = `${items.length} item${items.length === 1 ? '' : 's'}`;
    wtLabel.textContent = `${usedKg.toFixed(1)} / ${limitKg.toFixed(1)} kg`;
    wtFill.style.width = `${pct.toFixed(1)}%`;
    wtFill.classList.toggle('heavy', pct >= 85);

    clear(leftList);
    if (!nearby.length) leftList.appendChild(el('div', 'uh-loot-empty', 'Container is empty — click RESTOCK to generate fresh loot'));
    else for (const it of nearby) leftList.appendChild(buildRow(it, 'stolen', it.stolen ? 'STOLEN' : '', 'uh-loot-btn gold', 'TAKE', () => runAction('inventory.loot', { instanceId: it.instanceId }, '', 'Carry weight limit reached.')));

    clear(rightList);
    if (!items.length) rightList.appendChild(el('div', 'uh-loot-empty', 'Backpack is empty.'));
    else for (const it of items) rightList.appendChild(buildRow(it, 'equipped', isEquipped(it) ? 'EQUIPPED' : '', 'uh-loot-btn danger', 'DROP', () => runAction('inventory.drop', { instanceId: it.instanceId, qty: 1 }, '', 'Unable to drop item.')));
  }

  function open(title) { overrideTitle = title ? String(title) : ''; opened = true; backdrop.hidden = false; setNotice(''); refresh(); }
  function close() { if (!opened) return; opened = false; backdrop.hidden = true; busy = false; }
  function onKeyDown(ev) {
    if (!opened || isTyping(ev.target)) return;
    if (ev.key === 'Escape') { ev.preventDefault(); ev.stopPropagation(); close(); }
    else if (ev.code === 'Space' || ev.key === ' ') { ev.preventDefault(); ev.stopPropagation(); takeAll(); }
  }

  backdrop.addEventListener('click', ev => { if (ev.target === backdrop) close(); });
  if (typeof window !== 'undefined') window.addEventListener('keydown', onKeyDown, true);

  function dispose() {
    close();
    if (typeof window !== 'undefined') window.removeEventListener('keydown', onKeyDown, true);
    if (backdrop.parentNode) backdrop.parentNode.removeChild(backdrop);
  }

  return { open, close, isOpen: () => opened, refresh, dispose };
}
