/* road-panel.js - Pure-DOM 'Roads' inspector tab for Game Sim:
   Road Health Scorecard, Jump-to-Fault filter list, 120s Headless Traffic Drivability Probe,
   Unity RoadMeshBuilder telemetry, and Auto-Reload on file change. */

function el(tag, cls, txt) {
  const n = document.createElement(tag);
  if (cls) n.className = cls;
  if (txt !== undefined && txt !== null) n.textContent = String(txt);
  return n;
}
function clear(n) { while (n && n.firstChild) n.removeChild(n.firstChild); }

const KIND_FILTERS = [
  ['all', 'All'],
  ['buried', 'Buried'],
  ['floating', 'Float'],
  ['grade', 'Grade'],
  ['orphan', 'Orphan'],
  ['stranded', 'Dead-End'],
  ['overlap', 'Clip']
];

export function buildRoadsTab(host, refs, cb) {
  if (!host) return;

  // 1. Controls & Hot-Reload box
  const ctrlBox = el('section', 'gs-box');
  const hd = el('div', 'gs-head');
  hd.append(el('span', null, 'Road QA Workbench'));
  refs.roadStampPill = el('span', 'gs-pill ok', 'Live');
  hd.appendChild(refs.roadStampPill);

  const btnGrid = el('div', 'gs-btn-grid');
  const auditBtn = el('button', 'gs-btn primary', 'Run Road Audit'); auditBtn.type = 'button';
  auditBtn.addEventListener('click', () => cb.onRunRoadAudit && cb.onRunRoadAudit());
  const probeBtn = el('button', 'gs-btn warn', '120s Traffic Probe'); probeBtn.type = 'button';
  probeBtn.addEventListener('click', () => cb.onRunRoadProbe && cb.onRunRoadProbe());
  const reloadBtn = el('button', 'gs-btn', 'Reload Seed'); reloadBtn.type = 'button';
  reloadBtn.addEventListener('click', () => cb.onReloadSeed && cb.onReloadSeed());
  const meshBtn = el('button', 'gs-btn', 'Rebuild Unity Mesh'); meshBtn.type = 'button';
  meshBtn.addEventListener('click', () => cb.onRefreshRoadMesh && cb.onRefreshRoadMesh());
  btnGrid.append(auditBtn, probeBtn, reloadBtn, meshBtn);

  const autoLbl = el('label', 'gs-auto-reload');
  const autoChk = el('input'); autoChk.type = 'checkbox'; autoChk.id = 'gs-auto-reload';
  autoChk.addEventListener('change', () => cb.onToggleAutoReload && cb.onToggleAutoReload(autoChk.checked));
  autoLbl.append(autoChk, el('span', null, 'Auto-reload scene.json on disk change (keeps camera)'));

  refs.roadMeshInfo = el('div', 'gs-sub', 'Unity RoadMeshBuilder: loading...');
  ctrlBox.append(hd, btnGrid, autoLbl, refs.roadMeshInfo);
  host.appendChild(ctrlBox);

  // 2. Scorecard box
  const scBox = el('section', 'gs-box');
  const scHd = el('div', 'gs-head');
  scHd.append(el('span', null, 'Health & Drivability Scorecard'));
  refs.roadScoreBadge = el('span', 'gs-pill', '--/100');
  scHd.appendChild(refs.roadScoreBadge);
  refs.roadChips = el('div', 'gs-chips');
  refs.probeSummary = el('div', 'gs-sub', 'Click "120s Traffic Probe" for sub-second drivability test.');
  scBox.append(scHd, refs.roadChips, refs.probeSummary);
  host.appendChild(scBox);

  // 3. Faults list with kind filter + Next Fault
  const fltBox = el('section', 'gs-box');
  const fltHd = el('div', 'gs-head');
  refs.faultTitle = el('span', null, 'Road Faults (0)');
  const nextBtn = el('button', 'gs-mini-btn', 'Next Fault ->'); nextBtn.type = 'button';
  nextBtn.addEventListener('click', () => {
    const list = getFilteredFaults(refs);
    if (!list.length) return;
    refs.faultCursor = ((refs.faultCursor ?? -1) + 1) % list.length;
    if (cb.onJumpToFault) cb.onJumpToFault(list[refs.faultCursor]);
  });
  fltHd.append(refs.faultTitle, nextBtn);

  refs.faultFilter = 'all';
  refs.faultCursor = -1;
  refs.filterBar = el('div', 'gs-chips');
  refs.filterBtns = {};
  for (const [k, lbl] of KIND_FILTERS) {
    const b = el('button', 'gs-mini-btn', lbl);
    b.type = 'button';
    b.setAttribute('aria-pressed', k === 'all' ? 'true' : 'false');
    b.addEventListener('click', () => {
      refs.faultFilter = k;
      refs.faultCursor = -1;
      for (const [fk, fb] of Object.entries(refs.filterBtns)) fb.setAttribute('aria-pressed', fk === k ? 'true' : 'false');
      renderFaultList(refs, cb);
      if (cb.onRoadFaultFilterChanged) cb.onRoadFaultFilterChanged(k);
    });
    refs.filterBtns[k] = b;
    refs.filterBar.appendChild(b);
  }
  refs.faultList = el('div', 'gs-ev-list gs-fault-list');
  fltBox.append(fltHd, refs.filterBar, refs.faultList);
  host.appendChild(fltBox);

  // 4. Traffic Jam Hotspots box
  const jamBox = el('section', 'gs-box');
  refs.jamTitle = el('div', 'gs-head', 'Traffic Jam Hotspots (0)');
  refs.jamList = el('div', 'gs-ev-list');
  jamBox.append(refs.jamTitle, refs.jamList);
  host.appendChild(jamBox);
}

