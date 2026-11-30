/* capture-formation-sheets.mjs - Dynamic headless capture for Phase 1 Squad Formations (Sheet 7)
   and 4v4 Human Multi-Combat Melee Brawl (Sheet 8), preserving Sheets 1..6 untouched. */
import path from 'node:path';

function buildScenarioReport(scenario, lastFrame, pivotEvent, drift) {
  const o = lastFrame?.oracles || {};
  return {
    scenario,
    ticksRun: lastFrame?.tick || 0,
    pivotEvent: pivotEvent || 'None',
    winner: lastFrame?.winner || 'Active',
    isFinished: Boolean(lastFrame?.isFinished),
    oracles: o,
    formation: {
      friendlyBladeHits: o.friendlyBladeHits || 0,
      allyOverlapTicks: o.allyOverlapTicks || 0,
      minAllySepM: o.minAllySepM ?? null,
      formationRmsDriftM: o.formationRmsDriftM ?? 0,
      secondRankPolearmHits: o.secondRankPolearmHits || 0,
      flankHits: o.flankHits || 0,
    },
    drift,
  };
}

function clampUnique(idx, maxIdx, used) {
  let k = Math.max(0, Math.min(maxIdx, idx));
  while (used.has(k) && k < maxIdx) k++;
  while (used.has(k) && k > 0) k--;
  used.add(k);
  return k;
}

function countAlive(fighters, predicate) {
  let n = 0;
  for (const f of (fighters || [])) if (f.phase !== 'Dead' && predicate(f)) n++;
  return n;
}

function pushTraceLine(traceLines, scenario, frame) {
  const f0 = frame.fighters?.[0], f1 = frame.fighters?.[1];
  const o = frame.oracles || {};
  traceLines.push(JSON.stringify({
    scenario, tick: frame.tick, timeSec: frame.timeSec,
    f0: f0 ? { name: f0.name, phase: f0.phase, role: f0.formationRole, hp: f0.hp } : null,
    f1: f1 ? { name: f1.name, phase: f1.phase, role: f1.formationRole, hp: f1.hp } : null,
    oracles: { ff: o.friendlyBladeHits || 0, ovl: o.allyOverlapTicks || 0, rms: o.formationRmsDriftM || 0, r2p: o.secondRankPolearmHits || 0, flk: o.flankHits || 0 },
    events: (frame.recentEvents || []).map(e => `${e.kind}:${e.zone}:${e.damage?.toFixed?.(1) ?? 0}`),
  }));
}

