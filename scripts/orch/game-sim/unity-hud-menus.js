/* unity-hud-menus.js - Official Crimson Containment Pause Menu (PauseMenu.uxml),
   Left-Anchored Settings Screen (Settings.uxml), Flush Build Catalog Strip,
   and World-Space Floating Damage Popups. Zero legacy sliced PNGs. */

import { el, clear, makeSafeImg } from './unity-hud-chrome.js';
import { crimsonIconEl } from './unity-crimson-icons.js';

const SETTINGS_TABS = [
  ['General', 'Basic game settings and preferences.'],
  ['Graphics', 'Display, camera rendering, and visual fidelity.'],
  ['Audio', 'Master, SFX, dialogue, and ambience levels.'],
  ['Controls', 'Read-only list of key bindings used in simulation & combat.'],
  ['Gameplay', 'PlayerFollowCamera.cs tuning, weather, and tactical helpers.'],
  ['Accessibility', 'Subtitles, readability, and motion comfort.']
];

const UNITY_CONTROLS_LIST = [
  ['Select / Move / Attack', 'Left Button'],
  ['Attack Target / Dig / Block', 'Right Button'],
  ['Interact - Talk to People', 'E'],
  ['Reload', 'R'],
  ['Sprint', 'Shift / Right Shift'],
  ['Crouch', 'C'],
  ['Crawl', 'Z'],
  ['Weight Training', 'T'],
  ['Add to Selection', 'Shift / Ctrl'],
  ['Squad: Move / Attack / Hold / Follow', '1 / 2 / 3 / 4'],
  ['Build Mode', 'B'],
  ['Camera Orbit / Zoom / Tilt', 'MMB or RMB / Wheel / Shift + Wheel'],
  ['Toggle Workbench Overlay', 'Ctrl + Shift + D']
];

const uiPrefs = {
  language: 'English',
  displayHints: true,
  showTutorials: true,
  autosave: true,
  autosaveInterval: 5,
  fov: 90,
  screenShake: 75,
  motionBlur: true,
  subtitles: true,
  subtitleSize: 'Medium',
  bloodGore: 'Reduced',
  streamerMode: false,
  masterVol: 85,
  sfxVol: 90,
  musicVol: 65,
  shadows: true,
  vsync: true
};

/* ── Pause Menu (PauseMenu.uxml + pause_01_safehouse.jpg) ────────────────── */
export function renderPauseMenuScreen(host, ctx) {
  clear(host);
  const { ui, unityCam, clock, onResume, onOpenSettings, onToggleUnityCam, onExitWorkbench, onSave, onLoad } = ctx;
  const clk = clock || { day: 1, hh: '10', mm: '32', stage: 'I' };

  const vignette = el('div', 'zc-left-vignette');
  const screen = el('div', 'zc-screen');

  const header = el('div', 'zc-menu-header');
  const brandRow = el('div', 'zc-brand-row');
  brandRow.append(
    crimsonIconEl('zombera-mark', 'zc-brand-mark'),
    el('span', 'zc-micro zc-bone-txt', 'ZOMBERA  |  SURVIVAL NETWORK')
  );
  const statusPill = el('div', 'zc-row zc-status-pill');
  statusPill.append(el('span', 'zc-pulse-dot'), el('span', 'zc-micro zc-bone-txt', 'PAUSE MENU'));
  header.append(brandRow, statusPill);

  const body = el('div', 'zc-menu-body-ref');
  const stageRow = el('div', 'zc-stage-row');
  stageRow.append(el('span', 'zc-slash'), el('span', 'zc-eyebrow', `STAGE ${clk.stage}  /  THE OUTBREAK`));
  body.append(
    stageRow,
    el('h1', 'zc-lockup-hero', 'PAUSED'),
    el('div', 'zc-micro zc-pause-status', `DAY ${clk.day} · ${clk.hh}:${clk.mm} · STAGE ${clk.stage} · CASCADE BASIN`)
  );

  const stack = el('nav', 'zc-menu-stack-ref');
  const addBtn = (lbl, cls, fn) => {
    const b = el('button', cls, lbl);
    b.type = 'button';
    b.addEventListener('click', fn);
    stack.appendChild(b);
  };

  addBtn('▶  RESUME', 'zc-menu-continue', onResume);
  addBtn('◫  SAVE WORLD', 'zc-menu-item-clean', onSave);
  addBtn('◧  LOAD WORLD', 'zc-menu-item-clean', onLoad || onResume);
  addBtn('⚙  SETTINGS', 'zc-menu-item-clean', onOpenSettings);
  addBtn('←  MAIN MENU', 'zc-menu-item-clean', () => {
    const mm = window.__GAME_SIM__?.envBridge?.cloneDirector?.mainMenu;
    if (mm && mm.openMainMenu) { onResume(); mm.openMainMenu(); }
  });
  addBtn(`◈  UNITY CAMERA: ${unityCam.isEnabled() ? 'ACTIVE' : 'OFF'}`, 'zc-menu-item-clean', onToggleUnityCam);
  addBtn('→  RETURN TO WORKBENCH', 'zc-menu-item-clean zc-menu-item-dev', onExitWorkbench);

  if (ui.lastNotice) stack.appendChild(el('div', 'zc-menu-save-meta', ui.lastNotice));
  body.appendChild(stack);

  const footer = el('div', 'zc-menu-footer');
  footer.append(
    el('span', 'zc-micro', '[ESC] RESUME SIMULATION'),
    el('span', 'zc-micro', '●  SIMULATION PAUSED')
  );

  screen.append(header, body, footer);
  host.append(vignette, screen);
}

