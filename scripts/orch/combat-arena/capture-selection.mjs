/* capture-selection.mjs - Dynamic tile selection & label helpers for capture-combat-arena.mjs,
   including event-driven counter Release/Dodge sequencing for 1v1_human_duel. */

export function shortFighterTag(name) {
  const s = String(name || '');
  if (/wall_katana/i.test(s)) return 'Kat';
  if (/wall_shield/i.test(s)) return 'Shd';
  if (/sledge/i.test(s)) return 'Slg';
  if (/shield/i.test(s)) return 'Shd';
  if (/polearm/i.test(s)) return 'Pole';
  if (/katana/i.test(s)) return 'Kat';
  if (/zombie/i.test(s)) return 'Zmb';
  const parts = s.split('_').filter(Boolean);
  return (parts[parts.length - 1] || s || 'F').slice(0, 4);
}

export function findPostPivotInsetSpec(opts, relOffset) {
  const list = Array.isArray(opts.postPivotInsets)
    ? opts.postPivotInsets
    : (opts.postPivotInset ? [opts.postPivotInset] : []);
  return list.find(cfg => Array.isArray(cfg.offsets) && cfg.offsets.includes(relOffset)) || null;
}

export function findPeakInsetSpec(opts) {
  const list = Array.isArray(opts?.postPivotInsets)
    ? opts.postPivotInsets
    : (opts?.postPivotInset ? [opts.postPivotInset] : []);
  return list.find(cfg => Boolean(cfg?.labelFromPeak)) || null;
}

export function formatPeakDriftLabel(peak) {
  if (!peak || !peak.fighter) return 'Peak Drift';
  const tickTag = Number.isFinite(peak.tick) ? `F${peak.tick} ` : '';
  const dM = Number(peak.driftM);
  const dStr = Number.isFinite(dM)
    ? (dM < 0.01 ? ` (${(dM * 1000).toFixed(1)}mm)` : ` (${(dM * 100).toFixed(1)}cm)`)
    : '';
  return `${tickTag}Peak: ${peak.fighter}${dStr}`;
}

export function findFloorInsetSpec(opts) {
  const list = Array.isArray(opts?.postPivotInsets) ? opts.postPivotInsets : [];
  return list.find(cfg => Boolean(cfg?.dynamicFloorContact)) || null;
}

export function applyFloorContactSelection(selected, capturedFrames, pv, used, floorContactIdx, floorInsets, floorSpec) {
  if (floorContactIdx < 0 || !floorSpec?.offsets?.length) return;
  const offs = floorSpec.offsets;
  const stepDeltas = [0, 3];
  for (let k = 0; k < offs.length; k++) {
    const fIdx = floorContactIdx + (stepDeltas[k] ?? k), ins = floorInsets?.[k];
    if (!capturedFrames[fIdx]) continue;
    const slotIdx = selected.findIndex(s => s.relOff === offs[k]);
    const entry = { frame: { ...capturedFrames[fIdx], ...(ins || {}) }, relOff: fIdx - pv };
    if (slotIdx >= 0 && !used.has(fIdx)) {
      used.add(fIdx);
      selected[slotIdx] = entry;
    } else if (used.has(fIdx) && ins) {
      const existing = selected.find(s => s.frame === capturedFrames[fIdx]);
      if (existing) existing.frame = { ...existing.frame, ...ins };
    }
  }
}

export function applyPeakDriftSelection(selected, capturedFrames, pv, used, peakDriftIdx, peakDriftInset, peakSpec) {
  if (peakDriftIdx < 0 || !peakDriftInset || !capturedFrames[peakDriftIdx]) return;
  const targetOff = peakSpec?.offsets?.[0] ?? 3;
  const slotIdx = selected.findIndex(s => s.relOff === targetOff);
  if (used.has(peakDriftIdx)) {
    const existing = selected.find(s => s.frame === capturedFrames[peakDriftIdx]);
    if (existing && !existing.frame.insetDataUrl) existing.frame = { ...existing.frame, ...peakDriftInset };
    else if (slotIdx >= 0) selected[slotIdx].frame = { ...selected[slotIdx].frame, ...peakDriftInset };
    return;
  }
  used.add(peakDriftIdx);
  const entry = { frame: { ...capturedFrames[peakDriftIdx], ...peakDriftInset }, relOff: peakDriftIdx - pv };
  if (slotIdx >= 0) selected[slotIdx] = entry;
  else if (selected.length >= 2) selected[selected.length - 2] = entry;
}

