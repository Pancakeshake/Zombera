/* unity-hud-tabs.js - Official Crimson Containment full-bleed primary panels:
   F1 SquadPanel (roster + vitals/body needs + 22 stats + live skill readout),
   F2 InventoryPanel (6x5 smoked-glass field grid + Equipment paperdoll),
   F3 CraftingPanel (3-column Production Ledger + live craft queue). */

import { el, makeSafeImg } from './unity-hud-chrome.js';
import { crimsonPortraitUrl } from './unity-crimson-icons.js';

const EQUIP_LEFT = [
  ['Head', 'HEAD', 10, 10],
  ['Chest', 'CHEST', 10, 29],
  ['LeftHand', 'LEFT HAND', 10, 48],
  ['Legs', 'LEGS', 10, 67],
  ['Belt', 'BELT', 10, 86]
];
const EQUIP_RIGHT = [
  ['Face', 'FACE', 90, 21.5],
  ['Back', 'BACK', 90, 40.5],
  ['RightHand', 'RIGHT HAND', 90, 59.5],
  ['Feet', 'FEET', 90, 78.5]
];

const ATTRIBUTE_KEYS = ['Strength', 'Agility', 'Endurance', 'Constitution', 'Intelligence', 'Perception', 'Willpower'];

function buildSkillRows(state) {
  const c = (state && state.combat) || {};
  const lvls = c.skillLevels || {};
  const xps = c.skillXp || {};
  return Object.keys(lvls).map(name => ({
    name,
    level: lvls[name] ?? 10,
    xp: xps[name] ?? 0,
    xpNext: Math.max(100, (lvls[name] ?? 10) * 50)
  }));
}

function appendItemIconOrMono(parent, url, label) {
  const mono = (label || '?').slice(0, 2).toUpperCase();
  if (!url) {
    parent.appendChild(el('span', 'uh-islot-mono', mono));
    return;
  }
  const img = el('img');
  img.alt = label || '';
  img.decoding = 'async';
  img.addEventListener('error', () => {
    const fb = el('span', 'uh-islot-mono', mono);
    img.replaceWith(fb);
  }, { once: true });
  img.src = url;
  parent.appendChild(img);
}

export function renderUnityPrimaryTab(host, tabId, pCtx) {
  if (tabId === 'Squad') return renderSquadPanel(host, pCtx);
  if (tabId === 'Inventory') return renderInventoryPanel(host, pCtx);
  if (tabId === 'Crafting') return renderCraftingPanel(host, pCtx);
}

