// capture-world-w1.mjs - Permanent deterministic 5-shot World W1 visual QA & road-audit capture runner.
// Produces the canonical 5-shot milestone pack + metrics.json under artifacts/factory/captures/<tag>/
// for Run-CodexVisualCritic.ps1, without ever touching Combat (:9242) or Claude UI (:9229) ports.

import { spawn } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';

function parseArgs(argv) {
  const out = { hub: 'http://127.0.0.1:8790', tag: 'iter32', outDir: '', port: 9364, resume: false };
  for (let i = 0; i < argv.length; i++) {
    const k = argv[i], v = argv[i + 1];
    if (k === '--hub' && v) { out.hub = v.replace(/\/+$/, ''); i++; }
    else if (k === '--tag' && v) { out.tag = v; i++; }
    else if (k === '--out' && v) { out.outDir = v; i++; }
    else if (k === '--port' && v) { out.port = Number(v) || 9364; i++; }
    else if (k === '--resume') { out.resume = true; }
  }
  return out;
}

const sleep = ms => new Promise(r => setTimeout(r, ms));

function findChrome() {
  const candidates = [
    'C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe',
    'C:\\Program Files (x86)\\Google\\Chrome\\Application\\chrome.exe',
    'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe'
  ];
  return candidates.find(p => fs.existsSync(p));
}

async function fetchJson(url) {
  const r = await fetch(url);
  if (!r.ok) throw new Error(`GET ${url} -> HTTP ${r.status}`);
  return r.json();
}

async function connectCdp(port) {
  for (let i = 0; i < 60; i++) {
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
    this.errors = [];
    ws.addEventListener('message', ev => {
      const msg = JSON.parse(String(ev.data));
      if (msg.id && this.pending.has(msg.id)) {
        const { resolve, reject } = this.pending.get(msg.id);
        this.pending.delete(msg.id);
        if (msg.error) reject(new Error(msg.error.message || JSON.stringify(msg.error)));
        else resolve(msg.result);
      } else if (msg.method === 'Runtime.consoleAPICalled' && msg.params.type === 'error') {
        this.errors.push('[console] ' + (msg.params.args || []).map(a => a.value ?? a.description ?? '').join(' '));
      } else if (msg.method === 'Runtime.exceptionThrown') {
        this.errors.push('[exception] ' + (msg.params.exceptionDetails?.text || 'exception'));
      } else if (msg.method === 'Network.responseReceived' && msg.params.response?.status >= 400) {
        this.errors.push(`[http ${msg.params.response.status}] ${msg.params.response.url}`);
      }
    });
  }
  send(method, params = {}, timeoutMs = 35000) {
    const id = this.nextId++;
    this.ws.send(JSON.stringify({ id, method, params }));
    return new Promise((resolve, reject) => {
      const timer = setTimeout(() => {
        if (this.pending.has(id)) {
          this.pending.delete(id);
          reject(new Error(`CDP timeout after ${timeoutMs}ms on ${method}`));
        }
      }, timeoutMs);
      this.pending.set(id, {
        resolve: v => { clearTimeout(timer); resolve(v); },
        reject: e => { clearTimeout(timer); reject(e); }
      });
    });
  }
  async evalJs(expression, timeoutMs = 45000) {
    const res = await this.send('Runtime.evaluate', { expression, awaitPromise: true, returnByValue: true }, timeoutMs);
    if (res.exceptionDetails) {
      throw new Error(res.exceptionDetails.exception?.description || res.exceptionDetails.text || 'JS eval error');
    }
    return res.result?.value;
  }
  async shot(filePath) {
    const t0 = Date.now();
    console.log('[shot] capturing ' + path.basename(filePath));
    const { data } = await this.send('Page.captureScreenshot', { format: 'png', fromSurface: true }, 90000);
    fs.writeFileSync(filePath, Buffer.from(data, 'base64'));
    console.log(`CAPTURED ${path.basename(filePath)} (${Date.now() - t0}ms)`);
  }
}

