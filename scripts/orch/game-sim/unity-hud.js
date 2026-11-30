/* unity-hud.js - Official Zombera Crimson Containment Gameplay HUD over the live 3D viewport.
   1:1 parity with Assets/01_Game/08_UI/Toolkit/Screens/GameplayHud.uxml & ZomberaCrimsonTheme.uss:
   Flush 54px Top Bar (ZOMBERA brand + F1-F8 + [B] BUILD + arterial crimson ||/1x/2x/4x),
   compact PRESS [B] TO BUILD pill, Flush/Minimal Bottom Squad Deck with Scenario-Style portraits,
   full-bleed F1-F8 panels, Pause & Settings menus, and Crimson world overlays. */

import * as THREE from 'three';
import { createImmediateCrimsonAtlas, loadUnityUiArt } from './unity-art-atlas.js';
import {
  TAB_SPECS, SPEED_SPECS, FORMATIONS, el, clear,
  buildBrandChip, buildTopTabButton, buildSpeedButton, buildBuildPill,
  buildSquadPortraitCard, buildEmptySquadCard, buildBuildControlsPopup
} from './unity-hud-chrome.js';
import { crimsonIconEl } from './unity-crimson-icons.js';
import { renderUnityPrimaryTab } from './unity-hud-tabs.js';
import { renderUnitySecondaryTab } from './unity-hud-panels.js';
import {
  renderPauseMenuScreen, renderSettingsScreen, renderBuildBottomStrip, createDamagePopupLayer
} from './unity-hud-menus.js';
import { createUnityPortraitStudio } from './unity-portrait-studio.js';
import { createUnitySaveManager } from './unity-save-manager.js';
import { createUnityMapController } from './unity-world-map.js';
import { createUnityJobsController } from './unity-jobs-matrix.js';
import { createUnityBodyNeedsController } from './unity-body-needs.js';
import { createUnityFactionsAndOutbreak } from './unity-factions-outbreak.js';

const DEFAULT_ROSTER_NAMES = ['Elias Mercer', 'Elena Rostova', 'Marcus Vance', 'Devon Cole'];
const STAGE_ROMAN = ['I', 'II', 'III', 'IV', 'V'];
const FEMALE_NAME_RE = /\b(elena|sarah|maya|claire|kate|anna|nina|chloe|sara|tara|rachel|hannah)\b/i;

function resolveSquadPortraitIdx(name, sex, i) {
  const n = String(name || '');
  if (/devon/i.test(n)) return 3; // portrait_04.jpg (Asian male survivor)
  if (/marcus/i.test(n)) return 1; // portrait_02.jpg (bearded male)
  if (/elias/i.test(n)) return 0; // portrait_01.jpg (leader)
  if (/elena/i.test(n) || FEMALE_NAME_RE.test(n) || /^f(emale)?$/i.test(String(sex || ''))) return 2; // portrait_03.jpg (female)
  return [2, 1, 3, 0][i % 4];
}

function computeStageRoman(day, state) {
  const raw = state?.worldMeta?.outbreakStage ?? state?.outbreak?.stage;
  if (typeof raw === 'number' && raw >= 1) return STAGE_ROMAN[Math.min(4, Math.max(0, Math.floor(raw) - 1))];
  if (typeof raw === 'string' && raw.trim()) return raw.replace(/^stage\s*/i, '').toUpperCase();
  const d = Math.max(1, Number(day) || 1);
  return d >= 10 ? 'V' : d >= 7 ? 'IV' : d >= 5 ? 'III' : d >= 3 ? 'II' : 'I';
}

