/* unity-click-pulse.js - Unity MouseClickPulseOverlay.cs parity (6-ring zero-alloc pool,
   16px -> 84px, opacity 0.85 -> 0 over 0.28s), dynamic recoil-bloom tactical reticle,
   and bottom-right Combat / Vehicle / Horse status pill. Pure DOM, zero external URLs. */

import { el } from './unity-hud-chrome.js';

const PULSE_POOL_SIZE = 6;
const PULSE_LIFETIME = 0.28;
const PULSE_START_SIZE = 16;
const PULSE_END_SIZE = 84;
const PULSE_BASE_OPACITY = 0.85;

const isCanvasTarget = t => Boolean(t && t.tagName === 'CANVAS' && !(t.closest && t.closest('.uh-root')));

function createPulsePool(layer) {
  const pool = [];
  for (let i = 0; i < PULSE_POOL_SIZE; i++) {
    const node = el('div', 'uh-click-pulse'); node.hidden = true;
    layer.appendChild(node);
    pool.push({ node, active: false, age: 0, x: 0, y: 0 });
  }
  return pool;
}

function applyPulseStyle(slot) {
  const t = Math.min(1, Math.max(0, slot.age / PULSE_LIFETIME));
  const sz = (PULSE_START_SIZE + (PULSE_END_SIZE - PULSE_START_SIZE) * t).toFixed(1) + 'px';
  const s = slot.node.style;
  s.width = sz; s.height = sz;
  s.opacity = (PULSE_BASE_OPACITY * (1 - t)).toFixed(3);
  s.transform = `translate3d(${Math.round(slot.x)}px,${Math.round(slot.y)}px,0) translate(-50%,-50%)`;
}

function spawnPulse(pool, x, y) {
  let slot = null;
  for (const item of pool) {
    if (!item.active) { slot = item; break; }
    if (!slot || item.age > slot.age) slot = item;
  }
  slot.active = true; slot.age = 0; slot.x = x; slot.y = y; slot.node.hidden = false;
  applyPulseStyle(slot);
}

function tickPulses(pool, step) {
  for (const slot of pool) {
    if (!slot.active) continue;
    slot.age += step;
    if (slot.age >= PULSE_LIFETIME) { slot.active = false; slot.node.hidden = true; continue; }
    applyPulseStyle(slot);
  }
}

function createReticle(layer) {
  const root = el('div', 'uh-reticle'); root.hidden = true;
  root.append(
    el('span', 'uh-ret-tick uh-ret-t'), el('span', 'uh-ret-tick uh-ret-b'),
    el('span', 'uh-ret-tick uh-ret-l'), el('span', 'uh-ret-tick uh-ret-r'),
    el('span', 'uh-ret-dot')
  );
  layer.appendChild(root);
  return root;
}

function createStatusPill(layer) {
  const root = el('div', 'uh-status-pill'); root.hidden = true;
  const main = el('span', 'uh-status-main', '');
  const badge = el('span', 'uh-status-badge', '');
  root.append(main, badge);
  layer.appendChild(root);
  return { root, main, badge };
}

function formatPosture(stance) {
  const s = String(stance || '').toLowerCase();
  if (s.includes('crawl') || s.includes('prone')) return 'PRONE';
  return s.includes('crouch') ? 'CROUCH' : 'STAND';
}

function isHorseMounted(horse, ps) {
  if (horse) {
    if (typeof horse.isMounted === 'function') return Boolean(horse.isMounted());
    if (typeof horse.isRiding === 'function') return Boolean(horse.isRiding());
    if (typeof horse.mounted === 'boolean') return horse.mounted;
  }
  return Boolean(ps && ps.worldMeta && ps.worldMeta.mountedHorse);
}

function getHorseGait(horse, ps) {
  if (horse && typeof horse.getGait === 'function') {
    const g = String(horse.getGait() || '').trim().toUpperCase();
    if (g) return g;
  }
  if (horse && typeof horse.isGalloping === 'function') return horse.isGalloping() ? 'GALLOP' : 'TROT';
  if (horse && typeof horse.getSpeedKmh === 'function') return horse.getSpeedKmh() >= 22 ? 'GALLOP' : 'TROT';
  const sum = ps && ps.worldMeta && ps.worldMeta.ridingSummary;
  return (typeof sum === 'string' && /gallop/i.test(sum)) ? 'GALLOP' : 'TROT';
}

function formatWeaponStatus(c) {
  const name = String((c && c.equippedWeaponName) || 'Unarmed').toUpperCase();
  if (!c || c.isMelee || name === 'UNARMED') return `${name} · MELEE`;
  const mag = Math.max(0, Math.round(Number(c.magRounds) || 0));
  const cap = Math.max(0, Math.round(Number(c.magCapacity) || 0));
  const res = Math.max(0, Math.round(Number(c.reserveRounds) || 0));
  return `${name} · ${mag} / ${cap} (${res})`;
}

