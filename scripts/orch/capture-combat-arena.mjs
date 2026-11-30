// capture-combat-arena.mjs - Headless Chrome WebGL capture & oracle runner for Zombera Combat Arena.
// Drives /combat-arena deterministically at 30 Hz, produces 6 labelled 4x2 (1920x798) contact sheets,
// combat-trace.jsonl, oracles.json, and kenshi-matrix.json for Codex Red-Pen Visual QA.

import { spawn } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import { MELEE_AUDIT_ITEMS, RANGED_ZOMBIE_AUDIT_ITEMS, LIVE_SCENARIO_CONFIGS } from './combat-arena/capture-scenarios.mjs';
import { shortFighterTag, findPostPivotInsetSpec, findPeakInsetSpec, findFloorInsetSpec, formatPeakDriftLabel, applyPeakDriftSelection, applyFloorContactSelection, selectDynamicDuelTiles, buildOraclesSummary } from './combat-arena/capture-selection.mjs';
import { captureFormationSheets } from './combat-arena/capture-formation-sheets.mjs';
import { captureMountedSheets } from './combat-arena/capture-mounted-sheets.mjs';
import { captureElevationSheets } from './combat-arena/capture-elevation-sheets.mjs';

function parseArgs(argv) {
  const out = { hub: 'http://127.0.0.1:8790', outDir: '', port: 9242, seed: 42, roundId: '' };
  for (let i = 0; i < argv.length; i++) {
    const k = argv[i], v = argv[i + 1];
    if (k === '--hub' && v) { out.hub = v.replace(/\/+$/, ''); i++; }
    else if (k === '--out' && v) { out.outDir = v; i++; }
    else if (k === '--port' && v) { out.port = Number(v) || 9242; i++; }
    else if (k === '--seed' && v) { out.seed = Number(v) || 42; i++; }
    else if (k === '--round' && v) { out.roundId = v; i++; }
  }
  if (!out.roundId && out.outDir) out.roundId = path.basename(path.resolve(out.outDir));
  if (!out.roundId) out.roundId = 'round-01';
  return out;
}

const sleep = ms => new Promise(r => setTimeout(r, ms));

async function fetchJson(url, opts) {
  const r = await fetch(url, opts);
  if (!r.ok) throw new Error(`${opts?.method || 'GET'} ${url} -> HTTP ${r.status}`);
  return r.json();
}

function findChrome() {
  const candidates = [
    'C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe',
    'C:\\Program Files (x86)\\Google\\Chrome\\Application\\chrome.exe',
    'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe'
  ];
  return candidates.find(p => fs.existsSync(p));
}

async function connectCdp(port) {
  for (let i = 0; i < 45; i++) {
    try {
      const list = await fetchJson(`http://127.0.0.1:${port}/json/list`);
      const page = list.find(t => t.type === 'page' && t.webSocketDebuggerUrl);
      if (page) return page.webSocketDebuggerUrl;
    } catch { }
    await sleep(250);
  }
  throw new Error('Timed out waiting for Chrome CDP on port ' + port);
}

class CdpClient {
  constructor(ws) {
    this.ws = ws;
    this.nextId = 1;
    this.pending = new Map();
    this.consoleErrors = [];
    this.pageErrors = [];
    this.failedRequests = [];
    ws.addEventListener('message', ev => {
      const msg = JSON.parse(ev.data);
      if (msg.id && this.pending.has(msg.id)) {
        const { resolve, reject } = this.pending.get(msg.id);
        this.pending.delete(msg.id);
        if (msg.error) reject(new Error(msg.error.message || JSON.stringify(msg.error)));
        else resolve(msg.result);
      } else if (msg.method === 'Runtime.consoleAPICalled' && msg.params.type === 'error') {
        this.consoleErrors.push((msg.params.args || []).map(a => a.value ?? a.description ?? '').join(' '));
      } else if (msg.method === 'Runtime.exceptionThrown') {
        this.pageErrors.push(msg.params.exceptionDetails?.text || 'exception');
      } else if (msg.method === 'Network.responseReceived' && msg.params.response?.status >= 400) {
        this.failedRequests.push(`${msg.params.response.status} ${msg.params.response.url}`);
      }
    });
  }
  send(method, params = {}) {
    const id = this.nextId++;
    this.ws.send(JSON.stringify({ id, method, params }));
    return new Promise((resolve, reject) => this.pending.set(id, { resolve, reject }));
  }
  async evalExpr(expression) {
    const res = await this.send('Runtime.evaluate', { expression, awaitPromise: true, returnByValue: true });
    if (res.exceptionDetails) throw new Error(res.exceptionDetails.exception?.description || res.exceptionDetails.text || 'JS eval error');
    return res.result?.value;
  }
}

