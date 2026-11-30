/* unity-main-menu-intro.js - Official Crimson Containment Main Menu (MainMenu.uxml),
   Peace/Nightmare Glitch-Flash backdrop (main_peace.jpg <-> main_nightmare.jpg),
   New World Intro Beats, and Loading Screen Ledger. Pure DOM + verified Toolkit art. */

import { CRIMSON_ART, crimsonIconSvg } from './unity-crimson-icons.js';

const STYLE_ID = 'umm-main-menu-intro-style';
const DEFAULT_SEED = 'seed-1';
const INTRO_BEATS = [
  ['DAY 0 — FIRST REPORTS', 'Emergency broadcasts fracture across Cascade Basin.'],
  ['DAY 1 — QUARANTINE COLLAPSE', 'Containment perimeters fell before first light.'],
  ['STAGE I — EVACUATION FAILED', 'Convoy routes are overrun. No extraction is inbound.'],
  ['SURVIVE. REBUILD. HOLD THE LINE.', 'Rally remaining survivors and fortify what stands.']
];
const DEFAULT_LEDGER_STEPS = [
  'Terrain Heightmap & MicroSplat',
  'Shared Building Library (105 Layouts)',
  'Modular Character Wardrobe (76 Garments)',
  'City Population & NavMesh',
  'Enviro Weather & Audio Bank'
];