/* ── F1 SQUAD PANEL ─────────────────────────────────────────────────────── */
function renderSquadPanel(host, pCtx) {
  const { state, roster, atlas, buildPortraitCard, act, issueSquadOrder, ui } = pCtx;
  const h = (state && state.health) || {};
  const needs = (state && state.needs) || {};
  const inv = (state && state.inventory) || {};
  const stats = buildSkillRows(state);
  const unit = roster[ui.selectedUnitIdx] || roster[0] || { name: 'Elias Mercer', hpPct: 100, staminaPct: 100, power: 4 };

  const header = el('div', 'uh-squad-header uh-surface');
  const cardsRow = el('div', 'uh-squad-cards-row');
  for (let i = 0; i < Math.min(8, roster.length); i++) {
    const c = buildPortraitCard(atlas, roster[i], { selected: i === ui.selectedUnitIdx });
    c.addEventListener('click', () => { ui.selectedUnitIdx = i; ui.rerender(); });
    cardsRow.appendChild(c);
  }
  header.appendChild(cardsRow);
  host.appendChild(header);

  const details = el('div', 'uh-squad-details');

  const summary = el('div', 'uh-surface uh-scroll');
  summary.appendChild(el('div', 'uh-sec-title', (unit.name || 'Survivor').toUpperCase()));
  if (pCtx.bodyNeedsCtrl && typeof pCtx.bodyNeedsCtrl.renderBodyNeedsPanel === 'function') {
    pCtx.bodyNeedsCtrl.renderBodyNeedsPanel(summary, pCtx);
  } else {
    const hydPct = needs.hydration <= 1.5 ? Math.round((needs.hydration ?? 0.92) * 100) : Math.round(needs.hydration);
    const fatPct = needs.fatigue <= 1.5 ? Math.round((needs.fatigue ?? 0.08) * 100) : Math.round(needs.fatigue);
    const lines = [
      ['Health', `${Math.round(h.hp ?? unit.hpPct)} / ${Math.round(h.maxHp ?? 100)} (${h.healthState || 'Healthy'})`],
      ['Stamina', `${Math.round(unit.staminaPct ?? 100)}%`],
      ['Nutrition', `${Math.round(needs.fedKcal ?? 1600)} kcal (${needs.rationPolicy || 'Normal'})`],
      ['Hydration', `${hydPct}%`],
      ['Fatigue', `${fatPct}%`],
      ['Carry Weight', `${(inv.carryKg ?? 0).toFixed(1)} / ${inv.carryCapKg ?? 25} kg (${inv.carryBand || 'Normal'})`],
      ['Armor Rating', String(inv.armorRating ?? 0)],
      ['Order', unit.order || 'Player']
    ];
    for (const [k, v] of lines) {
      const r = el('div', 'uh-stat-row');
      r.append(el('span', null, k), el('span', 'uh-stat-val', v));
      summary.appendChild(r);
    }
  }
  const ordBar = el('div', 'uh-inv-ctrl');
  ordBar.style.marginTop = '10px';
  for (const ord of ['Follow', 'Hold', 'MoveTo', 'AttackMove']) {
    const b = el('button', 'uh-btn', ord);
    b.type = 'button';
    b.addEventListener('click', () => issueSquadOrder(ord));
    ordBar.appendChild(b);
  }
  const custBtn = el('button', 'uh-btn gold', 'CUSTOMIZE');
  custBtn.type = 'button';
  custBtn.addEventListener('click', () => {
    const cc = window.__GAME_SIM__?.envBridge?.cloneDirector?.charCreator;
    if (cc && cc.open) { if (window.__GAME_SIM__?.unityHud) window.__GAME_SIM__.unityHud.openTab(null); cc.open(ui.selectedUnitIdx || 0); }
  });
  const tradeBtn = el('button', 'uh-btn', 'TRADER [N]');
  tradeBtn.type = 'button';
  tradeBtn.addEventListener('click', () => {
    const eco = window.__GAME_SIM__?.envBridge?.cloneDirector?.economySocial;
    if (eco && eco.openTrader) { if (window.__GAME_SIM__?.unityHud) window.__GAME_SIM__.unityHud.openTab(null); eco.openTrader(); }
  });
  ordBar.append(custBtn, tradeBtn);
  summary.appendChild(ordBar);
  const ecoNow = window.__GAME_SIM__?.envBridge?.cloneDirector?.economySocial;
  if (ecoNow && typeof ecoNow.renderMoraleCard === 'function') {
    const mHost = el('div'); ecoNow.renderMoraleCard(mHost); summary.appendChild(mHost);
  }
  details.appendChild(summary);

  const gridCol = el('div', 'uh-surface uh-scroll');
  const attrs = stats.filter(s => ATTRIBUTE_KEYS.includes(s.name));
  const skills = stats.filter(s => !ATTRIBUTE_KEYS.includes(s.name));

  appendStatSection(gridCol, 'ATTRIBUTES', '', attrs, ui);
  appendStatSection(gridCol, 'SKILLS', '', skills, ui);

  const con = attrs.find(a => a.name === 'Endurance' || a.name === 'Constitution')?.level ?? 15;
  const derived = [
    { name: 'Max Health', level: Math.round(100 + con * 4) },
    { name: 'Stamina Pool', level: Math.round(100 + con * 2) },
    { name: 'Disease Resist', level: Math.round(con * 1.5) },
    { name: 'Bleed Recovery', level: Math.round(con * 2) }
  ];
  appendStatSection(gridCol, 'DERIVED (FROM CONSTITUTION)', 'blue', derived, ui);
  details.appendChild(gridCol);

  const modal = el('div', 'uh-surface uh-scroll');
  const sel = stats.find(s => s.name === ui.selectedStatKey) || stats[0] || { name: 'Strength', level: 10, xp: 0, xpNext: 100 };
  modal.appendChild(el('div', 'uh-sec-title', sel.name.toUpperCase()));
  modal.appendChild(el('div', 'zc-skill-lvl', `Level ${sel.level} / 100`));
  modal.appendChild(el('div', 'uh-set-cat-sub', `XP: ${Math.round(sel.xp || 0)} / ${Math.round(sel.xpNext || 100)}`));
  modal.appendChild(el('div', 'uh-sec-title', 'HOW TO LEVEL'));
  modal.appendChild(el('p', 'zc-panel-copy', `Improves automatically as ${unit.name} performs ${sel.name.toLowerCase()} actions in the world or trains at camp.`));
  modal.appendChild(el('div', 'uh-sec-title blue', 'ACTIVE EFFECTS'));
  modal.appendChild(el('p', 'zc-panel-copy', `+${(sel.level * 1.5).toFixed(1)}% effectiveness · +${(sel.level * 0.5).toFixed(1)}% efficiency & critical scaling.`));
  const trainBtn = el('button', 'uh-btn gold', `TRAIN ${sel.name.toUpperCase()} (+250 XP)`);
  trainBtn.type = 'button';
  trainBtn.addEventListener('click', () => act('skills.train', { stat: sel.name, xp: 250 }));
  modal.appendChild(trainBtn);
  details.appendChild(modal);

  host.appendChild(details);
}

