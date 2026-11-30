// capture-interior-layouts.mjs - Headless Chrome WebGL capture & geometric oracle runner
// for Zombera Interior Lab (Stage I1). Drives /world-viewer/app/interior-lab.html over
// dedicated CDP port 9372 with Chrome temp profile strictly on A:\ZomberaTemp\ps-temp,
// saving 4 high-res 2x2 (1920x1182) contact sheets + oracles.json under
// A:\Zombera\artifacts\interiors-factory\captures\<roundId>\.

import { spawn } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';

function parseArgs(argv) {
  const out = {
    hub: 'http://127.0.0.1:8790',
    outDir: '',
    port: 9372,
    roundId: ''
  };
  for (let i = 0; i < argv.length; i++) {
    const k = argv[i], v = argv[i + 1];
    if (k === '--hub' && v) { out.hub = v.replace(/\/+$/, ''); i++; }
    else if (k === '--out' && v) { out.outDir = v; i++; }
    else if (k === '--port' && v) { out.port = Number(v) || 9372; i++; }
    else if ((k === '--round' || k === '--round-id') && v) { out.roundId = v; i++; }
  }
  return out;
}

const sleep = ms => new Promise(r => setTimeout(r, ms));

async function fetchJson(url) {
  const r = await fetch(url);
  if (!r.ok) throw new Error(`GET ${url} -> HTTP ${r.status}`);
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
    if (res.exceptionDetails) {
      throw new Error(res.exceptionDetails.exception?.description || res.exceptionDetails.text || 'JS eval error');
    }
    return res.result?.value;
  }
}

function saveDataUrlPng(dataUrl, filePath) {
  const b64 = String(dataUrl || '').replace(/^data:image\/png;base64,/, '');
  fs.writeFileSync(filePath, Buffer.from(b64, 'base64'));
}

async function waitReady(cdp, timeoutMs = 45000) {
  const deadline = Date.now() + timeoutMs;
  while (Date.now() < deadline) {
    const ok = await cdp.evalExpr(`Boolean(window.__INTERIOR_LAB__ && window.__INTERIOR_LAB__.isReady())`).catch(() => false);
    if (ok) return true;
    await sleep(250);
  }
  const status = await cdp.evalExpr(`document.body ? document.body.innerText.slice(0, 300) : ''`).catch(() => '');
  throw new Error(`Interior Lab did not finish loading within timeout | console=${JSON.stringify(cdp.consoleErrors)} | page=${JSON.stringify(cdp.pageErrors)} | req=${JSON.stringify(cdp.failedRequests)} | text=${JSON.stringify(status)}`);
}

async function captureSheet(cdp, outPath, title, shotDefs) {
  const tiles = [];
  for (let i = 0; i < shotDefs.length; i++) {
    const s = shotDefs[i];
    if (s.floor !== undefined) {
      await cdp.evalExpr(`window.__INTERIOR_LAB__.setFloor(${JSON.stringify(s.floor)})`);
    }
    await cdp.evalExpr(`window.__INTERIOR_LAB__.setLabelsVisible(${Boolean(s.labels)})`);
    await cdp.evalExpr(`window.__INTERIOR_LAB__.setBadgeFilter(${JSON.stringify(s.badgeFilter ?? null)})`);
    await cdp.evalExpr(`window.__INTERIOR_LAB__.setDebugAnchors(${Boolean(s.debug)})`);
    await cdp.evalExpr(`window.__INTERIOR_LAB__.snapCamera(${JSON.stringify(s.cam)})`);
    await sleep(160);
    const dataUrl = await cdp.evalExpr(`window.__INTERIOR_LAB__.captureCanvasDataUrl()`);
    tiles.push({ label: `T${i} ${s.label}`, dataUrl });
  }
  const sheetUrl = await cdp.evalExpr(`window.__INTERIOR_LAB__.stitchSheetDataUrl(${JSON.stringify(tiles)}, ${JSON.stringify(title)}, '2x2')`);
  saveDataUrlPng(sheetUrl, outPath);
}