const OVERLAY_CSS = [
  `.umm-layer{position:fixed;inset:0;font-family:'ZomberaMontserrat','Segoe UI',system-ui,sans-serif;color:#E7E5DC;user-select:none;overflow:hidden;background:#09080A}.umm-layer[hidden]{display:none}`,
  `.umm-menu{z-index:80;display:flex;flex-direction:column;justify-content:space-between}`,
  `.umm-bg-peace,.umm-bg-nightmare{position:absolute;inset:0;background-size:cover;background-position:center;pointer-events:none}`,
  `.umm-bg-peace{background-image:url("${CRIMSON_ART.mainPeace}");z-index:0}`,
  `.umm-bg-nightmare{background-image:url("${CRIMSON_ART.mainNightmare}");z-index:1;opacity:0;animation:umm-nightmare-flash 9.2s infinite}`,
  `@keyframes umm-nightmare-flash{0%,56%{opacity:0;filter:none;transform:none}57%{opacity:.92;filter:contrast(1.18) saturate(1.2);transform:translate(-2px,0)}58.5%{opacity:0;transform:none}60%{opacity:1;filter:brightness(1.1) contrast(1.22);transform:translate(2px,0)}63%{opacity:.94;transform:none}64.5%{opacity:0}88%{opacity:0}89%{opacity:.55;transform:translate(-1px,0)}90%{opacity:0;transform:none}100%{opacity:0}}`,
  `.umm-vignette{position:absolute;inset:0;z-index:2;pointer-events:none;background:linear-gradient(90deg,rgba(9,8,10,.88) 0%,rgba(9,8,10,.64) 34%,rgba(9,8,10,.16) 62%,rgba(9,8,10,0) 100%)}`,
  `.umm-screen{position:relative;z-index:3;display:flex;flex-direction:column;justify-content:space-between;height:100%}`,
  `.umm-header{height:64px;margin:0 64px;display:flex;align-items:center;justify-content:space-between;border-bottom:1px solid rgba(255,255,255,.16);flex-shrink:0}`,
  `.umm-brand-row{display:flex;align-items:center;gap:12px}.umm-brand-mark{width:30px;height:22px;color:#D92B3A;display:inline-flex;align-items:center}.umm-brand-mark svg{width:100%;height:100%;display:block}`,
  `.umm-micro{font-size:10px;font-weight:700;letter-spacing:2px;color:#A5A29C;text-transform:uppercase}.umm-micro.bone{color:#E7E5DC}`,
  `.umm-status-pill{display:inline-flex;align-items:center;gap:8px;padding:4px 12px;background:rgba(9,8,10,.78);border:1px solid rgba(255,255,255,.16);border-radius:999px;backdrop-filter:blur(12px)}`,
  `.umm-pulse-dot{width:6px;height:6px;border-radius:50%;background:#D92B3A;box-shadow:0 0 8px rgba(217,43,58,.75)}`,
  `.umm-body-ref{flex:1 1 auto;padding:0 64px 72px;display:flex;flex-direction:column;justify-content:center;align-items:flex-start;min-height:0}`,
  `.umm-lockup-hero{margin:0 0 18px;font-size:clamp(48px,5.2vw,76px);font-weight:800;letter-spacing:6px;line-height:1;color:#F7F5EE;text-transform:uppercase;text-shadow:0 6px 28px rgba(0,0,0,.62)}`,
  `.umm-stack{width:310px;display:flex;flex-direction:column;gap:2px}`,
  `.umm-btn-continue{height:56px;margin-bottom:10px;padding:0 18px;display:flex;align-items:center;background:#D92B3A;border:0;border-left:3px solid #F7F5EE;color:#F7F5EE;font-family:inherit;font-size:15px;font-weight:700;letter-spacing:3px;text-transform:uppercase;cursor:pointer;transition:background .14s,padding-left .14s}`,
  `.umm-btn-continue:hover{background:#F14D54;padding-left:22px;color:#FFF}`,
  `.umm-save-meta{margin:0 0 14px;padding:2px 0 2px 12px;border-left:2px solid rgba(255,255,255,.30);color:#A5A29C;font-size:11px;font-weight:700;letter-spacing:1.5px;text-transform:uppercase}`,
  `.umm-btn-clean{height:40px;padding:0 14px 0 12px;display:flex;align-items:center;background:rgba(9,8,10,.36);border:0;border-left:2px solid transparent;color:#E7E5DC;font-family:inherit;font-size:13px;font-weight:700;letter-spacing:2px;text-align:left;text-transform:uppercase;cursor:pointer;transition:background .14s,border-color .14s,padding-left .14s,color .14s}`,
  `.umm-btn-clean:hover{background:rgba(217,43,58,.18);border-left-color:#D92B3A;padding-left:18px;color:#FFF}`,
  `.umm-btn-clean.exit{margin-top:6px;color:#A5A29C;font-size:11px}`,
  `.umm-setup{margin:6px 0 10px;padding:14px 16px;background:rgba(9,8,10,.94);backdrop-filter:blur(20px);border:1px solid rgba(255,255,255,.16);border-left:3px solid #D92B3A;border-radius:2px;display:flex;flex-direction:column;gap:10px}.umm-setup[hidden]{display:none}`,
  `.umm-field{display:flex;flex-direction:column;gap:4px;font-size:10px;font-weight:700;letter-spacing:2px;color:#A5A29C;text-transform:uppercase}`,
  `.umm-input{background:rgba(9,8,10,.88);border:1px solid rgba(255,255,255,.30);border-radius:2px;color:#F7F5EE;font-family:inherit;font-size:13px;font-weight:600;padding:8px 10px;outline:none}.umm-input:focus{border-color:#D92B3A}`,
  `.umm-check{display:flex;align-items:center;gap:9px;font-size:12px;font-weight:600;color:#E7E5DC;cursor:pointer}.umm-check input{accent-color:#D92B3A;width:15px;height:15px;cursor:pointer}`,
  `.umm-launch{height:40px;padding:0 16px;background:#D92B3A;border:1px solid #F14D54;border-radius:2px;color:#F7F5EE;font-family:inherit;font-size:12px;font-weight:800;letter-spacing:2px;text-transform:uppercase;cursor:pointer}.umm-launch:hover{background:#F14D54;color:#FFF}`,
  `.umm-footer{height:48px;margin:0 64px;display:flex;align-items:center;justify-content:space-between;border-top:1px solid rgba(255,255,255,.16);flex-shrink:0}`,
  `.umm-intro{z-index:82;display:flex;flex-direction:column;align-items:center;justify-content:center;padding:40px 28px;background:radial-gradient(circle at 50% 45%,rgba(217,43,58,.20) 0%,rgba(9,8,10,.96) 64%,#09080A 100%);cursor:pointer}`,
  `.umm-intro-body{position:relative;z-index:2;max-width:860px;text-align:center;display:flex;flex-direction:column;align-items:center;gap:14px}`,
  `.umm-intro-tag{font-size:11px;font-weight:800;letter-spacing:3px;color:#F14D54;text-transform:uppercase}`,
  `.umm-intro-title{margin:0;font-size:clamp(28px,4.4vw,54px);font-weight:800;letter-spacing:4px;color:#F7F5EE;text-transform:uppercase;text-shadow:0 4px 24px rgba(217,43,58,.45)}`,
  `.umm-intro-sub{margin:0;font-size:clamp(14px,1.6vw,18px);font-weight:500;letter-spacing:1.2px;color:#A5A29C}`,
  `.umm-beat-anim{animation:umm-beat-in .6s ease both}@keyframes umm-beat-in{from{opacity:0;transform:translateY(10px) scale(.985)}to{opacity:1;transform:none}}`,
  `.umm-intro-foot{position:fixed;left:64px;right:64px;bottom:34px;z-index:3;display:flex;flex-direction:column;gap:12px}`,
  `.umm-bar-track{width:100%;height:4px;background:rgba(255,255,255,.12);overflow:hidden;border-radius:2px}.umm-bar-fill{height:100%;width:0%;background:#D92B3A;transition:width .08s linear}`,
  `.umm-intro-row{display:flex;align-items:center;justify-content:space-between;gap:12px}`,
  `.umm-intro-hint{font-size:10px;font-weight:700;letter-spacing:2px;color:#A5A29C;text-transform:uppercase}`,
  `.umm-skip-btn{height:38px;padding:0 16px;background:rgba(14,13,16,.88);border:1px solid rgba(255,255,255,.16);border-left:2px solid #D92B3A;border-radius:2px;color:#E7E5DC;font-family:inherit;font-size:11px;font-weight:700;letter-spacing:2px;text-transform:uppercase;cursor:pointer}.umm-skip-btn:hover{background:rgba(34,16,20,.92);border-color:#D92B3A;color:#F7F5EE}`,
  `.umm-load{z-index:84;display:flex;align-items:center;justify-content:center;padding:24px;background:radial-gradient(circle at 50% 42%,rgba(217,43,58,.14) 0%,rgba(9,8,10,.98) 72%);opacity:1;transition:opacity .22s ease}.umm-load.is-fading{opacity:0}`,
  `.umm-ledger{position:relative;z-index:2;width:min(540px,92vw);padding:26px 30px;background:rgba(9,8,10,.94);backdrop-filter:blur(20px);border:1px solid rgba(255,255,255,.16);border-top:3px solid #D92B3A;border-radius:2px;box-shadow:0 24px 60px rgba(0,0,0,.86);display:flex;flex-direction:column;gap:14px}`,
  `.umm-ledger-head{display:flex;align-items:baseline;justify-content:space-between;gap:12px}.umm-ledger-title{margin:0;font-size:18px;font-weight:800;letter-spacing:2.5px;color:#F7F5EE;text-transform:uppercase}.umm-ledger-time{font-size:12px;font-weight:700;letter-spacing:1px;color:#A5A29C}`,
  `.umm-ledger-list{list-style:none;margin:0;padding:0;display:flex;flex-direction:column;gap:6px}`,
  `.umm-ledger-item{font-size:13px;font-weight:600;letter-spacing:.5px;color:#6F6C68;padding:7px 10px;background:rgba(255,255,255,.03);border-left:2px solid rgba(255,255,255,.12)}`,
  `.umm-ledger-item.active{color:#F7F5EE;border-left-color:#D92B3A;background:rgba(217,43,58,.14)}`,
  `.umm-ledger-item.done{color:#6CE09C;border-left-color:#39A869;background:rgba(57,168,105,.12)}`
].join('\n');