/* ── Settings Screen (Settings.uxml left-anchored over main_peace.jpg) ───── */
export function renderSettingsScreen(host, ctx) {
  clear(host);
  const { ui, unityCam, onBack, onApply } = ctx;
  const activeTab = ui.settingsTab || 'General';

  const frame = el('div', 'uh-set-frame zc-settings-frame');

  const nav = el('nav', 'uh-set-nav zc-glass-deep zc-settings-rail');
  const navHead = el('div', 'zc-stage-row zc-settings-rail-head');
  navHead.append(el('span', 'zc-slash'), el('span', 'zc-h2', 'SETTINGS'));
  nav.appendChild(navHead);
  for (const [id] of SETTINGS_TABS) {
    const active = id === activeTab;
    const b = el('button', 'uh-set-tab zc-rail-btn' + (active ? ' zc-rail-btn--active active' : ''), id.toUpperCase());
    b.type = 'button';
    b.addEventListener('click', () => { ui.settingsTab = id; ui.rerenderMenus(); });
    nav.appendChild(b);
  }

  const body = el('div', 'uh-set-body zc-glass zc-settings-sheet');
  const tabMeta = SETTINGS_TABS.find(t => t[0] === activeTab) || SETTINGS_TABS[0];
  const headRow = el('div', 'zc-settings-sheet-head');
  const titleWrap = el('div');
  titleWrap.append(el('h2', 'uh-set-cat-h', tabMeta[0].toUpperCase()), el('div', 'uh-set-cat-sub', tabMeta[1]));
  const closeX = el('button', 'uh-btn zc-settings-close', '✕');
  closeX.type = 'button';
  closeX.title = 'Close Settings (Esc)';
  closeX.addEventListener('click', onBack);
  headRow.append(titleWrap, closeX);
  body.appendChild(headRow);

  const list = el('div', 'uh-set-list');
  fillSettingsTab(list, activeTab, unityCam, ui);
  body.appendChild(list);

  const foot = el('div', 'uh-set-footer');
  const resetB = el('button', 'uh-set-btn ghost', 'RESET TO DEFAULTS');
  resetB.type = 'button';
  resetB.addEventListener('click', () => { unityCam.resetToUnityDefaults(); ui.rerenderMenus(); });
  const footR = el('div', 'uh-set-footer-r');
  const backB = el('button', 'uh-set-btn dark', 'BACK'); backB.type = 'button';
  backB.addEventListener('click', onBack);
  const applyB = el('button', 'uh-set-btn apply', 'APPLY'); applyB.type = 'button';
  applyB.addEventListener('click', onApply);
  footR.append(backB, applyB);
  foot.append(resetB, footR);
  body.appendChild(foot);

  frame.append(nav, body);
  host.appendChild(frame);
}