function appendStatSection(parent, title, cls, rows, ui) {
  parent.appendChild(el('div', 'uh-sec-title ' + cls, title));
  const g = el('div', 'uh-stat-grid2');
  for (const s of rows) {
    const r = el('button', 'uh-stat-row' + (ui.selectedStatKey === s.name ? ' active' : ''));
    r.type = 'button';
    r.append(el('span', null, s.name), el('span', 'uh-stat-val', String(s.level)));
    r.addEventListener('click', () => { ui.selectedStatKey = s.name; ui.rerender(); });
    g.appendChild(r);
  }
  parent.appendChild(g);
}

/* ── F2 INVENTORY + EQUIPMENT PAPERDOLL ─────────────────────────────────── */
function renderInventoryPanel(host, pCtx) {
  const { state, catalog, atlas, roster, buildPortraitCard, act, ui } = pCtx;
  const inv = (state && state.inventory) || {};
  const c = (state && state.combat) || {};
  const split = el('div', 'uh-inv-split');

  const left = el('div', 'uh-inv-left uh-surface');
  const charRow = el('div', 'uh-squad-cards-row zc-inv-roster');
  for (let i = 0; i < Math.min(5, roster.length); i++) {
    const card = buildPortraitCard(atlas, roster[i], { selected: i === ui.selectedUnitIdx });
    card.addEventListener('click', () => { ui.selectedUnitIdx = i; ui.rerender(); });
    charRow.appendChild(card);
  }
  left.appendChild(charRow);

  const ctrl = el('div', 'uh-inv-ctrl');
  const search = el('input', 'uh-input');
  search.placeholder = 'Search items...';
  search.value = ui.invSearch;
  search.style.flex = '1 1 180px';
  search.addEventListener('input', () => { ui.invSearch = search.value; ui.rerender(); });

  const filters = ['All', 'Weapon', 'Armor', 'Food', 'Medical', 'Material'];
  const fBtn = el('button', 'uh-btn', 'FILTER: ' + ui.invFilter.toUpperCase());
  fBtn.type = 'button';
  fBtn.addEventListener('click', () => {
    const next = (filters.indexOf(ui.invFilter) + 1) % filters.length;
    ui.invFilter = filters[next];
    ui.rerender();
  });

  const addStarter = el('button', 'uh-btn gold', '+ LOOT PACK');
  addStarter.type = 'button';
  addStarter.addEventListener('click', async () => {
    await act('inv.add', { itemId: 'weapon_glock', qty: 1 });
    await act('inv.add', { itemId: 'clothes_cape_backpack', qty: 1 });
  });

  const statsLbl = el('span', 'uh-set-val', `${inv.carryKg ?? 0}/${inv.carryCapKg ?? 25} kg · $${inv.cash ?? 0}`);
  ctrl.append(search, fBtn, addStarter, statsLbl);
  left.appendChild(ctrl);

  const gridWrap = el('div', 'uh-inv-grid uh-scroll');
  gridWrap.style.flex = '1 1 auto';
  const q = ui.invSearch.trim().toLowerCase();
  const bagItems = (inv.items || []).filter(it => {
    const nm = (it.displayName || it.name || it.itemId || '').toLowerCase();
    if (q && !nm.includes(q)) return false;
    if (ui.invFilter !== 'All' && !(it.category || '').toLowerCase().includes(ui.invFilter.toLowerCase())) return false;
    return true;
  });

  for (const it of bagItems) {
    const slot = buildItemSlot(atlas, it, ui.selectedItemId === it.itemId);
    slot.addEventListener('click', () => { ui.selectedItemId = it.itemId; ui.rerender(); });
    slot.addEventListener('dblclick', () => equipOrUseItem(it, act));
    gridWrap.appendChild(slot);
  }

  const padCount = Math.max(0, 30 - bagItems.length);
  for (let i = 0; i < padCount; i++) gridWrap.appendChild(el('div', 'uh-islot zc-islot-empty'));
  left.appendChild(gridWrap);

  const selItem = bagItems.find(x => x.itemId === ui.selectedItemId) || bagItems[0];
  if (selItem) {
    const actBar = el('div', 'uh-inv-ctrl zc-item-inspector-bar');
    actBar.appendChild(el('strong', null, `${selItem.displayName || selItem.name || selItem.itemId} (${selItem.weightKg ?? 0.5} kg)`));
    const eqB = el('button', 'uh-btn green', 'EQUIP / USE'); eqB.type = 'button';
    eqB.addEventListener('click', () => equipOrUseItem(selItem, act));
    const dropB = el('button', 'uh-btn danger', 'DROP 1'); dropB.type = 'button';
    dropB.addEventListener('click', () => act('inv.remove', { itemId: selItem.itemId, qty: 1 }));
    actBar.append(eqB, dropB);
    left.appendChild(actBar);
  }
  split.appendChild(left);

  const right = el('div', 'uh-surface zc-equip-col');
  const eqArea = el('div', 'uh-equip-area');

  const preview = el('div', 'uh-eq-preview');
  const pUrl = atlas ? atlas.portraitUrl(ui.selectedUnitIdx) : crimsonPortraitUrl(ui.selectedUnitIdx);
  const pImg = makeSafeImg(pUrl, '', 'Operator');
  if (pImg) preview.appendChild(pImg);
  preview.appendChild(el('div', 'uh-sec-title', `${c.equippedWeaponName || 'UNARMED'} · ARMOR ${inv.armorRating ?? 0}`));
  eqArea.appendChild(preview);

  const equippedMap = mapEquippedSlots(inv, c, catalog);
  for (const [slotId, hint, xPct, yPct] of [...EQUIP_LEFT, ...EQUIP_RIGHT]) {
    const eqItem = equippedMap[slotId];
    const card = el('button', 'uh-eq-slot' + (eqItem ? ' filled' : ''));
    card.type = 'button';
    card.style.left = xPct + '%';
    card.style.top = yPct + '%';
    if (eqItem) {
      const iUrl = atlas ? atlas.itemIcon(eqItem.itemId) : '';
      appendItemIconOrMono(card, iUrl, eqItem.name || eqItem.itemId);
      card.appendChild(el('span', 'uh-eq-itemlbl', eqItem.name || eqItem.itemId));
      card.title = `${hint}: ${eqItem.name} (click to unequip)`;
      card.addEventListener('click', () => act('inv.unequip', { slot: slotId }));
    } else {
      card.appendChild(el('span', 'uh-eq-hint', hint));
    }
    eqArea.appendChild(card);
  }

  const eqFoot = el('div', 'uh-eq-footer');
  for (const [lbl, action, args] of [
    ['FIRE', 'combat.fire', {}],
    ['RELOAD', 'combat.reload', {}],
    ['MELEE', 'combat.melee', { heavy: false }],
    ['+TARGET', 'combat.spawn_target', { distance: 12 }]
  ]) {
    const b = el('button', 'uh-btn', lbl); b.type = 'button';
    b.addEventListener('click', () => act(action, args));
    eqFoot.appendChild(b);
  }
  eqArea.appendChild(eqFoot);
  right.appendChild(eqArea);
  split.appendChild(right);
  host.appendChild(split);
}