export function createUnityClickPulseAndReticle(layer, extra, driver, horse) {
  const pool = createPulsePool(layer);
  const reticleEl = createReticle(layer);
  const pill = createStatusPill(layer);
  const fallbackCursor = { x: 0, y: 0, inside: false };
  let smoothBloom = 0;
  let hudRootCache = null;

  const getHud = () => (extra && extra.unityHud) || null;
  const isHudOn = () => { const h = getHud(); return Boolean(h && h.isEnabled && h.isEnabled()); };
  const isModalOpen = () => { const h = getHud(); return Boolean(h && h.hasOpenModal && h.hasOpenModal()); };
  const isBuildMode = () => { const h = getHud(); const b = h && h.getBuildState ? h.getBuildState() : null; return Boolean(b && b.buildMode); };
  const isDrivingNow = () => Boolean(driver && driver.isDriving && driver.isDriving());

  function onPointerDown(ev) {
    if ((ev.button !== 0 && ev.button !== 2) || !isHudOn() || isModalOpen() || !isCanvasTarget(ev.target)) return;
    spawnPulse(pool, ev.clientX, ev.clientY);
  }
  function onPointerMove(ev) {
    const inside = isCanvasTarget(ev.target);
    fallbackCursor.inside = inside;
    if (inside) { fallbackCursor.x = ev.clientX; fallbackCursor.y = ev.clientY; }
  }
  const onPointerLeave = () => { fallbackCursor.inside = false; };

  function updateReticle(step, combat, hoveredZombie, cursorClient, blocked, playerFocus) {
    const cur = cursorClient || fallbackCursor;
    const visible = !blocked && playerFocus !== false && !isBuildMode() && !isDrivingNow() && Boolean(cur && cur.inside);
    reticleEl.hidden = !visible;
    if (!visible) return;
    const rawBloom = Math.max(0, Number(combat && combat.recoilBloomDeg) || 0);
    smoothBloom += (rawBloom - smoothBloom) * Math.min(1, step * 16);
    const gap = Math.min(34, (combat && combat.isAiming ? 4 : 6) + smoothBloom * 2.4);
    reticleEl.classList.toggle('hostile', hoveredZombie !== null && hoveredZombie !== undefined && hoveredZombie !== false);
    reticleEl.style.setProperty('--ret-gap', gap.toFixed(1) + 'px');
    reticleEl.style.transform = `translate3d(${Math.round(cur.x)}px,${Math.round(cur.y)}px,0)`;
  }

  function updateStatusPill(ps, blocked) {
    const show = !blocked && !isBuildMode();
    pill.root.hidden = !show;
    if (!show) return;
    if (!hudRootCache) hudRootCache = document.querySelector('.uh-root');
    pill.root.classList.toggle('bar-collapsed', Boolean(hudRootCache && hudRootCache.classList.contains('bot-collapsed')));
    const driving = isDrivingNow();
    const mounted = !driving && isHorseMounted(horse, ps);
    pill.root.classList.toggle('mode-vehicle', driving);
    pill.root.classList.toggle('mode-horse', mounted);
    if (driving) {
      const kmh = driver && driver.getSpeedKmh ? Math.round(driver.getSpeedKmh()) : 0;
      pill.main.textContent = `VEHICLE · ${kmh} km/h (G Exit · H Horn)`;
      pill.badge.hidden = true;
      return;
    }
    if (mounted) {
      pill.main.textContent = `HORSE · ${getHorseGait(horse, ps)} (J Dismount)`;
      pill.badge.hidden = true;
      return;
    }
    const combat = (ps && ps.combat) || null;
    const posture = combat && combat.isBlocking ? 'BLOCKING' : formatPosture(combat && combat.stance);
    pill.main.textContent = formatWeaponStatus(combat);
    pill.badge.hidden = false; pill.badge.textContent = posture;
    pill.badge.classList.toggle('stance-crouch', posture === 'CROUCH' || posture === 'BLOCKING');
    pill.badge.classList.toggle('stance-prone', posture === 'PRONE');
  }

  function tick(dt, hoveredZombie, cursorClient, playerFocus) {
    const step = typeof dt === 'number' && dt >= 0 ? dt : 0.016;
    tickPulses(pool, step);
    const blocked = !isHudOn() || isModalOpen();
    const pt = extra && extra.playtest;
    const ps = !blocked && pt && pt.getState ? pt.getState() : null;
    updateReticle(step, ps && ps.combat, hoveredZombie, cursorClient, blocked, playerFocus);
    updateStatusPill(ps, blocked);
  }

  function dispose() {
    window.removeEventListener('pointerdown', onPointerDown, true);
    window.removeEventListener('pointermove', onPointerMove, true);
    window.removeEventListener('blur', onPointerLeave);
    for (const slot of pool) { slot.active = false; slot.node.remove(); }
    reticleEl.remove(); pill.root.remove();
  }

  window.addEventListener('pointerdown', onPointerDown, true);
  window.addEventListener('pointermove', onPointerMove, true);
  window.addEventListener('blur', onPointerLeave);
  return { tick, dispose };
}
