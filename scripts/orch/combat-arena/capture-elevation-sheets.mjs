/* capture-elevation-sheets.mjs - Headless visual capture for Phase 3 Prone Marksman Firing &
   +5.5m Elevated Rooftop Downward Defense (Sheet 11: 11-prone-and-rooftop-aim.png).
   Gracefully skips if Phase 3 C# scenarios are not yet deployed on :8790. */
import path from 'node:path';

function clampUnique(idx, maxIdx, used) {
  let k = Math.max(0, Math.min(maxIdx, idx));
  while (used.has(k) && k < maxIdx) k++;
  while (used.has(k) && k > 0) k--;
  used.add(k);
  return k;
}

function buildElevationReport(scenario, lastFrame, pivotEvent, drift) {
  const o = lastFrame?.oracles || {};
  return {
    scenario,
    ticksRun: lastFrame?.tick || 0,
    pivotEvent: pivotEvent || 'None',
    winner: lastFrame?.winner || 'Active',
    isFinished: Boolean(lastFrame?.isFinished),
    oracles: o,
    elevation: {
      proneHits: o.proneHits || 0,
      rooftopDownwardHits: o.rooftopDownwardHits || 0,
      groundClipShots: o.groundClipShots || 0,
      parapetClipShots: o.parapetClipShots || 0,
      steepestDownwardPitchDeg: o.steepestDownwardPitchDeg || 0,
    },
    drift,
  };
}

function pushElevTrace(traceLines, scenario, frame) {
  const o = frame.oracles || {};
  traceLines.push(JSON.stringify({
    scenario, tick: frame.tick, timeSec: frame.timeSec,
    platforms: (frame.platforms || []).length,
    oracles: {
      ph: o.proneHits || 0, rth: o.rooftopDownwardHits || 0,
      gClip: o.groundClipShots || 0, pClip: o.parapetClipShots || 0,
      maxPitch: +(o.steepestDownwardPitchDeg || 0).toFixed(1),
    },
    events: (frame.recentEvents || []).map(e => `${e.kind}:${e.zone}:${e.damage?.toFixed?.(1) ?? 0}`),
  }));
}

