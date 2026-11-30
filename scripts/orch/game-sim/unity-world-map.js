/* unity-world-map.js - Faithfully ports Unity Zombera's FogOfWarTextureBuilder.cs,
   MapStateService.cs, MapMarkerManager.cs, and MapMarkerType.cs into Game Sim's F4 MAP
   screen plus a live glowing 3D World Waypoint Beacon. Pure DOM + Canvas 2D + Three.js. */

export const MapMarkerType = Object.freeze({ Player: 0, Squad: 1, Mission: 2, POI: 3, Waypoint: 4, WorldEvent: 5 });

const FOG_N = 128, FOG_CELLS = FOG_N * FOG_N, TERRAIN_N = 256, MAP_W = 1280, MAP_H = 540, BASE_SPAN_V = 720, PLAYER_R = 180, SQUAD_R = 95;
const TOPO_STOPS = [[0, 44, 74, 48], [0.28, 78, 102, 56], [0.58, 118, 106, 74], [0.82, 146, 134, 116], [1, 198, 194, 184]];
const LEGEND_ITEMS = [['#fff', 'Player'], ['#f2b938', 'Squad'], ['#e5b74a', 'POI'], ['#ef476f', 'Hostiles'], ['#4ea8de', 'Vehicles'], ['#ffd166', 'Waypoint'], ['#2b2623', 'Fog of War']];
const LAYER_TOGGLES = [['fog', 'FOG'], ['pois', 'POIs'], ['roads', 'ROADS'], ['hostiles', 'HOSTILES']];
const clamp = (v, lo, hi) => (v < lo ? lo : v > hi ? hi : v);
const el = (t, c, s) => { const n = document.createElement(t); if (c) n.className = c; if (s != null) n.textContent = String(s); return n; };