function saveDataUrlPng(dataUrl, filePath) {
  const b64 = String(dataUrl || '').replace(/^data:image\/png;base64,/, '');
  fs.writeFileSync(filePath, Buffer.from(b64, 'base64'));
}

async function waitForGarments(cdp, timeoutMs = 6000) {
  const deadline = Date.now() + timeoutMs;
  while (Date.now() < deadline) {
    const ok = await cdp.evalExpr(`Boolean(window.__combatArena?.areGarmentsReady?.())`).catch(() => false);
    if (ok) return true;
    await sleep(100);
  }
  return false;
}

async function captureInset(cdp, cfg, restorePreset, restoreDebug) {
  if (cfg.hideDebug) await cdp.evalExpr(`window.__combatArena.setDebug(false)`);
  if (cfg.hideFx) await cdp.evalExpr(`window.__combatArena.setFxVisible(false)`);
  if (cfg.hideBlockLeaders) await cdp.evalExpr(`window.__combatArena.setBlockLeadersVisible(false)`);
  if (cfg.hideDeathBadges) await cdp.evalExpr(`window.__combatArena.setDeathBadgesVisible(false)`);
  await cdp.evalExpr(`window.__combatArena.setCameraPreset(${JSON.stringify(cfg.preset)})`);
  const dynLabel = cfg.labelFromEdgeTarget ? await cdp.evalExpr(`window.__edgeTargetLabel || ''`) : '';
  const insetDataUrl = await cdp.evalExpr(`window.__combatArena.captureCanvasDataUrl()`);
  if (cfg.hideDeathBadges) await cdp.evalExpr(`window.__combatArena.setDeathBadgesVisible(true)`);
  if (cfg.hideBlockLeaders) await cdp.evalExpr(`window.__combatArena.setBlockLeadersVisible(true)`);
  if (cfg.hideFx) await cdp.evalExpr(`window.__combatArena.setFxVisible(true)`);
  if (cfg.hideDebug && restoreDebug) await cdp.evalExpr(`window.__combatArena.setDebug(true)`);
  await cdp.evalExpr(`window.__combatArena.setCameraPreset(${JSON.stringify(restorePreset)})`);
  return { insetDataUrl, insetLabel: dynLabel || cfg.label || 'Inset', insetCorner: cfg.corner || 'tr', insetW: cfg.w || 166, insetH: cfg.h || 124 };
}

async function captureClipAuditSheet(cdp, outPath, title, items) {
  await cdp.evalExpr(`window.__combatArena.resetScenario('clip_audit', 42)`);
  await cdp.evalExpr(`window.__combatArena.setDebug(false); window.__combatArena.setCameraPreset('closeup')`);
  await waitForGarments(cdp, 6000);
  const tiles = [];
  for (let i = 0; i < items.length; i++) {
    const it = items[i];
    await cdp.evalExpr(`window.__combatArena.inspectClip(${JSON.stringify(it.clip)}, ${it.t}, ${JSON.stringify(it.weapon)})`);
    await waitForGarments(cdp, 4000); await sleep(60);
    const dataUrl = await cdp.evalExpr(`window.__combatArena.captureCanvasDataUrl()`);
    let insetDataUrl = null;
    if (it.insetPreset) {
      await cdp.evalExpr(`window.__combatArena.setCameraPreset(${JSON.stringify(it.insetPreset)})`);
      await sleep(30);
      insetDataUrl = await cdp.evalExpr(`window.__combatArena.captureCanvasDataUrl()`);
      await cdp.evalExpr(`window.__combatArena.setCameraPreset('closeup')`);
    }
    tiles.push({
      label: `T${i} ${it.clip} @${Math.round(it.t * 100)}% (${it.weapon})`, dataUrl,
      ...(insetDataUrl ? { insetDataUrl, insetLabel: it.insetLabel || 'Inset', insetCorner: it.insetCorner || 'tr', insetW: it.insetW || 166, insetH: it.insetH || 124 } : {})
    });
  }
  const sheetUrl = await cdp.evalExpr(`window.__combatArena.stitchSheetDataUrl(${JSON.stringify(tiles)}, ${JSON.stringify(title)})`);
  saveDataUrlPng(sheetUrl, outPath);
}

