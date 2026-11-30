/* panels.js - Pure-DOM right-rail inspector tabs for the Orch 'Game' tab:
   Systems (parity badges + clock/outbreak + indoor breakdown), Entities (buildings + event trace),
   Tuning (Unity-compatible SimTuning sliders + JSON export), and G1-G6 Parity Gates. */

import { buildRoadsTab, renderRoadAudit, renderRoadProbe, setRoadStampStatus } from './road-panel.js';

function el(tag, cls, txt) {
  const n = document.createElement(tag);
  if (cls) n.className = cls;
  if (txt !== undefined && txt !== null) n.textContent = String(txt);
  return n;
}
function clear(n) { while (n && n.firstChild) n.removeChild(n.firstChild); }

export function createGamePanels(cb) {
  const bodies = {
    playtest: document.getElementById('gs-tab-playtest'),
    systems: document.getElementById('gs-tab-systems'),
    roads: document.getElementById('gs-tab-roads'),
    entities: document.getElementById('gs-tab-entities'),
    tuning: document.getElementById('gs-tab-tuning'),
    parity: document.getElementById('gs-tab-parity')
  };
  const tabBtns = Array.from(document.querySelectorAll('#gs-insp-tabs .gs-seg-btn'));

  function selectTab(name) {
    tabBtns.forEach(b => b.setAttribute('aria-pressed', b.dataset.it === name ? 'true' : 'false'));
    Object.entries(bodies).forEach(([k, node]) => { if (node) node.hidden = (k !== name); });
    if (name === 'playtest' && cb.onRefreshPlaytest) cb.onRefreshPlaytest();
    if (name === 'parity' && cb.onRefreshGates) cb.onRefreshGates();
    if (name === 'roads' && !refs.lastRoadAudit && cb.onRunRoadAudit) cb.onRunRoadAudit();
  }
  tabBtns.forEach(b => b.addEventListener('click', () => selectTab(b.dataset.it)));

  const refs = {};
  buildSystemsTab(bodies.systems, refs, cb);
  buildRoadsTab(bodies.roads, refs, cb);
  buildEntitiesTab(bodies.entities, refs, cb);
  buildTuningTab(bodies.tuning, refs, cb);
  buildParityTab(bodies.parity, refs, cb);

  function renderFrame(frame, pinnedBuildingIdx) {
    if (!frame) return;
    if (refs.hourIn && document.activeElement !== refs.hourIn) refs.hourIn.value = String(frame.simHours);
    if (refs.hourVal) refs.hourVal.textContent = 'Day ' + frame.dayNumber + ' · ' + frame.clockText + ' (' + frame.dayPhase + ')';
    if (refs.obIn && document.activeElement !== refs.obIn) refs.obIn.value = String(Math.round(frame.outbreak * 100));
    if (refs.obVal) refs.obVal.textContent = Math.round(frame.outbreak * 100) + '% · ' + frame.outbreakPhase;

    if (refs.sysList && frame.systems) {
      clear(refs.sysList);
      for (const s of frame.systems) {
        const row = el('div', 'gs-row');
        const top = el('div', 'gs-row-top');
        top.append(el('strong', null, s.name), el('span', 'gs-tag ' + s.status, s.status));
        row.append(top, el('div', 'gs-sub', s.source + ' — ' + s.detail));
        refs.sysList.appendChild(row);
      }
    }

    if (refs.actChips && frame.stats && frame.stats.activityCounts) {
      clear(refs.actChips);
      const map = [['sleeping', 'In bed'], ['exercising', 'Exercising'], ['eating', 'Eating'], ['talking', 'Talking'], ['working', 'Working'], ['relaxing', 'Relaxing'], ['sheltering', 'Sheltering']];
      for (const [k, lbl] of map) {
        const v = frame.stats.activityCounts[k] || 0;
        if (k === 'sheltering' && v === 0) continue;
        refs.actChips.appendChild(el('span', 'gs-chip', lbl + ': ' + v));
      }
    }

    if (refs.nearBldgs) {
      clear(refs.nearBldgs);
      if (refs.unpinBtn) refs.unpinBtn.hidden = (pinnedBuildingIdx === null);
      for (const b of (frame.nearbyBuildings || []).slice(0, 10)) {
        const row = el('div', 'gs-row' + (b.mode === 'interior' ? ' live' : ''));
        const top = el('div', 'gs-row-top');
        const layoutTag = b.layoutName ? (b.layoutName + ' · ' + (b.storeys || 1) + 'F') : b.use;
        top.append(el('strong', null, layoutTag + ' #' + b.buildingIdx + ' (' + b.occupantCount + ')'),
          el('span', 'gs-tag ' + b.mode, b.mode === 'interior' ? ('LIVE UMA · ' + b.dist + 'm') : ('DATA · ' + b.dist + 'm')));
        const floorLine = (b.storeys > 1 && Array.isArray(b.floorCounts))
          ? ('Floors: ' + b.floorCounts.map((c, idx) => 'F' + (idx + 1) + ':' + c).join(' · ') + ' — ') : '';
        const sum = el('div', 'gs-sub', floorLine + (b.summary || 'Empty'));
        const btn = el('button', 'gs-mini-btn', b.mode === 'interior' ? 'Inspect Floors' : 'Peek Inside');
        btn.type = 'button';
        btn.addEventListener('click', () => cb.onPeekBuilding(b));
        row.append(top, sum, btn);
        refs.nearBldgs.appendChild(row);
      }
    }

    if (refs.evList) {
      clear(refs.evList);
      for (const ev of (frame.events || []).slice(0, 16)) {
        const r = el('div', 'gs-ev');
        r.append(el('code', null, 'T#' + ev.tick + ' ' + ev.clock), el('span', null, ev.text));
        refs.evList.appendChild(r);
      }
    }

    if (refs.parityHash) refs.parityHash.textContent = 'Tick #' + frame.fixedTick + ' · Hash #' + frame.stateHash;
  }

  function renderInspectedBuilding(b, activeFloorSlice, autoSwitchTab) {
    if (!refs.inspBox || !refs.inspBody) return;
    clear(refs.inspBody);
    if (!b) { refs.inspBox.hidden = true; return; }
    refs.inspBox.hidden = false;
    const storeys = Math.max(1, Number(b.storeys || 1));
    const titleBase = (b.layoutName || b.use || 'Building') + ' #' + b.buildingIdx + ' · ' + storeys + 'F';
    refs.inspTitle.textContent = titleBase + ' · ' + b.occupantCount + ' inside (' + b.dist + 'm)';

    if (storeys > 1 && cb.onSelectFloor) {
      const bar = el('div', 'gs-chips');
      const addFloorBtn = (label, flr) => {
        const fb = el('button', 'gs-mini-btn', label);
        fb.type = 'button';
        const isAct = (flr === null && (activeFloorSlice === null || activeFloorSlice === undefined)) || flr === activeFloorSlice;
        fb.setAttribute('aria-pressed', isAct ? 'true' : 'false');
        if (isAct) fb.style.outline = '1px solid #38bdf8';
        fb.addEventListener('click', () => cb.onSelectFloor(b, flr));
        bar.appendChild(fb);
      };
      addFloorBtn('All (' + storeys + 'F)', null);
      for (let f = 0; f < storeys; f++) {
        const cnt = Array.isArray(b.floorCounts) ? (b.floorCounts[f] || 0) : 0;
        addFloorBtn('F' + (f + 1) + ' (' + cnt + ')', f);
      }
      refs.inspBody.appendChild(bar);
    }

    const resList = (b.residents || []).filter(r =>
      activeFloorSlice === null || activeFloorSlice === undefined || Number(r.floor || 0) === activeFloorSlice
    );
    for (const r of resList) {
      const row = el('div', 'gs-row-top');
      const sexGlyph = r.sex === 'female' ? '♀ ' : '♂ ';
      const flrTag = storeys > 1 ? ('F' + (Number(r.floor || 0) + 1) + ' · ') : '';
      row.append(
        el('strong', null, sexGlyph + r.name),
        el('span', 'gs-sub', flrTag + (r.label || r.activity) + ' · ' + (r.roomLabel || r.roomHint || 'Room'))
      );
      refs.inspBody.appendChild(row);
    }

    const btn = el('button', 'gs-btn primary', 'Zoom & Peek Inside (Live UMA)');
    btn.type = 'button';
    btn.addEventListener('click', () => cb.onPeekBuilding(b));
    refs.inspBody.appendChild(btn);
    if (autoSwitchTab !== false) selectTab('entities');
  }

  function syncTuning(envelope) {
    if (!envelope || !envelope.tuning) return;
    if (refs.tuneHash) refs.tuneHash.textContent = 'SHA #' + (envelope.contentHash || '------');
    for (const [key, pair] of Object.entries(refs.tuneInputs || {})) {
      if (envelope.tuning[key] !== undefined && document.activeElement !== pair.input) {
        pair.input.value = String(envelope.tuning[key]);
        pair.val.textContent = pair.fmt(envelope.tuning[key]);
      }
    }
  }

  function renderGates(data) {
    if (!refs.gateList || !data) return;
    clear(refs.gateList);
    for (const g of data.gates || []) {
      const row = el('div', 'gs-row');
      const top = el('div', 'gs-row-top');
      top.append(el('strong', null, g.id + ' · ' + g.name), el('span', 'gs-tag ' + g.status, g.status));
      row.append(top, el('div', 'gs-sub', g.detail));
      refs.gateList.appendChild(row);
    }
  }

  return {
    selectTab, renderFrame, renderInspectedBuilding, syncTuning, renderGates,
    renderRoadAudit: (rpt, meshStats) => renderRoadAudit(refs, cb, rpt, meshStats),
    renderRoadProbe: probe => renderRoadProbe(refs, cb, probe),
    setRoadStampStatus: (txt, cls) => setRoadStampStatus(refs, txt, cls)
  };
}

