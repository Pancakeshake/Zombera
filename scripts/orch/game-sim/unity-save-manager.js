/* unity-save-manager.js - Authentic Unity Zombera SaveGameMenuController multi-slot
   localStorage session snapshot persistence and Pause-style Save/Load modal renderer. */

import { el, clear } from './unity-hud-chrome.js';

const STORAGE_KEY = 'zombera_gamesim_saves_v2';
const STYLE_ID = 'uh-save-modal-style';
const SLOT_DEFS = [['quicksave', 'QUICKSAVE'], ['autosave', 'AUTOSAVE'], ['slot1', 'SLOT 1'], ['slot2', 'SLOT 2'], ['slot3', 'SLOT 3'], ['slot4', 'SLOT 4']];
const SAVE_MODAL_CSS = [
  '.uh-save-card{width:min(640px,92vw);max-height:86vh;display:flex;flex-direction:column;gap:12px;padding:34px 40px;background:linear-gradient(135deg,rgba(8,10,14,.96),rgba(14,17,23,.94));border:1.5px solid rgba(242,185,56,.62);border-radius:6px;box-shadow:0 22px 50px rgba(0,0,0,.84);color:#f2ead8;font-family:\'ZomberaMontserrat\',\'Segoe UI\',system-ui,sans-serif;overflow-y:auto}',
  '.uh-save-title{margin:0;font-size:28px;font-weight:800;letter-spacing:.12em;color:#f6f1e4;text-transform:uppercase}.uh-save-sep{width:220px;height:3px;background:linear-gradient(90deg,#f2b938,transparent);margin-bottom:4px}',
  '.uh-save-notice{padding:7px 12px;border-radius:4px;font-size:12px;font-weight:700;color:#bbf7d0;background:rgba(45,138,75,.22);border:1px solid rgba(69,209,95,.5)}.uh-save-notice.err{color:#fecaca;background:rgba(153,27,27,.26);border-color:rgba(229,72,77,.55)}',
  '.uh-save-slots{display:flex;flex-direction:column;gap:10px}.uh-save-slot{padding:12px 14px;background:rgba(16,19,26,.92);border:1px solid rgba(242,185,56,.32);border-left:4px solid rgba(242,185,56,.75);border-radius:4px;display:flex;flex-direction:column;gap:6px}.uh-save-slot.empty{border-left-color:rgba(147,154,166,.45);opacity:.9}',
  '.uh-save-slot-top{display:flex;align-items:center;justify-content:space-between;gap:10px}.uh-save-slot-name{font-size:14px;font-weight:800;letter-spacing:.09em;color:#f2b938}.uh-save-slot-time{font-size:11px;color:#aeb5be}',
  '.uh-save-meta{font-size:12px;color:#ded9c3;line-height:1.45}.uh-save-sub{font-size:11.5px;color:#9aa2b0}.uh-save-acts{display:flex;align-items:center;gap:8px;margin-top:4px;flex-wrap:wrap}.uh-save-foot{display:flex;justify-content:flex-end;padding-top:8px;border-top:1px solid rgba(255,255,255,.08)}'
].join('\n');

const memStore = new Map();

function ensureStyles() {
  if (typeof document === 'undefined' || !document.head || document.getElementById(STYLE_ID)) return;
  const s = document.createElement('style');
  s.id = STYLE_ID;
  s.textContent = SAVE_MODAL_CSS;
  document.head.appendChild(s);
}

function mkBtn(cls, txt, onClick) {
  const b = el('button', cls, txt);
  b.type = 'button';
  b.addEventListener('click', onClick);
  return b;
}

function readStore() {
  try {
    if (typeof globalThis.localStorage !== 'undefined') {
      const raw = globalThis.localStorage.getItem(STORAGE_KEY);
      const parsed = raw ? JSON.parse(raw) : null;
      return parsed && typeof parsed === 'object' ? parsed : {};
    }
  } catch { /* fallback to in-memory map */ }
  return Object.fromEntries(memStore.entries());
}

function writeStore(obj) {
  try {
    if (typeof globalThis.localStorage !== 'undefined') {
      globalThis.localStorage.setItem(STORAGE_KEY, JSON.stringify(obj));
      return;
    }
  } catch { /* fallback to in-memory map */ }
  memStore.clear();
  for (const [k, v] of Object.entries(obj)) memStore.set(k, v);
}

function formatHour(hr) {
  const n = ((Number(hr) || 0) % 24 + 24) % 24;
  return `${String(Math.floor(n)).padStart(2, '0')}:${String(Math.floor((n % 1) * 60)).padStart(2, '0')}`;
}

function formatTimestamp(iso) {
  if (!iso) return 'EMPTY SLOT';
  const d = new Date(iso);
  return Number.isNaN(d.getTime()) ? String(iso) : `${d.toLocaleDateString()} ${d.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })}`;
}

function getGameSim() {
  return typeof globalThis.window !== 'undefined' ? globalThis.window.__GAME_SIM__ : globalThis.__GAME_SIM__;
}
function getEnviro() { return getGameSim()?.envBridge?.enviro || null; }

