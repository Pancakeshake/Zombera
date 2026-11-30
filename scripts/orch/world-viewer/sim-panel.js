/* sim-panel.js - Right-rail World Simulation control & live multi-LOD telemetry panel.
   Pure DOM nodes only; zero external URLs. */

function el(tag, cls, txt) {
  const n = document.createElement(tag);
  if (cls) n.className = cls;
  if (txt !== undefined && txt !== null) n.textContent = String(txt);
  return n;
}

function clear(node) {
  while (node && node.firstChild) node.removeChild(node.firstChild);
}

export function createSimPanel(cb) {
  const propPane = document.getElementById('wv-props-pane');
  const simPane = document.getElementById('wv-sim-pane');
  const tabBtns = Array.from(document.querySelectorAll('#wv-right-tabs .wv-seg-btn'));
  const topSimBtn = document.getElementById('wv-open-sim');

  function openTab(tabName) {
    const isSim = tabName === 'sim';
    if (propPane) propPane.hidden = isSim;
    if (simPane) simPane.hidden = !isSim;
    tabBtns.forEach(b => b.setAttribute('aria-pressed', b.dataset.pane === tabName ? 'true' : 'false'));
    if (topSimBtn) topSimBtn.classList.toggle('primary', isSim);
    if (isSim && cb.onTabOpened) cb.onTabOpened();
  }

  tabBtns.forEach(b => b.addEventListener('click', () => openTab(b.dataset.pane)));
  if (topSimBtn) topSimBtn.addEventListener('click', () => openTab(simPane && simPane.hidden ? 'sim' : 'props'));

  // Build World Simulation panel sections inside #wv-sim-pane
  const refs = {};
  if (simPane) buildPanelDom(simPane, refs, cb);

  function syncControls(cfg) {
    if (refs.playBtn) {
      refs.playBtn.textContent = cfg.running ? 'Pause' : 'Play Sim';
      refs.playBtn.classList.toggle('primary', !cfg.running);
    }
    if (refs.speedBtns) {
      refs.speedBtns.forEach(b => b.setAttribute('aria-pressed', Number(b.dataset.spd) === cfg.speed ? 'true' : 'false'));
    }
    if (refs.pinBtn) {
      refs.pinBtn.textContent = cfg.focusPinned ? 'Unpin Focus' : 'Pin Focus Here';
      refs.pinBtn.classList.toggle('primary', cfg.focusPinned);
    }
    if (refs.pinNote) {
      refs.pinNote.textContent = cfg.focusPinned
        ? ('Pinned at ' + Math.round(cfg.pinX) + ', ' + Math.round(cfg.pinZ) + ' — fly high to test LOD swaps')
        : 'Following camera target (zoom in/out to see LOD swaps)';
    }
  }

  function renderFrame(frame, cfg) {
    if (!frame || !frame.stats) return;
    const st = frame.stats;
    if (refs.clockBadge) refs.clockBadge.textContent = frame.clockText + ' · ' + frame.dayPhase;
    if (refs.settlementLbl) refs.settlementLbl.textContent = frame.settlementName || 'World';
    if (refs.hourInput && document.activeElement !== refs.hourInput) refs.hourInput.value = String(frame.simHours);
    if (refs.hourVal) refs.hourVal.textContent = frame.clockText;

    if (refs.carsStat) refs.carsStat.textContent = st.carsReal + ' real · ' + st.carsProxy + ' proxy (' + st.carsActive + '/' + st.carsTarget + ')';
    if (refs.pedsStat) refs.pedsStat.textContent = st.pedsReal + ' UMA · ' + st.pedsProxy + ' proxy (' + st.pedsActive + '/' + st.pedsTarget + ')';
    if (refs.popStat) refs.popStat.textContent = 'T2 ' + st.popT2Real + ' · T1 ' + st.popT1Proxy + ' · T0 ' + st.popT0Data;
    if (refs.bldgStat) refs.bldgStat.textContent = st.buildingsInteriorLive + ' cutaway · ' + st.buildingsDataSim + ' data';
    if (refs.graphStat) refs.graphStat.textContent = st.laneCount + ' lanes · ' + st.sidewalkCount + ' sidewalks · ' + st.totalResidents + ' residents';

    if (refs.actChips && st.activityCounts) {
      clear(refs.actChips);
      const order = [
        ['sleeping', 'In bed'], ['exercising', 'Exercising'], ['eating', 'Eating'],
        ['talking', 'Talking'], ['working', 'Working'], ['relaxing', 'Relaxing'], ['sheltering', 'Sheltering']
      ];
      for (const [k, lbl] of order) {
        const val = st.activityCounts[k] || 0;
        if (k === 'sheltering' && val === 0) continue;
        refs.actChips.appendChild(el('span', 'wv-sim-chip', lbl + ': ' + val));
      }
    }

    if (refs.nearList) {
      clear(refs.nearList);
      const list = (frame.nearbyBuildings || []).slice(0, 10);
      if (!list.length) {
        refs.nearList.appendChild(el('div', 'wv-empty', 'Move near a town or click Street Zoom to inspect building states.'));
      } else {
        for (const b of list) {
          const row = el('div', 'wv-sim-bldg-row' + (b.mode === 'interior' ? ' live' : ''));
          const top = el('div', 'wv-sim-bldg-top');
          top.appendChild(el('strong', null, b.use + ' #' + b.buildingIdx + ' (' + b.occupantCount + ')'));
          const tag = el('span', 'wv-sim-tag ' + b.mode, b.mode === 'interior' ? ('LIVE UMA · ' + b.dist + 'm') : ('DATA · ' + b.dist + 'm'));
          top.appendChild(tag);
          const sum = el('div', 'wv-sim-bldg-sum', b.summary || 'Empty');
          const actRow = el('div', 'wv-sim-bldg-acts');
          const peekBtn = el('button', 'wv-mini-btn', b.mode === 'interior' ? 'Zoom Closer' : 'Peek Inside');
          peekBtn.type = 'button';
          peekBtn.addEventListener('click', () => cb.onPeekBuilding(b));
          actRow.appendChild(peekBtn);
          row.append(top, sum, actRow);
          refs.nearList.appendChild(row);
        }
      }
    }
    if (refs.clearPeekBtn) refs.clearPeekBtn.hidden = (cfg.pinnedBuildingIdx === null);
  }

  function renderInspectBuilding(b) {
    if (!refs.inspectBox || !refs.inspectBody) return;
    clear(refs.inspectBody);
    if (!b) { refs.inspectBox.hidden = true; return; }
    refs.inspectBox.hidden = false;
    refs.inspectTitle.textContent = (b.use || 'Building') + ' #' + b.buildingIdx + ' · ' + b.occupantCount + ' inside (' + b.dist + 'm)';
    if (!b.residents || !b.residents.length) {
      refs.inspectBody.appendChild(el('div', 'wv-empty', 'No occupants indoors at this hour (check Morning/Night).'));
    } else {
      for (const r of b.residents) {
        const line = el('div', 'wv-sim-res-row');
        line.appendChild(el('strong', null, r.name));
        line.appendChild(el('span', 'wv-sub', r.label + ' · ' + r.roomHint));
        refs.inspectBody.appendChild(line);
      }
    }
    const btn = el('button', 'wv-btn primary', 'Zoom & Peek Inside (Live UMA)');
    btn.type = 'button';
    btn.addEventListener('click', () => cb.onPeekBuilding(b));
    refs.inspectBody.appendChild(btn);
  }

  return {
    openSimTab: () => openTab('sim'),
    syncControls,
    renderFrame,
    renderInspectBuilding
  };
}