async function runPhalanxRow(cdp, seed, traceLines, captureInset) {
  const scenario = 'squad_phalanx_vs_horde';
  const camPreset = 'squad_phalanx';
  await cdp.evalExpr(`window.__combatArena.resetScenario(${JSON.stringify(scenario)}, ${seed})`);
  await cdp.evalExpr(`window.__combatArena.setDebug(true); window.__combatArena.setCameraPreset(${JSON.stringify(camPreset)})`);

  const frames = [];
  let lastFrame = null, prevR2P = 0, firstContactIdx = -1, r2PoleIdx = -1;
  for (let t = 0; t < 240; ) {
    const dt = (firstContactIdx >= 0 && r2PoleIdx < 0) ? 1 : 2;
    t += dt;
    lastFrame = await cdp.evalExpr(`window.__combatArena.stepTicks(${dt})`);
    await cdp.evalExpr(`window.__combatArena.setCameraPreset(${JSON.stringify(camPreset)})`);
    pushTraceLine(traceLines, scenario, lastFrame);
    const evs = lastFrame.recentEvents || [];
    const o = lastFrame.oracles || {};
    const fighters = lastFrame.fighters || [];
    const r2p = o.secondRankPolearmHits || 0;
    const srIds = new Set(fighters.filter(f => f.formationRole === 'SecondRank' || (f.faction === 'Survivor' && f.weapon === 'Polearm')).map(f => f.id));
    const isR2Hit = r2p > prevR2P || evs.some(e => srIds.has(e.attackerId) && (e.kind === 'TraceHit' || e.kind === 'Knockdown'));
    prevR2P = r2p;
    const isContact = evs.some(e => e.kind === 'Blocked' || e.kind === 'Parried' || e.kind === 'TraceHit');

    let dataUrl = '';
    let insetObj = null;
    if (isR2Hit && r2PoleIdx < 0) {
      r2PoleIdx = frames.length;
      const r2Ev = evs.find(e => srIds.has(e.attackerId) && (e.kind === 'TraceHit' || e.kind === 'Knockdown'));
      const foc = r2Ev ? [r2Ev.attackerId, r2Ev.defenderId] : Array.from(srIds);
      const aId = r2Ev ? r2Ev.attackerId : null, dId = r2Ev ? r2Ev.defenderId : null;
      await cdp.evalExpr(`window.__r2pMainFocusIds = ${JSON.stringify(foc)}; window.__r2pAttackerId = ${JSON.stringify(aId)}; window.__r2pTargetId = ${JSON.stringify(dId)}; window.__combatArena.setCameraPreset(${JSON.stringify(camPreset)})`);
      dataUrl = await cdp.evalExpr(`window.__combatArena.captureCanvasDataUrl()`);
      insetObj = await captureInset(cdp, { preset: 'squad_r2pole_inset', label: 'R2Pole Reach', corner: 'tr', w: 172, h: 128 }, camPreset, true);
      await cdp.evalExpr(`window.__r2pMainFocusIds = null; window.__r2pAttackerId = null; window.__r2pTargetId = null; window.__combatArena.setCameraPreset(${JSON.stringify(camPreset)})`);
    } else {
      dataUrl = await cdp.evalExpr(`window.__combatArena.captureCanvasDataUrl()`);
      if (frames.length === 3) {
        insetObj = await captureInset(cdp, { preset: 'squad_phalanx_ranks_inset', label: '2-Rank Phalanx', corner: 'tr', w: 176, h: 128 }, camPreset, true);
      }
    }
    if (isContact && firstContactIdx < 0) firstContactIdx = frames.length;
    const tag = isR2Hit ? 'R2PoleHit' : (evs.find(e => e.kind === 'Blocked' || e.kind === 'TraceHit' || e.kind === 'Knockdown')?.kind || 'Hold');
    const rms = (o.formationRmsDriftM || 0).toFixed(2);
    const label = `F${lastFrame.tick} SPW ${tag} | RMS:${rms}m R2P:${r2p} FF:${o.friendlyBladeHits || 0} Ovl:${o.allyOverlapTicks || 0}`;
    frames.push({ tick: lastFrame.tick, label, dataUrl, ...(insetObj || {}) });
    if (lastFrame.isFinished && frames.length >= 16) break;
    if (r2PoleIdx >= 0 && frames.length >= r2PoleIdx + 22) break;
  }

  const maxIdx = Math.max(0, frames.length - 1);
  const used = new Set();
  const i0 = clampUnique(Math.min(3, maxIdx), maxIdx, used);
  const i1 = clampUnique(firstContactIdx >= 0 ? firstContactIdx : Math.floor(maxIdx * 0.30), maxIdx, used);
  const i2 = clampUnique(r2PoleIdx >= 0 ? r2PoleIdx : Math.floor(maxIdx * 0.60), maxIdx, used);
  const i3 = clampUnique(Math.min(maxIdx, Math.max(i2 + 10, Math.floor(maxIdx * 0.90))), maxIdx, used);
  const tiles = [i0, i1, i2, i3].sort((a, b) => a - b).map(i => frames[i]);
  const drift = await cdp.evalExpr(`window.__combatArena.getDriftStats()`);
  return { tiles, report: buildScenarioReport(scenario, lastFrame, r2PoleIdx >= 0 ? 'R2PoleHit' : 'Blocked', drift) };
}