async function captureScenarioSheet(cdp, scenario, seed, camPreset, debugOverlay, maxTicks, targetEvents, outPath, title, traceLines, opts = {}) {
  await cdp.evalExpr(`window.__combatArena.resetScenario(${JSON.stringify(scenario)}, ${seed})`);
  await cdp.evalExpr(`window.__combatArena.setDebug(${Boolean(debugOverlay)}); window.__combatArena.setCameraPreset(${JSON.stringify(camPreset)})`);

  const capturedFrames = [];
  let lastFrame = null;
  let pivotIdx = -1;
  let pivotEventKind = null;
  let fallbackPivotIdx = -1;
  let fallbackEventKind = null;
  let closeupIdx = -1;
  let includeEvIdx = -1;
  let windupCaptured = false;
  const stepChunk = opts.stepChunk || 1, postPivotFrames = opts.postPivotFrames || 10, secondaryTargets = opts.secondaryTargets || [];
  const peakSpec = findPeakInsetSpec(opts), floorSpec = findFloorInsetSpec(opts);
  let peakDriftIdx = -1, bestPeakM = -1, peakDriftInset = null, floorContactIdx = -1, floorInsets = [];

  for (let t = 0; t < maxTicks; t += stepChunk) {
    lastFrame = await cdp.evalExpr(`window.__combatArena.stepTicks(${stepChunk})`);
    const evs = lastFrame.recentEvents || [];
    const fighters = lastFrame.fighters || [];
    const f0 = fighters[0];
    const f1 = fighters[1];
    const fighterById = new Map(fighters.map(f => [f.id, f]));
    traceLines.push(JSON.stringify({
      scenario, tick: lastFrame.tick, timeSec: lastFrame.timeSec,
      f0: f0 ? { name: f0.name, phase: f0.phase, clip: f0.activeClip, t: f0.clipNormTime, hp: f0.hp } : null,
      f1: f1 ? { name: f1.name, phase: f1.phase, clip: f1.activeClip, t: f1.clipNormTime, hp: f1.hp } : null,
      events: evs.map(e => `${e.kind}:${e.zone}:${e.damage?.toFixed?.(1) ?? 0}`)
    }));
    const hitTarget = evs.find(e => targetEvents.includes(e.kind));
    const hitSecondary = evs.find(e => secondaryTargets.includes(e.kind));
    const hitAny = evs.find(e => ['TraceHit', 'Parried', 'Blocked', 'Knockdown', 'StaggerHeavy', 'GrabStart', 'GrenadeBlast', 'ProjectileHit', 'Death'].includes(e.kind));
    const closeupEv = (closeupIdx < 0 && opts.closeupEventKind && opts.closeupCamPreset)
      ? evs.find(e => e.kind === opts.closeupEventKind)
      : null;
    const pivotZoomEv = (pivotIdx < 0 && hitTarget && opts.pivotCamPreset) ? hitTarget : null;
    const isBlockWindow = Boolean(
      opts.blockWindowPreset &&
      (pivotIdx < 0 || (capturedFrames.length - pivotIdx) <= 3) &&
      (f1?.phase === 'Release' || hitTarget?.kind === 'Blocked' || hitTarget?.kind === 'Parried')
    );
    const isWindupZoom = Boolean(
      !windupCaptured &&
      opts.windupCamPreset &&
      pivotIdx < 0 &&
      f0?.phase === 'Windup' &&
      (f0?.clipNormTime || 0) >= (opts.windupMinNorm ?? 0.40)
    );
    const isLastTileZoom = Boolean(
      pivotIdx >= 0 &&
      opts.lastTileCamPreset &&
      typeof opts.lastTileOffset === 'number' &&
      (capturedFrames.length - pivotIdx) === opts.lastTileOffset
    );
    let dataUrl = '';
    let insetObj = null;
    let pendingInset = null;
    if (closeupEv) {
      await cdp.evalExpr(`window.__combatArena.setCameraPreset(${JSON.stringify(opts.closeupCamPreset)})`);
      dataUrl = await cdp.evalExpr(`window.__combatArena.captureCanvasDataUrl()`);
      if (opts.closeupInset) insetObj = await captureInset(cdp, opts.closeupInset, camPreset, debugOverlay);
      else await cdp.evalExpr(`window.__combatArena.setCameraPreset(${JSON.stringify(camPreset)})`);
    } else if (pivotZoomEv) {
      await cdp.evalExpr(`window.__combatArena.setCameraPreset(${JSON.stringify(opts.pivotCamPreset)})`);
      dataUrl = await cdp.evalExpr(`window.__combatArena.captureCanvasDataUrl()`);
      await cdp.evalExpr(`window.__combatArena.setCameraPreset(${JSON.stringify(camPreset)})`);
    } else if (isBlockWindow) {
      await cdp.evalExpr(`window.__combatArena.setCameraPreset(${JSON.stringify(opts.blockWindowPreset)})`);
      dataUrl = await cdp.evalExpr(`window.__combatArena.captureCanvasDataUrl()`);
      await cdp.evalExpr(`window.__combatArena.setCameraPreset(${JSON.stringify(camPreset)})`);
    } else if (isWindupZoom) {
      windupCaptured = true;
      await cdp.evalExpr(`window.__combatArena.setCameraPreset(${JSON.stringify(opts.windupCamPreset)})`);
      dataUrl = await cdp.evalExpr(`window.__combatArena.captureCanvasDataUrl()`);
      await cdp.evalExpr(`window.__combatArena.setCameraPreset(${JSON.stringify(camPreset)})`);
    } else if (isLastTileZoom) {
      if (opts.lastTileHideDeathBadges) await cdp.evalExpr(`window.__combatArena.setDeathBadgesVisible(false)`);
      await cdp.evalExpr(`window.__combatArena.setCameraPreset(${JSON.stringify(opts.lastTileCamPreset)})`);
      dataUrl = await cdp.evalExpr(`window.__combatArena.captureCanvasDataUrl()`);
      if (opts.lastTileHideDeathBadges) await cdp.evalExpr(`window.__combatArena.setDeathBadgesVisible(true)`);
      await cdp.evalExpr(`window.__combatArena.setCameraPreset(${JSON.stringify(camPreset)})`);
    } else {
      dataUrl = await cdp.evalExpr(`window.__combatArena.captureCanvasDataUrl()`);
    }
    if (!insetObj && pivotIdx < 0 && hitTarget && opts.pivotInset) {
      insetObj = await captureInset(cdp, opts.pivotInset, camPreset, debugOverlay);
    }
    if (!insetObj && opts.releaseSyncInset && pivotIdx < 0 && (f0?.phase === 'Release' || hitTarget)) {
      pendingInset = await captureInset(cdp, opts.releaseSyncInset, camPreset, debugOverlay);
      pendingInset._keepOffsets = opts.releaseSyncInset.keepOffsets || [-1, 0];
    }
    if (!insetObj && !pendingInset && opts.traceHitInset && pivotIdx < 0 && !closeupEv && !hitTarget && evs.some(e => e.kind === 'TraceHit')) {
      pendingInset = await captureInset(cdp, opts.traceHitInset, camPreset, debugOverlay);
      pendingInset._keepOffsets = opts.traceHitInset.keepOffsets || [-1];
    }
    if (!insetObj && !pendingInset && pivotIdx >= 0 && opts.dynamicCounterInset && f0?.phase === 'Release') {
      pendingInset = await captureInset(cdp, opts.dynamicCounterInset, camPreset, debugOverlay);
      pendingInset._isDynamicCounter = true;
    }
    if (peakSpec) {
      const st = await cdp.evalExpr(`window.__combatArena.getDriftStats()`);
      if (st?.peak && st.peak.tick === lastFrame.tick && (st.peak.driftM || 0) >= bestPeakM) {
        bestPeakM = st.peak.driftM || 0;
        peakDriftIdx = capturedFrames.length;
        peakDriftInset = await captureInset(cdp, { ...peakSpec, label: formatPeakDriftLabel(st.peak) }, camPreset, debugOverlay);
      }
    }
    if (floorSpec && pivotIdx >= 0) {
      if (floorContactIdx < 0 && f1?.phase === 'Down' && (f1?.clipNormTime || 0) >= 0.46) {
        floorContactIdx = capturedFrames.length;
        floorInsets[0] = await captureInset(cdp, { ...floorSpec, label: 'Pre-Touchdown' }, camPreset, debugOverlay);
      } else if (floorContactIdx >= 0 && capturedFrames.length === floorContactIdx + 3) {
        floorInsets[1] = await captureInset(cdp, { ...floorSpec, label: 'Floor Settled' }, camPreset, debugOverlay);
      }
    }
    const postInsetCfg = pivotIdx >= 0 ? findPostPivotInsetSpec(opts, capturedFrames.length - pivotIdx) : null;
    if (!insetObj && postInsetCfg && !postInsetCfg.dynamicFloorContact && (!postInsetCfg.labelFromPeak || !peakDriftInset)) {
      const cfg = postInsetCfg.labelFromPeak
        ? { ...postInsetCfg, label: formatPeakDriftLabel((await cdp.evalExpr(`window.__combatArena.getDriftStats()`))?.peak) }
        : postInsetCfg;
      insetObj = await captureInset(cdp, cfg, camPreset, debugOverlay);
    }
    const includeEv = (includeEvIdx < 0 && opts.includeEventKind) ? evs.find(e => e.kind === opts.includeEventKind) : null;
    let tag = hitTarget ? hitTarget.kind : (includeEv ? includeEv.kind : (hitSecondary ? hitSecondary.kind : (hitAny ? hitAny.kind : (f0?.phase || ''))));
    const deathEvs = evs.filter(e => e.kind === 'Death' && e.defenderId >= 0);
    if (tag === 'Death' && deathEvs.length > 0) {
      const deadTags = Array.from(new Set(deathEvs.map(e => {
        const df = fighterById.get(e.defenderId);
        return `${shortFighterTag(df?.name || 'Zmb')}#${e.defenderId}`;
      })));
      const deadLabel = deadTags.length <= 2 ? deadTags.join(',') : `${deadTags[0]}+${deadTags.length - 1}`;
      tag = `Death(${deadLabel})`;
    }
    const hpLabel = `${shortFighterTag(f0?.name)}/${shortFighterTag(f1?.name)} ${Math.round(f0?.hp || 0)}/${Math.round(f1?.hp || 0)}`;
    const clipActorPrefix = fighters.length > 2 ? `${shortFighterTag(f0?.name)}:` : '';
    const blastEv = evs.find(e => e.kind === 'GrenadeBlast');
    let label = '';
    if (closeupEv) {
      label = `F${lastFrame.tick} ${closeupEv.kind} (Zoom) | ${hpLabel}`;
    } else if (blastEv) {
      const blastHitIds = new Set(
        evs.filter(e =>
          e.tick === blastEv.tick &&
          e.defenderId >= 0 &&
          (e.attackerId === blastEv.attackerId || e.attackerId < 0) &&
          (e.kind === 'Knockdown' || e.kind === 'Death' || e.kind === 'StaggerHeavy' || e.kind === 'StaggerLight')
        ).map(e => e.defenderId)
      );
      const zTag = pivotZoomEv ? ' (Zoom)' : '';
      label = `F${lastFrame.tick} ${tag}${zTag} | ${hpLabel} | BlastHits:${blastHitIds.size}`;
    } else if (postInsetCfg?.preset === 'choke_blast_edge_inset') {
      label = `F${lastFrame.tick} BlastFollow | Edge Casualty Down | ${hpLabel}`;
    } else if (opts.showDefenderPhase && f1) {
      const s0 = shortFighterTag(f0?.name), s1 = shortFighterTag(f1?.name);
      const evPrefix = (hitTarget || hitSecondary || hitAny) ? `${tag} | ` : '';
      const p0 = f0?.phase || '', p1 = f1?.phase || '';
      label = `F${lastFrame.tick} ${evPrefix}${s0}:${p0} ${s1}:${p1} | ${f0?.activeClip || ''} ${Math.round((f0?.clipNormTime || 0) * 100)}% | ${hpLabel}`;
    } else {
      const zTag = (isLastTileZoom || isWindupZoom) ? ' (Zoom)' : '';
      label = `F${lastFrame.tick} ${tag}${zTag} | ${clipActorPrefix}${f0?.activeClip || ''} ${Math.round((f0?.clipNormTime || 0) * 100)}% | ${hpLabel}`;
    }
    const f0HitEv = opts.dynamicDuelSequence
      ? evs.find(e => e.attackerId === f0?.id && ['TraceHit', 'Blocked', 'Parried', 'GuardBroken'].includes(e.kind))
      : null;
    capturedFrames.push({
      tick: lastFrame.tick,
      label,
      dataUrl,
      ...(insetObj || {}),
      ...(pendingInset ? { _pendingInset: pendingInset } : {}),
      ...(opts.dynamicDuelSequence ? {
        _duel: {
          f0Phase: f0?.phase || '',
          f1Phase: f1?.phase || '',
          hasDodge: evs.some(e => e.kind === 'Dodge'),
          f0HitKind: f0HitEv?.kind || '',
        }
      } : {})
    });
    if (closeupEv) closeupIdx = capturedFrames.length - 1;
    if (includeEv) includeEvIdx = capturedFrames.length - 1;
    if (hitTarget && pivotIdx < 0) { pivotIdx = capturedFrames.length - 1; pivotEventKind = hitTarget.kind; }
    if (hitSecondary && fallbackPivotIdx < 0) { fallbackPivotIdx = capturedFrames.length - 1; fallbackEventKind = hitSecondary.kind; }
    if (hitAny && fallbackPivotIdx < 0) { fallbackPivotIdx = capturedFrames.length - 1; fallbackEventKind = hitAny.kind; }
    if (lastFrame.isFinished && capturedFrames.length >= 10) break;
    if (pivotIdx >= 0 && capturedFrames.length >= pivotIdx + postPivotFrames) break;
  }

  let selected = [];
  const pv = pivotIdx >= 0 ? pivotIdx : (fallbackPivotIdx >= 0 ? fallbackPivotIdx : Math.floor(capturedFrames.length * 0.5));
  if (capturedFrames.length <= 8) {
    selected = capturedFrames.map(({ _pendingInset, _duel, ...clean }) => clean);
  } else if (opts.dynamicDuelSequence) {
    selected = selectDynamicDuelTiles(capturedFrames, pv, opts.dynamicCounterInset?.cornersBySlot);
  } else {
    // Always include pre-contact (pv-2, pv-1), EXACT contact/event frame (pv), and staggered post-contact follow-through!
    const offsets = opts.offsets || [-2, -1, 0, 1, 2, 4, 6, 8];
    const used = new Set();
    for (const off of offsets) {
      let idx = Math.max(0, Math.min(capturedFrames.length - 1, pv + off));
      while (used.has(idx) && idx < capturedFrames.length - 1) idx++;
      while (used.has(idx) && idx > 0) idx--;
      used.add(idx);
      selected.push({ frame: capturedFrames[idx], relOff: idx - pv });
    }
    if (includeEvIdx >= 0 && !used.has(includeEvIdx)) {
      used.add(includeEvIdx);
      if (selected.length < 8) selected.push({ frame: capturedFrames[includeEvIdx], relOff: includeEvIdx - pv });
      else selected[0] = { frame: capturedFrames[includeEvIdx], relOff: includeEvIdx - pv };
    }
    while (selected.length < 8 && used.size < capturedFrames.length) {
      let idx = Math.max(0, Math.min(capturedFrames.length - 1, pv + 10));
      while (used.has(idx) && idx < capturedFrames.length - 1) idx++;
      while (used.has(idx) && idx > 0) idx--;
      used.add(idx);
      selected.push({ frame: capturedFrames[idx], relOff: idx - pv });
    }
    if (closeupIdx >= 0 && !used.has(closeupIdx) && selected.length >= 2) {
      selected[1] = { frame: capturedFrames[closeupIdx], relOff: closeupIdx - pv };
    }
    applyPeakDriftSelection(selected, capturedFrames, pv, used, peakDriftIdx, peakDriftInset, peakSpec);
    applyFloorContactSelection(selected, capturedFrames, pv, used, floorContactIdx, floorInsets, floorSpec);
    selected.sort((a, b) => a.frame.tick - b.frame.tick);
    selected = selected.map(({ frame, relOff }) => {
      const { _pendingInset, ...clean } = frame;
      if (!clean.insetDataUrl && _pendingInset && _pendingInset._keepOffsets.includes(relOff)) {
        const { _keepOffsets, ...ins } = _pendingInset;
        return { ...clean, ...ins };
      }
      return clean;
    });
  }

  const finalTitle = typeof opts.resolveTitle === 'function'
    ? opts.resolveTitle(pivotEventKind || fallbackEventKind)
    : title;
  const sheetUrl = await cdp.evalExpr(`window.__combatArena.stitchSheetDataUrl(${JSON.stringify(selected)}, ${JSON.stringify(finalTitle)})`);
  saveDataUrlPng(sheetUrl, outPath);
  const drift = await cdp.evalExpr(`window.__combatArena.getDriftStats()`);
  return { scenario, ticksRun: lastFrame?.tick || 0, pivotEvent: pivotEventKind || fallbackEventKind || 'None', winner: lastFrame?.winner || 'Active', isFinished: Boolean(lastFrame?.isFinished), oracles: lastFrame?.oracles || {}, drift };
}