function buildSystemsTab(host, refs, cb) {
  if (!host) return;
  const envBox = el('section', 'gs-box');
  const hHead = el('div', 'gs-head');
  hHead.append(el('span', null, 'Clock & Day Cycle'));
  refs.hourVal = el('b', null, 'Day 1 · 08:30');
  hHead.appendChild(refs.hourVal);
  refs.hourIn = el('input'); refs.hourIn.type = 'range'; refs.hourIn.min = '0'; refs.hourIn.max = '23.9'; refs.hourIn.step = '0.25'; refs.hourIn.value = '8.5';
  refs.hourIn.addEventListener('input', e => cb.onSetHour(Number(e.target.value)));

  const obHead = el('div', 'gs-head');
  obHead.append(el('span', null, 'Outbreak Progress'));
  refs.obVal = el('b', null, '0% · Dormant');
  obHead.appendChild(refs.obVal);
  refs.obIn = el('input'); refs.obIn.type = 'range'; refs.obIn.min = '0'; refs.obIn.max = '100'; refs.obIn.step = '2'; refs.obIn.value = '0';
  refs.obIn.addEventListener('input', e => cb.onSetOutbreak((Number(e.target.value) || 0) / 100));
  envBox.append(hHead, refs.hourIn, obHead, refs.obIn);
  host.appendChild(envBox);

  const actBox = el('section', 'gs-box');
  actBox.appendChild(el('div', 'gs-head', 'Global Indoor Data States'));
  refs.actChips = el('div', 'gs-chips');
  actBox.appendChild(refs.actChips);
  host.appendChild(actBox);

  const sysBox = el('section', 'gs-box');
  sysBox.appendChild(el('div', 'gs-head', 'Shared Core Parity Status'));
  refs.sysList = el('div', 'gs-tab-body');
  sysBox.appendChild(refs.sysList);
  host.appendChild(sysBox);
}

