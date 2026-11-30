/* unity-crafting-queue.js - Unity Zombera Timed Crafting Bill Queue (CraftingTabController.cs /
   CraftingBillRow.cs), floating bottom-right Crafting Progress Toast, and Golden Skill XP
   Level-Up Banner (SkillsTabController.cs). Pure DOM creation with zero external URLs. */

import { el, clear } from './unity-hud-chrome.js';

const STYLE_ID = 'uh-craft-queue-style';
const BANNER_HOLD_SEC = 4.8;
const BANNER_FADE_SEC = 0.45;
const SKILL_NAMES = ['Crafting', 'Medical', 'Marksmanship', 'Melee', 'Survival', 'Engineering', 'Cooking'];
const SKILL_PERKS = {
  Crafting: '+6% CRAFT SPEED & MATERIAL EFFICIENCY', Medical: '+8% HEALING EFFICIENCY & BLEED RECOVERY',
  Marksmanship: '+5% CRIT CHANCE & FASTER RELOAD', Melee: '+7% MELEE DAMAGE & STAMINA EFFICIENCY',
  Survival: '+6% FORAGE YIELD & WEATHER RESISTANCE', Engineering: '+8% STRUCTURE DURABILITY & POWER OUTPUT',
  Cooking: '+10% NUTRITION BONUS & RATION EFFICIENCY'
};
const CAT_RULES = [
  ['Medical', ['med', 'heal', 'firstaid', 'chem', 'pharma', 'bandage']],
  ['Marksmanship', ['ammo', 'gun', 'firearm', 'ranged', 'rifle', 'pistol', 'ballist', 'marksmanship']],
  ['Melee', ['melee', 'blade', 'sword', 'axe', 'bat', 'weapon']],
  ['Cooking', ['cook', 'food', 'ration', 'water', 'meal', 'kitchen', 'consumable']],
  ['Engineering', ['eng', 'power', 'elec', 'struct', 'base', 'mech', 'vehicle', 'tool', 'fort']],
  ['Survival', ['surv', 'camp', 'cloth', 'armor', 'garment', 'trap', 'hunt', 'gear']]
];
const FALLBACK_RECIPE = { recipeId: 'field_bandage', displayName: 'Field Bandage', category: 'Medical', station: 'Hand', craftSeconds: 3.5 };

