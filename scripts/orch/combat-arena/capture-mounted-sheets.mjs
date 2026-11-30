/* capture-mounted-sheets.mjs - Headless visual capture for Phase 2 Mounted Couched Lancing
   (Sheet 9: Horse, Motorcycle, Car Passenger Window) and Car-Window Lean-Out Melee +
   Passenger Bow & AR Drive-Bys (Sheet 10). Gracefully skips if Phase 2 C# is not yet deployed. */
import path from 'node:path';

const sleep = ms => new Promise(r => setTimeout(r, ms));

async function waitForMountedAssets(cdp, timeoutMs = 4500) {
  const end = Date.now() + timeoutMs;
  while (Date.now() < end) {
    const ok = await cdp.evalExpr(`Boolean(window.__mountedReady)`).catch(() => false);
    if (ok) return true;
    await sleep(100);
  }
  return false;
}

function clampUnique(idx, maxIdx, used) {
  let k = Math.max(0, Math.min(maxIdx, idx));
  while (used.has(k) && k < maxIdx) k++;
  while (used.has(k) && k > 0) k--;
  used.add(k);
  return k;
}

function buildMountedReport(scenario, lastFrame, pivotEvent, drift) {
  const o = lastFrame?.oracles || {};
  return {
    scenario,
    ticksRun: lastFrame?.tick || 0,
    pivotEvent: pivotEvent || 'None',
    winner: lastFrame?.winner || 'Active',
    isFinished: Boolean(lastFrame?.isFinished),
    oracles: o,
    mounted: {
      couchedLanceHits: o.couchedLanceHits || 0,
      windowMeleeHits: o.windowMeleeHits || 0,
      driveByProjectileHits: o.driveByProjectileHits || 0,
      cabinSelfClipHits: o.cabinSelfClipHits || 0,
      peakMountedImpactSpeedMps: o.peakMountedImpactSpeedMps || 0,
    },
    drift,
  };
}

function pushMountedTrace(traceLines, scenario, frame) {
  const o = frame.oracles || {};
  traceLines.push(JSON.stringify({
    scenario, tick: frame.tick, timeSec: frame.timeSec,
    carriers: (frame.carriers || []).map(c => ({ id: c.id, model: c.modelId, x: +(c.x || 0).toFixed(2), z: +(c.z || 0).toFixed(2), spd: +(c.speedMps || 0).toFixed(1) })),
    oracles: { cl: o.couchedLanceHits || 0, wm: o.windowMeleeHits || 0, dbp: o.driveByProjectileHits || 0, cabClip: o.cabinSelfClipHits || 0, peakV: +(o.peakMountedImpactSpeedMps || 0).toFixed(1) },
    events: (frame.recentEvents || []).map(e => `${e.kind}:${e.zone}:${e.damage?.toFixed?.(1) ?? 0}`),
  }));
}