function buildItemSlot(atlas, item, selected) {
  const s = el('button', 'uh-islot' + (selected ? ' selected' : ''));
  s.type = 'button';
  const label = item.displayName || item.name || item.itemId;
  const qty = item.quantity ?? item.qty ?? 1;
  const iUrl = atlas ? atlas.itemIcon(item.itemId) : '';
  appendItemIconOrMono(s, iUrl, label);
  if (qty > 1) s.appendChild(el('span', 'uh-islot-qty', 'x' + qty));
  s.appendChild(el('span', 'uh-islot-name', label));
  s.title = `${label} (${item.category || 'Item'})`;
  return s;
}

function equipOrUseItem(it, act) {
  const cat = (it.category || '').toLowerCase();
  if (cat.includes('food')) return act('needs.eat', { foodId: it.itemId });
  if (cat.includes('med')) return act('health.heal', { kind: 'bandage' });
  return act('inv.equip', { itemId: it.itemId });
}

function mapEquippedSlots(inv, combat, catalog) {
  const out = {};
  const eq = inv.equipped || {};
  const mapSlot = { Helmet: 'Head', Chest: 'Chest', Legs: 'Legs', Feet: 'Feet', Cape: 'Back', Back: 'Back', Belt: 'Belt', Face: 'Face', Primary: 'RightHand', Melee: 'LeftHand' };
  for (const [k, v] of Object.entries(eq)) {
    const target = mapSlot[k] || k;
    if (v) out[target] = typeof v === 'string' ? { itemId: v, name: v } : v;
  }
  if (!out.RightHand && combat && combat.equippedWeaponId) {
    const w = catalog && catalog.weapons ? catalog.weapons.find(x => x.weaponId === combat.equippedWeaponId) : null;
    out.RightHand = { itemId: (w && w.itemId) || combat.equippedWeaponId, name: combat.equippedWeaponName || combat.equippedWeaponId };
  }
  return out;
}

