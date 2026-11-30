/* game-clone-hud-fx.js - World-space Unity HUD parity overlay: RTS drag-box marquee
   selection, pooled overhead zombie health bars, proximity [E] interaction prompts,
   and live firearm reload progress indicator. Pure DOM creation, zero external URLs. */

import { el } from './unity-hud-chrome.js';
import { createUnityClickPulseAndReticle } from './unity-click-pulse.js';
import { createUnityLootDrawer } from './unity-loot-drawer.js';
import { createUnityDialogueAndWanted } from './unity-dialogue-ui.js';

const MAX_HP_BARS = 12;
const INTERACT_RANGE = 6.5;
const HOUSE_LOOT_RANGE = 12.0;
const ZOMBIE_BAR_RANGE = 28.0;
const PROMPT_CAM_MAX_DIST = 55;

const insideBox = (pt, x0, y0, x1, y1) => pt.x >= x0 && pt.x <= x1 && pt.y >= y0 && pt.y <= y1;
const pickCloser = (best, cand) => (!best || cand.dist < best.dist ? cand : best);
const isTypingTarget = t => Boolean(t && (t.tagName === 'INPUT' || t.tagName === 'SELECT' || t.tagName === 'TEXTAREA'));

function isHostileState(state) {
  const s = String(state || '').toLowerCase();
  return s.includes('chas') || s.includes('attack') || s.includes('lunge') || s.includes('combat');
}

function createHpBarPool(layer) {
  const pool = [];
  for (let i = 0; i < MAX_HP_BARS; i++) {
    const wrap = el('div', 'uh-enemy-hp'); wrap.hidden = true;
    const lbl = el('div', 'uh-enemy-hp-lbl');
    const track = el('div', 'uh-enemy-hp-track');
    const fill = el('div', 'uh-enemy-hp-fill');
    track.appendChild(fill);
    wrap.append(lbl, track);
    layer.appendChild(wrap);
    pool.push({ wrap, lbl, fill });
  }
  return pool;
}

function normalizeInteractable(it, d, py) {
  const kind = String(it.kind || it.type || '').toLowerCase();
  const base = { dist: d, x: it.x, y: (typeof it.y === 'number' ? it.y : py) + 1.75, z: it.z, raw: it };
  if (it.action) {
    const sfx = it.action.startsWith('inventory.') ? 'loot.pickup' : 'ui.confirm';
    return { ...base, kind: kind || 'custom', label: it.label || it.name || 'Interact', action: it.action, args: it.args || {}, sfx };
  }
  if (kind.includes('gen') || kind.includes('power')) {
    const lbl = it.label || (it.online ? 'Turn Off Generator' : 'Toggle Generator');
    return { ...base, kind: 'power', label: lbl, action: 'power.toggle', args: { nodeId: it.nodeId ?? it.id }, sfx: 'ui.confirm' };
  }
  if (kind.includes('farm') || kind.includes('plot') || kind.includes('crop')) {
    const ready = Boolean(it.ready || kind.includes('harvest'));
    return { ...base, kind: 'farm', label: it.label || (ready ? 'Harvest Crop' : 'Water Farm Plot'), action: ready ? 'farm.harvest' : 'farm.water', args: { plotId: it.plotId ?? it.id ?? 1 }, sfx: 'ui.confirm' };
  }
  return { ...base, kind: kind || 'loot', label: it.label || 'Loot Container', action: 'inventory.loot', args: it.args || {}, sfx: 'loot.pickup' };
}

function scanCustomInteractables(p, interactables, best) {
  if (!Array.isArray(interactables)) return best;
  let cur = best;
  for (const it of interactables) {
    if (!it || typeof it.x !== 'number' || typeof it.z !== 'number') continue;
    const d = Math.hypot(it.x - p.x, it.z - p.z);
    if (d <= INTERACT_RANGE) cur = pickCloser(cur, normalizeInteractable(it, d, p.y || 0));
  }
  return cur;
}

function scanCarInteractables(p, carStates, best) {
  if (!carStates) return best;
  let cur = best;
  for (const c of carStates.values()) {
    const d = Math.hypot(c.x - p.x, c.z - p.z);
    if (d <= INTERACT_RANGE) cur = pickCloser(cur, { kind: 'vehicle', dist: d, x: c.x, y: (c.y || p.y || 0) + 1.9, z: c.z, label: 'Drive Vehicle' });
  }
  return cur;
}