const QUEUE_CSS = [
  '.uh-cq-toast{position:fixed;right:18px;bottom:248px;z-index:43;width:276px;padding:10px 12px;background:linear-gradient(145deg,rgba(12,15,21,.96),rgba(7,9,13,.95));border:1.5px solid rgba(242,185,56,.72);border-radius:5px;box-shadow:0 14px 32px rgba(0,0,0,.78),inset 0 0 18px rgba(242,185,56,.08);color:#f3ebd7;font-family:\'ZomberaMontserrat\',\'Segoe UI\',system-ui,sans-serif;user-select:none}.uh-cq-toast[hidden],.uh-cq-banner[hidden]{display:none}',
  '.uh-cq-toast-top,.uh-cq-toast-foot,.uh-cq-row-top{display:flex;align-items:center;justify-content:space-between;gap:8px}.uh-cq-toast-top{margin-bottom:6px}.uh-cq-toast-foot{margin-top:7px}.uh-cq-toast-name{font-size:11.5px;font-weight:800;letter-spacing:.07em;color:#f7e2a8;text-transform:uppercase;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}.uh-cq-toast-time{font-size:11px;font-weight:800;color:#f2b938;font-variant-numeric:tabular-nums;flex:0 0 auto}',
  '.uh-cq-track{height:7px;border-radius:2px;background:rgba(24,28,36,.96);border:1px solid rgba(242,185,56,.35);overflow:hidden}.uh-cq-fill{height:100%;width:0%;background:linear-gradient(90deg,#c98a1c,#f2b938 65%,#ffe38e);box-shadow:0 0 8px rgba(242,185,56,.45);transition:width .08s linear}.uh-cq-fill.paused{background:linear-gradient(90deg,#64748b,#94a3b8);box-shadow:none}',
  '.uh-cq-badge{padding:2px 6px;border-radius:3px;font-size:10px;font-weight:800;letter-spacing:.06em;color:#f2d48c;background:rgba(242,185,56,.14);border:1px solid rgba(242,185,56,.34);text-transform:uppercase}.uh-cq-acts{display:flex;align-items:center;gap:5px;flex:0 0 auto}',
  '.uh-cq-mbtn{border:1px solid rgba(242,185,56,.46);background:rgba(22,26,34,.94);color:#efe6d0;font-family:inherit;font-size:10px;font-weight:800;letter-spacing:.05em;padding:3px 7px;border-radius:3px;cursor:pointer;text-transform:uppercase}.uh-cq-mbtn:hover{border-color:#f2b938;background:rgba(56,44,20,.95);color:#fff}.uh-cq-mbtn.gold{background:linear-gradient(180deg,#edc052,#bc8822);color:#111317;border-color:#ffe082}.uh-cq-mbtn.danger{border-color:rgba(229,72,77,.58);background:rgba(110,26,30,.72);color:#ffdcdc}.uh-cq-mbtn.danger:hover{border-color:#f87171;background:rgba(150,34,39,.9)}',
  '.uh-cq-panel{margin-top:10px;padding:10px;background:linear-gradient(180deg,rgba(13,16,22,.95),rgba(8,10,14,.95));border:1px solid rgba(242,185,56,.42);border-radius:4px;display:flex;flex-direction:column;gap:7px}.uh-cq-panel-hd{display:flex;align-items:center;justify-content:space-between;gap:8px;flex-wrap:wrap;padding-bottom:6px;border-bottom:1px solid rgba(242,185,56,.2)}.uh-cq-panel-ttl{font-size:11.5px;font-weight:800;letter-spacing:.1em;color:#f2b938;text-transform:uppercase}',
  '.uh-cq-list{display:flex;flex-direction:column;gap:6px;max-height:190px;overflow-y:auto}.uh-cq-empty{font-size:11px;color:#949cab;text-align:center;padding:8px 6px;border:1px dashed rgba(242,185,56,.22);border-radius:3px}.uh-cq-row{padding:7px 9px;background:rgba(19,23,31,.92);border:1px solid rgba(242,185,56,.22);border-left:3px solid rgba(242,185,56,.78);border-radius:3px;display:flex;flex-direction:column;gap:5px}.uh-cq-row.paused{border-left-color:#64748b;opacity:.76}.uh-cq-row-info{display:flex;align-items:center;gap:6px;min-width:0;flex-wrap:wrap}.uh-cq-row-name{font-size:12px;font-weight:800;color:#f5efdf;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}.uh-cq-row-meta{font-size:10.5px;color:#9da5b4;font-weight:700}',
  '.uh-cq-banner{position:fixed;top:138px;left:50%;transform:translateX(-50%) translateY(-10px) scale(.97);z-index:62;pointer-events:none;min-width:340px;max-width:92vw;padding:12px 24px 13px;display:flex;align-items:center;gap:14px;background:linear-gradient(180deg,rgba(18,20,27,.97),rgba(8,10,15,.97));border:1.5px solid rgba(242,185,56,.9);border-radius:6px;box-shadow:0 18px 46px rgba(0,0,0,.84),0 0 28px rgba(242,185,56,.28),inset 0 0 22px rgba(242,185,56,.12);color:#f6f0e0;font-family:\'ZomberaMontserrat\',\'Segoe UI\',system-ui,sans-serif;opacity:0;transition:opacity .42s ease,transform .36s ease}.uh-cq-banner.show{opacity:1;transform:translateX(-50%) translateY(0) scale(1)}',
  '.uh-cq-star{width:40px;height:40px;border-radius:50%;flex:0 0 auto;display:flex;align-items:center;justify-content:center;font-size:21px;color:#14120c;background:radial-gradient(circle at 35% 30%,#fff2b2,#f2b938 58%,#a97114);box-shadow:0 0 18px rgba(242,185,56,.78),inset 0 0 6px rgba(255,255,255,.55)}.uh-cq-btxt{display:flex;flex-direction:column;gap:2px;min-width:0}.uh-cq-bkick{font-size:10.5px;font-weight:900;letter-spacing:.22em;color:#f2b938;text-transform:uppercase}.uh-cq-btitle{font-size:18px;font-weight:900;letter-spacing:.1em;color:#fff7de;text-transform:uppercase;text-shadow:0 2px 10px rgba(242,185,56,.34)}.uh-cq-bperk{font-size:11px;font-weight:700;letter-spacing:.08em;color:#d6caa9;text-transform:uppercase}'
].join('\n');