async function runCircleRow(cdp, seed, traceLines, captureInset) {
  const scenario = 'squad_circle_surrounded';
  const camPreset = 'squad_circle';
  await cdp.evalExpr(`window.__combatArena.resetScenario(${JSON.stringify(scenario)}, ${seed})`);
  await cdp.evalExpr(`window.__combatArena.setDebug(true); window.__combatArena.setCameraPreset(${JSON.stringify(camPreset)})`);

  const frames = [];
  let lastFrame = null, firstHitIdx = -1, kdIdx = -1, kdLandIdx = -1, kdVictimId = -1, kickIdx = -1;
  for (let t = 0; t < 240; t += 2) {
    lastFrame = await cdp.evalExpr(`window.__combatArena.stepTicks(2)`);
    await cdp.evalExpr(`window.__combatArena.setCameraPreset(${JSON.stringify(camPreset)})`);
    pushTraceLine(traceLines, scenario, lastFrame);
    const evs = lastFrame.recentEvents || [];
    const o = lastFrame.oracles || {};
    const survAlive = countAlive(lastFrame.fighters, f => f.faction === 'Survivor');
    const kdEv = evs.find(e => e.kind === 'Knockdown');
    const isKd = Boolean(kdEv);
    const hitEv = evs.find(e => e.kind === 'Knockdown' || e.kind === 'StaggerHeavy' || e.kind === 'TraceHit' || e.kind === 'Blocked');
    const hasKick = (lastFrame.fighters || []).some(f => f.activeClip === 'UAL_Kick' || f.activeClip === 'KI_Kick_R1');
    const dataUrl = await cdp.evalExpr(`window.__combatArena.captureCanvasDataUrl()`);
    let insetObj = null;
    if (frames.length === 3 && !hitEv && captureInset) {
      insetObj = await captureInset(cdp, { preset: 'squad_circle_facings_inset', label: 'CIR Facings', corner: 'tr', w: 172, h: 128 }, camPreset, true);
    }
    if (hitEv && firstHitIdx < 0) {
      firstHitIdx = frames.length;
      if (captureInset && !isKd) {
        insetObj = await captureInset(cdp, { preset: 'squad_circle_stagger_inset', label: 'CIR Stagger', corner: 'tr', w: 172, h: 128 }, camPreset, true);
      }
    }
    if (isKd && kdIdx < 0) {
      kdIdx = frames.length;
      kdVictimId = kdEv.defenderId ?? -1;
      if (captureInset) {
        insetObj = await captureInset(cdp, { preset: 'squad_circle_kd_inset', label: 'CIR Knockdown', corner: 'tr', w: 172, h: 128 }, camPreset, true);
      }
    } else if (kdIdx >= 0 && kdLandIdx < 0 && frames.length >= kdIdx + 7) {
      const vic = (lastFrame.fighters || []).find(f => f.id === kdVictimId);
      const landed = !vic || vic.phase === 'Dead'
        || (vic.phase === 'Down' && (vic.clipNormTime || 0) >= 0.72)
        || frames.length >= kdIdx + 12;
      if (landed) {
        kdLandIdx = frames.length;
        if (captureInset) {
          insetObj = await captureInset(cdp, { preset: 'squad_circle_kd_inset', label: 'CIR KD Landing', corner: 'tr', w: 172, h: 128, hideDeathBadges: true, hideFx: true }, camPreset, true);
        }
      }
    } else if (hasKick && kickIdx < 0 && frames.length !== firstHitIdx) {
      kickIdx = frames.length;
    }
    const tag = isKd ? 'Knockdown' : (kdLandIdx === frames.length ? 'KD Land' : (hasKick ? 'Kick' : (hitEv?.kind || 'Perimeter')));
    const rms = (o.formationRmsDriftM || 0).toFixed(2);
    const label = `F${lastFrame.tick} CIR ${tag} | RMS:${rms}m S:${survAlive}/4 FF:${o.friendlyBladeHits || 0} Ovl:${o.allyOverlapTicks || 0}`;
    frames.push({ tick: lastFrame.tick, label, dataUrl, ...(insetObj || {}) });
    if (lastFrame.isFinished && frames.length >= 16) break;
    if (kdLandIdx >= 0 && lastFrame.tick >= 108 && frames.length >= kdLandIdx + 4) break;
  }

  const maxIdx = Math.max(0, frames.length - 1);
  const used = new Set();
  const i0 = clampUnique(Math.min(3, maxIdx), maxIdx, used);
  const i1 = clampUnique(firstHitIdx >= 0 ? firstHitIdx : Math.floor(maxIdx * 0.30), maxIdx, used);
  const i2 = clampUnique(kdIdx >= 0 ? kdIdx : (kickIdx >= 0 ? kickIdx : Math.floor(maxIdx * 0.62)), maxIdx, used);
  const i3 = clampUnique(kdLandIdx >= 0 ? kdLandIdx : Math.min(maxIdx, Math.max(i2 + 4, Math.floor(maxIdx * 0.90))), maxIdx, used);
  const tiles = [i0, i1, i2, i3].sort((a, b) => a - b).map(i => frames[i]);
  const drift = await cdp.evalExpr(`window.__combatArena.getDriftStats()`);
  return { tiles, report: buildScenarioReport(scenario, lastFrame, kdIdx >= 0 ? 'Knockdown' : 'TraceHit', drift) };
}

