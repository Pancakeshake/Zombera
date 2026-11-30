// capture-road-regression.mjs - Headless Chrome CLI road QA capture & scorecard runner.
// Calls /road-audit, /road-probe, and /road-mesh.bin, opens /game-sim/ in headless Chrome WebGL,
// captures fixed-camera city overview + Unity RoadMesh junction + top 3 worst faults, and compares
// metrics against an optional --baseline scorecard.json.

import { spawn } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';

function parseArgs(argv) {
  const out = { hub: 'http://127.0.0.1:8790', seed: 'seed-1', outDir: '', baseline: '', port: 9236, ticks: 2400 };
  for (let i = 0; i < argv.length; i++) {
    const k = argv[i], v = argv[i + 1];
    if (k === '--hub' && v) { out.hub = v.replace(/\/+$/, ''); i++; }
    else if (k === '--seed' && v) { out.seed = v; i++; }
    else if (k === '--out' && v) { out.outDir = v; i++; }
    else if (k === '--baseline' && v) { out.baseline = v; i++; }
    else if (k === '--port' && v) { out.port = Number(v) || 9236; i++; }
    else if (k === '--ticks' && v) { out.ticks = Number(v) || 2400; i++; }
  }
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
  for (let i = 0; i < 40; i++) {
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
      } else if (msg.method === 'Runtime.consoleAPICalled' && (msg.params.type === 'error' || msg.params.type === 'warning')) {
        const txt = (msg.params.args || []).map(a => a.value ?? a.description ?? '').join(' ');
        this.consoleErrors.push(`[${msg.params.type}] ${txt}`);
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
    if (res.exceptionDetails) throw new Error(res.exceptionDetails.text || 'JS eval error');
    return res.result?.value;
  }
  async screenshot(filePath) {
    const { data } = await this.send('Page.captureScreenshot', { format: 'png' });
    fs.writeFileSync(filePath, Buffer.from(data, 'base64'));
  }
}