function sampleTerrainY(t, x, z) {
  if (!t || !t.heights || !t.W || !t.H) return 0;
  const fx = clamp((x - t.ox) / t.cell - 0.5, 0, t.W - 1.001), fz = clamp((z - t.oz) / t.cell - 0.5, 0, t.H - 1.001);
  const ix = Math.floor(fx), iz = Math.floor(fz), tx = fx - ix, tz = fz - iz, h = t.heights, r = iz * t.W;
  return (h[r + ix] * (1 - tx) + h[r + ix + 1] * tx) * (1 - tz) + (h[r + t.W + ix] * (1 - tx) + h[r + t.W + ix + 1] * tx) * tz;
}
function resolveWorldBounds(vp) {
  const t = vp && vp.world && vp.world.terrain, m = vp && vp.world && vp.world.manifest;
  if (t && t.W && t.H && t.cell) return { minX: t.ox, minZ: t.oz, maxX: t.ox + t.W * t.cell, maxZ: t.oz + t.H * t.cell };
  if (m && m.bounds) return { minX: m.bounds.minX, minZ: m.bounds.minZ, maxX: m.bounds.maxX, maxZ: m.bounds.maxZ };
  const sz = (m && (m.worldSize || m.size)) || 2400, half = m && m.centered === false ? 0 : sz * 0.5;
  return { minX: -half, minZ: -half, maxX: sz - half, maxZ: sz - half };
}
function topoRgb(u, isWater, contour, shade) {
  if (isWater) return [18, 42, 62];
  const c = clamp(u, 0, 1), m = (contour ? 0.84 : 1) * clamp(0.86 + shade * 0.28, 0.72, 1.18);
  for (let i = 1; i < TOPO_STOPS.length; i++) {
    if (c > TOPO_STOPS[i][0]) continue;
    const a = TOPO_STOPS[i - 1], d = TOPO_STOPS[i], k = (c - a[0]) / (d[0] - a[0] || 1);
    return [clamp((a[1] + (d[1] - a[1]) * k) * m, 0, 255), clamp((a[2] + (d[2] - a[2]) * k) * m, 0, 255), clamp((a[3] + (d[3] - a[3]) * k) * m, 0, 255)];
  }
  return [clamp(198 * m, 0, 255), clamp(194 * m, 0, 255), clamp(184 * m, 0, 255)];
}
function sampleElev(t, wx, wz, dx, dz, sea) {
  if (t && t.heights) {
    const h = sampleTerrainY(t, wx, wz), ix = clamp(Math.round((wx - t.ox) / t.cell - 0.5), 0, t.W - 1), iz = clamp(Math.round((wz - t.oz) / t.cell - 0.5), 0, t.H - 1);
    return { h, water: h <= sea + 0.05 || Boolean(t.waterMask && t.waterMask[iz * t.W + ix] > 0), sh: (sampleTerrainY(t, wx + dx, wz) - h + sampleTerrainY(t, wx, wz + dz) - h) * 0.4 };
  }
  const h = (Math.sin(wx * 0.0022) * Math.cos(wz * 0.0019) + Math.sin((wx + wz) * 0.0051) * 0.45) * 0.65;
  return { h, water: h < -0.52, sh: (Math.cos(wx * 0.0022) - Math.sin(wz * 0.0019)) * 0.08 };
}
function buildTerrainCanvas(t, b) {
  const cv = document.createElement('canvas'); cv.width = TERRAIN_N; cv.height = TERRAIN_N;
  const ctx = cv.getContext('2d'), img = ctx.createImageData(TERRAIN_N, TERRAIN_N), px = img.data;
  const sx = b.maxX - b.minX || 1, sz = b.maxZ - b.minZ || 1, sea = t ? (t.seaLevel ?? -1e6) : -0.4;
  const lo = t ? Math.max(t.minY, sea) : -1, hi = t ? Math.max(t.maxY, lo + 1) : 1, step = t ? 12 : 0.22;
  for (let py = 0; py < TERRAIN_N; py++) {
    const wz = b.maxZ - ((py + 0.5) / TERRAIN_N) * sz;
    for (let pxI = 0; pxI < TERRAIN_N; pxI++) {
      const { h, water, sh } = sampleElev(t, b.minX + ((pxI + 0.5) / TERRAIN_N) * sx, wz, sx / TERRAIN_N, sz / TERRAIN_N, sea);
      const [r, g, bl] = topoRgb((h - lo) / (hi - lo || 1), water, !water && Math.abs(((h / step) % 1 + 1) % 1) < 0.08, sh), o = (py * TERRAIN_N + pxI) * 4;
      px[o] = r; px[o + 1] = g; px[o + 2] = bl; px[o + 3] = 255;
    }
  }
  ctx.putImageData(img, 0, 0); return cv;
}
function buildArterialLinks(sites) {
  const list = (sites || []).slice(0, 64), edges = [], seen = new Set();
  for (let i = 0; i < list.length; i++) {
    const a = list[i], best = [];
    for (let j = 0; j < list.length; j++) if (i !== j) best.push([Math.hypot(list[j].x - a.x, list[j].z - a.z), j]);
    best.sort((p, q) => p[0] - q[0]);
    for (let k = 0; k < Math.min(2, best.length); k++) {
      const j = best[k][1], key = i < j ? `${i}:${j}` : `${j}:${i}`;
      if (seen.has(key)) continue; seen.add(key);
      edges.push({ ax: a.x, az: a.z, bx: list[j].x, bz: list[j].z, major: /city|town/i.test(`${a.kind || ''} ${list[j].kind || ''}`) });
    }
  }
  return edges;
}
function createBeacon3D(THREE) {
  if (!THREE) return null;
  const group = new THREE.Group(); group.name = 'UnityWaypointBeacon'; group.visible = false;
  const mkM = (c, op, add) => new THREE.MeshBasicMaterial({ color: c, transparent: true, opacity: op, depthWrite: false, side: THREE.DoubleSide, blending: add ? THREE.AdditiveBlending : THREE.NormalBlending });
  const geos = [new THREE.CylinderGeometry(0.45, 1.05, 130, 16, 1, true), new THREE.CylinderGeometry(0.16, 0.26, 130, 10, 1, true), new THREE.RingGeometry(1.4, 2.5, 32), new THREE.OctahedronGeometry(1.15, 0)];
  const mats = [mkM(0xf2b938, 0.28, true), mkM(0xffe9a3, 0.42, true), mkM(0xffd166, 0.72, true), mkM(0xffdf7a, 0.9, false)];
  const [beam, core, ring, pin] = geos.map((g, i) => new THREE.Mesh(g, mats[i]));
  beam.position.y = 65; core.position.y = 65; ring.rotation.x = -Math.PI * 0.5; ring.position.y = 0.35; pin.position.y = 5.5;
  group.add(beam, core, ring, pin);
  return { group, beamMat: mats[0], ring, ringMat: mats[2], pin, geos, mats };
}
function collectThreatZones(frame, state, st, pose) {
  const bins = new Map(), zones = [];
  for (const z of ((frame && frame.zombies) || [])) {
    const k = `${Math.floor(z.x / 55)},${Math.floor(z.z / 55)}`;
    const b = bins.get(k) || { sx: 0, sz: 0, n: 0 };
    b.sx += z.x; b.sz += z.z; b.n++; bins.set(k, b);
  }
  for (const b of bins.values()) if (b.n >= 3) zones.push({ x: b.sx / b.n, z: b.sz / b.n, r: 28 + Math.min(48, b.n * 5), label: `HORDE (${b.n})` });
  const wStars = (state && ((state.worldMeta && state.worldMeta.wanted && state.worldMeta.wanted.stars) || (state.wanted && state.wanted.stars))) || 0;
  if (wStars > 0) zones.push({ x: pose.x, z: pose.z, r: 58 + wStars * 10, label: `WANTED ${wStars}★` });
  else if (((frame && frame.outbreak) || (st && st.outbreak) || 0) >= 0.35 && !zones.length) zones.push({ x: pose.x + 120, z: pose.z - 90, r: 65, label: 'OUTBREAK ZONE' });
  return zones;
}
function getPlayerPose(frame, vp) {
  const fp = frame && frame.player, ps = vp && vp.playerState;
  return { x: Number((fp && fp.x) ?? (frame && frame.playerX) ?? (ps && ps.x) ?? (frame && frame.focusX) ?? 0) || 0,
           z: Number((fp && fp.z) ?? (frame && frame.playerZ) ?? (ps && ps.z) ?? (frame && frame.focusZ) ?? 0) || 0,
           yaw: Number((fp && fp.yaw) ?? (frame && frame.playerYaw) ?? (ps && ps.yaw) ?? 0) || 0 };
}
function drawBackdrop(ctx, terrainCv, b, cx, cz, scale, zoom, toS) {
  ctx.fillStyle = '#0c0b0e'; ctx.fillRect(0, 0, MAP_W, MAP_H);
  const [bx0, by0] = toS(b.minX, b.maxZ), [bx1, by1] = toS(b.maxX, b.minZ);
  ctx.imageSmoothingEnabled = true; if (terrainCv) ctx.drawImage(terrainCv, bx0, by0, bx1 - bx0, by1 - by0);
  const step = zoom >= 2 ? 50 : zoom >= 0.8 ? 100 : 250, hw = MAP_W / (2 * scale), hh = MAP_H / (2 * scale);
  ctx.strokeStyle = 'rgba(242,185,56,0.08)'; ctx.lineWidth = 1; ctx.beginPath();
  for (let x = Math.floor((cx - hw) / step) * step; x <= cx + hw; x += step) { const sx = toS(x, cz)[0]; ctx.moveTo(sx, 0); ctx.lineTo(sx, MAP_H); }
  for (let z = Math.floor((cz - hh) / step) * step; z <= cz + hh; z += step) { const sy = toS(cx, z)[1]; ctx.moveTo(0, sy); ctx.lineTo(MAP_W, sy); }
  ctx.stroke(); return [bx0, by0, bx1, by1];
}
function drawRoadsAndSites(ctx, sites, links, frame, scale, toS) {
  for (const e of links) {
    const [x0, y0] = toS(e.ax, e.az), [x1, y1] = toS(e.bx, e.bz);
    ctx.strokeStyle = e.major ? 'rgba(218,179,102,0.52)' : 'rgba(164,152,126,0.34)'; ctx.lineWidth = e.major ? 2.2 : 1.2;
    ctx.beginPath(); ctx.moveTo(x0, y0); ctx.lineTo(x1, y1); ctx.stroke();
  }
  ctx.fillStyle = 'rgba(212,176,106,0.12)';
  for (const s of sites) { const [sx, sy] = toS(s.x, s.z); ctx.beginPath(); ctx.arc(sx, sy, Math.max(4, (s.radius || 42) * scale), 0, Math.PI * 2); ctx.fill(); }
  ctx.fillStyle = 'rgba(214,206,190,0.42)';
  for (const b of ((frame && frame.nearbyBuildings) || [])) { const [sx, sy] = toS(b.x, b.z), bw = Math.max(3, (b.width || 10) * scale), bd = Math.max(3, (b.depth || 10) * scale); ctx.fillRect(sx - bw * 0.5, sy - bd * 0.5, bw, bd); }
}
function drawPois(ctx, sites, fogOn, isRev, toS) {
  ctx.textAlign = 'center'; ctx.lineWidth = 1.6; ctx.strokeStyle = '#12100d';
  for (const s of sites) {
    const [sx, sy] = toS(s.x, s.z); if (sx < -24 || sx > MAP_W + 24 || sy < -24 || sy > MAP_H + 24) continue;
    const rev = !fogOn || isRev(s.x, s.z), sh = /city|police|hosp|civic/i.test(s.kind || '');
    ctx.fillStyle = rev ? '#f2b938' : 'rgba(130,124,112,0.55)'; ctx.beginPath();
    if (sh) { ctx.moveTo(sx, sy - 8); ctx.lineTo(sx + 7, sy - 4); ctx.lineTo(sx + 5, sy + 5); ctx.lineTo(sx, sy + 9); ctx.lineTo(sx - 5, sy + 5); ctx.lineTo(sx - 7, sy - 4); }
    else { ctx.moveTo(sx, sy - 7); ctx.lineTo(sx + 7, sy); ctx.lineTo(sx, sy + 7); ctx.lineTo(sx - 7, sy); }
    ctx.closePath(); ctx.fill(); ctx.stroke();
    ctx.fillStyle = rev ? '#f7ead0' : 'rgba(180,174,160,0.7)'; ctx.font = rev ? '700 11px sans-serif' : '700 10px sans-serif';
    ctx.fillText(rev ? String(s.name || s.kind || 'POI').toUpperCase() : '?', sx, rev ? sy - 11 : sy + 3.5);
  }
}
function drawDots(ctx, list, color, r, toS) {
  ctx.fillStyle = color; for (const it of (list || [])) { const [sx, sy] = toS(it.x, it.z); ctx.beginPath(); ctx.arc(sx, sy, r, 0, Math.PI * 2); ctx.fill(); }
}
function drawEventsAndActors(ctx, frame, state, st, pose, scale, pulse, showHostiles, toS) {
  if (showHostiles && frame) {
    for (const z of collectThreatZones(frame, state, st, pose)) {
      const [sx, sy] = toS(z.x, z.z), r = Math.max(12, z.r * scale);
      ctx.fillStyle = `rgba(239,71,111,${(0.08 + pulse * 0.1).toFixed(2)})`; ctx.strokeStyle = `rgba(239,71,111,${(0.45 + pulse * 0.45).toFixed(2)})`;
      ctx.lineWidth = 2; ctx.beginPath(); ctx.arc(sx, sy, r + pulse * 5, 0, Math.PI * 2); ctx.fill(); ctx.stroke();
      ctx.fillStyle = '#ff9bb2'; ctx.font = '700 10px sans-serif'; ctx.textAlign = 'center'; ctx.fillText(z.label, sx, sy - r - 6);
    }
    drawDots(ctx, frame.zombies, '#ef476f', 3.2, toS);
  }
  if (!frame) return;
  ctx.fillStyle = '#4ea8de'; for (const v of (frame.cars || frame.vehicles || [])) { const [sx, sy] = toS(v.x, v.z); ctx.fillRect(sx - 3.5, sy - 2.5, 7, 5); }
  drawDots(ctx, frame.pedestrians, 'rgba(82,183,136,0.75)', 2.4, toS);
}
function drawMissionStar(ctx, mis, pulse, toS) {
  const [mx, my] = toS(mis.x, mis.z), rOut = 8.5 + pulse * 2;
  ctx.fillStyle = '#ffb703'; ctx.strokeStyle = '#1b1304'; ctx.lineWidth = 1.6; ctx.beginPath();
  for (let i = 0; i < 10; i++) { const a = -Math.PI * 0.5 + (i * Math.PI) / 5, r = i % 2 === 0 ? rOut : 4; ctx[i ? 'lineTo' : 'moveTo'](mx + Math.cos(a) * r, my + Math.sin(a) * r); }
  ctx.closePath(); ctx.fill(); ctx.stroke();
  ctx.fillStyle = '#ffe08a'; ctx.font = '700 10px sans-serif'; ctx.textAlign = 'center'; ctx.fillText(mis.label, mx, my - 13);
}
function drawMarkersAndHud(ctx, frame, pose, mis, wp, hover, zoom, pulse, toS) {
  drawMissionStar(ctx, mis, pulse, toS);
  const [px, py] = toS(pose.x, pose.z);
  if (wp) {
    const [wx, wy] = toS(wp.x, wp.z), dist = Math.round(Math.hypot(wp.x - pose.x, wp.z - pose.z));
    ctx.save(); ctx.strokeStyle = '#ffd166'; ctx.lineWidth = 2; ctx.setLineDash([7, 5]); ctx.beginPath(); ctx.moveTo(px, py); ctx.lineTo(wx, wy); ctx.stroke(); ctx.restore();
    ctx.fillStyle = '#ffd166'; ctx.strokeStyle = '#161105'; ctx.lineWidth = 2; ctx.beginPath(); ctx.arc(wx, wy, 7, 0, Math.PI * 2); ctx.fill(); ctx.stroke();
    ctx.fillStyle = '#fff3c4'; ctx.font = '800 11px sans-serif'; ctx.textAlign = 'center'; ctx.fillText(`${wp.label} · ${dist}m`, wx, wy - 12);
  }
  (frame && frame.squad || []).forEach((m, i) => {
    const [sx, sy] = toS(m.x, m.z);
    ctx.fillStyle = '#f2b938'; ctx.strokeStyle = '#15120b'; ctx.lineWidth = 1.8; ctx.beginPath(); ctx.arc(sx, sy, 8, 0, Math.PI * 2); ctx.fill(); ctx.stroke();
    ctx.fillStyle = '#14110a'; ctx.font = '800 10px sans-serif'; ctx.textAlign = 'center'; ctx.fillText(String(i + 1), sx, sy + 3.5);
  });
  ctx.save(); ctx.translate(px, py); ctx.rotate(pose.yaw); ctx.fillStyle = '#fff'; ctx.strokeStyle = '#0e1116'; ctx.lineWidth = 2;
  ctx.beginPath(); ctx.moveTo(0, -10); ctx.lineTo(7, 8); ctx.lineTo(0, 4); ctx.lineTo(-7, 8); ctx.closePath(); ctx.fill(); ctx.stroke(); ctx.restore();
  ctx.fillStyle = 'rgba(11,13,17,0.8)'; ctx.fillRect(10, MAP_H - 28, 390, 20); ctx.fillStyle = '#e8dcc0'; ctx.font = '600 11px monospace'; ctx.textAlign = 'left';
  const hv = hover ? `CURSOR (${Math.round(hover.x)}, ${Math.round(hover.z)}) · ${Math.round(Math.hypot(hover.x - pose.x, hover.z - pose.z))}m` : 'HOVER MAP FOR COORDS';
  ctx.fillText(`${hv} · ZOOM ${Math.round(zoom * 100)}%`, 16, MAP_H - 14);
}
function buildLegendStrip() {
  const row = el('div', 'uh-inv-ctrl'), left = el('div', 'uh-inv-ctrl'); row.style.cssText = 'justify-content:space-between;font-size:11px';
  for (const [col, name] of LEGEND_ITEMS) {
    const chip = el('span', 'uh-btile-sub'), dot = el('span'); chip.style.cssText = 'display:inline-flex;align-items:center;gap:4px';
    dot.style.cssText = `width:9px;height:9px;border-radius:2px;background:${col};border:1px solid rgba(255,255,255,0.45)`;
    chip.append(dot, el('span', null, name)); left.appendChild(chip);
  }
  row.append(left, el('span', 'uh-btile-sub', 'Wheel: Zoom · Drag: Pan · Right-Click: Gold Waypoint')); return row;
}