function el(tag, cls, txt) {
  const n = document.createElement(tag);
  if (cls) n.className = cls;
  if (txt !== undefined && txt !== null) n.textContent = String(txt);
  return n;
}
function add(parent, ...kids) { for (const k of kids) if (k) parent.appendChild(k); return parent; }
function clear(node) { while (node && node.firstChild) node.removeChild(node.firstChild); }
function formatSaveMeta(seed) { return `WORLD SAVE // 01 · DAY 1 · ${(String(seed || DEFAULT_SEED).trim() || DEFAULT_SEED).toUpperCase()} · CASCADE BASIN`; }
function makeBtn(cls, label, onClick) { const b = el('button', cls, label); b.type = 'button'; b.addEventListener('click', onClick); return b; }

function ensureStyles() {
  if (typeof document === 'undefined' || !document.head) return;
  if (typeof document.getElementById === 'function' && document.getElementById(STYLE_ID)) return;
  const s = el('style', null, OVERLAY_CSS);
  s.id = STYLE_ID;
  document.head.appendChild(s);
}

function hasMenuQuery(search) {
  const raw = String(search || '');
  if (!raw) return false;
  return typeof URLSearchParams === 'function' ? new URLSearchParams(raw).get('menu') === '1' : /(?:^|[?&])menu=1(?:&|$)/.test(raw);
}