async function runRaiderBrawlSheet(cdp, seed, outPath, traceLines, captureInset, saveDataUrlPng) {
  const scenario = 'squad_4v4_raider_brawl';
  const camPreset = 'squad_brawl';
  await cdp.evalExpr(`window.__combatArena.resetScenario(${JSON.stringify(scenario)}, ${seed})`);
  await cdp.evalExpr(`window.__combatArena.setDebug(true); window.__combatArena.setCameraPreset(${JSON.stringify(camPreset)})`);

  const frames = [];
  let lastFrame = null, prevFlank = 0, firstContactIdx = -1, clashIdx = -1, flankIdx = -1;
  const actionIdxs = [];
  for (let t = 0; t < 300; t += 2) {
    lastFrame = await cdp.evalExpr(`window.__combatArena.stepTicks(2)`);
    await cdp.evalExpr(`window.__combatArena.setCameraPreset(${JSON.stringify(camPreset)})`);
    pushTraceLine(traceLines, scenario, lastFrame);
    const evs = lastFrame.recentEvents || [];
    const o = lastFrame.oracles || {};
    const fighters = lastFrame.fighters || [];
    const byId = new Map(fighters.map(f => [f.id, f]));
    const flk = o.flankHits || 0;
    const isClash = evs.some(e => e.kind === 'Parried' || e.kind === 'Blocked');
    const isFlank = flk > prevFlank || evs.some(e => {
      if (e.kind !== 'TraceHit' && e.kind !== 'Knockdown') return false;
      const d = byId.get(e.defenderId);
      return d && d.engagedTargetId >= 0 && d.engagedTargetId !== e.attackerId;
    });
    prevFlank = flk;
    const isContact = isClash || evs.some(e => e.kind === 'TraceHit' || e.kind === 'Knockdown');

    const dataUrl = await cdp.evalExpr(`window.__combatArena.captureCanvasDataUrl()`);
    let insetObj = null;
    if (isClash && clashIdx < 0) {
      clashIdx = frames.length;
      insetObj = await captureInset(cdp, { preset: 'squad_brawl_clash_inset', label: 'Parry Contact', corner: 'tr', w: 168, h: 124 }, camPreset, true);
    } else if (isFlank && flankIdx < 0 && frames.length !== clashIdx) {
      flankIdx = frames.length;
      insetObj = await captureInset(cdp, { preset: 'squad_brawl_flank_inset', label: '2v1 Flank', corner: 'br', w: 168, h: 124 }, camPreset, true);
    }
    if (isContact && firstContactIdx < 0) {
      firstContactIdx = frames.length;
      if (!insetObj && !isClash && !isFlank) {
        insetObj = await captureInset(cdp, { preset: 'squad_brawl_hit_inset', label: 'Trace Contact', corner: 'tr', w: 172, h: 128 }, camPreset, true);
      }
    }
    if (evs.some(e => e.kind === 'Knockdown' || e.kind === 'Death' || e.kind === 'StaggerHeavy' || e.kind === 'TraceHit')) {
      actionIdxs.push(frames.length);
    }

    const sAlive = countAlive(fighters, f => f.faction === 'Survivor');
    const rAlive = countAlive(fighters, f => f.faction !== 'Survivor');
    const isLate3v1 = (sAlive === 1 || rAlive === 1) && (sAlive + rAlive) >= 2;
    const isEndTile = isLate3v1 && (lastFrame.tick >= 294 || lastFrame.isFinished);
    if (!insetObj && isEndTile && !frames.some(x => x.insetLabel === '3v1 Active')) {
      insetObj = await captureInset(cdp, { preset: 'squad_brawl_active_inset', label: '3v1 Active', corner: 'tl', w: 172, h: 128 }, camPreset, true);
    }
    const tag = isFlank ? 'FlankHit' : (evs.find(e => ['Parried', 'Blocked', 'Death', 'Knockdown', 'TraceHit'].includes(e.kind))?.kind || 'Brawl');
    const label = `F${lastFrame.tick} ${tag} | S:${sAlive}/4 R:${rAlive}/4 Flk:${flk} FF:${o.friendlyBladeHits || 0} Ovl:${o.allyOverlapTicks || 0}`;
    frames.push({ tick: lastFrame.tick, label, dataUrl, ...(insetObj || {}) });
    if (lastFrame.isFinished && frames.length >= 20) break;
  }

  const maxIdx = Math.max(0, frames.length - 1);
  const used = new Set();
  const picks = [
    clampUnique(Math.min(3, maxIdx), maxIdx, used),
    clampUnique(firstContactIdx >= 0 ? firstContactIdx : Math.floor(maxIdx * 0.16), maxIdx, used),
    clampUnique(clashIdx >= 0 ? clashIdx : Math.floor(maxIdx * 0.28), maxIdx, used),
    clampUnique(flankIdx >= 0 ? flankIdx : Math.floor(maxIdx * 0.44), maxIdx, used),
  ];
  const active3v1Idx = frames.findIndex(x => x.insetLabel === '3v1 Active');
  const midTargets = [0.58, 0.72, 0.86, 0.98].map(p => Math.floor(maxIdx * p));
  for (let m = 0; m < midTargets.length; m++) {
    const tgt = midTargets[m];
    if (m === midTargets.length - 1 && active3v1Idx >= 0 && !used.has(active3v1Idx)) {
      picks.push(clampUnique(active3v1Idx, maxIdx, used));
      continue;
    }
    const nearAct = actionIdxs.find(i => !used.has(i) && Math.abs(i - tgt) <= Math.max(4, Math.floor(maxIdx * 0.08)));
    picks.push(clampUnique(nearAct !== undefined ? nearAct : tgt, maxIdx, used));
  }
  const selected = picks.sort((a, b) => a - b).map(i => frames[i]);
  const title = 'Sheet 8: 4v4 Human Multi-Combat Melee Clash (Wedge vs Raider Line)';
  const sheetUrl = await cdp.evalExpr(`window.__combatArena.stitchSheetDataUrl(${JSON.stringify(selected)}, ${JSON.stringify(title)})`);
  saveDataUrlPng(sheetUrl, outPath);
  const drift = await cdp.evalExpr(`window.__combatArena.getDriftStats()`);
  return buildScenarioReport(scenario, lastFrame, flankIdx >= 0 ? 'FlankHit' : (clashIdx >= 0 ? 'Blocked' : 'TraceHit'), drift);
}

export async function captureFormationSheets(cdp, outDir, seed, traceLines, captureInset, saveDataUrlPng) {
  const phalanx = await runPhalanxRow(cdp, seed, traceLines, captureInset);
  const circle = await runCircleRow(cdp, seed, traceLines, captureInset);
  const sheet7Tiles = [...phalanx.tiles, ...circle.tiles];
  const sheet7Title = 'Sheet 7: Squad Formations (SPW Phalanx Second-Rank Reach + CIR 360° Perimeter)';
  const sheet7Url = await cdp.evalExpr(`window.__combatArena.stitchSheetDataUrl(${JSON.stringify(sheet7Tiles)}, ${JSON.stringify(sheet7Title)})`);
  saveDataUrlPng(sheet7Url, path.join(outDir, '07-squad-formations.png'));

  const brawlReport = await runRaiderBrawlSheet(cdp, seed, path.join(outDir, '08-squad-4v4-melee-brawl.png'), traceLines, captureInset, saveDataUrlPng);
  return [phalanx.report, circle.report, brawlReport];
}