function clampUniqueIdx(idx, maxIdx, used) {
  let k = Math.max(0, Math.min(maxIdx, idx));
  while (used.has(k) && k < maxIdx) k++;
  while (used.has(k) && k > 0) k--;
  used.add(k);
  return k;
}

function annotateEvadedLabel(label) {
  if (/\(Evaded\)/i.test(label)) return label;
  return label.replace(/^(F\d+\s+\S+)/, '$1 (Evaded)');
}

function resolveCounterIndices(frames, pv, firstRecIdx) {
  const maxIdx = frames.length - 1;
  const winStart = frames.findIndex((fr, i) => i > firstRecIdx && fr._duel?.f0Phase === 'Windup');
  let winEnd = winStart;
  while (winEnd >= 0 && winEnd + 1 <= maxIdx && frames[winEnd + 1]._duel?.f0Phase === 'Windup') winEnd++;
  const windupIdx = winStart >= 0
    ? Math.min(winEnd, winStart + Math.floor((winEnd - winStart) * 0.60))
    : Math.min(maxIdx, firstRecIdx + 6);

  const relStart = frames.findIndex((fr, i) => i > firstRecIdx && fr._duel?.f0Phase === 'Release');
  let relEnd = relStart;
  while (relEnd >= 0 && relEnd + 1 <= maxIdx && frames[relEnd + 1]._duel?.f0Phase === 'Release') relEnd++;

  const hitIdx = relStart >= 0
    ? frames.findIndex((fr, i) => i >= relStart && i <= relEnd && Boolean(fr._duel?.f0HitKind))
    : -1;
  const closestIdx = hitIdx >= 0
    ? hitIdx
    : (relStart >= 0 ? Math.min(relEnd, relStart + 2) : Math.min(maxIdx, windupIdx + 4));

  const recAfter = relStart >= 0
    ? frames.findIndex((fr, i) => i > relStart && fr._duel?.f0Phase === 'Recovery')
    : -1;
  const resolveIdx = recAfter >= 0 ? recAfter : Math.min(maxIdx, closestIdx + 3);

  const dodgeOccurred = frames.some((fr, i) =>
    i >= Math.max(firstRecIdx, pv + 3) && i <= resolveIdx && (fr._duel?.f1Phase === 'Dodge' || fr._duel?.hasDodge)
  );
  const counterEvaded = relStart >= 0 && hitIdx < 0 && dodgeOccurred;
  return { windupIdx, relStart, closestIdx, resolveIdx, counterEvaded };
}

export function selectDynamicDuelTiles(frames, pv, counterCorners = ['tr', 'tl']) {
  const maxIdx = frames.length - 1;
  const used = new Set();
  const pick = idx => clampUniqueIdx(idx, maxIdx, used);

  const preIdx = pick(pv - 1);
  const blkIdx = pick(pv);
  const recoilIdx = pick(pv + 3);
  const recCand = frames.findIndex((fr, i) => i >= pv + 5 && fr._duel?.f1Phase === 'Recovery');
  const firstRecIdx = pick(recCand >= 0 ? recCand : pv + 7);

  const { windupIdx, relStart, closestIdx, resolveIdx, counterEvaded } = resolveCounterIndices(frames, pv, firstRecIdx);
  const iWind = pick(windupIdx);
  const iRel = pick(relStart >= 0 ? relStart : iWind + 3);
  const iClose = pick(closestIdx);
  const iRes = pick(resolveIdx);

  const counterCornerByIdx = new Map();
  if (relStart >= 0) {
    counterCornerByIdx.set(iRel, counterCorners?.[0] || 'tr');
    counterCornerByIdx.set(iClose, counterCorners?.[1] || 'tl');
  }
  const evadedLabelSet = new Set(counterEvaded ? [iClose, iRes] : []);
  const indices = [preIdx, blkIdx, recoilIdx, firstRecIdx, iWind, iRel, iClose, iRes].sort((a, b) => a - b);

  return indices.map(idx => {
    const { _pendingInset, _duel, ...clean } = frames[idx];
    const base = evadedLabelSet.has(idx) ? { ...clean, label: annotateEvadedLabel(clean.label) } : clean;
    if (!base.insetDataUrl && _pendingInset && _pendingInset._isDynamicCounter && counterCornerByIdx.has(idx)) {
      const { _isDynamicCounter, _keepOffsets, ...ins } = _pendingInset;
      return { ...base, ...ins, insetCorner: counterCornerByIdx.get(idx) };
    }
    return base;
  });
}