function scanHouseInteractables(p, peeks, best) {
  if (!Array.isArray(peeks)) return best;
  let cur = best;
  for (const b of peeks) {
    const bx = typeof b.x === 'number' ? b.x : (typeof b.centerX === 'number' ? b.centerX : b.cx);
    const bz = typeof b.z === 'number' ? b.z : (typeof b.centerZ === 'number' ? b.centerZ : b.cz);
    const d = (typeof bx === 'number' && typeof bz === 'number') ? Math.hypot(bx - p.x, bz - p.z) : Number(b.dist);
    if (Number.isFinite(d) && d <= HOUSE_LOOT_RANGE) {
      cur = pickCloser(cur, { kind: 'loot_house', dist: d, x: bx, y: (typeof b.y === 'number' ? b.y : (p.y || 0)) + 2.0, z: bz, label: 'Loot House Container' });
    }
  }
  return cur;
}

function scanNearestInteractable(p, interactables, vp, st) {
  let best = scanCustomInteractables(p, interactables, null);
  best = scanCarInteractables(p, vp.carStates, best);
  return scanHouseInteractables(p, st && st.lastFrame ? st.lastFrame.peekBuildings : null, best);
}

function collectVisibleZombies(zStates, p, hoveredId) {
  const list = [];
  if (!zStates) return list;
  for (const [id, z] of zStates) {
    const hp = typeof z.hp === 'number' ? z.hp : (typeof z.health === 'number' ? z.health : 80);
    const maxHp = Math.max(1, typeof z.maxHp === 'number' ? z.maxHp : (typeof z.maxHealth === 'number' ? z.maxHealth : 80));
    const hovered = hoveredId !== null && hoveredId !== undefined && id === hoveredId;
    const dist = Math.hypot(z.x - p.x, z.z - p.z);
    if (hovered || (dist <= ZOMBIE_BAR_RANGE && (hp < maxHp || isHostileState(z.state)))) {
      list.push({ id, z, hp, maxHp, hovered, dist });
    }
  }
  list.sort((a, b) => (b.hovered ? 1 : 0) - (a.hovered ? 1 : 0) || a.dist - b.dist);
  return list.length > MAX_HP_BARS ? list.slice(0, MAX_HP_BARS) : list;
}

async function runLootHouse(playtest, audio) {
  const ps = playtest.getState ? playtest.getState() : null;
  const nearby = ps && ps.inventory ? ps.inventory.nearbyLoot : null;
  if (nearby && nearby.length > 0) await playtest.act('inventory.loot', { instanceId: nearby[0].instanceId });
  else await playtest.act('inventory.refill_loot', {});
  if (audio && audio.playBank) audio.playBank('loot.pickup', { volume: 0.72 });
}

function makeDoorPrompt(door, p) {
  const src = (typeof door.x === 'number' && typeof door.z === 'number')
    ? door
    : (door.worldPos || door.position || null);
  const x = src && typeof src.x === 'number' ? src.x : undefined;
  const z = src && typeof src.z === 'number' ? src.z : undefined;
  const y = (src && typeof src.y === 'number' ? src.y : (p.y || 0)) + 1.65;
  return { kind: 'door', door, x, y, z, label: door.open ? 'Close Door' : 'Open Door' };
}