function captureExtendedState() {
  const g = getGameSim(), cd = g?.envBridge?.cloneDirector, uh = g?.unityHud;
  if (!cd) return null;
  return {
    charProfiles: cd.charCreator?.getAllProfiles?.() || null,
    economy: cd.economySocial?.exportState?.() || null,
    craftingQueue: cd.craftingQueue?.getQueue?.() || null,
    craftingSkills: cd.craftingQueue?.getStats?.()?.skills || null,
    buildTier: cd.buildUpgrades?.getTier?.() || null,
    buildSnap: cd.buildUpgrades?.getSnap?.() || null,
    wantedStars: cd.dialogue?.getStats?.()?.wantedStars ?? 0,
    jobsState: uh?.jobsCtrl?.exportState?.() || null,
    worldMapState: uh?.worldMap?.exportState?.() || null
  };
}

function restoreExtendedState(ext) {
  if (!ext || typeof ext !== 'object') return 0;
  const g = getGameSim(), cd = g?.envBridge?.cloneDirector, uh = g?.unityHud;
  if (!cd) return 0;
  let restored = 0;
  if (Array.isArray(ext.charProfiles) && cd.charCreator?.importProfiles) { cd.charCreator.importProfiles(ext.charProfiles); restored++; }
  if (ext.economy && cd.economySocial?.importState) { cd.economySocial.importState(ext.economy); restored++; }
  if (ext.buildTier && cd.buildUpgrades?.setTier) { cd.buildUpgrades.setTier(typeof ext.buildTier === 'object' ? ext.buildTier.id : ext.buildTier); restored++; }
  if (typeof ext.wantedStars === 'number' && cd.dialogue?.setWantedStars) { cd.dialogue.setWantedStars(ext.wantedStars); restored++; }
  if (ext.jobsState && uh?.jobsCtrl?.importState) { uh.jobsCtrl.importState(ext.jobsState); restored++; }
  if (ext.worldMapState && uh?.worldMap?.importState) { uh.worldMap.importState(ext.worldMapState); restored++; }
  if (Array.isArray(ext.craftingQueue) && cd.craftingQueue?.enqueueBill) {
    for (const b of ext.craftingQueue.slice(0, 6)) cd.craftingQueue.enqueueBill(b, { qty: Math.max(1, (b.totalQty || 1) - (b.completedQty || 0)), repeatForever: Boolean(b.repeatForever), free: true });
    restored++;
  }
  return restored;
}