function getFilteredFaults(refs) {
  const all = (refs.lastRoadAudit && refs.lastRoadAudit.faults) || [];
  return refs.faultFilter === 'all' ? all : all.filter(f => f.kind === refs.faultFilter);
}

export function renderRoadAudit(refs, cb, report, meshStats) {
  refs.lastRoadAudit = report;
  if (refs.roadMeshInfo && meshStats) {
    refs.roadMeshInfo.textContent = meshStats.triCount > 0
      ? `Unity RoadMeshBuilder: ${meshStats.roadCount} roads · ${meshStats.junctionCount} junctions · ${meshStats.triCount.toLocaleString()} tris`
      : 'Unity RoadMeshBuilder: 0 triangles in view radius';
  }
  if (!report) return;

  if (refs.roadScoreBadge) {
    const sc = Number(report.healthScore || 0);
    refs.roadScoreBadge.textContent = 'Health ' + sc + '/100';
    refs.roadScoreBadge.className = 'gs-pill ' + (sc >= 85 ? 'ok' : (sc >= 60 ? 'warn' : 'err'));
  }

  if (refs.roadChips) {
    clear(refs.roadChips);
    const items = [
      ['Polylines', report.totalPolylines],
      ['Lanes', report.totalLanes],
      ['Buried', report.buriedSegments + (report.worstBuriedM ? ` (-${report.worstBuriedM}m)` : '')],
      ['Float', report.floatingSegments + (report.worstFloatM ? ` (+${report.worstFloatM}m)` : '')],
      ['Grade', report.gradeSpikes + (report.maxGradePct ? ` (${report.maxGradePct}%)` : '')],
      ['Orphans', report.orphanLanes],
      ['Dead-End', report.strandedLanes],
      ['Clip Bldg', report.buildingOverlaps],
      ['Audit', report.computeMs + 'ms']
    ];
    for (const [k, v] of items) refs.roadChips.appendChild(el('span', 'gs-chip', k + ': ' + v));
  }
  renderFaultList(refs, cb);
}

function renderFaultList(refs, cb) {
  if (!refs.faultList) return;
  clear(refs.faultList);
  const list = getFilteredFaults(refs);
  if (refs.faultTitle) refs.faultTitle.textContent = `Road Faults (${list.length})`;
  if (!list.length) {
    refs.faultList.appendChild(el('div', 'gs-sub', 'No faults matching this filter in view radius.'));
    return;
  }
  for (let i = 0; i < list.length; i++) {
    const f = list[i];
    const row = el('div', 'gs-row gs-fault-row');
    const top = el('div', 'gs-row-top');
    top.append(
      el('strong', null, '#' + f.id + ' ' + f.kind.toUpperCase() + ' (' + f.roadClass + ')'),
      el('span', 'gs-tag ' + f.severity, f.severity)
    );
    row.append(top, el('div', 'gs-sub', f.detail));
    row.addEventListener('click', () => {
      refs.faultCursor = i;
      if (cb.onJumpToFault) cb.onJumpToFault(f);
    });
    refs.faultList.appendChild(row);
  }
}

export function renderRoadProbe(refs, cb, probe) {
  if (!probe) return;
  if (refs.probeSummary) {
    refs.probeSummary.textContent =
      `Drivability ${probe.drivabilityScore}/100 (${probe.simSeconds}s in ${probe.elapsedMs}ms) · ` +
      `Cars ${probe.peakActiveCars}/${probe.targetCars} · Cov ${probe.laneCoveragePct}% · ` +
      `Mean ${probe.meanSpeedMps} m/s · Stuck>5s ${probe.stuckCarsOver5s} · Honks ${probe.honkTotal} · U-Turns ${probe.uTurnTotal}`;
  }
  if (!refs.jamList) return;
  clear(refs.jamList);
  const hs = probe.hotspots || [];
  if (refs.jamTitle) refs.jamTitle.textContent = `Traffic Jam Hotspots (${hs.length})`;
  if (!hs.length) {
    refs.jamList.appendChild(el('div', 'gs-sub', 'Zero traffic deadlocks (>5s stall) detected!'));
    return;
  }
  for (const h of hs) {
    const row = el('div', 'gs-row gs-fault-row');
    const top = el('div', 'gs-row-top');
    top.append(el('strong', null, `Jam (${Math.round(h.x)}, ${Math.round(h.z)})`), el('span', 'gs-tag critical', h.stuckEvents + ' stuck'));
    row.append(top, el('div', 'gs-sub', h.detail));
    row.addEventListener('click', () => cb.onJumpToHotspot && cb.onJumpToHotspot(h));
    refs.jamList.appendChild(row);
  }
}

export function setRoadStampStatus(refs, text, cls) {
  if (!refs.roadStampPill) return;
  refs.roadStampPill.textContent = text;
  refs.roadStampPill.className = 'gs-pill ' + (cls || 'ok');
}