export function createCloneHudFx(vp, st, extra, audio, driver, horse) {
  const layer = el('div', 'uh-world-fx-layer'); layer.hidden = true;
  document.body.appendChild(layer);

  const marqueeBox = el('div', 'uh-marquee-box'); marqueeBox.hidden = true;
  layer.appendChild(marqueeBox);
  const hpPool = createHpBarPool(layer);

  const promptEl = el('div', 'uh-interact-prompt'); promptEl.hidden = true;
  const promptLbl = el('span', 'uh-interact-label', '');
  promptEl.append(el('span', 'uh-interact-key', 'E'), promptLbl);
  layer.appendChild(promptEl);

  const reloadEl = el('div', 'uh-reload-bar'); reloadEl.hidden = true;
  const reloadLbl = el('div', 'uh-reload-lbl', 'RELOADING... 0%');
  const reloadTrack = el('div', 'uh-reload-track');
  const reloadFill = el('div', 'uh-reload-fill');
  reloadTrack.appendChild(reloadFill);
  reloadEl.append(reloadLbl, reloadTrack);
  layer.appendChild(reloadEl);

  const clickReticle = createUnityClickPulseAndReticle(layer, extra, driver, horse);
  const lootDrawer = createUnityLootDrawer(extra, audio);
  const dialogue = createUnityDialogueAndWanted(extra, audio);

  const selectedSquadIds = new Set();
  const projVec = vp.camera.position.clone();
  const playerPosVec = vp.camera.position.clone();
  const ptTmp = { x: 0, y: 0 };
  let drag = null;
  let activePrompt = null;
  let scanAccum = 0.1;

  const isHudEnabled = () => Boolean(extra && extra.unityHud && extra.unityHud.isEnabled && extra.unityHud.isEnabled());
  const cancelMarquee = () => { drag = null; marqueeBox.hidden = true; };

  function isInteractionBlocked() {
    if (!isHudEnabled()) return true;
    if (lootDrawer && lootDrawer.isOpen()) return true;
    if (dialogue && dialogue.isOpen()) return true;
    const hud = extra.unityHud;
    if (hud.hasOpenModal && hud.hasOpenModal()) return true;
    const bs = hud.getBuildState ? hud.getBuildState() : null;
    return Boolean(bs && bs.buildMode);
  }

  function projectWorld(wx, wy, wz, rect, out) {
    projVec.set(wx, wy, wz).project(vp.camera);
    if (projVec.z < -1 || projVec.z > 1) return false;
    out.x = rect.left + (projVec.x * 0.5 + 0.5) * rect.width;
    out.y = rect.top + (-projVec.y * 0.5 + 0.5) * rect.height;
    return true;
  }

  function collectBoxSelection(x0, y0, x1, y1, rect) {
    selectedSquadIds.clear();
    if (vp.playerState && vp.playerState.active && vp.getPlayerPos) {
      const p = vp.getPlayerPos();
      if (projectWorld(p.x, (p.y || 0) + 0.9, p.z, rect, ptTmp) && insideBox(ptTmp, x0, y0, x1, y1)) selectedSquadIds.add(0);
    }
    if (!vp.squadStates) return;
    for (const [id, m] of vp.squadStates) {
      if (projectWorld(m.x, (m.y || 0) + 0.9, m.z, rect, ptTmp) && insideBox(ptTmp, x0, y0, x1, y1)) selectedSquadIds.add(id);
    }
  }

  function finishMarquee(d) {
    const rect = vp.renderer.domElement.getBoundingClientRect();
    collectBoxSelection(Math.min(d.x0, d.x1), Math.min(d.y0, d.y1), Math.max(d.x0, d.x1), Math.max(d.y0, d.y1), rect);
    if (selectedSquadIds.size > 0 && audio && audio.playBank) audio.playBank('ui.click', { volume: 0.3 });
  }

  function toggleDoorPrompt(prompt) {
    const door = prompt.door;
    door.open = !door.open;
    door.targetAngle = door.open ? Math.PI * 0.48 : 0;
    if (audio && audio.playBank) audio.playBank(door.open ? 'door.open' : 'door.close', { volume: 0.72 });
    prompt.label = door.open ? 'Close Door' : 'Open Door';
    promptLbl.textContent = prompt.label;
  }

  async function executePrompt(prompt) {
    if (!prompt) return;
    if (prompt.kind === 'door' && prompt.door) { toggleDoorPrompt(prompt); return; }
    if (prompt.kind === 'vehicle') { if (driver && driver.toggleDrive) driver.toggleDrive(); return; }
    if (prompt.kind === 'police_stop' && dialogue) { dialogue.openPoliceStop(prompt); return; }
    if (prompt.kind === 'npc_talk' && dialogue) { dialogue.openNpcDialogue(prompt); return; }
    if (prompt.raw && typeof prompt.raw.onInteract === 'function') { prompt.raw.onInteract(); return; }
    const playtest = extra && extra.playtest;
    if (!playtest || !playtest.act) return;
    if (prompt.kind === 'loot_house') {
      lootDrawer.open(prompt.label || 'House Kitchen Cabinet');
      return;
    } else if (prompt.action) {
      await playtest.act(prompt.action, prompt.args || {});
      if (audio && audio.playBank) audio.playBank(prompt.sfx || 'ui.confirm', { volume: 0.65 });
    }
    if (extra.unityHud && extra.unityHud.renderAll) extra.unityHud.renderAll();
    if (extra.stepNow) extra.stepNow(1);
  }

  function onPointerDown(ev) {
    if (ev.button !== 0 || isInteractionBlocked()) return;
    const camOn = Boolean(extra && extra.unityCam && extra.unityCam.isEnabled && extra.unityCam.isEnabled());
    if (!ev.shiftKey && !camOn) return;
    drag = { x0: ev.clientX, y0: ev.clientY, x1: ev.clientX, y1: ev.clientY, active: false, shift: ev.shiftKey };
  }

  function onPointerMove(ev) {
    if (!drag) return;
    if (isInteractionBlocked()) { cancelMarquee(); return; }
    drag.x1 = ev.clientX; drag.y1 = ev.clientY;
    if (!drag.active) {
      if (Math.hypot(drag.x1 - drag.x0, drag.y1 - drag.y0) < (drag.shift ? 4 : 14)) return;
      drag.active = true; marqueeBox.hidden = false;
    }
    marqueeBox.style.left = Math.min(drag.x0, drag.x1) + 'px';
    marqueeBox.style.top = Math.min(drag.y0, drag.y1) + 'px';
    marqueeBox.style.width = Math.abs(drag.x1 - drag.x0) + 'px';
    marqueeBox.style.height = Math.abs(drag.y1 - drag.y0) + 'px';
  }

  function onPointerUp(ev) {
    if (!drag || ev.button !== 0) return;
    const d = drag; cancelMarquee();
    if (d.active && !isInteractionBlocked()) finishMarquee(d);
  }

  function onKeyDown(ev) {
    if (ev.code !== 'KeyE' || ev.repeat || !activePrompt || isInteractionBlocked() || isTypingTarget(ev.target)) return;
    executePrompt(activePrompt);
  }

  function updateEnemyHpBars(rect, p, hoveredZombieId) {
    const list = collectVisibleZombies(vp.zStates, p, hoveredZombieId);
    let used = 0;
    for (const item of list) {
      if (!projectWorld(item.z.x, (item.z.y || 0) + 2.15, item.z.z, rect, ptTmp)) continue;
      if (ptTmp.x < rect.left - 50 || ptTmp.x > rect.right + 50 || ptTmp.y < rect.top - 30 || ptTmp.y > rect.bottom + 30) continue;
      const slot = hpPool[used++];
      const pct = Math.max(0, Math.min(100, (item.hp / item.maxHp) * 100));
      slot.wrap.hidden = false;
      slot.wrap.classList.toggle('hovered', item.hovered);
      slot.wrap.style.transform = `translate3d(${Math.round(ptTmp.x)}px,${Math.round(ptTmp.y)}px,0) translate(-50%,-100%)`;
      slot.lbl.textContent = `ZOMBIE · ${Math.round(item.hp)}/${Math.round(item.maxHp)}`;
      slot.fill.style.width = pct.toFixed(1) + '%';
    }
    for (let i = used; i < hpPool.length; i++) hpPool[i].wrap.hidden = true;
  }

  function positionPromptBadge(rect) {
    const hasCoords = typeof activePrompt.x === 'number' && typeof activePrompt.z === 'number';
    const projected = hasCoords && projectWorld(activePrompt.x, activePrompt.y, activePrompt.z, rect, ptTmp);
    const inSafe = projected && ptTmp.x > rect.left + 80 && ptTmp.x < rect.right - 80 && ptTmp.y > rect.top + 125 && ptTmp.y < rect.bottom - 225;
    promptEl.classList.toggle('docked', !inSafe);
    promptEl.style.transform = inSafe ? `translate3d(${Math.round(ptTmp.x)}px,${Math.round(ptTmp.y)}px,0) translate(-50%,-100%)` : '';
  }

  function isPromptOutOfView(p) {
    if (!st || st.focusMode !== 'player') return true;
    playerPosVec.set(p.x || 0, p.y || 0, p.z || 0);
    return vp.camera.position.distanceTo(playerPosVec) > PROMPT_CAM_MAX_DIST;
  }

  function updateInteractPrompt(dt, rect, p, interactables, hoveredDoor, mounted) {
    if ((driver && driver.isDriving && driver.isDriving()) || mounted || isInteractionBlocked() || isPromptOutOfView(p)) {
      activePrompt = null; promptEl.hidden = true; return;
    }
    if (hoveredDoor) {
      activePrompt = makeDoorPrompt(hoveredDoor, p);
    } else {
      if (activePrompt && activePrompt.kind === 'door') { activePrompt = null; scanAccum = 0.1; }
      scanAccum += dt;
      if (scanAccum >= 0.1) {
        scanAccum = 0;
        let cand = scanNearestInteractable(p, interactables, vp, st);
        const npcHit = dialogue && dialogue.scanNearestNpc ? dialogue.scanNearestNpc(p, vp, st) : null;
        if (npcHit) cand = pickCloser(cand, npcHit);
        activePrompt = cand;
      }
    }
    if (!activePrompt) { promptEl.hidden = true; return; }
    promptEl.hidden = false;
    promptLbl.textContent = activePrompt.label;
    positionPromptBadge(rect);
  }

  function updateReloadBar() {
    const playtest = extra && extra.playtest;
    const ps = playtest && playtest.getState ? playtest.getState() : null;
    const c = ps && ps.combat ? ps.combat : null;
    if (!c || !c.isReloading) { reloadEl.hidden = true; return; }
    const raw = typeof c.reloadProgress01 === 'number' ? c.reloadProgress01 : (typeof c.reloadProgress === 'number' ? c.reloadProgress : 0);
    const pct = Math.max(0, Math.min(100, Math.round(raw * 100)));
    reloadEl.hidden = false;
    reloadLbl.textContent = `RELOADING... ${pct}%`;
    reloadFill.style.width = pct + '%';
  }

  function tick(dt, hoveredZombieId, interactables, ctxInfo) {
    const step = dt || 0.016;
    const hudOn = isHudEnabled();
    layer.hidden = !hudOn;
    if (!hudOn) {
      cancelMarquee();
      clickReticle.tick(step, null, null);
      return;
    }
    const rect = vp.renderer.domElement.getBoundingClientRect();
    const p = vp.getPlayerPos ? vp.getPlayerPos() : { x: 0, y: 0, z: 0 };
    const info = ctxInfo || {};
    updateEnemyHpBars(rect, p, hoveredZombieId);
    updateInteractPrompt(step, rect, p, interactables, info.hoveredDoor || null, Boolean(info.mounted));
    updateReloadBar();
    if (dialogue && dialogue.tick) dialogue.tick(step, p, st ? st.lastFrame : null);
    clickReticle.tick(step, hoveredZombieId, info.cursorClient, Boolean(st && st.focusMode === 'player'));
  }

  function dispose() {
    vp.renderer.domElement.removeEventListener('pointerdown', onPointerDown);
    window.removeEventListener('pointermove', onPointerMove);
    window.removeEventListener('pointerup', onPointerUp);
    window.removeEventListener('blur', cancelMarquee);
    window.removeEventListener('keydown', onKeyDown);
    clickReticle.dispose();
    lootDrawer.dispose();
    if (dialogue && dialogue.dispose) dialogue.dispose();
    layer.remove();
  }

  vp.renderer.domElement.addEventListener('pointerdown', onPointerDown);
  window.addEventListener('pointermove', onPointerMove);
  window.addEventListener('pointerup', onPointerUp);
  window.addEventListener('blur', cancelMarquee);
  window.addEventListener('keydown', onKeyDown);

  return {
    tick,
    dispose,
    lootDrawer,
    dialogue,
    getSelectedSquadIds: () => Array.from(selectedSquadIds),
    isMarqueeActive: () => Boolean(drag && drag.active)
  };
}