async function runProneRow(cdp, seed, traceLines, captureInset) {
  const scenario = 'prone_marksman_firing';
  const cam = 'prone_overview';
  let initFrame = null;
  try {
    initFrame = await cdp.evalExpr(`window.__combatArena.resetScenario(${JSON.stringify(scenario)}, ${seed})`);
  } catch {
    return null;
  }
  const hasProneSupport = (initFrame?.fighters || []).some(f => f.stance !== undefined);
  if (!hasProneSupport) return null;
  await cdp.evalExpr(`window.__combatArena.setDebug(true); window.__combatArena.setCameraPreset(${JSON.stringify(cam)})`);

  const frames = [];
  let lastFrame = initFrame, firstFireIdx = -1, hitIdx = -1, standIdx = -1;
  let sawProne = false;
  for (let t = 0; t < 200; t += 2) {
    lastFrame = await cdp.evalExpr(`window.__combatArena.stepTicks(2)`);
    await cdp.evalExpr(`window.__combatArena.setCameraPreset(${JSON.stringify(cam)})`);
    pushElevTrace(traceLines, scenario, lastFrame);
    const evs = lastFrame.recentEvents || [];
    const o = lastFrame.oracles || {};
    const m = (lastFrame.fighters || []).find(f => f.faction === 'Survivor') || lastFrame.fighters?.[0];
    const stance = m?.stance || 'Standing';
    if (stance === 'Prone') sawProne = true;
    const isFire = evs.some(e => e.kind === 'ProjectileFired');
    const isHit = evs.some(e => e.kind === 'ProjectileHit' || e.kind === 'TraceHit');
    const dataUrl = await cdp.evalExpr(`window.__combatArena.captureCanvasDataUrl()`);
    let insetObj = null;
    if ((isFire || isHit) && stance === 'Prone' && firstFireIdx < 0) {
      firstFireIdx = frames.length;
      const clr = Number(m?.muzzleClearanceM || 0).toFixed(2);
      insetObj = await captureInset(cdp, { preset: 'prone_muzzle_inset', label: `Prone Muzzle clr=${clr}m`, corner: 'tl', w: 172, h: 128 }, cam, true);
    }
    const willStop = (standIdx >= 0 && frames.length >= standIdx + 7) || (lastFrame.isFinished && frames.length >= 11);
    if (!insetObj && willStop && isHit) {
      insetObj = await captureInset(cdp, { preset: 'prone_target_inset', label: 'Prone Impact', corner: 'tr', w: 168, h: 124 }, cam, true);
    }
    if (isHit && hitIdx < 0 && frames.length !== firstFireIdx) hitIdx = frames.length;
    if (sawProne && stance !== 'Prone' && standIdx < 0) standIdx = frames.length;

    const clrTxt = Number(m?.muzzleClearanceM || 0).toFixed(2);
    const tag = (sawProne && stance !== 'Prone') ? 'StandUp' : (isHit ? 'ProneHit' : (isFire ? 'ProneFire' : stance));
    const label = `F${lastFrame.tick} ${tag} | Clr:${clrTxt}m PH:${o.proneHits || 0} GClip:${o.groundClipShots || 0}`;
    frames.push({ tick: lastFrame.tick, label, dataUrl, ...(insetObj || {}) });
    if (standIdx >= 0 && frames.length >= standIdx + 8) break;
    if (lastFrame.isFinished && frames.length >= 12) break;
  }

  const maxIdx = Math.max(0, frames.length - 1);
  const used = new Set();
  const i0 = clampUnique(Math.min(2, maxIdx), maxIdx, used);
  const i1 = clampUnique(firstFireIdx >= 0 ? firstFireIdx : Math.floor(maxIdx * 0.30), maxIdx, used);
  const i2 = clampUnique(hitIdx >= 0 ? hitIdx : Math.floor(maxIdx * 0.62), maxIdx, used);
  const i3 = clampUnique(standIdx >= 0 ? standIdx : maxIdx, maxIdx, used);
  const tiles = [i0, i1, i2, i3].sort((a, b) => a - b).map(i => frames[i]);
  const drift = await cdp.evalExpr(`window.__combatArena.getDriftStats()`);
  return { tiles, report: buildElevationReport(scenario, lastFrame, hitIdx >= 0 ? 'ProneHit' : 'ProneFire', drift) };
}