export function buildOraclesSummary(args, loadedClips, scenarioReports, cdp, matrix) {
  const sum = fn => scenarioReports.reduce((s, r) => s + (fn(r) || 0), 0);
  const max = fn => Math.max(0, ...scenarioReports.map(r => fn(r) || 0));
  const totalPhantomHits = sum(r => r.oracles?.phantomHits);
  const totalVisualGhosts = sum(r => r.oracles?.visualGhosts);
  const totalNaNs = sum(r => r.oracles?.nanCount);
  const totalFriendlyBladeHits = sum(r => r.oracles?.friendlyBladeHits);
  const totalAllyOverlapTicks = sum(r => r.oracles?.allyOverlapTicks);
  const totalSecondRankPolearmHits = sum(r => r.oracles?.secondRankPolearmHits);
  const totalFlankHits = sum(r => r.oracles?.flankHits);
  const maxFormationRmsDriftM = +max(r => r.oracles?.formationRmsDriftM).toFixed(4);
  const totalCouchedLanceHits = sum(r => r.oracles?.couchedLanceHits);
  const totalWindowMeleeHits = sum(r => r.oracles?.windowMeleeHits);
  const totalDriveByProjectileHits = sum(r => r.oracles?.driveByProjectileHits);
  const totalCabinSelfClipHits = sum(r => r.oracles?.cabinSelfClipHits);
  const peakMountedImpactSpeedMps = +max(r => r.oracles?.peakMountedImpactSpeedMps).toFixed(2);
  const totalProneHits = sum(r => r.oracles?.proneHits);
  const totalRooftopDownwardHits = sum(r => r.oracles?.rooftopDownwardHits);
  const totalGroundClipShots = sum(r => r.oracles?.groundClipShots);
  const totalParapetClipShots = sum(r => r.oracles?.parapetClipShots);
  const steepestRaw = scenarioReports.map(r => Number(r.oracles?.steepestDownwardPitchDeg) || 0)
    .reduce((best, v) => (Math.abs(v) > Math.abs(best) ? v : best), 0);
  const steepestDownwardPitchDeg = +steepestRaw.toFixed(1);
  const maxLiveTraceDriftM = +max(r => r.drift?.maxDriftM).toFixed(4);
  const ok = totalPhantomHits === 0 && totalNaNs === 0 && totalFriendlyBladeHits === 0
    && totalAllyOverlapTicks === 0 && totalCabinSelfClipHits === 0
    && totalGroundClipShots === 0 && totalParapetClipShots === 0
    && cdp.pageErrors.length === 0 && cdp.failedRequests.length === 0;
  return {
    ok,
    roundId: args.roundId,
    loadedClipCount: loadedClips.length,
    totalPhantomHits,
    totalVisualGhosts,
    totalNaNs,
    totalFriendlyBladeHits,
    totalAllyOverlapTicks,
    maxFormationRmsDriftM,
    totalSecondRankPolearmHits,
    totalFlankHits,
    totalCouchedLanceHits,
    totalWindowMeleeHits,
    totalDriveByProjectileHits,
    totalCabinSelfClipHits,
    peakMountedImpactSpeedMps,
    totalProneHits,
    totalRooftopDownwardHits,
    totalGroundClipShots,
    totalParapetClipShots,
    steepestDownwardPitchDeg,
    maxLiveTraceDriftM,
    consoleErrors: cdp.consoleErrors,
    pageErrors: cdp.pageErrors,
    failedRequests: cdp.failedRequests,
    scenarios: scenarioReports,
    kenshiMatrix: matrix.cells || [],
  };
}
