/* unity-hud-chrome.js - Crimson Containment HUD chrome builders matching
   Assets/01_Game/08_UI/Toolkit/Screens/GameplayHud.uxml and ZomberaCrimsonTheme.uss.
   Preserves exported el/clear helpers used across all game-sim UI modules. */

import { crimsonIconEl, crimsonPortraitUrl } from './unity-crimson-icons.js';

export const TAB_SPECS = [
  ['Squad', 'nav-squad', 'F1', 'SQUAD'],
  ['Inventory', 'nav-inventory', 'F2', 'INVENTORY'],
  ['Crafting', 'nav-crafting', 'F3', 'CRAFTING'],
  ['Map', 'nav-map', 'F4', 'MAP'],
  ['Missions', 'nav-missions', 'F5', 'MISSIONS'],
  ['Formations', 'nav-formations', 'F6', 'FORMATIONS'],
  ['Jobs', 'nav-jobs', 'F7', 'JOBS'],
  ['Factions', 'nav-factions', 'F8', 'FACTIONS']
];

export const SPEED_SPECS = [
  [0, '||', 'Pause (Space)'],
  [1, '1x', 'Game Speed 1x'],
  [2, '2x', 'Game Speed 2x'],
  [4, '4x', 'Game Speed 4x']
];

export const FORMATIONS = [
  ['DEF', 'DefaultMovement', 'form-def', 'Default Grid'],
  ['SPR', 'Line', 'form-spr', 'Spread Line'],
  ['WDG', 'Wedge', 'form-wdg', 'Wedge'],
  ['CIR', 'DefensiveCircle', 'form-cir', 'Defensive Circle'],
  ['SPW', 'SpearWall', 'form-spw', 'Spear Wall']
];

export function el(tag, cls, txt) {
  const n = document.createElement(tag);
  if (cls) n.className = cls;
  if (txt !== undefined && txt !== null) n.textContent = String(txt);
  return n;
}

export function clear(n) {
  while (n && n.firstChild) n.removeChild(n.firstChild);
}

export function makeSafeImg(url, cls, alt = '') {
  if (!url) return null;
  const img = el('img', cls);
  img.alt = alt;
  img.decoding = 'async';
  img.addEventListener('error', () => { img.remove(); }, { once: true });
  img.src = url;
  return img;
}

export function buildBrandChip() {
  const wrap = el('div', 'zc-brand-chip');
  wrap.append(
    crimsonIconEl('zombera-mark', 'zc-brand-mark'),
    el('span', 'zc-brand-name', 'ZOMBERA')
  );
  return wrap;
}

export function buildTopTabButton(id, iconName, key, label) {
  const btn = el('button', 'zc-hud-tab uh-tab-btn');
  btn.type = 'button';
  btn.dataset.uhtab = id;
  btn.title = `${id} (${key})`;
  btn.setAttribute('aria-pressed', 'false');

  const text = el('span', 'zc-hud-tab-text');
  text.append(
    el('span', 'zc-hud-tab-key', key),
    el('span', 'zc-hud-tab-label', label || id.toUpperCase())
  );
  btn.append(crimsonIconEl(iconName, 'zc-icon'), text);
  return btn;
}

export function buildSpeedButton(val, label, tip) {
  const btn = el('button', 'zc-speed-btn uh-spd-btn', label);
  btn.type = 'button';
  btn.dataset.uhspd = String(val);
  btn.title = tip || label;
  btn.setAttribute('aria-pressed', 'false');
  return btn;
}

export function buildBuildPill() {
  const btn = el('button', 'zc-build-pill uh-build-toggle');
  btn.type = 'button';
  btn.dataset.uhbuild = '1';
  btn.title = 'Toggle Build Mode (B)';
  const lbl = el('span', 'zc-micro zc-build-pill-lbl', 'PRESS [B] TO BUILD');
  btn.append(crimsonIconEl('ui-build', 'zc-icon zc-icon--crimson'), lbl);
  return { btn, lbl };
}

export function buildSquadPortraitCard(atlas, unit, opts) {
  const selected = Boolean(opts && opts.selected);
  const card = el('button', 'zc-member-card uh-pcard' + (selected ? ' zc-member-card--selected selected' : ''));
  card.type = 'button';

  const head = el('div', 'zc-member-head');
  if (unit.isLeader) {
    head.appendChild(crimsonIconEl('ui-crown', 'zc-icon zc-icon--sm zc-icon--crimson'));
  }
  head.appendChild(el('span', 'zc-member-name', unit.name || 'Survivor'));
  card.appendChild(head);

  const portrait = el('div', 'zc-member-portrait');
  const pUrl = unit.customPortraitUrl || (atlas ? atlas.portraitUrl(unit.portraitIdx || 0) : crimsonPortraitUrl(unit.portraitIdx || 0));
  const img = makeSafeImg(pUrl, 'zc-member-portrait-img', unit.name || 'Survivor');
  if (img) portrait.appendChild(img);

  const overlay = el('div', 'zc-member-overlay');
  overlay.appendChild(el('span', 'zc-level-badge', String(unit.power || 1)));

  const chips = el('div', 'zc-member-chips');
  chips.append(
    crimsonIconEl('ui-helmet', 'zc-icon zc-icon--sm zc-icon--bone'),
    crimsonIconEl('ui-pack', 'zc-icon zc-icon--sm zc-icon--bone')
  );
  overlay.appendChild(chips);
  portrait.appendChild(overlay);
  card.appendChild(portrait);

  const hpPct = Math.max(0, Math.min(100, unit.hpPct ?? 100));
  const staPct = Math.max(0, Math.min(100, unit.staminaPct ?? 100));
  const bars = el('div', 'zc-member-bars');

  const hpTrack = el('div', 'zc-bar-track');
  const hpFill = el('div', 'zc-bar-hp' + (hpPct <= 35 ? ' zc-bar-hp--low' : ''));
  hpFill.style.width = `${hpPct.toFixed(1)}%`;
  hpTrack.appendChild(hpFill);

  const staTrack = el('div', 'zc-bar-track');
  const staFill = el('div', 'zc-bar-sta');
  staFill.style.width = `${staPct.toFixed(1)}%`;
  staTrack.appendChild(staFill);

  bars.append(hpTrack, staTrack);
  card.appendChild(bars);
  return card;
}

export function buildEmptySquadCard() {
  const card = el('button', 'zc-member-card zc-member-card--empty uh-pcard', '+ ADD SQUADMATE');
  card.type = 'button';
  card.title = 'Open Squad Roster (F1)';
  return card;
}

export function buildBuildControlsPopup() {
  const popup = el('aside', 'uh-build-popup zc-glass-deep');
  popup.hidden = true;
  popup.appendChild(el('h4', null, 'BUILD CONTROLS'));
  const rows = [
    ['LMB', 'Place Piece'],
    ['1 - 9', 'Quick Select'],
    ['Q / E', 'Rotate'],
    ['R', 'Repair'],
    ['X', 'Delete'],
    ['B / ESC', 'Exit Build']
  ];
  for (const [k, d] of rows) {
    const row = el('div', 'uh-build-popup-row');
    row.append(el('strong', null, k), el('span', null, d));
    popup.appendChild(row);
  }
  return popup;
}

/* Legacy exports kept as safe no-op shims if any external module imports them */
export function makeArtButton(cls, fallbackText) {
  const btn = el('button', cls || 'zc-btn', fallbackText || '');
  btn.type = 'button';
  return { btn, baseImg: null, selImg: null };
}
export function bindArtButton() {}