function buildEntitiesTab(host, refs, cb) {
  if (!host) return;
  refs.inspBox = el('section', 'gs-box'); refs.inspBox.hidden = true;
  const ih = el('div', 'gs-head');
  refs.inspTitle = el('span', null, 'Selected Building');
  ih.appendChild(refs.inspTitle);
  refs.inspBody = el('div', 'gs-tab-body');
  refs.inspBox.append(ih, refs.inspBody);
  host.appendChild(refs.inspBox);

  const bBox = el('section', 'gs-box');
  const bh = el('div', 'gs-head');
  bh.appendChild(el('span', null, 'Nearby Buildings (Data -> Live UMA)'));
  refs.unpinBtn = el('button', 'gs-mini-btn', 'Unpin'); refs.unpinBtn.type = 'button'; refs.unpinBtn.hidden = true;
  refs.unpinBtn.addEventListener('click', cb.onClearPeek);
  bh.appendChild(refs.unpinBtn);
  refs.nearBldgs = el('div', 'gs-tab-body');
  bBox.append(bh, refs.nearBldgs);
  host.appendChild(bBox);

  const evBox = el('section', 'gs-box');
  evBox.appendChild(el('div', 'gs-head', 'Live Simulation Event Trace'));
  refs.evList = el('div', 'gs-ev-list');
  evBox.appendChild(refs.evList);
  host.appendChild(evBox);
}