const HAT_JS = `function sampleTerrainY(g, x, z) {
  const t = g.vp?.world?.terrain;
  if (t && t.heights && t.W && t.H && Number.isFinite(t.ox) && Number.isFinite(t.oz) && Number.isFinite(t.cell)) {
    const fx = Math.min(Math.max((x - t.ox) / t.cell - 0.5, 0), t.W - 1.001);
    const fz = Math.min(Math.max((z - t.oz) / t.cell - 0.5, 0), t.H - 1.001);
    const ix = Math.floor(fx), iz = Math.floor(fz), tx = fx - ix, tz = fz - iz, h = t.heights;
    const a = h[iz * t.W + ix], b = h[iz * t.W + ix + 1], c = h[(iz + 1) * t.W + ix], d = h[(iz + 1) * t.W + ix + 1];
    const y = (a * (1 - tx) + b * tx) * (1 - tz) + (c * (1 - tx) + d * tx) * tz;
    if (Number.isFinite(y)) return y;
  }
  return g.vp?.getPlayerPos?.()?.y || 110;
}`;

async function waitForLodAndArt(cdp, label, waitArt = false, maxMs = 45000) {
  const t0 = Date.now();
  let last = null;
  while (Date.now() - t0 < maxMs) {
    last = await cdp.evalJs(`(() => {
      const g = window.__GAME_SIM__;
      const st = g?.vp?.getBuildingLodStats?.() || null;
      const imgs = Array.from(document.querySelectorAll('img')).filter(i => i.offsetParent !== null);
      const artReady = imgs.length >= 4 && imgs.every(i => i.complete && i.naturalWidth > 0);
      return { st, artReady, imgCount: imgs.length };
    })()`, 15000).catch(() => null);
    const st = last?.st;
    const lodOk = st && st.cubesVisible === 0 && st.loadingKits === 0 && (st.activeReal + st.activeShells) > 0;
    if (lodOk && (!waitArt || last?.artReady)) {
      console.log(`[lod] ${label} ready (${Date.now() - t0}ms): real=${st.activeReal} shells=${st.activeShells} cubes=${st.cubesVisible} imgs=${last.imgCount}`);
      return;
    }
    await sleep(400);
  }
  console.log(`[lod] ${label} timeout (${Date.now() - t0}ms):`, JSON.stringify(last));
}

async function openSeed(cdp, hub, seed) {
  console.log(`[seed] navigating to ${seed}...`);
  await cdp.send('Page.navigate', { url: `${hub}/game-sim/?seed=${encodeURIComponent(seed)}` });
  let readyState = null;
  for (let i = 0; i < 240; i++) {
    readyState = await cdp.evalJs(`(() => {
      const g = window.__GAME_SIM__;
      return {
        gs: Boolean(g),
        frame: Boolean(g?.st?.lastFrame),
        manifest: Boolean(g?.vp?.world?.manifest),
        roadMesh: Boolean(g?.vp?.world?.realRoadMesh)
      };
    })()`, 20000).catch(e => ({ err: String(e) }));
    if (readyState?.gs && readyState?.frame && readyState?.manifest && readyState?.roadMesh) break;
    if (i % 15 === 0) console.log(`[seed ${seed}] wait #${i}:`, JSON.stringify(readyState));
    await sleep(500);
  }
  if (!readyState?.roadMesh) {
    throw new Error(`GameSim did not finish loading road mesh for ${seed}: ${JSON.stringify(readyState)} errs=${JSON.stringify(cdp.errors.slice(0, 5))}`);
  }
  console.log(`[seed] ${seed} road mesh ready, configuring HUD/weather...`);
  await cdp.evalJs(`(async () => {
    const g = window.__GAME_SIM__;
    g.unityHud.setEnabled(true);
    g.unityCam.setEnabled(false);
    g.vp.setExternalCameraTick(null);
    g.vp.setLayer?.('interiors', false);
    g.envBridge.setWeather('Clear', true);
    g.envBridge.setHour(10.5);
    await g.stepNow(2);
    g.envBridge.cloneDirector?.realisticLots?.rebuildNow?.();
    g.envBridge.cloneDirector?.streetFurnishings?.rebuildNow?.();
  })()`, 60000);
  await waitForLodAndArt(cdp, seed, true, 45000);
  await sleep(700);
}