async function main() {
  const args = parseArgs(process.argv.slice(2));
  const outDir = args.outDir || path.resolve('artifacts/combat-factory/captures', args.roundId);
  fs.mkdirSync(outDir, { recursive: true });

  const me = await fetchJson(`${args.hub}/api/hub/me`);
  const csrf = me.csrfToken || '';
  const matrix = await fetchJson(`${args.hub}/api/combat-arena/batch`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', 'X-Orch-Token': csrf },
    body: JSON.stringify({ seedsPerCell: 10 })
  });
  fs.writeFileSync(path.join(outDir, 'kenshi-matrix.json'), JSON.stringify(matrix, null, 2));

  const chromeExe = findChrome();
  if (!chromeExe) throw new Error('Chrome/Edge executable not found');
  const profileDir = path.join('A:\\ZomberaTemp\\ps-temp', `combat-cdp-${Date.now()}`);
  fs.mkdirSync(profileDir, { recursive: true });

  const child = spawn(chromeExe, [
    '--headless=new', '--no-first-run', '--no-default-browser-check', '--disable-gpu-sandbox',
    '--enable-webgl', '--ignore-gpu-blocklist', '--use-gl=angle', '--use-angle=d3d11',
    '--window-size=1280,960', `--remote-debugging-port=${args.port}`, `--user-data-dir=${profileDir}`, 'about:blank'
  ], { stdio: 'ignore' });

  const traceLines = [];
  const scenarioReports = [];
  let cdp = null;
  try {
    const wsUrl = await connectCdp(args.port);
    const ws = new WebSocket(wsUrl);
    await new Promise((res, rej) => { ws.addEventListener('open', res); ws.addEventListener('error', rej); });
    cdp = new CdpClient(ws);
    await cdp.send('Page.enable');
    await cdp.send('Runtime.enable');
    await cdp.send('Network.enable');
    await cdp.send('Page.navigate', { url: `${args.hub}/combat-arena` });

    for (let i = 0; i < 80; i++) {
      const ok = await cdp.evalExpr(`Boolean(window.__combatArena && window.__combatArena.isReady())`).catch(() => false);
      if (ok) break;
      await sleep(250);
    }
    const ready = await cdp.evalExpr(`Boolean(window.__combatArena && window.__combatArena.isReady())`);
    if (!ready) throw new Error('Combat Arena did not finish loading within 20s');
    const loadedClips = await cdp.evalExpr(`window.__combatArena.listClips()`);
    await cdp.evalExpr(`window.__combatArena.setCleanCapture(true)`);

    // Sheet 1: Melee Clips & Weapon Grip Audit (Kevin Iglesias + UAL)
    await captureClipAuditSheet(cdp, path.join(outDir, '01-clip-audit-melee.png'),
      'Sheet 1: Melee Retarget & Weapon Grip Audit (UAL + Kevin Iglesias)', MELEE_AUDIT_ITEMS);

    // Sheet 2: Ranged + ZombieFemale Clips Audit
    await captureClipAuditSheet(cdp, path.join(outDir, '02-clip-audit-ranged-zombie.png'),
      'Sheet 2: Ranged (Kevin Iglesias) & ZombieFemale Combat Clips Audit', RANGED_ZOMBIE_AUDIT_ITEMS);

    // Sheets 3..6: Live Combat Scenarios centered on their exact named outcome events
    for (const sc of LIVE_SCENARIO_CONFIGS) {
      scenarioReports.push(await captureScenarioSheet(
        cdp, sc.scenario, args.seed, sc.camPreset, sc.debugOverlay, sc.maxTicks, sc.targetEvents,
        path.join(outDir, sc.fileName), sc.title, traceLines, sc.opts
      ));
    }

    // Sheets 7..8: Phase 1 Squad Formations (SPW Phalanx + CIR 360°) & 4v4 Human Multi-Combat Melee Clash
    const formReports = await captureFormationSheets(cdp, outDir, args.seed, traceLines, captureInset, saveDataUrlPng);
    scenarioReports.push(...formReports);

    // Sheets 9..10: Phase 2 Mounted Couched Lancing (Horse, Moto, Car) & Car-Window Melee / Bow+AR Drive-Bys (skips gracefully if C# not live)
    const mountedReports = await captureMountedSheets(cdp, outDir, args.seed, traceLines, captureInset, saveDataUrlPng);
    scenarioReports.push(...mountedReports);

    // Sheet 11: Phase 3 Prone Marksman Firing & +5.5m Rooftop Downward Defense (skips gracefully if C# not live)
    const elevReports = await captureElevationSheets(cdp, outDir, args.seed, traceLines, captureInset, saveDataUrlPng);
    scenarioReports.push(...elevReports);

    const summary = buildOraclesSummary(args, loadedClips, scenarioReports, cdp, matrix);
    fs.writeFileSync(path.join(outDir, 'combat-trace.jsonl'), traceLines.join('\n') + '\n');
    fs.writeFileSync(path.join(outDir, 'oracles.json'), JSON.stringify(summary, null, 2));
    console.log(JSON.stringify({
      ok: summary.ok, outDir, loadedClipCount: loadedClips.length,
      totalPhantoms: summary.totalPhantomHits, totalGhosts: summary.totalVisualGhosts,
      totalFF: summary.totalFriendlyBladeHits, totalOvl: summary.totalAllyOverlapTicks,
      r2Pole: summary.totalSecondRankPolearmHits, flank: summary.totalFlankHits,
      couchedLance: summary.totalCouchedLanceHits, winMelee: summary.totalWindowMeleeHits,
      driveByProj: summary.totalDriveByProjectileHits, cabClip: summary.totalCabinSelfClipHits,
      proneHits: summary.totalProneHits, roofHits: summary.totalRooftopDownwardHits,
      gClip: summary.totalGroundClipShots, pClip: summary.totalParapetClipShots,
      maxDriftM: summary.maxLiveTraceDriftM, consoleErrs: cdp.consoleErrors.length, failedReqs: cdp.failedRequests.length
    }));
  } finally {
    try { child.kill(); } catch { }
    try { fs.rmSync(profileDir, { recursive: true, force: true }); } catch { }
  }
}

main().catch(err => { console.error('CAPTURE_FAIL:', err); process.exit(1); });