export function createUnityHudOverlay(ctx) {
  const { st, vp, unityCam, playtest, stepNow, setRunning, setSpeed, setScenario, issueSquadOrder, onModeChanged } = ctx;
  const ui = {
    enabled: false, activeTab: null, pauseOpen: false, settingsOpen: false, settingsTab: 'General',
    pausedByMenu: false, bottomExpanded: true, buildMode: false, buildSearch: '', buildPage: 0,
    buildTier: 1, selectedBuildId: null, activeSquadPage: 1, squadPageCount: 4,
    activeFormation: 'DefaultMovement', selectedUnitIdx: 0, selectedStatKey: 'Strength',
    selectedItemId: null, selectedRecipeId: null, craftQty: 1, invSearch: '', invFilter: 'All',
    craftSearch: '', craftCat: 'All', atlas: createImmediateCrimsonAtlas(), lastBottomSig: '',
    rerender: () => renderPanel(), rerenderBottom: () => renderBottom(true), rerenderMenus: () => renderMenus()
  };

  const dmgPopups = createDamagePopupLayer(vp.camera);
  const portraitStudio = createUnityPortraitStudio(THREE, vp);
  const saveMgr = createUnitySaveManager({ st, vp, unityCam, playtest, stepNow });
  const worldMap = createUnityMapController(THREE, vp, st);
  const jobsCtrl = createUnityJobsController();
  const bodyNeedsCtrl = createUnityBodyNeedsController();
  const factionsOutbreakCtrl = createUnityFactionsAndOutbreak();

  const root = el('div', 'uh-root zc-root'); root.hidden = true;
  ui.atlas.applyRootCssVars(root);
  document.body.appendChild(root);

  const backdrop = el('div', 'uh-backdrop'); backdrop.hidden = true;

  // ── FLUSH TOP BAR (54px smoked obsidian glass) ────────────────────────────
  const topBar = el('header', 'uh-topbar zc-hud-topbar');
  const brandChip = buildBrandChip();
  const tabsGroup = el('div', 'uh-tabs-group zc-hud-tabs');
  const tabBtns = new Map();
  for (const [id, iconName, key, label] of TAB_SPECS) {
    const btn = buildTopTabButton(id, iconName, key, label);
    btn.addEventListener('click', () => toggleTab(id));
    tabBtns.set(id, btn);
    tabsGroup.appendChild(btn);
  }

  const timeGroup = el('div', 'uh-time-group zc-hud-time');
  const topBuildBtn = el('button', 'zc-speed-btn zc-topbar-build', '[B] BUILD');
  topBuildBtn.type = 'button';
  topBuildBtn.title = 'Toggle Build Mode (B)';
  topBuildBtn.setAttribute('aria-pressed', 'false');
  topBuildBtn.addEventListener('click', () => setBuildMode(!ui.buildMode));
  timeGroup.appendChild(topBuildBtn);

  const speedBtns = new Map();
  for (const [val, lbl, tip] of SPEED_SPECS) {
    const btn = buildSpeedButton(val, lbl, tip);
    btn.addEventListener('click', () => {
      if (val === 0) setRunning(false);
      else { setSpeed(val); setRunning(true); }
      refreshTopBar();
    });
    speedBtns.set(val, btn);
    timeGroup.appendChild(btn);
  }
  topBar.append(brandChip, tabsGroup, timeGroup);

  // ── TOP-RIGHT OVERLAYS, PANELS, BUILD PILL & BOTTOM SQUAD DECK ────────────
  const overlays = el('div', 'uh-world-overlays');
  const wantedBox = el('div', 'uh-wanted-box'); wantedBox.hidden = true;
  const wantedStars = el('div', 'uh-wanted-stars'), wantedMeta = el('div', 'uh-wanted-meta');
  wantedBox.append(wantedStars, wantedMeta);
  const stealthPill = el('div', 'uh-stealth-pill'); stealthPill.hidden = true;
  overlays.append(wantedBox, stealthPill);

  const panelsHost = el('section', 'uh-panels zc-panel-overlay'); panelsHost.hidden = true;
  const panelHeader = el('div', 'uh-panel-header zc-panel-header');
  const panelHeadLeft = el('div', 'zc-row'), panelTitle = el('span', 'uh-panel-title', 'SQUAD');
  panelHeadLeft.append(el('span', 'zc-slash'), panelTitle);
  const panelCloseBtn = el('button', 'uh-btn zc-panel-close', 'CLOSE [ESC]'); panelCloseBtn.type = 'button';
  panelCloseBtn.addEventListener('click', () => applyTab(null));
  panelHeader.append(panelHeadLeft, panelCloseBtn);
  const panelBody = el('div', 'uh-panel-body');
  panelsHost.append(panelHeader, panelBody);

  const buildPopup = buildBuildControlsPopup();
  const buildPill = buildBuildPill();
  buildPill.btn.addEventListener('click', () => setBuildMode(!ui.buildMode));

  const bottomBar = el('footer', 'uh-bottom zc-squad-dock');
  const botRow1 = el('div', 'uh-bot-row1 zc-squad-header');
  const squadLeft = el('div', 'zc-row zc-squad-left');
  squadLeft.appendChild(el('span', 'zc-micro zc-squad-kicker', 'SQUADS'));
  const squadTabsHost = el('div', 'uh-squad-tabs-row zc-row');
  const addSquadBtn = el('button', 'zc-squad-tab zc-squad-add', '+');
  addSquadBtn.type = 'button'; addSquadBtn.title = 'Add Squad Group';
  addSquadBtn.addEventListener('click', () => {
    if (ui.squadPageCount < 6) { ui.squadPageCount++; ui.activeSquadPage = ui.squadPageCount; renderBottomRow1Tabs(); }
  });
  squadLeft.append(squadTabsHost, addSquadBtn);

  const formStrip = el('div', 'uh-form-strip zc-row');
  const formBtns = new Map();
  for (const [code, fKey, iconName, tip] of FORMATIONS) {
    const btn = el('button', 'zc-formation-btn uh-form-btn');
    btn.type = 'button'; btn.title = `${tip} (${code})`; btn.dataset.uhform = code;
    btn.append(crimsonIconEl(iconName, 'zc-icon zc-icon--xs'), el('span', null, code));
    btn.addEventListener('click', () => { ui.activeFormation = fKey; issueSquadOrder('Follow', fKey); syncBottomChrome(); });
    formBtns.set(fKey, btn); formStrip.appendChild(btn);
  }

  const clockRight = el('div', 'zc-row zc-clock-group');
  const dayClockText = el('span', 'zc-micro zc-day-clock', 'DAY 1  |  08:30  ·  STAGE I');
  const collapseBtn = el('button', 'zc-collapse-btn', '▾ MINIMAL');
  collapseBtn.type = 'button'; collapseBtn.title = 'Toggle Flush / Minimal Squad Bar';
  collapseBtn.addEventListener('click', () => {
    ui.bottomExpanded = !ui.bottomExpanded;
    root.classList.toggle('bot-collapsed', !ui.bottomExpanded);
    bottomBar.classList.toggle('zc-squad-dock--minimal', !ui.bottomExpanded);
    syncBottomChrome(); renderBottom(true);
  });
  clockRight.append(el('span', 'zc-pulse-dot'), dayClockText, collapseBtn);
  botRow1.append(squadLeft, formStrip, clockRight);
  const botRow2 = el('div', 'uh-bot-row2 zc-squad-cards');
  bottomBar.append(botRow1, botRow2);

  const pauseScreen = el('div', 'uh-pause-screen'); pauseScreen.hidden = true;
  const settingsScreen = el('div', 'uh-settings-screen'); settingsScreen.hidden = true;
  root.append(backdrop, dmgPopups.layer, overlays, panelsHost, buildPopup, buildPill.btn, topBar, bottomBar, pauseScreen, settingsScreen);

  let manifestLoaded = false;
  function ensureManifestLoaded() {
    if (manifestLoaded) return;
    manifestLoaded = true;
    loadUnityUiArt().then(atlas => {
      ui.atlas = atlas;
      atlas.applyRootCssVars(root);
      if (ui.enabled) renderAll();
    });
  }

  function syncBottomChrome() {
    collapseBtn.textContent = ui.bottomExpanded ? '▾ MINIMAL' : '▴ FLUSH';
    buildPill.btn.classList.toggle('active', ui.buildMode);
    buildPill.lbl.textContent = ui.buildMode ? 'EXIT [B] BUILD MODE' : 'PRESS [B] TO BUILD';
    buildPill.btn.hidden = Boolean(ui.activeTab);
    topBuildBtn.classList.toggle('zc-speed-btn--active', ui.buildMode);
    topBuildBtn.classList.toggle('active', ui.buildMode);
    topBuildBtn.setAttribute('aria-pressed', ui.buildMode ? 'true' : 'false');
    for (const [fKey, btn] of formBtns) {
      const on = ui.activeFormation === fKey;
      btn.classList.toggle('zc-formation-btn--active', on);
      btn.classList.toggle('active', on);
    }
    renderBottomRow1Tabs();
    refreshDayClock();
  }

  function renderBottomRow1Tabs() {
    clear(squadTabsHost);
    for (let i = 1; i <= ui.squadPageCount; i++) {
      const active = i === ui.activeSquadPage;
      const b = el('button', 'zc-squad-tab uh-sq-tab' + (active ? ' zc-squad-tab--active active' : ''), 'SQUAD ' + i);
      b.type = 'button';
      b.addEventListener('click', () => { ui.activeSquadPage = i; renderBottomRow1Tabs(); renderBottom(true); });
      squadTabsHost.appendChild(b);
    }
  }

  function getClockInfo() {
    const f = st.lastFrame;
    const ps = playtest.getState();
    const envSt = window.__GAME_SIM__?.envBridge?.enviro?.getState?.();
    const hr = envSt && typeof envSt.hour === 'number' ? envSt.hour : (f && typeof f.timeOfDayHours === 'number' ? f.timeOfDayHours : 8.5);
    const hh = String(Math.floor(hr) % 24).padStart(2, '0');
    const mm = String(Math.floor((hr - Math.floor(hr)) * 60)).padStart(2, '0');
    const day = f ? (f.dayNumber || 1) : 1;
    const stage = computeStageRoman(day, ps);
    return { day, hh, mm, stage };
  }

  function refreshDayClock() {
    const { day, hh, mm, stage } = getClockInfo();
    dayClockText.textContent = `DAY ${day}  |  ${hh}:${mm}  ·  STAGE ${stage}`;
  }

  function getRosterUnits() {
    const state = playtest.getState() || {};
    const h = state.health || {}; const c = state.combat || {};
    const playerHp = Math.max(0, Math.min(100, ((h.hp ?? 100) / Math.max(1, h.maxHp ?? 100)) * 100));
    const sl = c.skillLevels || {};
    const lvls = Object.values(sl);
    const avgPwr = lvls.length ? Math.round(lvls.reduce((a, b) => a + b, 0) / lvls.length) : 4;
    const units = [{
      id: 0, name: state.playerName || DEFAULT_ROSTER_NAMES[0], sex: 'male', isLeader: true, portraitIdx: 0,
      hpPct: playerHp, staminaPct: Math.max(0, Math.min(100, c.stamina ?? 100)),
      power: Math.max(1, avgPwr),
      order: 'Player', x: st.lastFrame ? st.lastFrame.playerX : 0, z: st.lastFrame ? st.lastFrame.playerZ : 0
    }];
    const sq = (st.lastFrame && st.lastFrame.squad) || [];
    for (let i = 0; i < sq.length && units.length < 8; i++) {
      const m = sq[i];
      const name = m.name || DEFAULT_ROSTER_NAMES[(i + 1) % DEFAULT_ROSTER_NAMES.length];
      const sex = /devon|marcus|elias/i.test(name) ? 'male' : (m.sex || (FEMALE_NAME_RE.test(name) ? 'female' : (i === 0 ? 'female' : 'male')));
      units.push({
        id: m.id, name, sex, isLeader: false,
        portraitIdx: resolveSquadPortraitIdx(name, sex, i),
        hpPct: Math.max(0, Math.min(100, m.health ?? 100)), staminaPct: Math.max(0, Math.min(100, m.stamina ?? 86)),
        power: Math.max(1, m.level ?? (3 + i)), order: m.order || 'Follow', x: m.x, z: m.z
      });
    }
    if (ui.use3dPortraits) {
      for (const u of units) u.customPortraitUrl = portraitStudio.getPortraitUrl(u);
    }
    return units;
  }

  function applyTab(tabId) {
    ui.activeTab = tabId;
    if (tabId) { ui.pauseOpen = false; ui.settingsOpen = false; }
    for (const [id, btn] of tabBtns) {
      const on = id === tabId;
      btn.classList.toggle('zc-hud-tab--active', on);
      btn.classList.toggle('active', on);
      btn.setAttribute('aria-pressed', on ? 'true' : 'false');
    }
    backdrop.hidden = !tabId;
    panelsHost.hidden = !tabId;
    buildPill.btn.hidden = Boolean(tabId);
    if (tabId) {
      renderPanel();
      if (playtest && typeof playtest.loadAll === 'function' && (!playtest.getCatalog || !playtest.getCatalog())) {
        playtest.loadAll().then(() => { if (ui.activeTab === tabId) renderPanel(); });
      }
    }
    renderMenus();
  }

  function toggleTab(tabId) { applyTab(ui.activeTab === tabId ? null : tabId); }

  function setBuildMode(on) {
    ui.buildMode = Boolean(on);
    if (ui.buildMode) {
      applyTab(null);
      ui.bottomExpanded = true;
      root.classList.remove('bot-collapsed');
      bottomBar.classList.remove('zc-squad-dock--minimal');
    }
    buildPopup.hidden = !ui.buildMode;
    syncBottomChrome();
    renderBottom(true);
  }

  function openPauseMenu(sub) {
    applyTab(null);
    ui.pauseOpen = true;
    ui.settingsOpen = sub === 'settings';
    if (st.running) { ui.pausedByMenu = true; setRunning(false); }
    renderMenus();
    refreshTopBar();
  }

  function closePauseMenu() {
    ui.pauseOpen = false; ui.settingsOpen = false;
    renderMenus();
    if (ui.pausedByMenu) { ui.pausedByMenu = false; setRunning(true); }
    refreshTopBar();
  }

  function renderMenus() {
    pauseScreen.hidden = !ui.pauseOpen || ui.settingsOpen;
    settingsScreen.hidden = !ui.settingsOpen;
    if (ui.pauseOpen && !ui.settingsOpen) {
      if (ui.saveLoadMode) {
        saveMgr.renderSaveLoadModal(pauseScreen, ui.saveLoadMode, res => {
          ui.saveLoadMode = null;
          if (res && res.summary) ui.lastNotice = res.summary;
          if (res && res.loaded) closePauseMenu();
          else renderMenus();
        });
      } else {
        renderPauseMenuScreen(pauseScreen, {
          ui, unityCam, clock: getClockInfo(),
          onResume: closePauseMenu,
          onOpenSettings: () => { ui.settingsOpen = true; renderMenus(); },
          onToggleUnityCam: () => { ctx.toggleUnityCam(); renderMenus(); },
          onExitWorkbench: () => { closePauseMenu(); setEnabled(false); },
          onSave: () => { ui.saveLoadMode = 'save'; renderMenus(); },
          onLoad: () => { ui.saveLoadMode = 'load'; renderMenus(); }
        });
      }
    }
    if (ui.settingsOpen) {
      renderSettingsScreen(settingsScreen, {
        ui, unityCam, atlas: ui.atlas,
        onBack: () => { ui.settingsOpen = false; renderMenus(); },
        onApply: () => { ui.settingsOpen = false; renderMenus(); }
      });
    }
  }

  function renderPanel() {
    if (!ui.activeTab) return;
    panelHeader.hidden = false;
    panelTitle.textContent = ui.activeTab.toUpperCase();
    clear(panelBody);
    const pCtx = {
      frame: st.lastFrame, state: playtest.getState(),
      catalog: playtest.getCatalog ? playtest.getCatalog() : null,
      atlas: ui.atlas, roster: getRosterUnits(), buildPortraitCard: buildSquadPortraitCard,
      act: async (a, args) => { await playtest.act(a, args); renderAll(); },
      runProbe: async req => { await playtest.runProbe(req); renderAll(); },
      issueSquadOrder: (o, f) => { if (f) ui.activeFormation = f; issueSquadOrder(o, f); syncBottomChrome(); renderAll(); },
      setScenario: sc => { setScenario(sc); applyTab(null); },
      onMapClick: (x, z) => { st.pendingPlayerTarget = { x, z }; stepNow(1); applyTab(null); },
      worldMap, jobsCtrl, bodyNeedsCtrl, factionsOutbreakCtrl,
      worldSites: (vp.world && vp.world.manifest && vp.world.manifest.sites) || [],
      ui
    };
    if (ui.activeTab === 'Squad' || ui.activeTab === 'Inventory' || ui.activeTab === 'Crafting') {
      renderUnityPrimaryTab(panelBody, ui.activeTab, pCtx);
    } else {
      renderUnitySecondaryTab(panelBody, ui.activeTab, pCtx);
    }
  }

  function renderBottom(force) {
    if (!ui.bottomExpanded) { clear(botRow2); ui.lastBottomSig = 'collapsed'; return; }
    const catalog = playtest.getCatalog ? playtest.getCatalog() : null;
    if (ui.buildMode) {
      ui.lastBottomSig = 'build';
      clear(botRow2);
      renderBuildBottomStrip(botRow2, ui, catalog, ui.atlas, async (a, args) => { await playtest.act(a, args); renderAll(); });
      return;
    }
    const roster = getRosterUnits();
    const sig = `${ui.selectedUnitIdx}|${ui.activeSquadPage}|${ui.use3dPortraits ? 1 : 0}|` +
      roster.map(u => `${u.name}:${Math.round(u.hpPct)}:${Math.round(u.staminaPct)}:${u.power}`).join(',');
    if (!force && sig === ui.lastBottomSig) return;
    ui.lastBottomSig = sig;
    clear(botRow2);
    for (let i = 0; i < 8; i++) {
      if (i < roster.length) {
        const u = roster[i];
        const card = buildSquadPortraitCard(ui.atlas, u, { selected: i === ui.selectedUnitIdx });
        card.addEventListener('click', () => {
          ui.selectedUnitIdx = i;
          if (i > 0) vp.focusXZ(u.x, u.z, 26);
          renderBottom(true);
          if (ui.activeTab === 'Squad' || ui.activeTab === 'Inventory') renderPanel();
        });
        botRow2.appendChild(card);
      } else {
        const empty = buildEmptySquadCard();
        empty.addEventListener('click', () => applyTab('Squad'));
        botRow2.appendChild(empty);
      }
    }
  }

  function refreshTopBar() {
    refreshDayClock();
    for (const [v, btn] of speedBtns) {
      const active = (v === 0 && !st.running) || (v > 0 && st.running && Math.round(st.speed) === v);
      btn.classList.toggle('zc-speed-btn--active', active);
      btn.classList.toggle('active', active);
      btn.setAttribute('aria-pressed', active ? 'true' : 'false');
    }
  }

  function refreshOverlays() {
    const state = playtest.getState();
    if (!state) return;
    const w = (state.worldMeta && state.worldMeta.wanted) || state.wanted || {};
    const showW = w.stars > 0 || w.phase === 'Cooldown' || w.phase === 'Arrested';
    wantedBox.hidden = !showW;
    if (showW) {
      clear(wantedStars);
      for (let i = 1; i <= 5; i++) wantedStars.appendChild(el('span', i <= w.stars ? '' : 'dim', '★'));
      wantedMeta.textContent = `${w.phase} · ${w.policePresence} · Heat ${w.heat}`;
    }
    const c = state.combat || {};
    const showS = c.stance && c.stance !== 'Standing' && c.stance !== 'Upright';
    stealthPill.hidden = !showS;
    if (showS) stealthPill.textContent = `${c.stance.toUpperCase()} · ${c.stealthState || 'Hidden'}`;
  }

  function renderAll() {
    if (!ui.enabled) return;
    syncBottomChrome();
    refreshTopBar();
    refreshOverlays();
    renderBottom(true);
    if (ui.activeTab) renderPanel();
    if (ui.pauseOpen || ui.settingsOpen) renderMenus();
  }

  function setEnabled(on) {
    ui.enabled = Boolean(on);
    document.body.classList.toggle('gs-unity-hud-mode', ui.enabled);
    root.hidden = !ui.enabled;
    if (ui.enabled) { ensureManifestLoaded(); renderAll(); }
    else { applyTab(null); ui.pauseOpen = false; ui.settingsOpen = false; ui.buildMode = false; buildPopup.hidden = true; renderMenus(); }
    vp.resize();
    if (onModeChanged) onModeChanged(ui.enabled);
  }

  function onFrame(frame) {
    if (!ui.enabled || !frame) return;
    refreshTopBar(); refreshOverlays();
    const ps = playtest.getState();
    if (ps) bodyNeedsCtrl.syncFromState(ps, ui.selectedUnitIdx);
    if (ps && ps.combat && ps.combat.lastDamageDealt > 0 && ps.combat.lastEventSeq !== ui.lastDmgSeq) {
      ui.lastDmgSeq = ps.combat.lastEventSeq;
      const tgt = (ps.combat.targets && ps.combat.targets[0]) || { x: frame.playerX + 4, z: frame.playerZ };
      dmgPopups.spawn(tgt.x, (frame.playerY || 0) + 1.9, tgt.z, '-' + Math.round(ps.combat.lastDamageDealt), ps.combat.lastDamageDealt >= 40 ? 'crit' : 'hit');
    }
    if (!ui.activeTab && !ui.buildMode && ui.bottomExpanded) renderBottom(false);
  }

  function handleKeyDown(ev) {
    if (!ui.enabled) return;
    if (ev.ctrlKey && ev.shiftKey && ev.code === 'KeyD') { ev.preventDefault(); setEnabled(false); return; }
    if (ev.target && (ev.target.tagName === 'INPUT' || ev.target.tagName === 'SELECT' || ev.target.tagName === 'TEXTAREA')) return;
    const fMap = { F1: 'Squad', F2: 'Inventory', F3: 'Crafting', F4: 'Map', F5: 'Missions', F6: 'Formations', F7: 'Jobs', F8: 'Factions' };
    if (fMap[ev.code]) { ev.preventDefault(); toggleTab(fMap[ev.code]); return; }
    if (ev.code === 'Escape') {
      ev.preventDefault();
      if (document.querySelector('.uh-dlg-card:not([hidden]), .uh-loot-overlay:not([hidden])')) return;
      if (ui.saveLoadMode) { ui.saveLoadMode = null; renderMenus(); return; }
      if (ui.settingsOpen) { ui.settingsOpen = false; renderMenus(); return; }
      if (ui.pauseOpen) { closePauseMenu(); return; }
      if (ui.buildMode) { setBuildMode(false); return; }
      if (ui.activeTab) { applyTab(null); return; }
      openPauseMenu('main'); return;
    }
    if (ev.code === 'KeyB') { setBuildMode(!ui.buildMode); return; }
    if (ev.code === 'KeyI') { toggleTab('Inventory'); return; }
    if (ev.code === 'KeyM') { toggleTab('Map'); return; }
    if (ev.code === 'Space' && !ui.activeTab && !ui.pauseOpen) { ev.preventDefault(); setRunning(!st.running); refreshTopBar(); return; }
    if (ui.buildMode && ev.code.startsWith('Digit')) {
      const idx = Number(ev.code.slice(5)) - 1;
      const item = ((playtest.getCatalog && playtest.getCatalog()?.buildPieces) || [])[ui.buildPage * 9 + idx];
      if (item) { ui.selectedBuildId = item.id; playtest.act('build.place', { pieceId: item.id, tier: ui.buildTier, free: true }); renderBottom(true); }
    }
  }
  window.addEventListener('keydown', handleKeyDown);

  return {
    isEnabled: () => ui.enabled, setEnabled, openTab: applyTab, toggleTab, setBuildMode, openPauseMenu, closePauseMenu,
    onFrame, tick: dt => { dmgPopups.tick(dt); worldMap.tick(dt, st.lastFrame); }, renderAll, refresh: renderAll,
    getBuildState: () => ({ buildMode: ui.buildMode, selectedBuildId: ui.selectedBuildId, buildTier: ui.buildTier }),
    getActiveFormation: () => ui.activeFormation || 'DefaultMovement',
    hasOpenModal: () => Boolean(ui.activeTab || ui.pauseOpen || ui.settingsOpen || ui.saveLoadMode),
    getPortraitStats: () => portraitStudio.getStats(),
    saveManager: saveMgr, worldMap, jobsCtrl, bodyNeedsCtrl, factionsOutbreakCtrl
  };
}