function normalizeSteps(steps) {
  const src = Array.isArray(steps) && steps.length ? steps : DEFAULT_LEDGER_STEPS;
  return src.map(e => (typeof e === 'string'
    ? { label: e, durationMs: null }
    : { label: String(e?.label || 'Loading Module'), durationMs: Number(e?.durationMs) || null }));
}

function buildWorldSetup(cfg, onSeedEdit, onLaunch) {
  const box = el('div', 'umm-setup'); box.hidden = true;
  const seedInput = el('input', 'umm-input'); seedInput.type = 'text'; seedInput.value = cfg.seed;
  seedInput.addEventListener('input', () => { cfg.seed = seedInput.value.trim() || DEFAULT_SEED; onSeedEdit(cfg.seed); });
  const checkInput = el('input'); checkInput.type = 'checkbox'; checkInput.checked = Boolean(cfg.customizeSurvivor);
  checkInput.addEventListener('change', () => { cfg.customizeSurvivor = Boolean(checkInput.checked); });
  const launchBtn = makeBtn('umm-launch', 'DEPLOY TO WORLD', ev => {
    if (ev && typeof ev.stopPropagation === 'function') ev.stopPropagation();
    cfg.seed = seedInput.value.trim() || DEFAULT_SEED;
    cfg.customizeSurvivor = Boolean(checkInput.checked);
    onLaunch({ ...cfg });
  });
  add(box,
    add(el('label', 'umm-field', 'World Seed'), seedInput),
    add(el('label', 'umm-check'), checkInput, el('span', null, 'Customize Survivors Before Deploy')),
    launchBtn
  );
  return { box, seedInput, checkInput, launchBtn };
}

function buildMainMenuDom(cfg, h) {
  const menu = el('section', 'umm-layer umm-menu'); menu.hidden = true; menu.setAttribute('aria-label', 'Zombera Main Menu');

  const mark = el('span', 'umm-brand-mark');
  mark.innerHTML = crimsonIconSvg('zombera-mark');
  const header = add(el('div', 'umm-header'),
    add(el('div', 'umm-brand-row'), mark, el('span', 'umm-micro bone', 'ZOMBERA  |  SURVIVAL NETWORK')),
    add(el('div', 'umm-status-pill'), el('span', 'umm-pulse-dot'), el('span', 'umm-micro bone', 'MAIN MENU'))
  );

  const saveMeta = el('div', 'umm-save-meta', formatSaveMeta(cfg.seed));
  const setup = buildWorldSetup(cfg, s => { saveMeta.textContent = formatSaveMeta(s); }, h.onLaunch);

  const stack = add(el('nav', 'umm-stack'),
    makeBtn('umm-btn-continue', '▶  CONTINUE', h.onContinue),
    saveMeta,
    makeBtn('umm-btn-clean', '+  NEW WORLD', () => { setup.box.hidden = !setup.box.hidden; h.onClickSfx(); }),
    setup.box,
    makeBtn('umm-btn-clean', '◈  CHARACTER CREATOR', h.onCharCreator),
    makeBtn('umm-btn-clean', '◫  LOAD WORLD', h.onLoadGame),
    makeBtn('umm-btn-clean', '⚙  SETTINGS', h.onSettings),
    makeBtn('umm-btn-clean exit', '→  EXIT TO WORKBENCH', h.onExitWorkbench)
  );

  const body = add(el('div', 'umm-body-ref'), el('h1', 'umm-lockup-hero', 'ZOMBERA'), stack);
  const footer = add(el('div', 'umm-footer'),
    el('span', 'umm-micro', '[ENTER] SELECT   [ESC] BACK'),
    el('span', 'umm-micro', '●  SYSTEM ONLINE')
  );
  const screen = add(el('div', 'umm-screen'), header, body, footer);
  add(menu, el('div', 'umm-bg-peace'), el('div', 'umm-bg-nightmare'), el('div', 'umm-vignette'), screen);
  return { menu, setup, saveMeta };
}