function fillSettingsTab(list, tab, unityCam, ui) {
  if (tab === 'General') {
    addSelectRow(list, 'Language', uiPrefs.language, ['English', 'Deutsch', 'Français', 'Español'], v => { uiPrefs.language = v; });
    addToggleRow(list, 'Display Hints', uiPrefs.displayHints, v => { uiPrefs.displayHints = v; ui.rerenderMenus(); });
    addToggleRow(list, 'Show Tutorials', uiPrefs.showTutorials, v => { uiPrefs.showTutorials = v; ui.rerenderMenus(); });
    addToggleRow(list, 'Autosave', uiPrefs.autosave, v => { uiPrefs.autosave = v; ui.rerenderMenus(); });
    addSliderRow(list, 'Autosave Interval', uiPrefs.autosaveInterval, 1, 30, 1, v => `${v} min`, v => { uiPrefs.autosaveInterval = v; });
    addSliderRow(list, 'Field of View (FOV)', uiPrefs.fov, 60, 110, 1, v => String(v), v => { uiPrefs.fov = v; unityCam.setConfig({ fov: v }); });
    addSliderRow(list, 'Screen Shake', uiPrefs.screenShake, 0, 100, 5, v => `${v}%`, v => { uiPrefs.screenShake = v; });
    addToggleRow(list, 'Motion Blur', uiPrefs.motionBlur, v => { uiPrefs.motionBlur = v; ui.rerenderMenus(); });
    addToggleRow(list, 'Subtitles', uiPrefs.subtitles, v => { uiPrefs.subtitles = v; ui.rerenderMenus(); });
    addSelectRow(list, 'Subtitle Size', uiPrefs.subtitleSize, ['Small', 'Medium', 'Large'], v => { uiPrefs.subtitleSize = v; });
    addSelectRow(list, 'Blood & Gore', uiPrefs.bloodGore, ['Full', 'Reduced', 'Off'], v => { uiPrefs.bloodGore = v; });
    addToggleRow(list, 'Streamer Mode', uiPrefs.streamerMode, v => { uiPrefs.streamerMode = v; ui.rerenderMenus(); });
    return;
  }
  if (tab === 'Controls') {
    for (const [action, binding] of UNITY_CONTROLS_LIST) {
      const row = el('div', 'uh-set-row');
      row.append(el('span', null, action), el('span', 'uh-set-val zc-kbd-val', binding));
      list.appendChild(row);
    }
    return;
  }
  if (tab === 'Gameplay') {
    const cfg = unityCam.getConfig();
    const envB = window.__GAME_SIM__?.envBridge;
    if (envB) {
      const es = envB.enviro.getState();
      addSelectRow(list, 'Enviro 3 Weather', es.weatherId, ['Clear', 'Cloudy', 'Rain', 'Storm', 'Foggy', 'Snow'], v => { envB.setWeather(v, false); ui.rerenderMenus(); });
      addSliderRow(list, 'Time of Day (Enviro)', es.hour, 0, 24, 0.25, v => `${String(Math.floor(v)).padStart(2, '0')}:${String(Math.floor((v % 1) * 60)).padStart(2, '0')}`, v => envB.setHour(v));
      addToggleRow(list, 'MicroSplat Terrain PBR', envB.microSplat.isEnabled(), v => { envB.microSplat.setEnabled(v); ui.rerenderMenus(); });
    }
    addToggleRow(list, 'Unity PlayerFollowCamera Active', unityCam.isEnabled(), v => { unityCam.setEnabled(v); ui.rerenderMenus(); });
    addSliderRow(list, 'Follow Distance', cfg.distance, cfg.minZoomDistance, cfg.maxZoomDistance, 0.5, v => `${v.toFixed(1)} m`, v => unityCam.setConfig({ distance: v }));
    addSliderRow(list, 'Pitch Angle', cfg.pitchDeg, cfg.minPitchDegrees, cfg.maxPitchDegrees, 1, v => `${Math.round(v)}°`, v => unityCam.setConfig({ pitchDeg: v }));
    addSliderRow(list, 'Follow Smooth Time', cfg.followSmoothTime, 0.02, 0.45, 0.01, v => `${v.toFixed(2)} s`, v => unityCam.setConfig({ followSmoothTime: v }));
    addSliderRow(list, 'Rotation Smooth Time', cfg.rotationSmoothTime, 0.02, 0.4, 0.01, v => `${v.toFixed(2)} s`, v => unityCam.setConfig({ rotationSmoothTime: v }));
    addSliderRow(list, 'Orbit Sensitivity', cfg.orbitSensitivity, 0.1, 1.0, 0.02, v => v.toFixed(2), v => unityCam.setConfig({ orbitSensitivity: v }));
    addSliderRow(list, 'Vehicle Look-Ahead', cfg.vehicleLookAheadMaxMeters, 0, 16, 0.5, v => `${v.toFixed(1)} m`, v => unityCam.setConfig({ vehicleLookAheadMaxMeters: v }));
    return;
  }
  if (tab === 'Audio') {
    addSliderRow(list, 'Master Volume', uiPrefs.masterVol, 0, 100, 1, v => `${v}%`, v => { uiPrefs.masterVol = v; });
    addSliderRow(list, 'Effects Volume', uiPrefs.sfxVol, 0, 100, 1, v => `${v}%`, v => { uiPrefs.sfxVol = v; });
    addSliderRow(list, 'Music Volume', uiPrefs.musicVol, 0, 100, 1, v => `${v}%`, v => { uiPrefs.musicVol = v; });
    return;
  }
  addToggleRow(list, 'Dynamic Shadows', uiPrefs.shadows, v => { uiPrefs.shadows = v; ui.rerenderMenus(); });
  addToggleRow(list, 'V-Sync', uiPrefs.vsync, v => { uiPrefs.vsync = v; ui.rerenderMenus(); });
  addToggleRow(list, 'High-Contrast Subtitles', uiPrefs.subtitles, v => { uiPrefs.subtitles = v; ui.rerenderMenus(); });
}