async function captureCouchedLanceSheet(cdp, seed, outPath, traceLines, captureInset, saveDataUrlPng) {
  const scenario = 'mounted_couched_lance_pass';
  let initFrame = null;
  try {
    initFrame = await cdp.evalExpr(`window.__combatArena.resetScenario(${JSON.stringify(scenario)}, ${seed})`);
  } catch {
    return null;
  }
  if (!initFrame?.carriers?.length) return null;
  await cdp.evalExpr(`window.__combatArena.setDebug(true); window.__combatArena.setCameraPreset('mounted_overview')`);
  await waitForMountedAssets(cdp, 4500);

  const slots = [
    { key: 'horse', cam: 'mounted_horse', tag: 'Horse', approach: null, impact: null },
    { key: 'motorcycle', cam: 'mounted_moto', tag: 'Moto', approach: null, impact: null },
    { key: 'sedan', cam: 'mounted_car', tag: 'CarWin', approach: null, impact: null },
  ];
  const overviewFrames = [];
  let lastFrame = initFrame;

  for (let t = 0; t < 200; t++) {
    lastFrame = await cdp.evalExpr(`window.__combatArena.stepTicks(1)`);
    pushMountedTrace(traceLines, scenario, lastFrame);
    const carriers = lastFrame.carriers || [];
    const fighters = lastFrame.fighters || [];
    const evs = lastFrame.recentEvents || [];
    const o = lastFrame.oracles || {};
    const cById = new Map(carriers.map(c => [c.id, c]));

    for (const sl of slots) {
      const car = carriers.find(c => String(c.modelId || c.kind || '').toLowerCase().includes(sl.key));
      if (!car) continue;
      const riders = fighters.filter(f => f.mountId === car.id);
      const rIds = new Set(riders.map(r => r.id));
      const hitEv = evs.find(e => rIds.has(e.attackerId) && (e.kind === 'Knockdown' || e.kind === 'TraceHit'));
      const spd = (car.speedMps || 0).toFixed(1);
      if (!sl.approach && !sl.impact && t >= 1 && (t >= 2 || riders.some(r => r.lanceCouched))) {
        await cdp.evalExpr(`window.__combatArena.setCameraPreset(${JSON.stringify(sl.cam)})`);
        const dataUrl = await cdp.evalExpr(`window.__combatArena.captureCanvasDataUrl()`);
        sl.approach = {
          tick: lastFrame.tick,
          label: `F${lastFrame.tick} ${sl.tag} Charge | v:${spd}m/s CL:${o.couchedLanceHits || 0} CabClip:${o.cabinSelfClipHits || 0}`,
          dataUrl,
        };
      }
      if (!sl.impact && hitEv) {
        await cdp.evalExpr(`window.__mountedImpactAttackerId = ${JSON.stringify(hitEv.attackerId)}; window.__combatArena.setCameraPreset(${JSON.stringify(sl.cam)})`);
        const dataUrl = await cdp.evalExpr(`window.__combatArena.captureCanvasDataUrl()`);
        const insetObj = await captureInset(cdp, { preset: 'mounted_impact_inset', label: `${sl.tag} Impact`, corner: sl.key === 'motorcycle' ? 'tl' : (sl.key === 'horse' ? 'bl' : 'tr'), w: 172, h: 128, hideDeathBadges: true }, sl.cam, true);
        await cdp.evalExpr(`window.__mountedImpactAttackerId = null`);
        sl.impact = {
          tick: lastFrame.tick,
          label: `F${lastFrame.tick} ${sl.tag} ${hitEv.kind} | v:${spd}m/s dmg:${(hitEv.damage || 0).toFixed(0)} CabClip:${o.cabinSelfClipHits || 0}`,
          dataUrl,
          ...insetObj,
        };
      }
    }

    if (t % 12 === 0 || (evs.some(e => e.kind === 'Knockdown' || e.kind === 'TraceHit') && overviewFrames.length < 10)) {
      await cdp.evalExpr(`window.__combatArena.setCameraPreset('mounted_overview')`);
      const inFrame = await cdp.evalExpr(`Boolean(window.__mountedOverviewInFrame)`).catch(() => true);
      if (inFrame) {
        const dataUrl = await cdp.evalExpr(`window.__combatArena.captureCanvasDataUrl()`);
        overviewFrames.push({
          tick: lastFrame.tick,
          label: `F${lastFrame.tick} All Mounts | CL:${o.couchedLanceHits || 0} PeakV:${(o.peakMountedImpactSpeedMps || 0).toFixed(1)}m/s CabClip:${o.cabinSelfClipHits || 0}`,
          dataUrl,
        });
      }
    }
    if (slots.every(s => s.approach && s.impact) && overviewFrames.length >= 4) break;
    if (lastFrame.isFinished && t >= 20) break;
  }

  const fallback = overviewFrames[0] || { label: 'F0 Mounted', dataUrl: await cdp.evalExpr(`window.__combatArena.captureCanvasDataUrl()`) };
  const tiles = [
    slots[0].approach || fallback,
    slots[0].impact || overviewFrames[Math.min(1, overviewFrames.length - 1)] || fallback,
    slots[1].approach || fallback,
    slots[1].impact || overviewFrames[Math.min(2, overviewFrames.length - 1)] || fallback,
    slots[2].approach || fallback,
    slots[2].impact || overviewFrames[Math.min(3, overviewFrames.length - 1)] || fallback,
    overviewFrames[Math.floor(overviewFrames.length * 0.5)] || fallback,
    overviewFrames[overviewFrames.length - 1] || fallback,
  ];
  const title = 'Sheet 9: Mounted Couched Lancing (Horse, Motorcycle & Car Passenger Window)';
  const sheetUrl = await cdp.evalExpr(`window.__combatArena.stitchSheetDataUrl(${JSON.stringify(tiles)}, ${JSON.stringify(title)})`);
  saveDataUrlPng(sheetUrl, outPath);
  const drift = await cdp.evalExpr(`window.__combatArena.getDriftStats()`);
  return buildMountedReport(scenario, lastFrame, 'CouchedLanceHit', drift);
}