export function createUnitySaveManager(ctx) {
  const { st, vp, unityCam, playtest, stepNow, audio } = ctx || {};
  const playSfx = key => { if (audio && typeof audio.playBank === 'function') audio.playBank(key); };
  const findTitle = id => (SLOT_DEFS.find(s => s[0] === id)?.[1]) || String(id || 'QUICKSAVE').toUpperCase();

  function captureSnapshot(slotId, label) {
    const ps = playtest?.getState?.() || {};
    const envSt = getEnviro()?.getState?.() || null;
    const p = vp?.getPlayerPos?.() || {};
    const camCfg = unityCam?.getConfig?.() || null;
    const f = st?.lastFrame || null;
    const h = ps.health || {}, c = ps.combat || {}, inv = ps.inventory || {}, b = ps.base || {}, sq = ps.squad || {};

    return {
      slotId,
      label: label || findTitle(slotId),
      savedAtIso: new Date().toISOString(),
      seedId: st?.seedId || 'seed-1',
      dayNumber: Number(f?.dayNumber ?? ps.world?.dayNumber ?? 1),
      hour: Number(envSt?.hour ?? f?.hour ?? 12),
      weather: String(envSt?.weatherId || envSt?.enviroTypeName || envSt?.weather || 'Clear'),
      player: { x: Number(p.x) || 0, y: Number(p.y) || 0, z: Number(p.z) || 0, yaw: Number(p.yaw) || 0 },
      camConfig: camCfg ? { ...camCfg } : null,
      activeFormation: String(sq.activeFormation || sq.formation || st?.activeFormation || 'DefaultMovement'),
      hp: Math.round(Number(h.hp ?? 100)),
      kills: Number(c.kills ?? 0),
      itemCount: Array.isArray(inv.items) ? inv.items.length : 0,
      baseCount: Array.isArray(b.placedPieces) ? b.placedPieces.length : Number(b.count ?? 0),
      equippedWeapon: String(c.equippedWeaponName || c.equippedWeaponId || 'Unarmed'),
      extended: captureExtendedState()
    };
  }

  function saveSlot(slotId, label) {
    const id = String(slotId || 'quicksave');
    const store = readStore();
    const snapshot = captureSnapshot(id, label);
    store[id] = snapshot;
    writeStore(store);
    playSfx('ui.confirm');
    return { ok: true, snapshot, summary: `Saved ${snapshot.label} — Day ${snapshot.dayNumber} ${formatHour(snapshot.hour)} · ${snapshot.weather}` };
  }

  function loadSlot(slotId) {
    const id = String(slotId || 'quicksave');
    const snap = readStore()[id];
    if (!snap) return { ok: false, error: `Slot ${findTitle(id)} is empty.` };

    const p = snap.player || { x: 0, y: 0, z: 0, yaw: 0 };
    if (st) st.pendingTeleportPlayer = { x: p.x, z: p.z };
    if (vp?.playerState) {
      vp.playerState.x = vp.playerState.tx = p.x;
      vp.playerState.y = vp.playerState.ty = p.y;
      vp.playerState.z = vp.playerState.tz = p.z;
      vp.playerState.yaw = vp.playerState.tyaw = p.yaw;
      vp.playerState.active = true;
    }

    const enviro = getEnviro();
    if (enviro) {
      if (typeof snap.hour === 'number') {
        if (typeof enviro.setTimeOfDayOverride === 'function') enviro.setTimeOfDayOverride(snap.hour);
        else if (typeof enviro.setHour === 'function') enviro.setHour(snap.hour);
        if (st) st.pendingSetHour = snap.hour;
      }
      if (snap.weather && typeof enviro.setWeather === 'function') enviro.setWeather(snap.weather, true);
    }

    if (snap.camConfig && unityCam?.setConfig) unityCam.setConfig(snap.camConfig);
    const extRestored = restoreExtendedState(snap.extended);
    if (typeof stepNow === 'function') stepNow(1);
    playSfx('ui.confirm');
    const extTag = extRestored > 0 ? ` · ${extRestored} systems restored` : '';
    return { ok: true, loaded: true, summary: `Loaded ${snap.label} — Day ${snap.dayNumber} ${formatHour(snap.hour)} · ${snap.weather}${extTag}`, snapshot: snap };
  }

  function deleteSlot(slotId) {
    const id = String(slotId || 'quicksave');
    const store = readStore();
    const deleted = Object.prototype.hasOwnProperty.call(store, id);
    delete store[id];
    writeStore(store);
    playSfx('ui.click');
    return { ok: true, deleted, slotId: id };
  }

  function listSlots() {
    const store = readStore();
    return SLOT_DEFS.map(([slotId, title]) => ({ slotId, title, snapshot: store[slotId] || null }));
  }

  function renderSaveLoadModal(host, mode, onDone) {
    ensureStyles();
    const isLoad = String(mode || 'save').toLowerCase() === 'load';
    let notice = '', isErr = false;

    function draw() {
      clear(host);
      const card = el('section', 'uh-save-card');
      card.append(el('h2', 'uh-save-title', isLoad ? 'LOAD GAME' : 'SAVE GAME'), el('div', 'uh-save-sep'));
      if (notice) card.appendChild(el('div', 'uh-save-notice' + (isErr ? ' err' : ''), notice));

      const list = el('div', 'uh-save-slots');
      for (const slot of listSlots()) {
        const snap = slot.snapshot;
        const box = el('div', 'uh-save-slot' + (snap ? '' : ' empty'));
        const top = el('div', 'uh-save-slot-top');
        top.append(el('span', 'uh-save-slot-name', slot.title), el('span', 'uh-save-slot-time', snap ? formatTimestamp(snap.savedAtIso) : 'EMPTY SLOT'));
        box.appendChild(top);
        if (snap) {
          box.append(
            el('div', 'uh-save-meta', `Day ${snap.dayNumber} · ${formatHour(snap.hour)} · ${snap.weather} · Pos (${Math.round(snap.player?.x || 0)}, ${Math.round(snap.player?.z || 0)})`),
            el('div', 'uh-save-sub', `HP ${snap.hp} · ${snap.equippedWeapon} · ${snap.kills} Kills · ${snap.itemCount} Items · ${snap.baseCount} Bases · ${snap.activeFormation}`)
          );
        } else {
          box.appendChild(el('div', 'uh-save-sub', 'No saved session snapshot in this slot.'));
        }
        const acts = el('div', 'uh-save-acts');
        if (!isLoad) acts.appendChild(mkBtn('uh-btn gold', 'SAVE', () => { const r = saveSlot(slot.slotId, slot.title); notice = r.summary; isErr = !r.ok; draw(); }));
        if (snap) {
          acts.appendChild(mkBtn('uh-btn green', 'LOAD', () => { const r = loadSlot(slot.slotId); if (r.ok && onDone) onDone(r); else { notice = r.error || 'Failed to load slot.'; isErr = true; draw(); } }));
          acts.appendChild(mkBtn('uh-btn danger', 'DELETE', () => { deleteSlot(slot.slotId); notice = `Deleted ${slot.title}.`; isErr = false; draw(); }));
        }
        box.appendChild(acts);
        list.appendChild(box);
      }

      const foot = el('div', 'uh-save-foot');
      foot.appendChild(mkBtn('uh-btn', 'BACK', () => { if (onDone) onDone({ ok: false, cancelled: true }); }));
      card.append(list, foot);
      host.appendChild(card);
    }

    draw();
  }

  return { saveSlot, loadSlot, deleteSlot, listSlots, renderSaveLoadModal };
}