function buildIntroDom(onSkip) {
  const layer = el('section', 'umm-layer umm-intro'); layer.hidden = true; layer.setAttribute('aria-label', 'New World Intro');
  layer.addEventListener('click', onSkip);
  const tag = el('div', 'umm-intro-tag', 'TRANSMISSION 01 / 04');
  const title = el('h2', 'umm-intro-title', INTRO_BEATS[0][0]);
  const sub = el('p', 'umm-intro-sub', INTRO_BEATS[0][1]);
  const body = add(el('div', 'umm-intro-body'), tag, title, sub);
  const fill = el('div', 'umm-bar-fill');
  const skipBtn = makeBtn('umm-skip-btn', '[SPACE / ESC / CLICK] SKIP INTRO', ev => {
    if (ev && typeof ev.stopPropagation === 'function') ev.stopPropagation();
    onSkip();
  });
  const foot = add(el('div', 'umm-intro-foot'),
    add(el('div', 'umm-bar-track'), fill),
    add(el('div', 'umm-intro-row'), el('span', 'umm-intro-hint', 'STAGE I · CASCADE BASIN'), skipBtn)
  );
  add(layer, body, foot);
  return { layer, body, tag, title, sub, fill, skipBtn };
}

function buildLoadingDom() {
  const layer = el('section', 'umm-layer umm-load'); layer.hidden = true; layer.setAttribute('aria-label', 'Loading World');
  const timer = el('span', 'umm-ledger-time', '0.0s');
  const fill = el('div', 'umm-bar-fill');
  const list = el('ul', 'umm-ledger-list');
  const card = add(el('div', 'umm-ledger'),
    add(el('div', 'umm-ledger-head'), el('h3', 'umm-ledger-title', 'LOADING WORLD'), timer),
    add(el('div', 'umm-bar-track'), fill), list
  );
  add(layer, card);
  return { layer, timer, fill, list };
}