/* ── F3 CRAFTING PANEL (Production Ledger: 20% | 42% | 38%) ─────────────── */
function renderCraftingPanel(host, pCtx) {
  const { state, catalog, atlas, act, ui } = pCtx;
  const recipes = (catalog && catalog.recipes) || [];
  const bag = ((state && state.inventory && state.inventory.items) || []);
  const haveById = new Map();
  for (const it of bag) haveById.set(it.itemId, (haveById.get(it.itemId) || 0) + (it.quantity ?? it.qty ?? 1));

  const cols = el('div', 'uh-craft-cols');

  const c1 = el('div', 'uh-craft-col uh-surface uh-scroll');
  const search = el('input', 'uh-input');
  search.placeholder = 'Search recipes...';
  search.value = ui.craftSearch;
  search.addEventListener('input', () => { ui.craftSearch = search.value; ui.rerender(); });
  c1.appendChild(search);

  const cats = ['All', ...Array.from(new Set(recipes.map(r => r.category || 'Misc')))];
  for (const cat of cats) {
    const b = el('button', 'uh-btn zc-craft-cat' + (ui.craftCat === cat ? ' active' : ''), cat);
    b.type = 'button';
    b.addEventListener('click', () => { ui.craftCat = cat; ui.rerender(); });
    c1.appendChild(b);
  }
  cols.appendChild(c1);

  const c2 = el('div', 'uh-craft-col uh-surface uh-scroll');
  const q = ui.craftSearch.trim().toLowerCase();
  const filtered = recipes.filter(r => {
    if (ui.craftCat !== 'All' && (r.category || 'Misc') !== ui.craftCat) return false;
    if (q && !(r.displayName || r.recipeId).toLowerCase().includes(q)) return false;
    return true;
  });

  const selected = filtered.find(r => r.recipeId === ui.selectedRecipeId) || filtered[0] || null;
  for (const r of filtered) {
    const row = el('button', 'uh-craft-row' + (selected && selected.recipeId === r.recipeId ? ' active' : ''));
    row.type = 'button';
    const outId = r.outputs && r.outputs[0] ? r.outputs[0].itemId : '';
    const iconUrl = atlas ? atlas.itemIcon(outId) : '';
    const im = makeSafeImg(iconUrl, '', r.displayName || r.recipeId);
    if (im) row.appendChild(im);
    const info = el('div');
    info.style.textAlign = 'left';
    info.append(el('strong', null, r.displayName || r.recipeId), el('div', 'uh-btile-sub', `${r.category} · ${Math.round(r.craftSeconds || 5)}s · ${r.station || 'Hand'}`));
    row.appendChild(info);
    row.addEventListener('click', () => { ui.selectedRecipeId = r.recipeId; ui.rerender(); });
    c2.appendChild(row);
  }
  cols.appendChild(c2);

  const c3 = el('div', 'uh-craft-col uh-surface');
  if (!selected) {
    c3.appendChild(el('div', 'uh-set-cat-sub', 'No recipes match the current filter.'));
  } else {
    c3.appendChild(el('div', 'uh-btile-sub', `Operator: Elias Mercer · Station: ${selected.station || 'Hand'}`));
    const head = el('div', 'uh-craft-detail-head');
    const ib = el('div', 'uh-craft-iconbox');
    const oId = selected.outputs && selected.outputs[0] ? selected.outputs[0].itemId : '';
    const oUrl = atlas ? atlas.itemIcon(oId) : '';
    appendItemIconOrMono(ib, oUrl, selected.displayName || selected.recipeId);
    const titles = el('div');
    titles.append(el('div', 'uh-sec-title', (selected.displayName || selected.recipeId).toUpperCase()), el('div', 'uh-btile-sub', `${selected.category} · Craft Time ${Math.round(selected.craftSeconds || 5)}s`));
    head.append(ib, titles);
    c3.appendChild(head);

    const ingList = el('div', 'uh-scroll');
    ingList.style.flex = '1 1 auto';
    ingList.appendChild(el('div', 'uh-sec-title', 'INGREDIENTS'));
    for (const ing of (selected.ingredients || [])) {
      const need = (ing.quantity || 1) * ui.craftQty;
      const have = haveById.get(ing.itemId) || 0;
      const r = el('div', 'uh-stat-row');
      r.append(el('span', null, ing.itemId), el('span', 'uh-stat-val', `${have} / ${need}`));
      ingList.appendChild(r);
    }
    ingList.appendChild(el('div', 'uh-sec-title blue', 'OUTPUTS'));
    for (const o of (selected.outputs || [])) {
      const r = el('div', 'uh-stat-row');
      r.append(el('span', null, o.itemId), el('span', 'uh-stat-val', `x${(o.quantity || 1) * ui.craftQty}`));
      ingList.appendChild(r);
    }
    c3.appendChild(ingList);

    const qtyRow = el('div', 'uh-inv-ctrl');
    const minus = el('button', 'uh-btn', '-'); minus.type = 'button';
    minus.addEventListener('click', () => { ui.craftQty = Math.max(1, ui.craftQty - 1); ui.rerender(); });
    const qLbl = el('span', 'uh-sec-title', `QTY: ${ui.craftQty}`);
    const plus = el('button', 'uh-btn', '+'); plus.type = 'button';
    plus.addEventListener('click', () => { ui.craftQty = Math.min(20, ui.craftQty + 1); ui.rerender(); });
    const maxB = el('button', 'uh-btn', 'MAX'); maxB.type = 'button';
    maxB.addEventListener('click', () => { ui.craftQty = 5; ui.rerender(); });
    qtyRow.append(minus, qLbl, plus, maxB);

    const actRow = el('div', 'uh-inv-ctrl');
    const getQueue = () => window.__GAME_SIM__?.envBridge?.cloneDirector?.craftingQueue;
    const craftB = el('button', 'uh-btn gold', 'CRAFT'); craftB.type = 'button'; craftB.style.flex = '1';
    craftB.addEventListener('click', () => {
      const cq = getQueue();
      if (cq) { cq.enqueueBill(selected, { qty: ui.craftQty, free: false }); ui.rerender(); }
      else act('craft.craft', { recipeId: selected.recipeId, free: false });
    });
    const freeB = el('button', 'uh-btn green', 'QUEUE / FREE'); freeB.type = 'button'; freeB.style.flex = '1';
    freeB.addEventListener('click', () => {
      const cq = getQueue();
      if (cq) { cq.enqueueBill(selected, { qty: ui.craftQty, free: true }); ui.rerender(); }
      else act('craft.craft', { recipeId: selected.recipeId, free: true });
    });
    actRow.append(craftB, freeB);
    c3.append(qtyRow, actRow);
  }
  const qHost = el('div');
  const cqNow = window.__GAME_SIM__?.envBridge?.cloneDirector?.craftingQueue;
  if (cqNow && typeof cqNow.renderQueuePanel === 'function') { cqNow.renderQueuePanel(qHost); c3.appendChild(qHost); }
  cols.appendChild(c3);
  host.appendChild(cols);
}