function ensureStyles() {
  if (typeof document === 'undefined' || !document.head || document.getElementById(STYLE_ID)) return;
  const s = document.createElement('style');
  s.id = STYLE_ID;
  s.textContent = QUEUE_CSS;
  document.head.appendChild(s);
}

const wrap = (cls, ...kids) => { const d = el('div', cls); d.append(...kids); return d; };
const mkBtn = (cls, txt, fn) => { const b = el('button', cls, txt); b.type = 'button'; b.addEventListener('click', fn); return b; };
const humanizeId = raw => String(raw || 'Item').replace(/[_-]+/g, ' ').replace(/\b\w/g, c => c.toUpperCase());
const billQtyText = b => (b.repeatForever ? `${b.completedQty}/∞` : `${b.completedQty}/${b.totalQty}`);
const billProgressPct = b => `${Math.max(0, Math.min(100, (b.elapsed / Math.max(1.5, b.craftSeconds)) * 100)).toFixed(1)}%`;
const billRemainingText = b => {
  const rem = Math.max(0, b.craftSeconds - b.elapsed).toFixed(1);
  return b.paused ? `PAUSED · ${rem}s` : `${rem}s`;
};

function skillForCategory(category) {
  const low = String(category || '').toLowerCase();
  for (const [skill, keys] of CAT_RULES) if (keys.some(k => low.includes(k))) return skill;
  return 'Crafting';
}

function resolveSkillName(raw) {
  const low = String(raw || '').trim().toLowerCase();
  return SKILL_NAMES.find(n => n.toLowerCase() === low) || (raw ? humanizeId(raw) : 'Crafting');
}

function normalizeCraftSeconds(val) {
  if (val === undefined || val === null || val === '') return 4.0;
  const num = Number(val);
  return Number.isFinite(num) ? Math.max(1.5, num) : 4.0;
}

function resolveRecipe(extra, recipe, opts) {
  if (typeof recipe === 'string') {
    const list = extra?.playtest?.getCatalog?.()?.recipes;
    const found = Array.isArray(list) ? list.find(r => r && r.recipeId === recipe) : null;
    return found || { recipeId: recipe, displayName: opts.name || humanizeId(recipe), category: opts.category || 'Crafting', station: opts.station || 'Workbench', craftSeconds: opts.craftSeconds };
  }
  return recipe && typeof recipe === 'object' ? recipe : FALLBACK_RECIPE;
}

function createToastView(onPause, onCancel) {
  const root = el('aside', 'uh-cq-toast');
  root.hidden = true;
  const name = el('div', 'uh-cq-toast-name', 'CRAFTING: -');
  const time = el('div', 'uh-cq-toast-time', '0.0s');
  const fill = el('div', 'uh-cq-fill');
  const badge = el('span', 'uh-cq-badge', '+0 queued');
  const pauseBtn = mkBtn('uh-cq-mbtn', 'PAUSE', onPause);
  root.append(
    wrap('uh-cq-toast-top', name, time),
    wrap('uh-cq-track', fill),
    wrap('uh-cq-toast-foot', badge, wrap('uh-cq-acts', pauseBtn, mkBtn('uh-cq-mbtn danger', '×', onCancel)))
  );
  document.body.appendChild(root);
  return { root, name, time, fill, badge, pauseBtn };
}