async function focusAndShot(cdp, outPath, seed, tx, tz, dx, dy, dz, reloadRoadMesh = false) {
  const yInfo = await cdp.evalJs(`(async () => {
    const g = window.__GAME_SIM__;
    ${HAT_JS}
    const y = sampleTerrainY(g, ${tx}, ${tz});
    ${reloadRoadMesh ? `await g.vp.loadRealRoadMesh(${JSON.stringify(seed)}, ${tx}, ${tz}, 900);` : ''}
    g.vp.setCameraPose(${tx + dx}, y + ${dy}, ${tz + dz}, ${tx}, y + 1, ${tz});
    const t0 = performance.now();
    g.envBridge.cloneDirector?.realisticLots?.rebuildNow?.(${tx}, ${tz});
    g.envBridge.cloneDirector?.streetFurnishings?.rebuildNow?.(${tx}, ${tz});
    return { y: +y.toFixed(2), rebuildMs: Math.round(performance.now() - t0) };
  })()`, reloadRoadMesh ? 180000 : 90000);
  console.log(`[focus] ${path.basename(outPath)} at (${Math.round(tx)}, ${yInfo?.y}, ${Math.round(tz)}) rebuild=${yInfo?.rebuildMs}ms`);
  await waitForLodAndArt(cdp, path.basename(outPath), false, 30000);
  await sleep(650);
  await cdp.shot(outPath);
}

async function topDownCityShot(cdp, outPath, seed, tx, tz, altitudeM = 500) {
  const yInfo = await cdp.evalJs(`(async () => {
    const g = window.__GAME_SIM__;
    ${HAT_JS}
    const y = sampleTerrainY(g, ${tx}, ${tz});
    await g.vp.loadRealRoadMesh(${JSON.stringify(seed)}, ${tx}, ${tz}, 900);
    const cam = g.vp.camera;
    const prevFar = cam ? cam.far : null;
    const prevFog = g.vp.scene ? g.vp.scene.fog : null;
    if (cam && cam.far < 4000) { cam.far = 4000; cam.updateProjectionMatrix(); }
    if (g.vp.scene) g.vp.scene.fog = null;
    g.vp.setCameraPose(${tx}, y + ${altitudeM}, ${tz + 32}, ${tx}, y, ${tz});
    g.envBridge.cloneDirector?.realisticLots?.rebuildNow?.(${tx}, ${tz});
    g.envBridge.cloneDirector?.streetFurnishings?.rebuildNow?.(${tx}, ${tz});
    window.__prevTopDownState = { prevFar, prevFog };
    return { y: +y.toFixed(2) };
  })()`, 180000);
  console.log(`[topdown] ${path.basename(outPath)} at (${Math.round(tx)}, ${yInfo?.y}, ${Math.round(tz)}) alt=${altitudeM}m`);
  await waitForLodAndArt(cdp, path.basename(outPath), false, 30000);
  await sleep(800);
  await cdp.shot(outPath);
  await cdp.evalJs(`(() => {
    const g = window.__GAME_SIM__;
    const st = window.__prevTopDownState;
    if (st && g?.vp) {
      if (st.prevFar && g.vp.camera) { g.vp.camera.far = st.prevFar; g.vp.camera.updateProjectionMatrix(); }
      if (g.vp.scene) g.vp.scene.fog = st.prevFog;
    }
  })()`);
}