async function main() {
  const args = parseArgs(process.argv.slice(2));
  const outDir = args.outDir || path.resolve('A:\\Zombera\\artifacts\\interiors-factory\\captures', args.roundId || 'i1-latest');
  const roundId = args.roundId || path.basename(outDir);
  fs.mkdirSync(outDir, { recursive: true });

  const chromeExe = findChrome();
  if (!chromeExe) throw new Error('Chrome/Edge executable not found');
  const profileDir = path.join('A:\\ZomberaTemp\\ps-temp', `interior-cdp-${Date.now()}`);
  fs.mkdirSync(profileDir, { recursive: true });

  const child = spawn(chromeExe, [
    '--headless=new', '--no-first-run', '--no-default-browser-check', '--disable-gpu-sandbox',
    '--enable-webgl', '--ignore-gpu-blocklist', '--use-gl=angle', '--use-angle=d3d11',
    '--window-size=1280,720', `--remote-debugging-port=${args.port}`, `--user-data-dir=${profileDir}`, 'about:blank'
  ], { stdio: 'ignore' });

  const buildingReports = [];
  let cdp = null;
  try {
    const wsUrl = await connectCdp(args.port);
    const ws = new WebSocket(wsUrl);
    await new Promise((res, rej) => { ws.addEventListener('open', res); ws.addEventListener('error', rej); });
    cdp = new CdpClient(ws);
    await cdp.send('Page.enable');
    await cdp.send('Runtime.enable');
    await cdp.send('Network.enable');
    await cdp.send('Page.navigate', { url: `${args.hub}/world-viewer/app/interior-lab.html?building=corner-shop&floor=0` });

    await waitReady(cdp, 45000);
    await cdp.evalExpr(`window.__INTERIOR_LAB__.setCleanCapture(true)`);
    await sleep(200);

    // Sheet 1: corner-shop (Retail / SalesFloor + Stocked Aisles + Clerk/Customer + Browse_Shelf)
    const shopOracles = await cdp.evalExpr(`window.__INTERIOR_LAB__.getOracles()`);
    buildingReports.push(shopOracles);
    await captureSheet(cdp, path.join(outDir, '01-corner-shop-retail.png'),
      'Sheet 1: corner-shop (F0) — Retail Counter, Stocked Aisles & Shelf Browsing', [
        { label: 'Cutaway Overview (F0 Stocked SalesFloor, Coolers, Office)', cam: 'overview', floor: 0, labels: false },
        { label: '3/4 Counter: Full Customer Shoes, Crisp POS Screen & Clerk Exchange', cam: { layoutCam: { pos: [5.35, 1.64, 4.46], target: [2.55, 0.74, 6.12] } }, floor: 0, labels: true, badgeFilter: ['BehindCounter_Clerk', 'FrontCounter_Customer'] },
        { label: 'Side Profile: Full Shoes, Counter Base Support & POS Card Tap', cam: { layoutCam: { pos: [5.44, 1.16, 5.90], target: [2.45, 0.74, 6.06] } }, floor: 0, labels: false },
        { label: '3/4 Aisle: Browse_Shelf Full Shoes, Plinth & Branded Stocked Bays', cam: { layoutCam: { pos: [3.96, 1.24, 0.04], target: [6.64, 0.96, 2.66] } }, floor: 0, labels: true, badgeFilter: ['Browse_Shelf'] }
      ]);

    // Sheet 2 & Sheet 3: house-two-storey (LivingRoom Sit_WatchTV, Dining+Kitchen Sit_Eat, Bedroom Sleep_Supine)
    await cdp.evalExpr(`window.__INTERIOR_LAB__.loadBuilding('house-two-storey', 0)`);
    await waitReady(cdp, 45000);
    await sleep(250);
    const houseOracles = await cdp.evalExpr(`window.__INTERIOR_LAB__.getOracles()`);
    buildingReports.push(houseOracles);

    await captureSheet(cdp, path.join(outDir, '02-house-living-kitchen.png'),
      'Sheet 2: house-two-storey (F0) — LivingRoom Sit_WatchTV + Kitchen & Dining Sit_Eat', [
        { label: 'Cutaway Overview (F0 Living, Dining, Kitchen, Study)', cam: { cutaway: true, layoutCam: { pos: [6.85, 19.20, 19.40], target: [8.50, 0.55, 7.45] } }, floor: 0, labels: false },
        { label: 'Paired Sightline: Sit_WatchTV on Matte Sofa -> Wide 65" OLED TV', cam: { layoutCam: { pos: [9.62, 1.70, 5.18], target: [10.82, 0.80, 8.25] } }, floor: 0, labels: true, badgeFilter: ['Sit_WatchTV'] },
        { label: 'Side Profile: Relaxed Sit_WatchTV Lounge Pose, Remote & Soles on Floor', cam: { layoutCam: { pos: [10.42, 0.92, 6.16], target: [9.48, 0.66, 8.25] } }, floor: 0, labels: false },
        { label: 'Inside Dining->Kitchen: Sit_Eat Seat, Knee, Shoes, Fork & L-Kitchen', cam: { layoutCam: { pos: [9.84, 2.02, 12.96], target: [5.38, -0.24, 11.78] } }, floor: 0, labels: true, badgeFilter: ['Sit_Eat'] }
      ]);

    await captureSheet(cdp, path.join(outDir, '03-house-bedroom-sleep.png'),
      'Sheet 3: house-two-storey (F1) — Master Bedroom Sleep_Supine & Plan Verification', [
        { label: 'Cutaway Overview (F1 Bedrooms, Lounge, Bath, Stairs)', cam: 'overview', floor: 1, labels: false },
        { label: '3/4 Bedroom: Face-Up Sleep_Supine on Solid-Wall Bed04 + Bedside Nightstand', cam: { layoutCam: { pos: [7.15, 2.02, 10.55], target: [10.15, 0.72, 12.85] } }, floor: 1, labels: true, badgeFilter: ['Sleep_Supine'] },
        { label: 'Broadside Pillow Profile: Ear, Neck, Head on Pillow & Upper Mattress Contact', cam: { layoutCam: { pos: [9.08, 0.88, 10.55], target: [10.34, 0.70, 12.68] } }, floor: 1, labels: false },
        { label: 'Top-Down Plan (F1 Door/Stair & Clearance Audit)', cam: 'topdown', floor: 1, labels: false }
      ]);

    // Sheet 4: clinic (Receptionist, ExamRoom Face-Up Supine, Inside-Office Manager Sit_DeskWork)
    await cdp.evalExpr(`window.__INTERIOR_LAB__.loadBuilding('clinic', 0)`);
    await waitReady(cdp, 45000);
    await sleep(250);
    const clinicOracles = await cdp.evalExpr(`window.__INTERIOR_LAB__.getOracles()`);
    buildingReports.push(clinicOracles);

    await captureSheet(cdp, path.join(outDir, '04-clinic-reception-office.png'),
      'Sheet 4: clinic (F0) — Receptionist, Exam Room & Inside-Office Sit_DeskWork', [
        { label: 'Cutaway Overview (F0 Clinic Reception, Exam Rooms, Office)', cam: 'overview', floor: 0, labels: false },
        { label: '3/4 Reception: Curved Desk, Clipboard Greeting, Customer & Waiting Patient', cam: { layoutCam: { pos: [11.18, 1.92, 10.22], target: [13.80, 0.60, 7.75] } }, floor: 0, labels: true, badgeFilter: ['BehindCounter_Receptionist', 'FrontCounter_Customer', 'Waiting_Seated'] },
        { label: '3/4 Exam Room: Face-Up Patient on Hospital Bed + Vitals + IV', cam: { layoutCam: { pos: [0.32, 1.94, 12.28], target: [2.58, 0.54, 14.25] } }, floor: 0, labels: true, badgeFilter: ['Sleep_Supine'] },
        { label: 'Inside Manager Office: Sit_DeskWork Hands on Keys, Seat, Shoes & Dressed Shelf', cam: { layoutCam: { pos: [17.92, 1.80, 12.22], target: [17.54, 0.78, 14.68] } }, floor: 0, labels: true, badgeFilter: ['Sit_DeskWork'] }
      ]);

    const sum = key => buildingReports.reduce((acc, r) => acc + Number(r?.[key] || 0), 0);
    const summary = {
      ok: sum('floatingPropCount') === 0 &&
          sum('doorStairBlockedCount') === 0 &&
          sum('propOverlapCount') === 0 &&
          sum('backwardsFacingCount') === 0 &&
          sum('npcClipCount') === 0 &&
          sum('failedPropCount') === 0 &&
          sum('dressedNpcCount') === sum('npcCount') &&
          cdp.pageErrors.length === 0 &&
          cdp.failedRequests.length === 0,
      roundId,
      buildingsCaptured: buildingReports.map(r => r.buildingId),
      totals: {
        placedPropCount: sum('placedPropCount'),
        npcCount: sum('npcCount'),
        dressedNpcCount: sum('dressedNpcCount'),
        floatingPropCount: sum('floatingPropCount'),
        doorStairBlockedCount: sum('doorStairBlockedCount'),
        propOverlapCount: sum('propOverlapCount'),
        backwardsFacingCount: sum('backwardsFacingCount'),
        npcClipCount: sum('npcClipCount'),
        failedPropCount: sum('failedPropCount')
      },
      consoleErrors: cdp.consoleErrors,
      pageErrors: cdp.pageErrors,
      failedRequests: cdp.failedRequests,
      buildings: buildingReports
    };

    fs.writeFileSync(path.join(outDir, 'oracles.json'), JSON.stringify(summary, null, 2));
    console.log(JSON.stringify({
      ok: summary.ok,
      outDir,
      totals: summary.totals,
      consoleErrs: cdp.consoleErrors.length,
      pageErrs: cdp.pageErrors.length,
      failedReqs: cdp.failedRequests.length
    }));
  } finally {
    try { child.kill(); } catch { }
    try { fs.rmSync(profileDir, { recursive: true, force: true }); } catch { }
  }
}

main().catch(err => { console.error('INTERIOR_CAPTURE_FAIL:', err); process.exit(1); });