async function runCarWindowRow(cdp, seed, traceLines, captureInset) {
  const scenario = 'car_window_melee_driveby';
  const cam = 'car_window';
  await cdp.evalExpr(`window.__mountedReady = false`);
  await cdp.evalExpr(`window.__combatArena.resetScenario(${JSON.stringify(scenario)}, ${seed})`);
  await cdp.evalExpr(`window.__combatArena.setDebug(true); window.__combatArena.setCameraPreset(${JSON.stringify(cam)})`);
  await waitForMountedAssets(cdp, 5000);
  await cdp.evalExpr(`window.__combatArena.setCameraPreset(${JSON.stringify(cam)})`);

  const frames = [];
  let lastFrame = null, leanIdx = -1, hitIdx = -1, sweepIdx = -1, returnIdx = -1;
  for (let t = 0; t < 180; t += 2) {
    lastFrame = await cdp.evalExpr(`window.__combatArena.stepTicks(2)`);
    await cdp.evalExpr(`window.__combatArena.setCameraPreset(${JSON.stringify(cam)})`);
    pushMountedTrace(traceLines, scenario, lastFrame);
    const evs = lastFrame.recentEvents || [];
    const o = lastFrame.oracles || {};
    const pass = (lastFrame.fighters || []).find(f => (f.leanOutRatio || 0) > 0.05) || lastFrame.fighters?.[1];
    const lean = Number(pass?.leanOutRatio || 0);
    const hitEv = evs.find(e => e.kind === 'TraceHit' || e.kind === 'Knockdown');
    const dataUrl = await cdp.evalExpr(`window.__combatArena.captureCanvasDataUrl()`);
    let insetObj = null;
    if (lean >= 0.75 && leanIdx < 0) leanIdx = frames.length;
    if (hitEv && hitIdx < 0) {
      hitIdx = frames.length;
      insetObj = await captureInset(cdp, { preset: 'car_window_inset', label: 'Window Slash', corner: 'tr', w: 168, h: 124 }, cam, true);
    } else if (hitIdx >= 0 && sweepIdx < 0 && pass?.hasBladeTrace && lastFrame.tick >= 10) {
      sweepIdx = frames.length;
      insetObj = await captureInset(cdp, { preset: 'car_window_sweep_inset', label: 'Window Sweep', corner: 'tr', w: 172, h: 128 }, cam, true);
    } else if (hitIdx >= 0 && returnIdx < 0 && frames.length === hitIdx + 11) {
      returnIdx = frames.length;
      insetObj = await captureInset(cdp, { preset: 'car_window_return_inset', label: 'LeanOut Return', corner: 'tr', w: 172, h: 128 }, cam, true);
    }
    const tag = hitEv ? hitEv.kind : (pass?.hasBladeTrace ? 'WindowSweep' : (lean >= 0.6 ? 'LeanOut' : 'Approach'));
    const label = `F${lastFrame.tick} CarWin ${tag} | Lean:${lean.toFixed(2)} WM:${o.windowMeleeHits || 0} CabClip:${o.cabinSelfClipHits || 0}`;
    frames.push({ tick: lastFrame.tick, label, dataUrl, ...(insetObj || {}) });
    if (hitIdx >= 0 && frames.length >= hitIdx + 14) break;
    if (lastFrame.isFinished && frames.length >= 10) break;
  }

  const maxIdx = Math.max(0, frames.length - 1);
  const used = new Set();
  const i0 = clampUnique(leanIdx >= 0 ? leanIdx : Math.min(1, maxIdx), maxIdx, used);
  const i1 = clampUnique(hitIdx >= 0 ? hitIdx : Math.floor(maxIdx * 0.35), maxIdx, used);
  const i2 = clampUnique(sweepIdx >= 0 ? sweepIdx : Math.min(maxIdx, i1 + 2), maxIdx, used);
  const i3 = clampUnique(returnIdx >= 0 ? returnIdx : Math.min(maxIdx, Math.max(i2 + 6, Math.floor(maxIdx * 0.90))), maxIdx, used);
  const tiles = [i0, i1, i2, i3].sort((a, b) => a - b).map(i => frames[i]);
  const drift = await cdp.evalExpr(`window.__combatArena.getDriftStats()`);
  return { tiles, report: buildMountedReport(scenario, lastFrame, hitIdx >= 0 ? 'WindowMeleeHit' : 'LeanOut', drift) };
}