function createBannerView() {
  const root = el('div', 'uh-cq-banner');
  root.hidden = true;
  const title = el('div', 'uh-cq-btitle', 'CRAFTING · LV. 2');
  const perk = el('div', 'uh-cq-bperk', SKILL_PERKS.Crafting);
  root.append(el('div', 'uh-cq-star', '★'), wrap('uh-cq-btxt', el('div', 'uh-cq-bkick', 'SKILL LEVEL UP'), title, perk));
  document.body.appendChild(root);
  return { root, title, perk };
}

export function createUnityCraftingQueue(extra, audio) {
  ensureStyles();
  const hasDom = typeof document !== 'undefined' && Boolean(document.body);
  const queue = [];
  const skills = Object.fromEntries(SKILL_NAMES.map(n => [n, { level: 1, xp: 0, nextXp: 100 }]));
  const rowRefs = new Map();
  let nextId = 1, totalCompleted = 0, itemsCrafted = 0, levelUps = 0, bannerTimer = 0, fadeTimer = 0;
  let mountedHost = null, mountedPanel = null, panelRecipe = null;

  const playSfx = key => { audio?.playBank?.(key); };
  const findActiveBill = () => queue.find(b => !b.paused) || null;
  const findDisplayBill = () => findActiveBill() || queue[0] || null;
  const toast = hasDom
    ? createToastView(() => { const b = findDisplayBill(); if (b) pauseBill(b.id); }, () => { const b = findDisplayBill(); if (b) cancelBill(b.id); })
    : null;
  const banner = hasDom ? createBannerView() : null;

  function syncToast(structureChanged) {
    if (!toast) return;
    const bill = findDisplayBill();
    toast.root.hidden = !bill;
    if (!bill) return;
    if (structureChanged) {
      toast.name.textContent = `CRAFTING: ${bill.name}`;
      toast.pauseBtn.textContent = bill.paused ? 'RESUME' : 'PAUSE';
      toast.fill.classList.toggle('paused', bill.paused);
    }
    const extraQueued = Math.max(0, queue.length - 1);
    toast.badge.textContent = extraQueued > 0 ? `+${extraQueued} queued · ${billQtyText(bill)}` : billQtyText(bill);
    toast.time.textContent = billRemainingText(bill);
    toast.fill.style.width = billProgressPct(bill);
  }

  function updateRowInPlace(bill) {
    const ref = rowRefs.get(bill.id);
    if (!ref) return;
    ref.fill.style.width = billProgressPct(bill);
    ref.time.textContent = billRemainingText(bill);
    ref.qty.textContent = billQtyText(bill);
  }

  function refreshViews() {
    syncToast(true);
    if (mountedHost && mountedHost.isConnected) { renderQueuePanel(mountedHost, panelRecipe); return; }
    mountedHost = null;
    mountedPanel = null;
    rowRefs.clear();
  }

  function pickQuickRecipe() {
    if (panelRecipe) return panelRecipe;
    if (queue[0]) return { recipeId: queue[0].recipeId, displayName: queue[0].name, category: queue[0].category, station: queue[0].station, craftSeconds: queue[0].craftSeconds };
    const list = extra?.playtest?.getCatalog?.()?.recipes;
    return Array.isArray(list) && list.length ? list[0] : FALLBACK_RECIPE;
  }

  function buildBillRow(bill) {
    const qty = el('span', 'uh-cq-badge', billQtyText(bill));
    const time = el('span', 'uh-cq-toast-time', billRemainingText(bill));
    const fill = el('div', 'uh-cq-fill' + (bill.paused ? ' paused' : ''));
    fill.style.width = billProgressPct(bill);
    const info = wrap('uh-cq-row-info', el('span', 'uh-cq-row-name', bill.name), el('span', 'uh-cq-row-meta', bill.station), qty);
    const acts = wrap('uh-cq-acts', time, mkBtn('uh-cq-mbtn', bill.paused ? 'RESUME' : 'PAUSE', () => pauseBill(bill.id)), mkBtn('uh-cq-mbtn danger', '×', () => cancelBill(bill.id)));
    rowRefs.set(bill.id, { fill, time, qty });
    return wrap('uh-cq-row' + (bill.paused ? ' paused' : ''), wrap('uh-cq-row-top', info, acts), wrap('uh-cq-track', fill));
  }

  function renderQueuePanel(host, selectedRecipe) {
    if (!host) return null;
    mountedHost = host;
    if (selectedRecipe !== undefined) panelRecipe = selectedRecipe;
    rowRefs.clear();
    if (!mountedPanel || mountedPanel.parentNode !== host) {
      mountedPanel = host.querySelector('.uh-cq-panel') || el('section', 'uh-cq-panel');
      if (mountedPanel.parentNode !== host) host.appendChild(mountedPanel);
    }
    clear(mountedPanel);
    const quick = wrap(
      'uh-cq-acts',
      mkBtn('uh-cq-mbtn gold', '+1x', () => enqueueBill(pickQuickRecipe(), { qty: 1 })),
      mkBtn('uh-cq-mbtn', '+5x', () => enqueueBill(pickQuickRecipe(), { qty: 5 })),
      mkBtn('uh-cq-mbtn', '+∞', () => enqueueBill(pickQuickRecipe(), { qty: 1, repeatForever: true }))
    );
    const list = el('div', 'uh-cq-list');
    if (!queue.length) list.appendChild(el('div', 'uh-cq-empty', 'No active bills queued. Use +1x, +5x, or +∞ to queue crafts.'));
    else for (const bill of queue) list.appendChild(buildBillRow(bill));
    mountedPanel.append(wrap('uh-cq-panel-hd', el('span', 'uh-cq-panel-ttl', `ACTIVE CRAFTING QUEUE (${queue.length})`), quick), list);
    return mountedPanel;
  }

  function enqueueBill(recipe, opts = {}) {
    const src = resolveRecipe(extra, recipe, opts);
    const bill = {
      id: `bill-${nextId++}`, recipeId: String(src.recipeId || 'craft_item'),
      name: String(src.displayName || src.name || humanizeId(src.recipeId)),
      category: String(src.category || opts.category || 'Crafting'),
      station: String(src.station || opts.station || 'Workbench'),
      totalQty: Math.max(1, Math.floor(Number(opts.qty ?? 1) || 1)),
      completedQty: 0, repeatForever: Boolean(opts.repeatForever),
      craftSeconds: normalizeCraftSeconds(opts.craftSeconds ?? src.craftSeconds),
      elapsed: 0, paused: false, free: Boolean(opts.free)
    };
    queue.push(bill);
    playSfx('ui.click');
    refreshViews();
    return { ...bill };
  }

  function pauseBill(id) {
    const bill = id ? queue.find(b => b.id === id) : queue[0];
    if (!bill) return null;
    bill.paused = !bill.paused;
    playSfx('ui.click');
    refreshViews();
    return { ...bill };
  }

  function cancelBill(id) {
    const idx = id ? queue.findIndex(b => b.id === id) : (queue.length ? 0 : -1);
    if (idx < 0) return null;
    const [removed] = queue.splice(idx, 1);
    playSfx('ui.click');
    refreshViews();
    return { ...removed };
  }

  function triggerLevelUp(skillName, newLevel, perkText) {
    const name = resolveSkillName(skillName);
    const lvl = Math.max(1, Math.floor(Number(newLevel) || 1));
    if (!skills[name]) skills[name] = { level: lvl, xp: 0, nextXp: Math.round(100 + lvl * 30) };
    else if (lvl > skills[name].level) skills[name].level = lvl;
    const perk = String(perkText || SKILL_PERKS[name] || '+5% SKILL MASTERY & EFFICIENCY').toUpperCase();
    levelUps += 1;
    bannerTimer = BANNER_HOLD_SEC;
    fadeTimer = 0;
    if (banner) {
      banner.title.textContent = `${name.toUpperCase()} · LV. ${lvl}`;
      banner.perk.textContent = perk;
      banner.root.hidden = false;
      banner.root.classList.add('show');
    }
    playSfx('ui.confirm');
    return { skill: name, level: lvl, perkText: perk };
  }

  function addSkillXp(skillName, amount) {
    const name = resolveSkillName(skillName);
    const gain = Math.max(0, Number(amount) || 0);
    if (!skills[name]) skills[name] = { level: 1, xp: 0, nextXp: 100 };
    const entry = skills[name];
    entry.xp += gain;
    let leveled = false;
    while (entry.xp >= entry.nextXp) {
      entry.xp -= entry.nextXp;
      entry.level += 1;
      entry.nextXp = Math.round(100 + entry.level * 30);
      leveled = true;
    }
    if (leveled) triggerLevelUp(name, entry.level, SKILL_PERKS[name]);
    return { skill: name, ...entry, leveled };
  }

  function completeBillCycle(bill) {
    bill.completedQty += 1;
    itemsCrafted += 1;
    try {
      const p = extra?.playtest?.act?.('craft.craft', { recipeId: bill.recipeId, free: true });
      if (p && typeof p.catch === 'function') p.catch(() => {});
    } catch { /* non-blocking playtest craft hook */ }
    playSfx('ui.click');
    addSkillXp(skillForCategory(bill.category), 35);
    if (!bill.repeatForever && bill.completedQty >= bill.totalQty) {
      const idx = queue.indexOf(bill);
      if (idx >= 0) queue.splice(idx, 1);
      totalCompleted += 1;
      refreshViews();
      return;
    }
    bill.elapsed = 0;
    syncToast(false);
    updateRowInPlace(bill);
  }

  function tickBanner(dt) {
    if (bannerTimer > 0) {
      bannerTimer = Math.max(0, bannerTimer - dt);
      if (bannerTimer === 0 && banner) { banner.root.classList.remove('show'); fadeTimer = BANNER_FADE_SEC; }
      return;
    }
    if (fadeTimer > 0) {
      fadeTimer = Math.max(0, fadeTimer - dt);
      if (fadeTimer === 0 && banner) banner.root.hidden = true;
    }
  }

  function tick(dt) {
    const step = Number.isFinite(dt) && dt > 0 ? dt : 0;
    if (step > 0) tickBanner(step);
    const active = findActiveBill();
    if (!active) return;
    if (step > 0) active.elapsed += step;
    if (active.elapsed >= active.craftSeconds) { completeBillCycle(active); return; }
    syncToast(false);
    updateRowInPlace(active);
  }

  function getStats() {
    const active = findActiveBill();
    const skillCopy = Object.fromEntries(Object.entries(skills).map(([k, v]) => [k, { ...v }]));
    return { queueLength: queue.length, activeBill: active ? { ...active } : null, totalCompleted, itemsCrafted, levelUps, bannerActive: bannerTimer > 0, skills: skillCopy };
  }

  function dispose() {
    queue.length = 0;
    rowRefs.clear();
    if (toast?.root?.parentNode) toast.root.parentNode.removeChild(toast.root);
    if (banner?.root?.parentNode) banner.root.parentNode.removeChild(banner.root);
    if (mountedPanel?.parentNode) mountedPanel.parentNode.removeChild(mountedPanel);
    mountedHost = null;
    mountedPanel = null;
  }

  return {
    tick, enqueueBill, pauseBill, cancelBill, renderQueuePanel, addSkillXp, triggerLevelUp,
    getQueue: () => queue.map(b => ({ ...b })),
    getStats, dispose
  };
}