function addToggleRow(parent, label, value, onChange) {
  const row = el('div', 'uh-set-row');
  row.appendChild(el('span', null, label));
  const btn = el('button', 'uh-set-toggle zc-toggle' + (value ? ' is-on' : ''));
  btn.type = 'button';
  btn.setAttribute('aria-pressed', value ? 'true' : 'false');
  btn.append(el('span', 'zc-toggle-box', value ? '✓' : ''), el('span', 'zc-toggle-lbl', value ? 'ON' : 'OFF'));
  btn.addEventListener('click', () => onChange(!value));
  row.appendChild(btn);
  parent.appendChild(row);
}

function addSliderRow(parent, label, value, min, max, step, fmt, onChange) {
  const row = el('div', 'uh-set-row');
  row.appendChild(el('span', null, label));
  const wrap = el('div', 'uh-set-slider-wrap');
  const input = el('input', 'uh-set-slider');
  input.type = 'range';
  input.min = String(min);
  input.max = String(max);
  input.step = String(step);
  input.value = String(value);
  const valLbl = el('span', 'uh-set-val', fmt(Number(value)));
  input.addEventListener('input', () => {
    const v = Number(input.value);
    valLbl.textContent = fmt(v);
    onChange(v);
  });
  wrap.append(input, valLbl);
  row.appendChild(wrap);
  parent.appendChild(row);
}

function addSelectRow(parent, label, value, options, onChange) {
  const row = el('div', 'uh-set-row');
  row.appendChild(el('span', null, label));
  const sel = el('select', 'uh-select');
  sel.style.minWidth = '240px';
  for (const o of options) {
    const opt = el('option', null, o);
    opt.value = o;
    if (o === value) opt.selected = true;
    sel.appendChild(opt);
  }
  sel.addEventListener('change', () => onChange(sel.value));
  row.appendChild(sel);
  parent.appendChild(row);
}