async function runDrivebyJeepRow(cdp, seed, traceLines, captureInset) {
  const scenario = 'passenger_bow_and_gun_driveby';
  const cam = 'driveby_jeep';
  await cdp.evalExpr(`window.__mountedReady = false`);
  await cdp.evalExpr(`window.__combatArena.resetScenario(${JSON.stringify(scenario)}, ${seed})`);
  await cdp.evalExpr(`window.__combatArena.setDebug(true); window.__combatArena.setCameraPreset(${JSON.stringify(cam)})`);
  await waitForMountedAssets(cdp, 5000);
  await cdp.evalExpr(`window.__combatArena.setCameraPreset(${JSON.stringify(cam)})`);

  const frames = [];
  let lastFrame = null, fireIdx = -1, hitIdx = -1;
  for (let t = 0; t < 180; t += 2) {
    lastFrame = await cdp.evalExpr(`window.__combatArena.stepTicks(2)`);
    await cdp.evalExpr(`window.__combatArena.setCameraPreset(${JSON.stringify(cam)})`);
    pushMountedTrace(traceLines, scenario, lastFrame);
    const evs = lastFrame.recentEvents || [];
    const o = lastFrame.oracles || {};
    const isFire = evs.some(e => e.kind === 'ProjectileFired');
    const isHit = evs.some(e => e.kind === 'ProjectileHit');
    const dataUrl = await cdp.evalExpr(`window.__combatArena.captureCanvasDataUrl()`);
    let insetObj = null;
    if ((isFire || isHit) && fireIdx < 0) {
      fireIdx = frames.length;
      const shooterIds = new Set(evs.filter(e => e.kind === 'ProjectileFired' || e.kind === 'ProjectileHit').map(e => e.attackerId));
      const shooters = (lastFrame.fighters || []).filter(f => shooterIds.has(f.id));
      const wTags = Array.from(new Set(shooters.map(s => s.weapon === 'AssaultRifle' ? 'AR' : (s.weapon || 'Gun'))));
      const aimLabel = wTags.length ? `Jeep ${wTags.join('+')} Aim` : 'Jeep Bow/AR Aim';
      insetObj = await captureInset(cdp, { preset: 'driveby_aim_inset', label: aimLabel, corner: 'tl', w: 172, h: 128 }, cam, true);
    }
    if (isHit && hitIdx < 0 && frames.length !== fireIdx) hitIdx = frames.length;
    const tag = isHit ? 'DriveByHit' : (isFire ? 'Volley' : 'Sweep');
    const label = `F${lastFrame.tick} Jeep ${tag} | DBP:${o.driveByProjectileHits || 0} CabClip:${o.cabinSelfClipHits || 0}`;
    frames.push({ tick: lastFrame.tick, label, dataUrl, ...(insetObj || {}) });
    if (hitIdx >= 0 && frames.length >= hitIdx + 14) break;
    if (lastFrame.isFinished && frames.length >= 10) break;
  }

  const maxIdx = Math.max(0, frames.length - 1);
  const used = new Set();
  const i0 = clampUnique(Math.min(2, maxIdx), maxIdx, used);
  const i1 = clampUnique(fireIdx >= 0 ? fireIdx : Math.floor(maxIdx * 0.35), maxIdx, used);
  const i2 = clampUnique(hitIdx >= 0 ? hitIdx : Math.floor(maxIdx * 0.65), maxIdx, used);
  const i3 = clampUnique(Math.min(maxIdx, Math.max(i2 + 6, Math.floor(maxIdx * 0.92))), maxIdx, used);
  const tiles = [i0, i1, i2, i3].sort((a, b) => a - b).map(i => frames[i]);
  const drift = await cdp.evalExpr(`window.__combatArena.getDriftStats()`);
  return { tiles, report: buildMountedReport(scenario, lastFrame, hitIdx >= 0 ? 'ProjectileHit' : 'ProjectileFired', drift) };
}

export async function captureMountedSheets(cdp, outDir, seed, traceLines, captureInset, saveDataUrlPng) {
  const lanceReport = await captureCouchedLanceSheet(
    cdp, seed, path.join(outDir, '09-couched-lance-mounted.png'), traceLines, captureInset, saveDataUrlPng
  );
  if (!lanceReport) return [];
  const winRow = await runCarWindowRow(cdp, seed, traceLines, captureInset);
  const jeepRow = await runDrivebyJeepRow(cdp, seed, traceLines, captureInset);
  const sheet10Tiles = [...winRow.tiles, ...jeepRow.tiles];
  const title10 = 'Sheet 10: Car Window Lean-Out Sword Melee & Passenger Bow/Gun Drive-Bys';
  const url10 = await cdp.evalExpr(`window.__combatArena.stitchSheetDataUrl(${JSON.stringify(sheet10Tiles)}, ${JSON.stringify(title10)})`);
  saveDataUrlPng(url10, path.join(outDir, '10-car-window-driveby.png'));
  return [lanceReport, winRow.report, jeepRow.report];
}