export function createUnityMainMenuAndIntro(opts = {}) {
  ensureStyles();
  const host = opts.container || (typeof document !== 'undefined' ? document.body : null);
  const beatMs = Math.max(20, Number(opts.beatDurationMs) || 2600);
  const stepMs = Math.max(15, Number(opts.stepDurationMs) || 240);
  const fadeMs = Math.max(0, opts.fadeDurationMs !== undefined ? Number(opts.fadeDurationMs) : 220);
  const worldConfig = {
    seed: String(opts.seedId || DEFAULT_SEED).trim() || DEFAULT_SEED,
    mapSizeTier: String(opts.mapSizeTier || 'standard'),
    customizeSurvivor: opts.customizeByDefault !== false
  };
  const state = {
    menuOpen: false, introActive: false, loadingActive: false, disposed: false,
    openCount: 0, introsPlayed: 0, introsSkipped: 0, ledgersCompleted: 0, introBeatIndex: -1
  };
  let introTimers = [], introTick = null, introCb = null;
  let loadTimers = [], loadTick = null, loadCb = null;

  const playSfx = key => { if (opts.audio && typeof opts.audio.playBank === 'function') opts.audio.playBank(key); };
  const clearAll = arr => { while (arr.length) clearTimeout(arr.pop()); };
  const runMenuAction = (fn, arg) => { playSfx('ui.confirm'); closeMainMenu(); if (typeof fn === 'function') fn(arg); };

  function handleLaunch(cfg) {
    playSfx('ui.confirm'); closeMainMenu();
    if (cfg.customizeSurvivor && typeof opts.onOpenCharCreator === 'function') { opts.onOpenCharCreator(cfg); return; }
    playNewGameIntro(() => {
      if (typeof opts.onIntroComplete === 'function') opts.onIntroComplete(cfg);
      if (opts.skipLedgerOnLaunch) { if (typeof opts.onStartNewGame === 'function') opts.onStartNewGame(cfg); return; }
      showLoadingLedger(opts.loadingSteps, () => { if (typeof opts.onStartNewGame === 'function') opts.onStartNewGame(cfg); });
    });
  }

  const menuDom = buildMainMenuDom(worldConfig, {
    onContinue: () => runMenuAction(opts.onContinue),
    onCharCreator: () => runMenuAction(opts.onOpenCharCreator),
    onLoadGame: () => runMenuAction(opts.onOpenLoadGame),
    onSettings: () => runMenuAction(opts.onOpenSettings),
    onExitWorkbench: () => runMenuAction(opts.onExitWorkbench),
    onClickSfx: () => playSfx('ui.click'),
    onLaunch: handleLaunch
  });
  const introDom = buildIntroDom(() => skipIntro());
  const loadDom = buildLoadingDom();
  if (host) add(host, menuDom.menu, introDom.layer, loadDom.layer);

  function onKeyDown(ev) {
    if (!state.introActive) return;
    const code = ev.code || ev.key;
    if (code !== 'Space' && code !== ' ' && code !== 'Escape') return;
    if (typeof ev.preventDefault === 'function') ev.preventDefault();
    skipIntro();
  }

  function stopIntro() {
    clearAll(introTimers);
    if (introTick) { clearInterval(introTick); introTick = null; }
    if (typeof globalThis.removeEventListener === 'function') globalThis.removeEventListener('keydown', onKeyDown);
  }

  function finishIntro(skipped) {
    if (!state.introActive) return;
    stopIntro();
    state.introActive = false; state.introBeatIndex = -1; introDom.layer.hidden = true;
    if (skipped) state.introsSkipped += 1; else state.introsPlayed += 1;
    const cb = introCb; introCb = null;
    if (typeof cb === 'function') cb({ skipped });
  }

  function renderBeat(idx) {
    const [headline, subline] = INTRO_BEATS[idx];
    state.introBeatIndex = idx;
    introDom.tag.textContent = `TRANSMISSION 0${idx + 1} / 0${INTRO_BEATS.length}`;
    introDom.title.textContent = headline;
    introDom.sub.textContent = subline;
    introDom.body.className = 'umm-intro-body';
    void introDom.body.offsetWidth;
    introDom.body.className = 'umm-intro-body umm-beat-anim';
  }

  function playNewGameIntro(onComplete) {
    if (state.disposed) return;
    stopIntro(); closeMainMenu();
    state.introActive = true;
    introCb = typeof onComplete === 'function' ? onComplete : null;
    introDom.layer.hidden = false; introDom.fill.style.width = '0%';
    renderBeat(0);
    const startMs = Date.now(), totalMs = beatMs * INTRO_BEATS.length;
    if (typeof globalThis.addEventListener === 'function') globalThis.addEventListener('keydown', onKeyDown);
    for (let i = 1; i < INTRO_BEATS.length; i++) introTimers.push(setTimeout(() => { if (state.introActive) renderBeat(i); }, beatMs * i));
    introTick = setInterval(() => { introDom.fill.style.width = `${Math.min(100, ((Date.now() - startMs) / totalMs) * 100).toFixed(1)}%`; }, 60);
    introTimers.push(setTimeout(() => { introDom.fill.style.width = '100%'; finishIntro(false); }, totalMs));
  }

  function skipIntro() { if (!state.introActive) return; playSfx('ui.click'); finishIntro(true); }
  function stopLoading() { clearAll(loadTimers); if (loadTick) { clearInterval(loadTick); loadTick = null; } }

  function finishLoading() {
    stopLoading();
    state.loadingActive = false; state.ledgersCompleted += 1;
    loadDom.layer.hidden = true; loadDom.layer.className = 'umm-layer umm-load';
    const cb = loadCb; loadCb = null;
    if (typeof cb === 'function') cb();
  }

  function showLoadingLedger(steps, onDone) {
    if (state.disposed) return;
    const isFn = typeof steps === 'function';
    const items = normalizeSteps(isFn ? null : steps);
    stopLoading();
    state.loadingActive = true;
    loadCb = typeof (isFn ? steps : onDone) === 'function' ? (isFn ? steps : onDone) : null;
    loadDom.layer.className = 'umm-layer umm-load'; loadDom.layer.hidden = false;
    loadDom.fill.style.width = '0%'; loadDom.timer.textContent = '0.0s';
    clear(loadDom.list);

    const rows = items.map(it => {
      const li = el('li', 'umm-ledger-item', `[·] ${it.label}`);
      loadDom.list.appendChild(li);
      return { li, label: it.label, ms: it.durationMs || stepMs };
    });
    const startMs = Date.now();
    loadTick = setInterval(() => { loadDom.timer.textContent = `${((Date.now() - startMs) / 1000).toFixed(1)}s`; }, 100);
    let elapsed = 0;
    rows.forEach((row, idx) => {
      const t0 = elapsed, t1 = elapsed + row.ms; elapsed = t1;
      loadTimers.push(setTimeout(() => { row.li.className = 'umm-ledger-item active'; row.li.textContent = `[>] ${row.label}`; }, t0));
      loadTimers.push(setTimeout(() => { row.li.className = 'umm-ledger-item done'; row.li.textContent = `[✓] ${row.label}`; loadDom.fill.style.width = `${(((idx + 1) / rows.length) * 100).toFixed(1)}%`; }, t1));
    });
    loadTimers.push(setTimeout(() => { loadDom.layer.className = 'umm-layer umm-load is-fading'; loadTimers.push(setTimeout(finishLoading, fadeMs)); }, elapsed + 80));
  }

  function openMainMenu() {
    if (state.disposed) return;
    state.menuOpen = true; state.openCount += 1;
    menuDom.setup.box.hidden = true;
    menuDom.saveMeta.textContent = formatSaveMeta(worldConfig.seed);
    menuDom.menu.hidden = false;
    if (typeof opts.onMenuOpen === 'function') opts.onMenuOpen();
  }

  function closeMainMenu() {
    if (!state.menuOpen) return;
    state.menuOpen = false;
    menuDom.menu.hidden = true; menuDom.setup.box.hidden = true;
    if (typeof opts.onMenuClose === 'function') opts.onMenuClose();
  }

  function isOpen() { return state.menuOpen; }
  function getStats() { return { ...state, activeOverlay: state.loadingActive ? 'loading' : (state.introActive ? 'intro' : (state.menuOpen ? 'menu' : 'none')), worldConfig: { ...worldConfig } }; }

  function dispose() {
    if (state.disposed) return;
    state.disposed = true;
    stopIntro(); stopLoading();
    state.menuOpen = state.introActive = state.loadingActive = false;
    introCb = loadCb = null;
    for (const n of [menuDom.menu, introDom.layer, loadDom.layer]) if (n && n.parentNode) n.parentNode.removeChild(n);
  }

  const query = opts.search !== undefined ? opts.search : (globalThis.location && globalThis.location.search);
  if (opts.autoOpenFromQuery !== false && hasMenuQuery(query)) openMainMenu();
  return { openMainMenu, closeMainMenu, isOpen, playNewGameIntro, skipIntro, showLoadingLedger, getStats, dispose };
}