/* ── Build Mode 9-Tile Strip (Crimson Containment Flush Footprint) ───────── */
export function renderBuildBottomStrip(host, ui, catalog, atlas, act) {
  const strip = el('div', 'uh-build-strip');
  const all = (catalog && catalog.buildPieces) || [];
  const q = (ui.buildSearch || '').trim().toLowerCase();
  const filtered = q ? all.filter(p => p.id.toLowerCase().includes(q) || (p.category || '').toLowerCase().includes(q)) : all;
  const maxPage = Math.max(0, Math.ceil(filtered.length / 9) - 1);
  if (ui.buildPage > maxPage) ui.buildPage = maxPage;
  const slice = filtered.slice(ui.buildPage * 9, ui.buildPage * 9 + 9);

  const ctrl = el('div', 'uh-build-ctrl');
  const search = el('input', 'uh-input');
  search.placeholder = 'Search build pieces...';
  search.value = ui.buildSearch;
  search.style.width = '180px';
  search.addEventListener('input', () => { ui.buildSearch = search.value; ui.buildPage = 0; ui.rerenderBottom(); });

  const prev = el('button', 'uh-btn', '◀'); prev.type = 'button';
  prev.addEventListener('click', () => { ui.buildPage = Math.max(0, ui.buildPage - 1); ui.rerenderBottom(); });
  const pg = el('span', 'uh-btile-sub', `${ui.buildPage + 1}/${maxPage + 1}`);
  const next = el('button', 'uh-btn', '▶'); next.type = 'button';
  next.addEventListener('click', () => { ui.buildPage = Math.min(maxPage, ui.buildPage + 1); ui.rerenderBottom(); });
  const tier = el('button', 'uh-btn', `TIER T${ui.buildTier}`); tier.type = 'button';
  tier.addEventListener('click', () => { ui.buildTier = (ui.buildTier % 5) + 1; ui.rerenderBottom(); });
  const place = el('button', 'uh-btn gold', 'PLACE'); place.type = 'button';
  place.addEventListener('click', () => {
    const pick = ui.selectedBuildId || (slice[0] && slice[0].id);
    if (pick) act('build.place', { pieceId: pick, tier: ui.buildTier, free: true });
  });
  const del = el('button', 'uh-btn danger', 'DELETE LAST'); del.type = 'button';
  del.addEventListener('click', () => act('build.demolish_last', {}));
  const hint = el('span', 'zc-micro zc-build-hints', '[R] REPAIR · [Q/E] ROTATE · [X] DELETE · [B] EXIT');
  ctrl.append(search, prev, pg, next, tier, place, del, hint);
  strip.appendChild(ctrl);

  const tiles = el('div', 'uh-build-tiles');
  for (let i = 0; i < 9; i++) {
    const p = slice[i];
    const t = el('button', 'uh-btile' + (p && ui.selectedBuildId === p.id ? ' active' : ''));
    t.type = 'button';
    t.appendChild(el('span', 'uh-btile-num', String(i + 1)));
    if (p) {
      const bUrl = atlas ? atlas.buildingIcon(ui.buildPage * 9 + i) : '';
      const im = makeSafeImg(bUrl, '', p.id);
      if (im) t.appendChild(im);
      t.append(el('span', 'uh-btile-name', p.id.replace(/_/g, ' ')), el('span', 'uh-btile-sub', `${p.category} · HP ${p.hp}`));
      t.addEventListener('click', () => {
        ui.selectedBuildId = p.id;
        act('build.place', { pieceId: p.id, tier: ui.buildTier, free: true });
        ui.rerenderBottom();
      });
    } else {
      t.disabled = true;
    }
    tiles.appendChild(t);
  }
  strip.appendChild(tiles);
  host.appendChild(strip);
}

/* ── World-Space Floating Damage Popups ─────────────────────────────────── */
export function createDamagePopupLayer(camera) {
  const layer = el('div', 'uh-dmg-layer');
  const active = [];

  function spawn(wx, wy, wz, text, kind) {
    const node = el('div', 'uh-dmg ' + (kind || 'hit'), text);
    layer.appendChild(node);
    active.push({ wx, wy, wz, vy: 1.4, life: 1.1, maxLife: 1.1, node });
  }

  function tick(dt) {
    if (!active.length || !camera) return;
    const w = layer.clientWidth || window.innerWidth;
    const h = layer.clientHeight || window.innerHeight;
    for (let i = active.length - 1; i >= 0; i--) {
      const p = active[i];
      p.life -= dt;
      if (p.life <= 0) {
        p.node.remove();
        active.splice(i, 1);
        continue;
      }
      p.wy += p.vy * dt;
      const v = camera.position.clone().set(p.wx, p.wy, p.wz).project(camera);
      if (v.z > 1) { p.node.style.opacity = '0'; continue; }
      p.node.style.left = `${(v.x * 0.5 + 0.5) * w}px`;
      p.node.style.top = `${(-v.y * 0.5 + 0.5) * h}px`;
      p.node.style.opacity = String(Math.max(0, Math.min(1, p.life / (p.maxLife * 0.6))));
    }
  }

  return { layer, spawn, tick };
}