async function main() {
  const args = parseArgs(process.argv.slice(2));
  const outDir = args.outDir || path.resolve('artifacts/orch/road-regression', new Date().toISOString().replace(/[:.]/g, '-'));
  fs.mkdirSync(outDir, { recursive: true });

  const me = await fetchJson(`${args.hub}/api/hub/me`);
  const csrf = me.csrfToken || '';
  const manifest = await fetchJson(`${args.hub}/api/world/viewer/${encodeURIComponent(args.seed)}/manifest`);
  const sites = manifest.sites || [];
  const mainCity = sites.find(s => /^city_/i.test(s.name || '')) || sites.find(s => /city|metropolis/i.test(s.kind || '')) || sites[0] || { x: 0, z: 0, name: 'Origin' };
  const stamp = await fetchJson(`${args.hub}/api/game-sim/${encodeURIComponent(args.seed)}/stamp`);
  const audit = await fetchJson(`${args.hub}/api/game-sim/${encodeURIComponent(args.seed)}/road-audit?x=${mainCity.x}&z=${mainCity.z}&r=900`);
  const probe = await fetchJson(`${args.hub}/api/game-sim/${encodeURIComponent(args.seed)}/road-probe`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', 'X-Orch-Token': csrf },
    body: JSON.stringify({ focusX: audit.focusX, focusZ: audit.focusZ, radiusM: 680, ticks: args.ticks })
  });
  const meshRes = await fetch(`${args.hub}/api/game-sim/${encodeURIComponent(args.seed)}/road-mesh.bin?x=${audit.focusX}&z=${audit.focusZ}&r=850`);
  const meshBuf = await meshRes.arrayBuffer();
  const meshDv = new DataView(meshBuf);
  const meshStats = {
    bytes: meshBuf.byteLength,
    tris: meshBuf.byteLength >= 16 ? meshDv.getUint32(4, true) : 0,
    junctions: meshBuf.byteLength >= 16 ? meshDv.getUint32(8, true) : 0,
    roads: meshBuf.byteLength >= 16 ? meshDv.getUint32(12, true) : 0
  };

  const chromeExe = findChrome();
  if (!chromeExe) throw new Error('Chrome/Edge executable not found');
  const profileDir = path.join('A:\\ZomberaTemp\\ps-temp', `road-reg-cdp-${Date.now()}`);
  fs.mkdirSync(profileDir, { recursive: true });

  const child = spawn(chromeExe, [
    '--headless=new', '--no-first-run', '--no-default-browser-check', '--disable-gpu-sandbox',
    '--enable-webgl', '--ignore-gpu-blocklist', '--use-gl=angle', '--use-angle=d3d11',
    '--window-size=1600,960', `--remote-debugging-port=${args.port}`, `--user-data-dir=${profileDir}`, 'about:blank'
  ], { stdio: 'ignore' });

  const shots = [];
  let cdp = null;
  try {
    const wsUrl = await connectCdp(args.port);
    const ws = new WebSocket(wsUrl);
    await new Promise((res, rej) => { ws.addEventListener('open', res); ws.addEventListener('error', rej); });
    cdp = new CdpClient(ws);
    await cdp.send('Page.enable');
    await cdp.send('Runtime.enable');
    await cdp.send('Network.enable');
    await cdp.send('Emulation.setDeviceMetricsOverride', { width: 1600, height: 960, deviceScaleFactor: 1, mobile: false });

    const targetUrl = `${args.hub}/game-sim/?seed=${encodeURIComponent(args.seed)}`;
    await cdp.send('Page.navigate', { url: targetUrl });

    // Wait for __GAME_SIM__ + terrain + Unity road mesh + audit
    for (let i = 0; i < 60; i++) {
      const ready = await cdp.evalExpr(`Boolean(window.__GAME_SIM__ && window.__GAME_SIM__.vp.world.manifest && window.__GAME_SIM__.vp.getRoadMeshStats() && window.__GAME_SIM__.roadQa.getReports().audit)`);
      if (ready) break;
      await sleep(300);
    }

    await cdp.evalExpr(`(async () => {
      const gs = window.__GAME_SIM__;
      gs.vp.focusXZ(${audit.focusX}, ${audit.focusZ}, 190);
      await gs.roadQa.refreshRoadMesh(850, ${audit.focusX}, ${audit.focusZ});
      await gs.roadQa.runRoadAudit(900);
      gs.panels.selectTab('roads');
      await gs.roadQa.runRoadProbe(${Math.min(args.ticks, 1600)}, 680);
      await gs.stepNow(6);
    })()`);
    await sleep(1100);
    const s1 = path.join(outDir, '01_city_roads_overview.png');
    await cdp.screenshot(s1);
    shots.push({ name: '01_city_roads_overview.png', label: 'City Overview (Unity RoadMesh + Faults + Roads Tab)' });

    // Close-up street view showing Unity RoadMeshBuilder curbs/stripes/junction + traffic
    await cdp.evalExpr(`(async () => {
      const gs = window.__GAME_SIM__;
      gs.vp.focusXZ(${audit.focusX}, ${audit.focusZ}, 54);
      await gs.stepNow(10);
    })()`);
    await sleep(1000);
    const s2 = path.join(outDir, '02_unity_road_mesh_closeup.png');
    await cdp.screenshot(s2);
    shots.push({ name: '02_unity_road_mesh_closeup.png', label: 'Close-Up Street & Junction (Unity RoadMeshBuilder ZRM1)' });

    // Top 3 distinct road faults (prefer distinct kinds when available)
    const picked = [];
    const seenKinds = new Set();
    for (const f of (audit.faults || [])) {
      if (picked.length >= 3) break;
      if (!seenKinds.has(f.kind)) { picked.push(f); seenKinds.add(f.kind); }
    }
    for (const f of (audit.faults || [])) {
      if (picked.length >= 3) break;
      if (!picked.includes(f)) picked.push(f);
    }

    for (let i = 0; i < picked.length; i++) {
      const f = picked[i];
      await cdp.evalExpr(`(async () => {
        const gs = window.__GAME_SIM__;
        gs.vp.setLayer('roadFaults', true);
        gs.vp.setHighlightedFault(${JSON.stringify(f)});
        gs.vp.focusXZ(${f.x}, ${f.z}, 42);
        await gs.roadQa.ensureRoadMeshNear(${f.x}, ${f.z}, 850);
        await gs.stepNow(2);
      })()`);
      await sleep(850);
      const fname = `0${i + 3}_fault_${f.kind}_${f.id}.png`;
      await cdp.screenshot(path.join(outDir, fname));
      shots.push({ name: fname, label: `Fault #${f.id} (${f.kind}): ${f.detail}`, fault: f });
    }

    ws.close();
  } finally {
    try { child.kill('SIGKILL'); } catch { }
    try { fs.rmSync(profileDir, { recursive: true, force: true }); } catch { }
  }

  const scorecard = {
    capturedUtc: new Date().toISOString(),
    seedId: args.seed,
    stamp: stamp.stamp,
    updatedUtc: stamp.updatedUtc,
    mesh: meshStats,
    audit: {
      healthScore: audit.healthScore,
      totalPolylines: audit.totalPolylines,
      totalSegments: audit.totalSegments,
      buriedSegments: audit.buriedSegments,
      floatingSegments: audit.floatingSegments,
      gradeSpikes: audit.gradeSpikes,
      buildingOverlaps: audit.buildingOverlaps,
      totalLanes: audit.totalLanes,
      orphanLanes: audit.orphanLanes,
      strandedLanes: audit.strandedLanes,
      stronglyConnectedComponents: audit.stronglyConnectedComponents,
      largestSccLanes: audit.largestSccLanes,
      worstBuriedM: audit.worstBuriedM,
      worstFloatM: audit.worstFloatM,
      maxGradePct: audit.maxGradePct,
      computeMs: audit.computeMs,
      topFaults: (audit.faults || []).slice(0, 10)
    },
    probe: {
      drivabilityScore: probe.drivabilityScore,
      ticksRun: probe.ticksRun,
      simSeconds: probe.simSeconds,
      elapsedMs: probe.elapsedMs,
      peakActiveCars: probe.peakActiveCars,
      targetCars: probe.targetCars,
      laneCoveragePct: probe.laneCoveragePct,
      meanSpeedMps: probe.meanSpeedMps,
      stuckCarsOver5s: probe.stuckCarsOver5s,
      honkTotal: probe.honkTotal,
      uTurnTotal: probe.uTurnTotal,
      hotspots: (probe.hotspots || []).slice(0, 8)
    },
    telemetry: {
      consoleErrors: cdp?.consoleErrors || [],
      pageErrors: cdp?.pageErrors || [],
      failedRequests: cdp?.failedRequests || []
    },
    screenshots: shots
  };

  if (args.baseline && fs.existsSync(args.baseline)) {
    const base = JSON.parse(fs.readFileSync(args.baseline, 'utf8'));
    scorecard.deltaVsBaseline = {
      baselinePath: args.baseline,
      healthScore: scorecard.audit.healthScore - (base.audit?.healthScore ?? 0),
      buriedSegments: scorecard.audit.buriedSegments - (base.audit?.buriedSegments ?? 0),
      floatingSegments: scorecard.audit.floatingSegments - (base.audit?.floatingSegments ?? 0),
      gradeSpikes: scorecard.audit.gradeSpikes - (base.audit?.gradeSpikes ?? 0),
      orphanLanes: scorecard.audit.orphanLanes - (base.audit?.orphanLanes ?? 0),
      buildingOverlaps: scorecard.audit.buildingOverlaps - (base.audit?.buildingOverlaps ?? 0),
      drivabilityScore: scorecard.probe.drivabilityScore - (base.probe?.drivabilityScore ?? 0),
      laneCoveragePct: Number((scorecard.probe.laneCoveragePct - (base.probe?.laneCoveragePct ?? 0)).toFixed(1)),
      stuckCarsOver5s: scorecard.probe.stuckCarsOver5s - (base.probe?.stuckCarsOver5s ?? 0)
    };
  }

  fs.writeFileSync(path.join(outDir, 'scorecard.json'), JSON.stringify(scorecard, null, 2));
  console.log(JSON.stringify({ ok: true, outDir, scorecard }, null, 2));
}

main().catch(err => { console.error(err); process.exit(1); });