async function runRooftopRow(cdp, seed, traceLines, captureInset) {
  const scenario = 'rooftop_downward_defense';
  const cam = 'rooftop_overview';
  let initFrame = null;
  try {
    initFrame = await cdp.evalExpr(`window.__combatArena.resetScenario(${JSON.stringify(scenario)}, ${seed})`);
  } catch {
    return null;
  }
  if (!initFrame?.platforms?.length) return null;
  await cdp.evalExpr(`window.__combatArena.setDebug(true); window.__combatArena.setCameraPreset(${JSON.stringify(cam)})`);

  const frames = [];
  let lastFrame = initFrame, volleyIdx = -1, steepIdx = -1, blastIdx = -1;
  for (let t = 0; t < 220; t += 2) {
    lastFrame = await cdp.evalExpr(`window.__combatArena.stepTicks(2)`);
    await cdp.evalExpr(`window.__combatArena.setCameraPreset(${JSON.stringify(cam)})`);
    pushElevTrace(traceLines, scenario, lastFrame);
    const evs = lastFrame.recentEvents || [];
    const o = lastFrame.oracles || {};
    const roofDef = (lastFrame.fighters || []).filter(f => f.faction === 'Survivor' || (f.elevationY || f.y || 0) > 1.5);
    const minPitchRad = roofDef.reduce((m, f) => Math.min(m, Number(f.aimPitchRad) || 0), 0);
    const pitchDeg = Math.round(minPitchRad * 180 / Math.PI);
    const isHit = evs.some(e => e.kind === 'ProjectileHit' || e.kind === 'TraceHit');
    const isBlast = evs.some(e => e.kind === 'GrenadeBlast');
    const dataUrl = await cdp.evalExpr(`window.__combatArena.captureCanvasDataUrl()`);
    let insetObj = null;
    if (isHit && volleyIdx < 0) {
      volleyIdx = frames.length;
      insetObj = await captureInset(cdp, { preset: 'rooftop_muzzle_inset', label: 'Parapet Muzzle', corner: 'tr', w: 172, h: 128 }, cam, true);
    } else if (!insetObj && volleyIdx >= 0 && frames.length === volleyIdx + 1) {
      insetObj = await captureInset(cdp, { preset: 'rooftop_muzzle_inset', label: 'Parapet Overwatch', corner: 'tr', w: 172, h: 128 }, cam, true);
    }
    if (!insetObj && pitchDeg <= -32 && steepIdx < 0 && frames.length >= 4) {
      steepIdx = frames.length;
      insetObj = await captureInset(cdp, { preset: 'rooftop_parapet_inset', label: `Parapet Pitch ${pitchDeg}°`, corner: 'tr', w: 172, h: 128 }, cam, true);
    }
    if (isBlast && blastIdx < 0) blastIdx = frames.length;

    const tag = isBlast ? 'RoofBlast' : (isHit ? 'RoofHit' : 'Overwatch');
    const label = `F${lastFrame.tick} Roof ${tag} | Pitch:${pitchDeg}° RTH:${o.rooftopDownwardHits || 0} PClip:${o.parapetClipShots || 0}`;
    frames.push({ tick: lastFrame.tick, label, dataUrl, ...(insetObj || {}) });
    if (blastIdx >= 0 && steepIdx >= 0 && frames.length >= Math.max(blastIdx, steepIdx) + 12) break;
    if (lastFrame.isFinished && frames.length >= 14) break;
  }

  const maxIdx = Math.max(0, frames.length - 1);
  const used = new Set();
  const i0 = clampUnique(Math.min(2, maxIdx), maxIdx, used);
  const i1 = clampUnique(volleyIdx >= 0 ? volleyIdx : Math.floor(maxIdx * 0.30), maxIdx, used);
  const i2 = clampUnique(steepIdx >= 0 ? steepIdx : Math.floor(maxIdx * 0.62), maxIdx, used);
  const i3 = clampUnique(blastIdx >= 0 ? blastIdx : maxIdx, maxIdx, used);
  const tiles = [i0, i1, i2, i3].sort((a, b) => a - b).map(i => frames[i]);
  const drift = await cdp.evalExpr(`window.__combatArena.getDriftStats()`);
  return { tiles, report: buildElevationReport(scenario, lastFrame, blastIdx >= 0 ? 'RoofBlast' : 'RoofHit', drift) };
}

export async function captureElevationSheets(cdp, outDir, seed, traceLines, captureInset, saveDataUrlPng) {
  const prone = await runProneRow(cdp, seed, traceLines, captureInset);
  const roof = await runRooftopRow(cdp, seed, traceLines, captureInset);
  if (!prone && !roof) return [];
  const reports = [];
  const tiles = [];
  if (prone) { tiles.push(...prone.tiles); reports.push(prone.report); }
  if (roof) { tiles.push(...roof.tiles); reports.push(roof.report); }
  if (tiles.length === 8) {
    const title = 'Sheet 11: Prone Marksman Firing & +5.5m Rooftop Downward Parapet Defense';
    const url = await cdp.evalExpr(`window.__combatArena.stitchSheetDataUrl(${JSON.stringify(tiles)}, ${JSON.stringify(title)})`);
    saveDataUrlPng(url, path.join(outDir, '11-prone-and-rooftop-aim.png'));
  }
  return reports;
}