async function main() {
  const args = parseArgs(process.argv.slice(2));
  const outDir = args.outDir || path.resolve('artifacts/factory/captures', args.tag);
  fs.mkdirSync(outDir, { recursive: true });

  console.log('[init] fetching seed-1 road-audit...');
  const audit1 = await fetchJson(`${args.hub}/api/game-sim/seed-1/road-audit`);
  console.log('[init] seed-1 health=' + audit1.healthScore + ', fetching seed-2 road-audit...');
  const audit2 = await fetchJson(`${args.hub}/api/game-sim/seed-2/road-audit`);
  console.log('[init] seed-2 health=' + audit2.healthScore + ', launching headless Chrome...');

  const chromeExe = findChrome();
  if (!chromeExe) throw new Error('Chrome/Edge executable not found');
  const profileDir = path.join('A:\\ZomberaTemp\\ps-temp', `world-w1-cdp-${Date.now()}`);
  fs.mkdirSync(profileDir, { recursive: true });

  const child = spawn(chromeExe, [
    '--headless=new', '--no-first-run', '--no-default-browser-check',
    '--enable-webgl', '--ignore-gpu-blocklist', '--use-gl=angle', '--use-angle=d3d11',
    '--window-size=1440,810', `--remote-debugging-port=${args.port}`, `--user-data-dir=${profileDir}`, 'about:blank'
  ], { stdio: 'ignore' });

  let cdp = null;
  let lotStats = null;
  let streetStats = null;
  let poses = null;

  try {
    const wsUrl = await connectCdp(args.port);
    const ws = new WebSocket(wsUrl);
    await new Promise((res, rej) => { ws.addEventListener('open', res); ws.addEventListener('error', rej); });
    cdp = new CdpClient(ws);
    await cdp.send('Page.enable');
    await cdp.send('Runtime.enable');
    await cdp.send('Network.enable');

    const pShot1 = path.join(outDir, `${args.tag}-02-apron-boulevard-seed1.png`);
    const pShot2 = path.join(outDir, `${args.tag}-04-suburban-yards-seed1.png`);
    const pShot3 = path.join(outDir, `${args.tag}-05-carpark-lights-seed1.png`);
    const pShot4 = path.join(outDir, `${args.tag}-06-mountain-guardrails-seed1.png`);
    const pShot5 = path.join(outDir, `${args.tag}-08-commercial-apron-seed2.png`);
    const pShot6 = path.join(outDir, `${args.tag}-09-city-topdown-seed1.png`);
    const pShot7 = path.join(outDir, `${args.tag}-10-city-topdown-seed2.png`);
    const needSeed1 = !args.resume || !fs.existsSync(pShot1) || !fs.existsSync(pShot2) || !fs.existsSync(pShot3) || !fs.existsSync(pShot4) || !fs.existsSync(pShot6);
    const needSeed2 = !args.resume || !fs.existsSync(pShot5) || !fs.existsSync(pShot7);

    // --- SEED 1 ---
    if (needSeed1) {
      await openSeed(cdp, args.hub, 'seed-1');
      const spots1 = await cdp.evalJs(`(() => {
        const g = window.__GAME_SIM__;
        const p = g.vp.getPlayerPos();
        const cars = g.vp.getParkedCars ? g.vp.getParkedCars() : [];
        const bldgs = g.st.lastFrame?.nearbyBuildings || [];
        return {
          player: { x: p.x, y: p.y || 110, z: p.z },
          carSample: cars.length > 0 ? cars[Math.floor(cars.length / 2)] : null,
          carCount: cars.length,
          bldgCount: bldgs.length,
          sampleBldg: bldgs[0] || null
        };
      })()`);
      poses = { px: +spots1.player.x.toFixed(1), py: +spots1.player.y.toFixed(1), pz: +spots1.player.z.toFixed(1), bldgCount: spots1.bldgCount, sampleBldg: spots1.sampleBldg };

      // Shot 1: Boulevard exit apron & junction (iter31-02)
      if (!args.resume || !fs.existsSync(pShot1)) {
        await cdp.evalJs(`(() => {
          const g = window.__GAME_SIM__;
          const p = g.vp.getPlayerPos();
          const y = p.y || 110;
          g.vp.setCameraPose(p.x - 14, y + 14, p.z + 18, p.x + 8, y + 0.5, p.z - 6);
        })()`);
        await waitForLodAndArt(cdp, path.basename(pShot1), true, 30000);
        await sleep(650);
        await cdp.shot(pShot1);
      } else { console.log('[skip] ' + path.basename(pShot1)); }

      // Shot 2: Suburban residential yards & fences (iter31-04)
      const statsRes = await cdp.evalJs(`(() => {
        const g = window.__GAME_SIM__;
        ${HAT_JS}
        const y = sampleTerrainY(g, 1918, 9720);
        if (${!args.resume || !fs.existsSync(pShot2)}) {
          g.vp.setCameraPose(1878, y + 26, 9760, 1918, y + 1, 9720);
          g.envBridge.cloneDirector?.realisticLots?.rebuildNow?.(1918, 9720);
          g.envBridge.cloneDirector?.streetFurnishings?.rebuildNow?.(1918, 9720);
        }
        return {
          y: +y.toFixed(2),
          lots: g.envBridge.cloneDirector?.realisticLots?.getStats?.() || null,
          street: g.envBridge.cloneDirector?.streetFurnishings?.getStats?.() || null
        };
      })()`, 60000);
      lotStats = statsRes?.lots || null;
      streetStats = statsRes?.street || null;
      if (!args.resume || !fs.existsSync(pShot2)) {
        console.log('[focus] ' + path.basename(pShot2) + ' at (1918, ' + statsRes?.y + ', 9720)');
        await waitForLodAndArt(cdp, path.basename(pShot2), false, 30000);
        await sleep(650);
        await cdp.shot(pShot2);
      } else { console.log('[skip] ' + path.basename(pShot2)); }

      // Shot 3: Commercial car park & acute road fork (iter31-05)
      if (!args.resume || !fs.existsSync(pShot3)) {
        const cp1 = spots1.carSample || { x: spots1.player.x + 125, z: spots1.player.z - 155 };
        await focusAndShot(cdp, pShot3, 'seed-1', cp1.x, cp1.z, -28, 22, 32, false);
      } else { console.log('[skip] ' + path.basename(pShot3)); }

      // Shot 4: Mountain switchback guardrails & steep slope (iter31-06)
      if (!args.resume || !fs.existsSync(pShot4)) {
        await focusAndShot(cdp, pShot4, 'seed-1', 960, 10180, -45, 38, 55, true);
      } else { console.log('[skip] ' + path.basename(pShot4)); }

      // Shot 6: High top-down city macro layout audit (seed-1 City_1)
      if (!args.resume || !fs.existsSync(pShot6)) {
        const cx1 = Math.round(spots1.player.x + 60);
        const cz1 = Math.round(spots1.player.z - 120);
        await topDownCityShot(cdp, pShot6, 'seed-1', cx1, cz1, 520);
      } else { console.log('[skip] ' + path.basename(pShot6)); }
    }

    // --- SEED 2 ---
    if (needSeed2) {
      await openSeed(cdp, args.hub, 'seed-2');
      const spots2 = await cdp.evalJs(`(() => {
        const g = window.__GAME_SIM__;
        const p = g.vp.getPlayerPos();
        const cars = g.vp.getParkedCars ? g.vp.getParkedCars() : [];
        return {
          player: { x: p.x, y: p.y || 110, z: p.z },
          carSample: cars.length > 0 ? cars[Math.floor(cars.length / 2)] : null
        };
      })()`);
      if (!args.resume || !fs.existsSync(pShot5)) {
        const cp2 = spots2.carSample || { x: spots2.player.x + 125, z: spots2.player.z - 155 };
        await focusAndShot(cdp, pShot5, 'seed-2', cp2.x, cp2.z, -28, 22, 32, false);
      } else { console.log('[skip] ' + path.basename(pShot5)); }

      // Shot 7: High top-down city macro layout audit (seed-2 core)
      if (!args.resume || !fs.existsSync(pShot7)) {
        const cx2 = Math.round(spots2.player.x + 60);
        const cz2 = Math.round(spots2.player.z - 120);
        await topDownCityShot(cdp, pShot7, 'seed-2', cx2, cz2, 520);
      } else { console.log('[skip] ' + path.basename(pShot7)); }
    } else { console.log('[skip] seed-2 shots'); }

    ws.close();
  } finally {
    try { child.kill('SIGKILL'); } catch { }
    try { fs.rmSync(profileDir, { recursive: true, force: true }); } catch { }
  }

  const metrics = {
    tag: args.tag,
    capturedUtc: new Date().toISOString(),
    healthScore: audit1.healthScore,
    totalPolylines: audit1.totalPolylines,
    totalSegments: audit1.totalSegments,
    floatingSegments: audit1.floatingSegments,
    worstFloatM: audit1.worstFloatM,
    buriedSegments: audit1.buriedSegments,
    worstBuriedM: audit1.worstBuriedM,
    gradeSpikes: audit1.gradeSpikes,
    maxGradePct: audit1.maxGradePct,
    buildingOverlaps: audit1.buildingOverlaps,
    orphanLanes: audit1.orphanLanes,
    strandedLanes: audit1.strandedLanes,
    sccs: audit1.stronglyConnectedComponents,
    seed2Audit: {
      healthScore: audit2.healthScore,
      floatingSegments: audit2.floatingSegments,
      buriedSegments: audit2.buriedSegments,
      gradeSpikes: audit2.gradeSpikes,
      maxGradePct: audit2.maxGradePct,
      buildingOverlaps: audit2.buildingOverlaps,
      orphanLanes: audit2.orphanLanes,
      sccs: audit2.stronglyConnectedComponents
    },
    lotStats,
    streetStats,
    poses,
    errors: cdp?.errors || []
  };
  fs.writeFileSync(path.join(outDir, 'metrics.json'), JSON.stringify(metrics, null, 2));
  console.log(JSON.stringify({ ok: metrics.errors.length === 0, outDir, healthScore: metrics.healthScore, seed2Health: audit2.healthScore, buildingOverlaps: metrics.buildingOverlaps, errors: metrics.errors.length }));
}

main().catch(err => { console.error('WORLD_W1_CAPTURE_FAIL:', err); process.exit(1); });