function buildPanelDom(host, refs, cb) {
  clear(host);

  // 1. Live Simulation Controls (Zombera exact TrafficSimulation + CrowdSimulation + PopulationStore)
  const ctrlBox = el('section', 'wv-box');
  const head = el('div', 'wv-box-head');
  head.appendChild(el('span', null, 'World Simulation'));
  refs.clockBadge = el('span', 'wv-badge ok', '08:30 · Day');
  head.appendChild(refs.clockBadge);
  ctrlBox.appendChild(head);

  const btnRow = el('div', 'wv-btn-row');
  refs.playBtn = el('button', 'wv-btn primary', 'Play Sim'); refs.playBtn.type = 'button';
  refs.playBtn.addEventListener('click', cb.onToggleRun);
  const flyBtn = el('button', 'wv-btn', 'Fly City'); flyBtn.type = 'button';
  flyBtn.addEventListener('click', cb.onFlyCity);
  const resetBtn = el('button', 'wv-btn', 'Reset'); resetBtn.type = 'button';
  resetBtn.addEventListener('click', cb.onReset);
  btnRow.append(refs.playBtn, flyBtn, resetBtn);
  ctrlBox.appendChild(btnRow);

  const spdSeg = el('div', 'wv-seg wv-seg-full');
  refs.speedBtns = [1, 5, 20, 60].map(v => {
    const b = el('button', 'wv-seg-btn', v + 'x'); b.type = 'button'; b.dataset.spd = String(v);
    b.setAttribute('aria-pressed', v === 1 ? 'true' : 'false');
    b.addEventListener('click', () => cb.onSpeed(v));
    spdSeg.appendChild(b);
    return b;
  });
  ctrlBox.appendChild(spdSeg);

  const hRow = el('div', 'wv-box-head');
  hRow.appendChild(el('span', null, 'Time Of Day'));
  refs.hourVal = el('b', null, '08:30');
  hRow.appendChild(refs.hourVal);
  refs.hourInput = el('input');
  refs.hourInput.type = 'range'; refs.hourInput.min = '0'; refs.hourInput.max = '23.9'; refs.hourInput.step = '0.25'; refs.hourInput.value = '8.5';
  refs.hourInput.addEventListener('input', e => cb.onHour(Number(e.target.value)));
  const hPresets = el('div', 'wv-btn-row');
  [['02:00', 2], ['08:00', 8], ['13:00', 13], ['19:00', 19]].forEach(([lbl, hr]) => {
    const b = el('button', 'wv-btn', lbl); b.type = 'button';
    b.addEventListener('click', () => cb.onHour(hr));
    hPresets.appendChild(b);
  });
  ctrlBox.append(hRow, refs.hourInput, hPresets);

  const obHead = el('div', 'wv-box-head');
  obHead.appendChild(el('span', null, 'Outbreak Level'));
  const obVal = el('b', null, '0%');
  obHead.appendChild(obVal);
  const obIn = el('input');
  obIn.type = 'range'; obIn.min = '0'; obIn.max = '100'; obIn.step = '5'; obIn.value = '0';
  obIn.addEventListener('input', e => { const v = Number(e.target.value) || 0; obVal.textContent = v + '%'; cb.onOutbreak(v / 100); });
  ctrlBox.append(obHead, obIn);
  host.appendChild(ctrlBox);

  // 2. Distance LOD & Focus Testing
  const lodBox = el('section', 'wv-box');
  const lodHead = el('div', 'wv-box-head');
  lodHead.appendChild(el('span', null, 'Distance LOD & Focus'));
  refs.settlementLbl = el('span', 'wv-sub', 'Idle');
  lodHead.appendChild(refs.settlementLbl);
  lodBox.appendChild(lodHead);

  const pinRow = el('div', 'wv-btn-row');
  refs.pinBtn = el('button', 'wv-btn', 'Pin Focus Here'); refs.pinBtn.type = 'button';
  let isPinned = false;
  refs.pinBtn.addEventListener('click', () => { isPinned = !isPinned; cb.onPinFocus(isPinned); });
  refs.clearPeekBtn = el('button', 'wv-btn danger', 'Unpin Interior'); refs.clearPeekBtn.type = 'button'; refs.clearPeekBtn.hidden = true;
  refs.clearPeekBtn.addEventListener('click', cb.onClearPeek);
  pinRow.append(refs.pinBtn, refs.clearPeekBtn);
  refs.pinNote = el('div', 'wv-sub', 'Following camera target');
  lodBox.append(pinRow, refs.pinNote);

  const chkWrap = el('div', 'wv-layers');
  const mkChk = (lbl, checked, fn) => {
    const l = el('label');
    const c = el('input'); c.type = 'checkbox'; c.checked = checked;
    c.addEventListener('change', () => fn(c.checked));
    l.append(c, document.createTextNode(' ' + lbl));
    return l;
  };
  chkWrap.append(
    mkChk('LOD Rings', true, cb.onShowRings),
    mkChk('Auto Peek Inside', true, cb.onAutoPeek)
  );
  lodBox.appendChild(chkWrap);

  const mkDist = (label, min, max, init, fn) => {
    const hd = el('div', 'wv-box-head');
    hd.appendChild(el('span', null, label));
    const val = el('b', null, init + ' m');
    hd.appendChild(val);
    const rng = el('input'); rng.type = 'range'; rng.min = String(min); rng.max = String(max); rng.step = '5'; rng.value = String(init);
    rng.addEventListener('input', e => { const n = Number(e.target.value) || init; val.textContent = n + ' m'; fn(n); });
    lodBox.append(hd, rng);
  };
  mkDist('Car Real Swap Dist', 35, 220, 95, cb.onCarRealDist);
  mkDist('UMA Real Swap Dist', 20, 140, 55, cb.onPedRealDist);
  host.appendChild(lodBox);

  // 3. Live Multi-LOD Telemetry
  const statBox = el('section', 'wv-box');
  statBox.appendChild(el('div', 'wv-box-head', 'Live LOD Breakdown'));
  const kv = el('div', 'wv-sim-kv');
  const addKv = (k, init) => {
    const row = el('div', 'wv-sim-kv-row');
    row.appendChild(el('span', 'wv-sub', k));
    const v = el('b', null, init);
    row.appendChild(v);
    kv.appendChild(row);
    return v;
  };
  refs.carsStat = addKv('Cars', '-');
  refs.pedsStat = addKv('Pedestrians', '-');
  refs.popStat = addKv('Pop Rings', '-');
  refs.bldgStat = addKv('Buildings', '-');
  refs.graphStat = el('div', 'wv-sub', 'Using Zombera C# Traffic + Crowd + Population');
  refs.actChips = el('div', 'wv-chips');
  statBox.append(kv, refs.graphStat, refs.actChips);
  host.appendChild(statBox);

  // 4. Clicked Building Inspector
  refs.inspectBox = el('section', 'wv-box'); refs.inspectBox.hidden = true;
  const iHead = el('div', 'wv-box-head');
  refs.inspectTitle = el('span', null, 'Selected Building');
  iHead.appendChild(refs.inspectTitle);
  refs.inspectBody = el('div', 'wv-sim-inspect');
  refs.inspectBox.append(iHead, refs.inspectBody);
  host.appendChild(refs.inspectBox);

  // 5. Nearby Buildings Data States (Click Peek Inside to materialize real UMA people!)
  const nearBox = el('section', 'wv-box wv-catalog-box');
  const nHead = el('div', 'wv-box-head');
  nHead.appendChild(el('span', null, 'Building States (Data -> Live UMA)'));
  nearBox.appendChild(nHead);
  refs.nearList = el('div', 'wv-prop-list');
  refs.nearList.appendChild(el('div', 'wv-empty', 'Click Play Sim to run live traffic, pedestrians, and indoor states.'));
  nearBox.appendChild(refs.nearList);
  host.appendChild(nearBox);
}