function buildTuningTab(host, refs, cb) {
  if (!host) return;
  const box = el('section', 'gs-box');
  const hd = el('div', 'gs-head');
  hd.appendChild(el('span', null, 'SimTuning (Unity Plug-in Block)'));
  refs.tuneHash = el('span', 'gs-hash', 'SHA #------');
  hd.appendChild(refs.tuneHash);
  box.appendChild(hd);

  refs.tuneInputs = {};
  const specs = [
    ['carRealDistMeters', 'Car Real FBX Swap Dist', 35, 220, 5, v => v + ' m'],
    ['pedRealDistMeters', 'UMA Real Swap Dist', 20, 140, 5, v => v + ' m'],
    ['interiorPeekDistMeters', 'Interior Cutaway Dist', 25, 120, 5, v => v + ' m'],
    ['maxCars', 'Max Active Cars', 0, 80, 2, v => String(v)],
    ['maxPedestrians', 'Max Sidewalk Peds', 0, 64, 2, v => String(v)],
    ['maxZombies', 'Max Active Zombies', 0, 80, 2, v => String(v)],
    ['zombieChaseSpeed', 'Zombie Chase Speed', 1.5, 6.5, 0.2, v => Number(v).toFixed(1) + ' m/s'],
    ['playerWalkSpeed', 'Player Walk Speed', 2.0, 9.0, 0.2, v => Number(v).toFixed(1) + ' m/s']
  ];
  for (const [key, lbl, min, max, step, fmt] of specs) {
    const row = el('div', 'gs-tune-row');
    const rHead = el('div', 'gs-head');
    rHead.appendChild(el('span', null, lbl));
    const val = el('b', null, fmt(min));
    rHead.appendChild(val);
    const inp = el('input'); inp.type = 'range'; inp.min = String(min); inp.max = String(max); inp.step = String(step);
    inp.addEventListener('input', () => { val.textContent = fmt(inp.value); });
    inp.addEventListener('change', () => cb.onTuningChanged(readTuningValues(refs.tuneInputs)));
    refs.tuneInputs[key] = { input: inp, val, fmt };
    row.append(rHead, inp);
    box.appendChild(row);
  }

  const actions = el('div', 'gs-btn-grid');
  const expBtn = el('button', 'gs-btn primary', 'Export Unity JSON'); expBtn.type = 'button';
  expBtn.addEventListener('click', cb.onExportTuning);
  const rstBtn = el('button', 'gs-btn', 'Reset Defaults'); rstBtn.type = 'button';
  rstBtn.addEventListener('click', cb.onResetTuning);
  actions.append(expBtn, rstBtn);
  box.append(actions, el('p', 'gs-help', 'Same [Serializable] tuning fields embedded by Unity ScriptableObjects in Shared Sim.'));
  host.appendChild(box);
}

function readTuningValues(map) {
  const out = {};
  for (const [k, pair] of Object.entries(map)) out[k] = Number(pair.input.value);
  return out;
}

function buildParityTab(host, refs, cb) {
  if (!host) return;
  const box = el('section', 'gs-box');
  const hd = el('div', 'gs-head');
  hd.appendChild(el('span', null, 'Non-Drift Parity Gates (G1-G6)'));
  const refBtn = el('button', 'gs-mini-btn', 'Refresh'); refBtn.type = 'button';
  refBtn.addEventListener('click', cb.onRefreshGates);
  hd.appendChild(refBtn);
  refs.parityHash = el('div', 'gs-hash', 'Tick #0 · Hash #--------');
  refs.gateList = el('div', 'gs-tab-body');
  box.append(hd, refs.parityHash, refs.gateList);
  host.appendChild(box);
}