export function createUnityMapController(THREE, vp, st) {
  const fogGrid = new Uint8Array(FOG_CELLS), fogCv = document.createElement('canvas'); fogCv.width = FOG_N; fogCv.height = FOG_N;
  const fogCtx = fogCv.getContext('2d'), fogImg = fogCtx.createImageData(FOG_N, FOG_N), beacon = createBeacon3D(THREE);
  const view = { zoom: 1, panX: 0, panZ: 0, mode: 'move', fog: true, pois: true, roads: true, hostiles: true };
  let bounds = resolveWorldBounds(vp), terrainCv = null, roadLinks = [], lastSeed = null, lastTerrainRef = null;
  let fogDirty = true, exploredCells = 0, animT = 0, waypoint = null, lastFrame = null, lastState = null, hover = null, activePanel = null;

  const getExploredPct = () => Number(((exploredCells / FOG_CELLS) * 100).toFixed(1));
  const fogIdx = (wx, wz) => ({ ix: Math.floor(clamp((wx - bounds.minX) / (bounds.maxX - bounds.minX || 1), 0, 0.9999) * FOG_N), iz: Math.floor(clamp((wz - bounds.minZ) / (bounds.maxZ - bounds.minZ || 1), 0, 0.9999) * FOG_N) });
  const isRevealed = (wx, wz) => { const { ix, iz } = fogIdx(wx, wz); return fogGrid[iz * FOG_N + ix] >= 128; };
  function syncWorld() {
    const w = vp && vp.world, seed = (w && w.seedId) || null, terr = (w && w.terrain) || null;
    if (seed !== lastSeed) { lastSeed = seed; fogGrid.fill(0); exploredCells = 0; fogDirty = true; terrainCv = null; roadLinks = []; }
    if (terr !== lastTerrainRef || !terrainCv) { lastTerrainRef = terr; bounds = resolveWorldBounds(vp); terrainCv = buildTerrainCanvas(terr, bounds); roadLinks = buildArterialLinks(w && w.manifest && w.manifest.sites); fogDirty = true; }
    if (beacon && vp && vp.worldGroup && beacon.group.parent !== vp.worldGroup) vp.worldGroup.add(beacon.group);
  }
  function revealAround(wx, wz, radius) {
    syncWorld();
    const sx = bounds.maxX - bounds.minX || 1, sz = bounds.maxZ - bounds.minZ || 1, c = fogIdx(wx, wz);
    const rx = Math.ceil((radius / sx) * FOG_N) + 1, rz = Math.ceil((radius / sz) * FOG_N) + 1, inner = radius * 0.72, feather = Math.max(1, radius - inner);
    for (let iz = clamp(c.iz - rz, 0, FOG_N - 1); iz <= clamp(c.iz + rz, 0, FOG_N - 1); iz++) {
      const dz = bounds.minZ + ((iz + 0.5) / FOG_N) * sz - wz;
      for (let ix = clamp(c.ix - rx, 0, FOG_N - 1); ix <= clamp(c.ix + rx, 0, FOG_N - 1); ix++) {
        const d = Math.hypot(bounds.minX + ((ix + 0.5) / FOG_N) * sx - wx, dz); if (d > radius) continue;
        const v = d <= inner ? 255 : Math.round(255 * (1 - (d - inner) / feather)), k = iz * FOG_N + ix;
        if (v > fogGrid[k]) { if (fogGrid[k] < 128 && v >= 128) exploredCells++; fogGrid[k] = v; fogDirty = true; }
      }
    }
  }
  function syncFogCanvas() {
    if (!fogDirty) return;
    const px = fogImg.data;
    for (let iz = 0; iz < FOG_N; iz++) {
      const py = FOG_N - 1 - iz;
      for (let ix = 0; ix < FOG_N; ix++) { const o = (py * FOG_N + ix) * 4; px[o] = 14; px[o + 1] = 12; px[o + 2] = 15; px[o + 3] = Math.round(224 * (1 - fogGrid[iz * FOG_N + ix] / 255)); }
    }
    fogCtx.putImageData(fogImg, 0, 0); fogDirty = false;
  }
  function syncBeaconPos() {
    if (!beacon) return; if (!waypoint) { beacon.group.visible = false; return; }
    syncWorld(); waypoint.y = sampleTerrainY(vp && vp.world && vp.world.terrain, waypoint.x, waypoint.z);
    beacon.group.position.set(waypoint.x, waypoint.y, waypoint.z); beacon.group.visible = true;
  }
  function setWaypoint(wx, wz, label) {
    const x = Number(wx) || 0, z = Number(wz) || 0;
    waypoint = { x, z, y: sampleTerrainY(vp && vp.world && vp.world.terrain, x, z), label: label || 'WAYPOINT' };
    syncBeaconPos(); drawActiveMap(); return waypoint;
  }
  function clearWaypoint() { waypoint = null; if (beacon) beacon.group.visible = false; drawActiveMap(); }
  function drawActiveMap() {
    if (!activePanel || !activePanel.canvas.isConnected) return;
    syncWorld(); syncFogCanvas();
    const ctx = activePanel.canvas.getContext('2d'), pose = getPlayerPose(lastFrame, vp), scale = (MAP_H / BASE_SPAN_V) * view.zoom;
    const cx = pose.x + view.panX, cz = pose.z + view.panZ, toS = (wx, wz) => [MAP_W * 0.5 + (wx - cx) * scale, MAP_H * 0.5 - (wz - cz) * scale];
    const sites = (vp && vp.world && vp.world.manifest && vp.world.manifest.sites) || [], ms = sites.find(s => !isRevealed(s.x, s.z)) || sites[0];
    const mis = ms ? { x: ms.x, z: ms.z, label: `OBJ: ${ms.name || ms.kind || 'SECTOR'}` } : { x: pose.x + 210, z: pose.z + 140, label: 'OBJ: RECON SECTOR' };
    activePanel.title.textContent = `SECTOR WORLD MAP · PLAYER (${Math.round(pose.x)}, ${Math.round(pose.z)})`;
    activePanel.exp.textContent = `EXPLORED: ${Math.round(getExploredPct())}%`;
    const [bx0, by0, bx1, by1] = drawBackdrop(ctx, terrainCv, bounds, cx, cz, scale, view.zoom, toS);
    if (view.roads) drawRoadsAndSites(ctx, sites, roadLinks, lastFrame, scale, toS);
    if (view.fog) {
      ctx.drawImage(fogCv, bx0, by0, bx1 - bx0, by1 - by0); ctx.fillStyle = 'rgba(14,12,15,0.9)';
      if (bx0 > 0) ctx.fillRect(0, 0, bx0, MAP_H); if (bx1 < MAP_W) ctx.fillRect(bx1, 0, MAP_W - bx1, MAP_H);
      if (by0 > 0) ctx.fillRect(bx0, 0, bx1 - bx0, by0); if (by1 < MAP_H) ctx.fillRect(bx0, by1, bx1 - bx0, MAP_H - by1);
    }
    if (view.pois) drawPois(ctx, sites, view.fog, isRevealed, toS);
    const pulse = 0.5 + 0.5 * Math.sin(animT * 4.2);
    drawEventsAndActors(ctx, lastFrame, lastState, st, pose, scale, pulse, view.hostiles, toS);
    drawMarkersAndHud(ctx, lastFrame, pose, mis, waypoint, hover, view.zoom, pulse, toS);
  }
  function bindCanvasEvents(canvas, pCtx) {
    const toW = ev => {
      const r = canvas.getBoundingClientRect(), p = getPlayerPose(lastFrame, vp), sc = (MAP_H / BASE_SPAN_V) * view.zoom;
      return { x: p.x + view.panX + (((ev.clientX - r.left) / (r.width || 1)) * MAP_W - MAP_W * 0.5) / sc, z: p.z + view.panZ - (((ev.clientY - r.top) / (r.height || 1)) * MAP_H - MAP_H * 0.5) / sc };
    };
    let drag = null;
    canvas.addEventListener('mousedown', ev => { if (ev.button === 0) drag = { x: ev.clientX, y: ev.clientY, px: view.panX, pz: view.panZ, moved: false }; });
    canvas.addEventListener('mousemove', ev => {
      hover = toW(ev);
      if (drag) {
        const dx = ev.clientX - drag.x, dy = ev.clientY - drag.y, r = canvas.getBoundingClientRect(), sc = (MAP_H / BASE_SPAN_V) * view.zoom;
        if (Math.hypot(dx, dy) > 5) drag.moved = true;
        view.panX = drag.px - ((dx / (r.width || 1)) * MAP_W) / sc; view.panZ = drag.pz + ((dy / (r.height || 1)) * MAP_H) / sc;
      }
      drawActiveMap();
    });
    canvas.addEventListener('mouseup', ev => {
      if (ev.button !== 0 || !drag) return;
      const moved = drag.moved; drag = null; if (moved) return;
      const w = toW(ev); if (view.mode === 'waypoint') setWaypoint(w.x, w.z, 'WAYPOINT'); else if (pCtx && pCtx.onMapClick) pCtx.onMapClick(w.x, w.z);
    });
    canvas.addEventListener('mouseleave', () => { drag = null; hover = null; drawActiveMap(); });
    canvas.addEventListener('contextmenu', ev => { ev.preventDefault(); const w = toW(ev); setWaypoint(w.x, w.z, 'WAYPOINT'); });
    canvas.addEventListener('wheel', ev => { ev.preventDefault(); view.zoom = clamp(view.zoom * (ev.deltaY > 0 ? 0.86 : 1.16), 0.4, 4); drawActiveMap(); }, { passive: false });
  }
  function renderMapTab(host, pCtx) {
    lastFrame = (pCtx && pCtx.frame) || lastFrame; lastState = (pCtx && pCtx.state) || lastState;
    if (exploredCells === 0 && lastFrame) { const p = getPlayerPose(lastFrame, vp); revealAround(p.x, p.z, PLAYER_R); for (const m of (lastFrame.squad || [])) revealAround(m.x, m.z, SQUAD_R); }
    const wrap = el('div', 'uh-surface'), bar = el('div', 'uh-inv-ctrl'); wrap.style.cssText = 'flex:1 1 auto;display:flex;flex-direction:column;gap:6px';
    const title = el('strong', null, 'SECTOR WORLD MAP'), exp = el('span', 'uh-stat-val', `EXPLORED: ${Math.round(getExploredPct())}%`);
    const mkBtn = (txt, fn, active) => { const b = el('button', active ? 'uh-btn active' : 'uh-btn', txt); b.type = 'button'; b.addEventListener('click', fn); return b; };
    const modeLbl = () => (view.mode === 'move' ? 'LEFT-CLICK: MOVE SQUAD' : 'LEFT-CLICK: PLACE WAYPOINT');
    const modeBtn = mkBtn(modeLbl(), () => { view.mode = view.mode === 'move' ? 'waypoint' : 'move'; modeBtn.textContent = modeLbl(); modeBtn.classList.toggle('gold', view.mode === 'waypoint'); });
    modeBtn.classList.toggle('gold', view.mode === 'waypoint');
    bar.append(title, exp, mkBtn('-', () => { view.zoom = clamp(view.zoom * 0.78, 0.4, 4); drawActiveMap(); }), mkBtn('+', () => { view.zoom = clamp(view.zoom * 1.28, 0.4, 4); drawActiveMap(); }), mkBtn('100%', () => { view.zoom = 1; view.panX = 0; view.panZ = 0; drawActiveMap(); }), mkBtn('CENTER PLAYER', () => { view.panX = 0; view.panZ = 0; drawActiveMap(); }), mkBtn('CLEAR WAYPOINT', () => clearWaypoint()), modeBtn);
    for (const [k, l] of LAYER_TOGGLES) { const b = mkBtn(l, () => { view[k] = !view[k]; b.classList.toggle('active', view[k]); drawActiveMap(); }, view[k]); bar.appendChild(b); }
    const canvas = el('canvas'); canvas.width = MAP_W; canvas.height = MAP_H;
    canvas.style.cssText = 'width:100%;flex:1 1 auto;cursor:crosshair;border:1px solid rgba(242,185,56,0.35);background:#0c0b0e';
    bindCanvasEvents(canvas, pCtx); activePanel = { canvas, title, exp };
    wrap.append(bar, canvas, buildLegendStrip()); host.appendChild(wrap); drawActiveMap();
  }
  function tick(dt, frame) {
    animT += Math.min(0.1, Math.max(0, Number(dt) || 0.016)); if (frame) lastFrame = frame; syncWorld();
    if (frame) { const p = getPlayerPose(frame, vp); revealAround(p.x, p.z, PLAYER_R); for (const m of (frame.squad || [])) revealAround(m.x, m.z, SQUAD_R); }
    if (beacon && waypoint) {
      syncBeaconPos(); const s = 1 + 0.35 * Math.sin(animT * 3.8);
      beacon.ring.scale.set(s, s, 1); beacon.ringMat.opacity = 0.45 + 0.35 * Math.cos(animT * 3.8);
      beacon.beamMat.opacity = 0.22 + 0.1 * Math.sin(animT * 2.4); beacon.pin.rotation.y = animT * 1.9; beacon.pin.position.y = 5.4 + 0.85 * Math.sin(animT * 3.1);
    }
    drawActiveMap();
  }
  function getStats() {
    const sites = (vp && vp.world && vp.world.manifest && vp.world.manifest.sites) || [];
    return { exploredPct: getExploredPct(), exploredCells, totalCells: FOG_CELLS, discoveredPois: sites.filter(s => isRevealed(s.x, s.z)).length, totalPois: sites.length, hasWaypoint: Boolean(waypoint), waypoint: waypoint ? { ...waypoint } : null, zoom: view.zoom, mode: view.mode, layers: { fog: view.fog, pois: view.pois, roads: view.roads, hostiles: view.hostiles } };
  }
  function dispose() {
    activePanel = null; waypoint = null; if (!beacon) return;
    if (beacon.group.parent) beacon.group.parent.remove(beacon.group);
    beacon.geos.forEach(g => g.dispose()); beacon.mats.forEach(m => m.dispose());
  }
  function exportState() {
    const runs = [];
    for (let i = 0; i < FOG_CELLS; ) {
      if (fogGrid[i] < 128) { i++; continue; }
      let j = i; while (j < FOG_CELLS && fogGrid[j] >= 128) j++;
      runs.push([i, j - i]); i = j;
    }
    return { runs, waypoint: waypoint ? { x: waypoint.x, z: waypoint.z, label: waypoint.label } : null };
  }
  function importState(data) {
    if (!data || typeof data !== 'object') return;
    if (Array.isArray(data.runs)) {
      fogGrid.fill(0); exploredCells = 0;
      for (const [s, len] of data.runs) {
        for (let k = s; k < Math.min(FOG_CELLS, s + len); k++) { fogGrid[k] = 255; exploredCells++; }
      }
      fogDirty = true;
    }
    if (data.waypoint) setWaypoint(data.waypoint.x, data.waypoint.z, data.waypoint.label);
  }
  return { tick, setWaypoint, clearWaypoint, getWaypoint: () => (waypoint ? { ...waypoint } : null), getExploredPct, revealAround, renderMapTab, exportState, importState, getStats, dispose };
}
