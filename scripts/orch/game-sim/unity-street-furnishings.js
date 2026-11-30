/* unity-street-furnishings.js - Batched urban street-craft layer: boulevard shade trees,
   arterial traffic-signal cantilever poles, local STOP signs & street blades, cobra-head
   streetlamps, fire hydrants, suburban mailboxes, bus-stop shelters & pocket-park plazas. */
import {
  clamp, hash01, createFurnishingMaterials, emitStreetTree, emitTrafficSignal, emitStopSign, emitStreetLamp, emitFireHydrant, emitMailbox, emitBusShelter, emitParkDressing, hitsBaseObstacle, registerBaseListener, getLotRegistry, registerLotListener, pointInDrivewayCorridor, pointInCarParkBounds, publishRoadSegments, createRoadHeightSampler, createTerrainSurfaceSampler, extendParkPathToSidewalk, isParkRoadConnectionSafe, publishPocketParks, isJunctionBackedByRoadMesh, isJunctionSignSpotValid
} from './unity-street-furnishings-geo.js';
import { createRoadEdgeSampler } from './unity-realistic-lots-apron-math.js';
import { populateSharedNeighborhoodGreens } from './unity-street-greenspace.js';
import { populateMountainBackslopes } from './unity-street-mountain-verge.js';
import { traceParkToCarParkPath } from './unity-street-park-paths.js';
import { publishParkEntryCutsFromParks } from './unity-realistic-lots-park-entry.js';
const STREAM_RADIUS = 300, REBUILD_MOVE_DIST = 75, CELL = 28, POLE_ROAD_PAD = 2.4, TREE_ROAD_PAD = 2.95;
const BUCKET_KEYS = ['metal', 'wood', 'foliage', 'stone'];
const DIST_HEX = [0xc2ac91, 0xd2a46c, 0x909ea8, 0xb693d6, 0x8bb6d0];
const RIBBON_CLS_HEX = [0x232831, 0x2c333f, 0x373f4b, 0x434b58];
const isMajorRoad = (cls, hw) => cls !== 0 && (cls === 1 || cls === 2 || hw >= 3.8);

const mkBldg = (x, y, z, w, d, h, yaw, dist) => (Number.isFinite(x) && Number.isFinite(z) && w >= 1.5 && d >= 1.5 && h >= 1.2
  ? { x, y: Number(y) || 0, z, w: clamp(w, 2, 90), d: clamp(d, 2, 90), h, yaw: Number(yaw) || 0, district: Math.max(0, Math.round(Number(dist) || 0)) } : null);

function classifyDistrict(palette, r, g, b) {
  let best = 0, bestD = Infinity;
  for (let i = 0; i < palette.length; i++) {
    const c = palette[i], d = (c.r - r) ** 2 + (c.g - g) ** 2 + (c.b - b) ** 2;
    if (d < bestD) { bestD = d; best = i; }
  }
  return best;
}

function extractBuildings(vp, extra, palette, cache) {
  const w = vp?.world, out = [];
  const pushMeta = src => { for (const b of src) { const it = b && mkBldg(b.x, b.y, b.z, Number(b.w ?? b.width) || 8, Number(b.d ?? b.depth) || 8, Number(b.h ?? b.height) || 4.5, b.yaw, b.district ?? b.districtId); if (it) out.push(it); } };
  if (Array.isArray(w?.buildingMeta) && w.buildingMeta.length) { pushMeta(w.buildingMeta); return out; }
  const raw = w?.buildingsRaw, rArr = raw instanceof Float32Array ? raw : raw?.rawData;
  if (rArr && rArr.length) {
    const st = Math.max(8, Number(raw?.stride || w?.buildingsStride) || 10), cnt = Math.min(Math.floor(rArr.length / st), Number(raw?.count) || Math.floor(rArr.length / st));
    for (let i = 0; i < cnt; i++) { const o = i * st, it = mkBldg(rArr[o], rArr[o + 1], rArr[o + 2], rArr[o + 3], rArr[o + 4], rArr[o + 5], rArr[o + 6], Math.abs(Math.round(rArr[o + 7] || 0)) % 5); if (it) out.push(it); }
    return out;
  }
  const mesh = w?.buildingsMesh, arr = mesh?.instanceMatrix?.array, cnt = mesh?.count || 0;
  if (arr && cnt) {
    if (cache.mesh === mesh && cache.count === cnt) return cache.items;
    const col = mesh.instanceColor?.array;
    for (let i = 0; i < cnt; i++) {
      const o = i * 16, bw = Math.hypot(arr[o], arr[o + 1], arr[o + 2]), bh = Math.hypot(arr[o + 4], arr[o + 5], arr[o + 6]), bd = Math.hypot(arr[o + 8], arr[o + 9], arr[o + 10]);
      const it = mkBldg(arr[o + 12], arr[o + 13] - bh * 0.5, arr[o + 14], bw, bd, bh, Math.atan2(arr[o + 8], arr[o + 10]), col ? classifyDistrict(palette, col[i * 3], col[i * 3 + 1], col[i * 3 + 2]) : 0);
      if (it) out.push(it);
    }
    cache.mesh = mesh; cache.count = cnt; cache.items = out; return out;
  }
  const near = extra?.st?.lastFrame?.nearbyBuildings || w?.nearbyBuildings;
  if (Array.isArray(near)) pushMeta(near);
  return out;
}

function inferRibbonClass(ch, hw) {
  if (Number.isFinite(ch?.userData?.roadClass)) return clamp(Math.round(ch.userData.roadClass), 0, 3);
  const nm = String(ch?.name || '').toLowerCase();
  if (nm.includes('highway')) return 0;
  if (nm.includes('arterial')) return 1;
  if (nm.includes('collector')) return 2;
  if (nm.includes('local')) return 3;
  const idx = RIBBON_CLS_HEX.indexOf(ch?.material?.color?.getHex?.());
  return idx >= 0 ? idx : (hw >= 6.5 ? 0 : hw >= 4.4 ? 1 : hw >= 3.4 ? 2 : 3);
}

function extractRoadSegments(vp) {
  const ud = vp?.world?.roadsGroup?.userData?.roadSegments;
  if (ud && ud.length >= 6) return ud instanceof Float32Array ? ud : Float32Array.from(ud);
  const out = [], children = vp?.world?.roadsGroup?.children;
  if (children) {
    for (const ch of children) {
      const pos = ch?.geometry?.attributes?.position?.array;
      if (!pos || pos.length < 6) continue;
      if (ch.isMesh && pos.length >= 18) {
        for (let k = 0; k + 17 < pos.length; k += 18) {
          const ax = (pos[k] + pos[k + 3]) * 0.5, az = (pos[k + 2] + pos[k + 5]) * 0.5;
          const bx = (pos[k + 6] + pos[k + 15]) * 0.5, bz = (pos[k + 8] + pos[k + 17]) * 0.5;
          const hw = Math.hypot(pos[k + 3] - pos[k], pos[k + 5] - pos[k + 2]) * 0.5;
          if (Math.hypot(bx - ax, bz - az) >= 0.4 && hw >= 1 && hw <= 22) out.push(ax, az, bx, bz, hw, inferRibbonClass(ch, hw));
        }
      } else if (ch.isLineSegments && !out.length) {
        const cls = inferRibbonClass(ch, 3.5), hw = [7.0, 5.0, 3.9, 3.3][cls];
        for (let k = 0; k + 5 < pos.length; k += 6) out.push(pos[k], pos[k + 2], pos[k + 3], pos[k + 5], hw, cls);
      }
    }
  }
  const rs = vp?.world?.roadSamples;
  if (!out.length && rs && rs.length >= 4) {
    for (let k = 0; k + 3 < rs.length; k += 4) {
      const x = rs[k], z = rs[k + 2], s = Math.sin(rs[k + 3]) * 4, c = Math.cos(rs[k + 3]) * 4;
      out.push(x - s, z - c, x + s, z + c, 3.4, 3);
    }
  }
  return new Float32Array(out);
}

function buildSpatialIndex(segs, buildings, fx, fz, rad) {
  const segGrid = new Map(), bldgGrid = new Map(), nearSegs = [], nearBldgs = [];
  const addBox = (map, x0, x1, z0, z1, idx) => {
    for (let gx = Math.floor(x0 / CELL); gx <= Math.floor(x1 / CELL); gx++) {
      for (let gz = Math.floor(z0 / CELL); gz <= Math.floor(z1 / CELL); gz++) {
        const k = `${gx},${gz}`, a = map.get(k); if (a) a.push(idx); else map.set(k, [idx]);
      }
    }
  };
  for (let i = 0; i + 5 < segs.length; i += 6) {
    const ax = segs[i], az = segs[i + 1], bx = segs[i + 2], bz = segs[i + 3], hw = segs[i + 4], cls = Math.round(segs[i + 5]);
    const len = Math.hypot(bx - ax, bz - az);
    if (len < 0.4 || Math.abs((ax + bx) * 0.5 - fx) > rad + 85 || Math.abs((az + bz) * 0.5 - fz) > rad + 85) continue;
    const idx = nearSegs.length;
    nearSegs.push({ ax, az, bx, bz, hw, cls, len, ux: (bx - ax) / len, uz: (bz - az) / len });
    addBox(segGrid, Math.min(ax, bx) - hw - 4.5, Math.max(ax, bx) + hw + 4.5, Math.min(az, bz) - hw - 4.5, Math.max(az, bz) + hw + 4.5, idx);
  }
  for (const b of buildings) {
    if (Math.abs(b.x - fx) > rad + 45 || Math.abs(b.z - fz) > rad + 45) continue;
    const idx = nearBldgs.length, hr = Math.hypot(b.w, b.d) * 0.5 + 2;
    nearBldgs.push(b); addBox(bldgGrid, b.x - hr, b.x + hr, b.z - hr, b.z + hr, idx);
  }
  const segDist = (s, x, z) => {
    const dx = s.bx - s.ax, dz = s.bz - s.az, t = clamp(((x - s.ax) * dx + (z - s.az) * dz) / (s.len * s.len), 0, 1);
    const rx = s.ax + dx * t, rz = s.az + dz * t;
    return { dSq: (rx - x) ** 2 + (rz - z) ** 2, rx, rz };
  };
  const query = (map, x, z, r, fn) => {
    const rC = Math.ceil(r / CELL), cx = Math.floor(x / CELL), cz = Math.floor(z / CELL);
    for (let gx = cx - rC; gx <= cx + rC; gx++) for (let gz = cz - rC; gz <= cz + rC; gz++) {
      const list = map.get(`${gx},${gz}`); if (!list) continue;
      for (let i = 0; i < list.length; i++) if (fn(list[i])) return true;
    }
    return false;
  };
  const hitsRoad = (x, z, pad = 0.45) => query(segGrid, x, z, pad + 14, i => { const s = nearSegs[i], p = s.hw + pad; return segDist(s, x, z).dSq < p * p; });
  const hitsBldg = (x, z, pad = 1.0) => query(bldgGrid, x, z, pad + 16, i => {
    const b = nearBldgs[i], dx = x - b.x, dz = z - b.z, c = Math.cos(b.yaw), s = Math.sin(b.yaw);
    return Math.abs(dx * c - dz * s) < b.w * 0.5 + pad && Math.abs(dx * s + dz * c) < b.d * 0.5 + pad;
  });
  const nearestRoad = (x, z, maxDist, minCls = 0) => {
    let bestSq = maxDist * maxDist, best = null;
    query(segGrid, x, z, maxDist, i => {
      const s = nearSegs[i]; if (s.cls < minCls) return false;
      const r = segDist(s, x, z); if (r.dSq < bestSq) { bestSq = r.dSq; best = { seg: s, rx: r.rx, rz: r.rz, dist: Math.sqrt(r.dSq) }; }
      return false;
    });
    return best;
  };
  const collectRoadsWithin = (x, z, maxDist) => {
    const seen = new Set(), out = [], maxSq = maxDist * maxDist;
    query(segGrid, x, z, maxDist, i => {
      if (seen.has(i)) return false; seen.add(i);
      const s = nearSegs[i], r = segDist(s, x, z);
      if (r.dSq < maxSq) out.push({ seg: s, rx: r.rx, rz: r.rz, dist: Math.sqrt(r.dSq) });
      return false;
    });
    return out.sort((a, b) => a.dist - b.dist);
  };
  return { nearSegs, nearBldgs, hitsRoad, hitsBldg, nearestRoad, collectRoadsWithin };
}

function buildCarParkZones(rawCars, fx, fz, rad) {
  const near = [], boxes = [], lim2 = (rad + 60) ** 2;
  for (let i = 0; i < rawCars.length; i++) { const c = rawCars[i]; if (c && Number.isFinite(c.x) && Number.isFinite(c.z) && (c.x - fx) ** 2 + (c.z - fz) ** 2 <= lim2) near.push(c); }
  const vis = new Uint8Array(near.length);
  for (let i = 0; i < near.length; i++) {
    if (vis[i]) continue;
    const q = [i]; vis[i] = 1;
    let minX = near[i].x, maxX = minX, minZ = near[i].z, maxZ = minZ;
    for (let h = 0; h < q.length; h++) for (let j = 0; j < near.length; j++) {
      if (vis[j]) continue;
      const a = near[q[h]], b = near[j];
      if ((a.x - b.x) ** 2 + (a.z - b.z) ** 2 <= 400) {
        vis[j] = 1; q.push(j);
        if (b.x < minX) minX = b.x; if (b.x > maxX) maxX = b.x;
        if (b.z < minZ) minZ = b.z; if (b.z > maxZ) maxZ = b.z;
      }
    }
    if (q.length >= 3) boxes.push({ x0: minX - 4.5, x1: maxX + 4.5, z0: minZ - 4.5, z1: maxZ + 4.5 });
  }
  const inCarPark = (x, z, pad = 0) => boxes.some(b => x >= b.x0 - pad && x <= b.x1 + pad && z >= b.z0 - pad && z <= b.z1 + pad);
  const nearParkedCar = (x, z, minD = 3.6) => { const m2 = minD * minD; for (let i = 0; i < near.length; i++) if ((near[i].x - x) ** 2 + (near[i].z - z) ** 2 < m2) return true; return false; };
  return { boxes, near, inCarPark, nearParkedCar };
}

function detectJunctions(segs) {
  const clusters = [], cellMap = new Map();
  const addEnd = (x, z, ux, uz, hw, cls, segLen) => {
    if (segLen < 2.0) return;
    const gx = Math.floor(x / 5), gz = Math.floor(z / 5);
    let found = null, bestD = 20.25;
    for (let ix = gx - 1; ix <= gx + 1; ix++) for (let iz = gz - 1; iz <= gz + 1; iz++) {
      const list = cellMap.get(`${ix},${iz}`); if (!list) continue;
      for (const id of list) { const cl = clusters[id], d2 = (cl.x - x) ** 2 + (cl.z - z) ** 2; if (d2 < bestD) { bestD = d2; found = cl; } }
    }
    if (!found) {
      found = { x, z, sx: x, sz: z, n: 1, arms: [] };
      const idx = clusters.length, key = `${gx},${gz}`, a = cellMap.get(key);
      clusters.push(found); if (a) a.push(idx); else cellMap.set(key, [idx]);
    } else { found.sx += x; found.sz += z; found.n++; found.x = found.sx / found.n; found.z = found.sz / found.n; }
    for (const a of found.arms) if (a.ux * ux + a.uz * uz > 0.90) { if (cls < a.cls) a.cls = cls; if (hw > a.hw) a.hw = hw; return; }
    found.arms.push({ ux, uz, hw, cls, ang: Math.atan2(uz, ux) });
  };
  for (const s of segs) { addEnd(s.ax, s.az, s.ux, s.uz, s.hw, s.cls, s.len); addEnd(s.bx, s.bz, -s.ux, -s.uz, s.hw, s.cls, s.len); }
  const junctions = [], blockers = [];
  for (const cl of clusters) {
    if (cl.arms.length >= 3) {
      cl.arms.sort((a, b) => a.ang - b.ang);
      cl.hasArterial = cl.arms.some(a => isMajorRoad(a.cls, a.hw)); cl.hasHighway = cl.arms.some(a => a.cls === 0);
      junctions.push(cl); blockers.push(cl);
    } else if (cl.arms.length === 1 || (cl.arms.length === 2 && cl.arms[0].ux * cl.arms[1].ux + cl.arms[0].uz * cl.arms[1].uz > -0.75)) blockers.push(cl);
  }
  return { junctions, blockers };
}

function cornerPoint(j, iA, margin) {
  const a = j.arms[iA], b = j.arms[(iA + 1) % j.arms.length];
  let dAng = b.ang - a.ang; if (dAng <= 0) dAng += Math.PI * 2;
  if (dAng < 0.72 || dAng > 2.65) return null;
  const mid = a.ang + dAng * 0.5, mh = Math.max(a.hw, b.hw);
  const dist = clamp((mh + margin) / Math.max(0.45, Math.sin(dAng * 0.5)), mh + 2.6, mh + 9.0);
  return { x: j.x + Math.cos(mid) * dist, z: j.z + Math.sin(mid) * dist, bx: Math.cos(mid), bz: Math.sin(mid), a, b };
}

function buildChains(segs, junctions) {
  const used = new Uint8Array(segs.length), endMap = new Map(), chains = [];
  const reg = (x, z, idx) => { const k = `${Math.round(x * 0.5)},${Math.round(z * 0.5)}`, a = endMap.get(k); if (a) a.push(idx); else endMap.set(k, [idx]); };
  for (let i = 0; i < segs.length; i++) { reg(segs[i].ax, segs[i].az, i); reg(segs[i].bx, segs[i].bz, i); }
  const atJunc = (x, z) => junctions.some(j => (j.x - x) ** 2 + (j.z - z) ** 2 < 24);
  const findNext = (x, z, ux, uz, cls) => {
    if (atJunc(x, z)) return null;
    const gx = Math.round(x * 0.5), gz = Math.round(z * 0.5);
    let best = -1, bestDot = 0.86, flip = false;
    for (let ix = gx - 1; ix <= gx + 1; ix++) for (let iz = gz - 1; iz <= gz + 1; iz++) {
      const list = endMap.get(`${ix},${iz}`); if (!list) continue;
      for (const j of list) {
        if (used[j] || segs[j].cls !== cls) continue;
        const s = segs[j];
        if ((s.ax - x) ** 2 + (s.az - z) ** 2 < 2.25) { const d = s.ux * ux + s.uz * uz; if (d > bestDot) { bestDot = d; best = j; flip = false; } }
        else if ((s.bx - x) ** 2 + (s.bz - z) ** 2 < 2.25) { const d = -s.ux * ux - s.uz * uz; if (d > bestDot) { bestDot = d; best = j; flip = true; } }
      }
    }
    return best >= 0 ? { idx: best, flip } : null;
  };
  for (let i = 0; i < segs.length; i++) {
    if (used[i] || segs[i].cls === 0) continue;
    used[i] = 1;
    const s0 = segs[i], pts = [[s0.ax, s0.az], [s0.bx, s0.bz]];
    let ux = s0.ux, uz = s0.uz, len = s0.len, hwSum = s0.hw * s0.len;
    for (let step = 0; step < 24; step++) {
      const end = pts[pts.length - 1], nx = findNext(end[0], end[1], ux, uz, s0.cls);
      if (!nx) break;
      used[nx.idx] = 1; const ns = segs[nx.idx];
      pts.push(nx.flip ? [ns.ax, ns.az] : [ns.bx, ns.bz]);
      ux = nx.flip ? -ns.ux : ns.ux; uz = nx.flip ? -ns.uz : ns.uz; len += ns.len; hwSum += ns.hw * ns.len;
    }
    chains.push({ pts, cls: s0.cls, hw: hwSum / len, len });
  }
  return chains;
}

function sampleChain(pts, dist) {
  let acc = 0;
  for (let i = 0; i + 1 < pts.length; i++) {
    const ax = pts[i][0], az = pts[i][1], bx = pts[i + 1][0], bz = pts[i + 1][1], l = Math.hypot(bx - ax, bz - az);
    if (acc + l >= dist || i + 2 === pts.length) {
      const t = l > 1e-4 ? clamp((dist - acc) / l, 0, 1) : 0;
      return { x: ax + (bx - ax) * t, z: az + (bz - az) * t, ux: (bx - ax) / (l || 1), uz: (bz - az) / (l || 1) };
    }
    acc += l;
  }
  return null;
}

function readFocus(vp) {
  const t = vp?.controls?.target;
  if (t && Number.isFinite(t.x) && Number.isFinite(t.z)) return { x: t.x, z: t.z };
  const ps = vp?.playerState;
  if (ps && ps.active && Number.isFinite(ps.x) && Number.isFinite(ps.z)) return { x: ps.x, z: ps.z };
  const c = vp?.camera?.position || vp?.getPlayerPos?.();
  return c && Number.isFinite(c.x) && Number.isFinite(c.z) ? { x: c.x, z: c.z } : { x: 0, z: 0 };
}

export function traceParkPaths(px, pz, rds, sp, cars, corridors, cpBounds, ty, sea, roadYAt, roadSampler = null, pathHalf = 1.15, planterObbs = null) {
  const parkY = ty(px, pz), mkDir = (tx, tz) => { const l = Math.hypot(tx - px, tz - pz) || 1; return { ux: (tx - px) / l, uz: (tz - pz) / l }; };
  const trace = (ux, uz) => {
    let prevY = ty(px + ux * 5.5, pz + uz * 5.5), maxSlope = 0;
    for (let l = 6.5; l <= 54; l += 1.0) {
      const wx = px + ux * l, wz = pz + uz * l, wy = ty(wx, wz), stepSlope = Math.abs(wy - prevY);
      prevY = wy; if (stepSlope > maxSlope) maxSlope = stepSlope;
      if (stepSlope > 0.24 || wy <= sea + 0.4 || sp.hitsBldg(wx, wz, 2.6) || cars.inCarPark(wx, wz, 1.5) || cars.nearParkedCar(wx, wz, 3.6) || pointInDrivewayCorridor(corridors, wx, wz, 1) || pointInCarParkBounds(cpBounds, wx, wz, 1.5)) return null;
      if (sp.hitsRoad(wx, wz, 1.35)) return (l >= 8.0 && isParkRoadConnectionSafe(parkY, ux, uz, l, wx, wz, maxSlope, sp.nearestRoad(wx, wz, 24, 0), ty, roadYAt)) ? extendParkPathToSidewalk(px, pz, ux, uz, l, sp.hitsRoad, roadSampler, pathHalf, ty) : null;
    }
    return null;
  };
  const primary = rds.find(r => isMajorRoad(r.seg.cls, r.seg.hw)) || rds[0], paths = [], d1 = mkDir(primary.rx, primary.rz), r1 = trace(d1.ux, d1.uz);
  if (r1) paths.push({ ux: d1.ux, uz: d1.uz, ...r1 });
  for (let i = 0; i < rds.length && paths.length < 2; i++) {
    const dc = mkDir(rds[i].rx, rds[i].rz);
    if (paths.length && Math.abs(paths[0].ux * dc.ux + paths[0].uz * dc.uz) >= 0.72) continue;
    const r2 = trace(dc.ux, dc.uz); if (r2) paths.push({ ux: dc.ux, uz: dc.uz, ...r2 });
  }
  if (paths.length === 1) { const p0 = paths[0]; for (const [ux, uz] of [[-p0.uz, p0.ux], [p0.uz, -p0.ux], [-p0.ux, -p0.uz]]) { const rx = trace(ux, uz); if (rx) { paths.push({ ux, uz, ...rx }); break; } } }
  const lotLink = traceParkToCarParkPath(px, pz, cpBounds, sp, corridors, ty, sea, paths, planterObbs, cars); if (lotLink) paths.push(lotLink);
  return paths;
}

export function populatePocketParks(buckets, sp, cars, ty, fx, fz, sea, r2, clearSpot, corridors, cpBounds, roadYAt, surfTy = ty, roadSampler = null, planterObbs = null) {
  const STEP = 44, MAX_PARKS = 14, MIN_SPACING_SQ = 140 * 140, cands = [];
  const g0x = Math.floor((fx - STREAM_RADIUS) / STEP), g1x = Math.ceil((fx + STREAM_RADIUS) / STEP);
  const g0z = Math.floor((fz - STREAM_RADIUS) / STEP), g1z = Math.ceil((fz + STREAM_RADIUS) / STEP);
  for (let gx = g0x; gx <= g1x; gx++) for (let gz = g0z; gz <= g1z; gz++) {
    const px = gx * STEP + 22 + (hash01(gx, gz) - 0.5) * 14, pz = gz * STEP + 22 + (hash01(gz + 9, gx - 4) - 0.5) * 14;
    if ((px - fx) ** 2 + (pz - fz) ** 2 > r2) continue;
    const y0 = ty(px, pz); if (y0 <= sea + 0.6) continue;
    const maxDy = Math.max(Math.abs(ty(px + 5, pz) - y0), Math.abs(ty(px - 5, pz) - y0), Math.abs(ty(px, pz + 5) - y0), Math.abs(ty(px, pz - 5) - y0));
    if (maxDy / 5 > 0.16 || sp.hitsBldg(px, pz, 13.5) || sp.hitsRoad(px, pz, 13.0) || cars.inCarPark(px, pz, 12) || cars.nearParkedCar(px, pz, 8) || pointInDrivewayCorridor(corridors, px, pz, 6) || pointInCarParkBounds(cpBounds, px, pz, 10)) continue;
    const rds = sp.collectRoadsWithin(px, pz, 56).filter(r => r.seg.cls >= 1);
    if (!rds.length || sp.nearBldgs.filter(b => (b.x - px) ** 2 + (b.z - pz) ** 2 <= 6400).length < 2) continue;
    const hasBlvd = rds.some(r => isMajorRoad(r.seg.cls, r.seg.hw));
    const isLarge = !sp.hitsBldg(px, pz, 24) && !sp.hitsRoad(px, pz, 16);
    cands.push({ px, pz, gx, gz, rds, isLarge, prio: (isLarge ? 2 : 0) + (hasBlvd ? 1 : 0) + hash01(gx * 17, gz * 31) * 0.5 });
  }
  cands.sort((a, b) => b.prio - a.prio);
  const placed = []; let pocketParks = 0, parkTrees = 0;
  for (let i = 0; i < cands.length && pocketParks < MAX_PARKS; i++) {
    const c = cands[i];
    if (placed.some(p => (p.px - c.px) ** 2 + (p.pz - c.pz) ** 2 < MIN_SPACING_SQ)) continue;
    const paths = traceParkPaths(c.px, c.pz, c.rds, sp, cars, corridors, cpBounds, ty, sea, roadYAt, roadSampler, c.isLarge ? 1.25 : 1.1, planterObbs);
    if (!paths.length) continue;
    parkTrees += emitParkDressing(buckets, { ...c, paths }, sp, cars, surfTy, clearSpot, corridors, cpBounds);
    placed.push({ px: c.px, pz: c.pz, rOut: c.isLarge ? 6.65 : 5.55, isLarge: c.isLarge, paths }); pocketParks++;
  }
  return { pocketParks, parkTrees, list: placed };
}

export function createUnityStreetFurnishings(THREE, vp, extra) {
  const rootGroup = new THREE.Group(); rootGroup.name = 'unity-street-furnishings-3d';
  const ensureAttached = () => { const s = vp?.scene; if (s && rootGroup.parent !== s) s.add(rootGroup); };
  ensureAttached();
  const { mats, textures } = createFurnishingMaterials(THREE), palette = DIST_HEX.map(h => new THREE.Color(h));
  const ty = (x, z) => { const y = extra?.terrainYAt?.(x, z); return Number.isFinite(y) ? y : 0; };
  const bldgCache = { mesh: null, count: -1, items: [] };
  let roadRef = null, roadSegsRef = null, lastRealRoadRef = null, roadSegs = new Float32Array(0), visible = true, builtOnce = false;
  let lastFx = NaN, lastFz = NaN, lastGen = -1, lastMeshRef = null, lastMetaRef = null, lastRawRef = null, lastBCount = 0, lastCarsRef = null, lastCarCount = 0, lastLotVer = -1, lastBaseVer = -1, lastBaseRef = null;
  let stats = { streetTrees: 0, trafficSignals: 0, stopSigns: 0, streetLamps: 0, hydrants: 0, mailboxes: 0, busStops: 0, pocketParks: 0, drawCalls: 0, tris: 0 };

  function rebuildNow(fxIn, fzIn) {
    ensureAttached();
    const foc = readFocus(vp), fx = Number.isFinite(Number(fxIn)) ? Number(fxIn) : foc.x, fz = Number.isFinite(Number(fzIn)) ? Number(fzIn) : foc.z;
    const w = vp?.world, rRef = w?.roadsGroup || w?.roadSamples || null, rsRef = w?.roadsGroup?.userData?.roadSegments || null;
    if (rRef !== roadRef || rsRef !== roadSegsRef) { roadRef = rRef; roadSegsRef = rsRef; roadSegs = extractRoadSegments(vp); publishRoadSegments(roadSegs, 6, w?.seedId || ''); }
    const buildings = extractBuildings(vp, extra, palette, bldgCache), sp = buildSpatialIndex(roadSegs, buildings, fx, fz, STREAM_RADIUS);
    if (typeof window !== 'undefined') window.__zomberaHitsBldg = (x, z, pad = 0.8) => sp.hitsBldg(x, z, pad);
    const carsRef = vp?.getParkedCars?.() || null, rawCars = Array.isArray(carsRef) ? carsRef : [];
    const cars = buildCarParkZones(rawCars, fx, fz, STREAM_RADIUS), lotReg = getLotRegistry();
    const corridors = lotReg?.drivewayCorridors || [], cpBounds = lotReg?.carParkBounds || [];
    const sea = Number.isFinite(w?.terrain?.seaLevel) ? w.terrain.seaLevel : -1e5;
    const { junctions, blockers } = detectJunctions(sp.nearSegs), chains = buildChains(sp.nearSegs, junctions);
    const buckets = {}; for (const k of BUCKET_KEYS) buckets[k] = { pos: [], uv: [], col: [] };
    const r2 = STREAM_RADIUS * STREAM_RADIUS, placedTrees = [], placedLamps = [], placedStops = [], placedBoxes = [], placedSignals = [];
    const nearAny = (arr, x, z, minD) => { const m2 = minD * minD; for (let i = 0; i < arr.length; i += 2) if ((arr[i] - x) ** 2 + (arr[i + 1] - z) ** 2 < m2) return true; return false; };
    const nearBlocker = (x, z, minD) => { const m2 = minD * minD; for (let i = 0; i < blockers.length; i++) if ((blockers[i].x - x) ** 2 + (blockers[i].z - z) ** 2 < m2) return true; return false; };
    const clearSpot = (x, z, rPad, bPad, dwPad = 0) => (x - fx) ** 2 + (z - fz) ** 2 <= r2 && ty(x, z) > sea + 0.35 && !sp.hitsRoad(x, z, rPad) && !sp.hitsBldg(x, z, bPad) && !cars.inCarPark(x, z, 0) && !cars.nearParkedCar(x, z, 3.6) && !pointInDrivewayCorridor(corridors, x, z, dwPad) && !pointInCarParkBounds(cpBounds, x, z, 0.5) && !hitsBaseObstacle(x, z, bPad >= 4 ? 1.4 : 0.6);
    const roadYAt = createRoadHeightSampler(vp, extra, fx, fz, STREAM_RADIUS);
    let streetTrees = 0, trafficSignals = 0, stopSigns = 0, streetLamps = 0, hydrants = 0, mailboxes = 0, busStops = 0;

    const pushBehindCurb = (j, c, bPad, minR2) => {
      let cx = c.x, cz = c.z;
      for (let s = 0; s < 3; s++) {
        if ((cx - j.x) ** 2 + (cz - j.z) ** 2 >= minR2 && clearSpot(cx, cz, POLE_ROAD_PAD, bPad)) return { x: cx, z: cz };
        cx += c.bx * 0.95; cz += c.bz * 0.95;
      }
      return ((cx - j.x) ** 2 + (cz - j.z) ** 2 >= minR2 && clearSpot(cx, cz, POLE_ROAD_PAD, bPad)) ? { x: cx, z: cz } : null;
    };

    for (let ji = 0; ji < junctions.length; ji++) {
      const j = junctions[ji]; if ((j.x - fx) ** 2 + (j.z - fz) ** 2 > r2 || j.hasHighway || !isJunctionBackedByRoadMesh(j, roadYAt)) continue;
      const allowSignal = j.hasArterial && !nearAny(placedSignals, j.x, j.z, 14);
      const maxArmHw = j.arms.reduce((m, a) => Math.max(m, a.hw), 3.5), minJuncR2 = (maxArmHw + POLE_ROAD_PAD) ** 2;
      const corners = [];
      for (let k = 0; k < j.arms.length; k++) { const c = cornerPoint(j, k, allowSignal ? 2.85 : 2.65); if (c) corners.push(c); }
      const picks = corners.length >= 4 ? [corners[0], corners[2]] : corners.slice(0, 2);
      for (let p = 0; p < picks.length; p++) {
        const pt = pushBehindCurb(j, picks[p], 0.95, minJuncR2);
        if (!pt || !isJunctionSignSpotValid(j, picks[p], pt, roadYAt, sp, ty)) continue;
        if (j.hasArterial) {
          if (!allowSignal || nearAny(placedSignals, pt.x, pt.z, 6.5)) continue;
          const arm = isMajorRoad(picks[p].a.cls, picks[p].a.hw) ? picks[p].a : picks[p].b;
          let ax = -arm.uz, az = arm.ux; if (ax * (j.x - pt.x) + az * (j.z - pt.z) < 0) { ax = -ax; az = -az; }
          emitTrafficSignal(buckets, pt.x, ty(pt.x, pt.z), pt.z, Math.atan2(ax, az), Math.atan2(arm.ux, arm.uz), p === 1);
          placedLamps.push(pt.x, pt.z); placedSignals.push(pt.x, pt.z); trafficSignals++;
        } else { emitStopSign(buckets, pt.x, ty(pt.x, pt.z), pt.z, Math.atan2(picks[p].a.ux, picks[p].a.uz)); stopSigns++; }
      }
      if (!j.hasArterial && (ji & 1) === 0 && corners.length >= 3) {
        const lp = pushBehindCurb(j, corners[1], 1.35, minJuncR2);
        if (lp && !nearAny(placedLamps, lp.x, lp.z, 18)) { emitStreetLamp(buckets, lp.x, ty(lp.x, lp.z), lp.z, Math.atan2(j.x - lp.x, j.z - lp.z)); placedLamps.push(lp.x, lp.z); streetLamps++; }
      }
      if ((ji & 1) === 0 && j.arms.length) {
        const a = j.arms[0], nx = -a.uz, nz = a.ux, hx = j.x + a.ux * 7.2 + nx * (a.hw + 2.55), hz = j.z + a.uz * 7.2 + nz * (a.hw + 2.55);
        if (clearSpot(hx, hz, POLE_ROAD_PAD, 0.9)) { emitFireHydrant(buckets, hx, ty(hx, hz), hz, Math.atan2(-nx, -nz)); hydrants++; }
      }
    }

    for (let ci = 0; ci < chains.length; ci++) {
      const ch = chains[ci], isMajor = isMajorRoad(ch.cls, ch.hw);
      if (isMajor) {
        let side = (ci & 1) ? 1 : -1;
        for (let d = 18; d < ch.len - 8; d += 34) {
          const s = sampleChain(ch.pts, d); side = -side; if (!s) continue;
          const nx = -s.uz * side, nz = s.ux * side, lx = s.x + nx * (ch.hw + 2.65), lz = s.z + nz * (ch.hw + 2.65);
          if (!clearSpot(lx, lz, POLE_ROAD_PAD, 1.4) || nearBlocker(lx, lz, 10.5) || nearAny(placedLamps, lx, lz, 11)) continue;
          emitStreetLamp(buckets, lx, ty(lx, lz), lz, Math.atan2(-nx, -nz)); placedLamps.push(lx, lz); streetLamps++;
        }
        if (ch.len >= 28 && busStops < 8) for (let d = Math.min(ch.len * 0.5, 42); d <= ch.len - 13 && busStops < 8; d += 85) {
          const s = sampleChain(ch.pts, d); if (!s) continue;
          const ry = roadYAt(s.x, s.z), sy = Number.isFinite(ry) ? ry : ty(s.x, s.z);
          for (const sideB of [1, -1]) {
            const nx = -s.uz * sideB, nz = s.ux * sideB, bx = s.x + nx * (ch.hw + 2.85), bz = s.z + nz * (ch.hw + 2.85), by = ty(bx, bz);
            const endsOk = !sp.hitsRoad(bx + s.ux * 1.8, bz + s.uz * 1.8, 1.35) && !sp.hitsRoad(bx - s.ux * 1.8, bz - s.uz * 1.8, 1.35);
            if (Math.abs(by - sy) <= 0.85 && endsOk && clearSpot(bx, bz, 1.85, 2.2, 1.5) && !nearBlocker(bx, bz, 12.5) && !nearAny(placedStops, bx, bz, 70)) {
              emitBusShelter(buckets, bx, by, bz, Math.atan2(-nx, -nz)); placedStops.push(bx, bz); busStops++; break;
            }
          }
        }
      }
      const treeOff = ch.hw + 3.35;
      for (const side of [-1, 1]) for (let d = side < 0 ? 12 : 24; d < ch.len - 6; d += 24) {
        const s = sampleChain(ch.pts, d + (hash01(ci * 13 + side, d) - 0.5) * 3.8); if (!s) continue;
        const nx = -s.uz * side, nz = s.ux * side, tx = s.x + nx * treeOff, tz = s.z + nz * treeOff, tyTree = ty(tx, tz);
        if (Math.abs(tyTree - ty(s.x, s.z)) > 1.20) continue;
        if (!clearSpot(tx, tz, TREE_ROAD_PAD, 4.2, 0.5) || nearBlocker(tx, tz, 11.5) || nearAny(placedTrees, tx, tz, 11) || nearAny(placedLamps, tx, tz, 4.2) || nearAny(placedStops, tx, tz, 5.2)) continue;
        emitStreetTree(buckets, tx, tyTree, tz, isMajor ? 1.08 : 0.98, hash01(tx, tz), false); placedTrees.push(tx, tz); streetTrees++;
      }
    }

    for (const b of sp.nearBldgs) {
      if (b.district !== 0 || b.h >= 12 || (b.x - fx) ** 2 + (b.z - fz) ** 2 > r2) continue;
      const nr = sp.nearestRoad(b.x, b.z, 18, 2); if (!nr) continue;
      const vx = b.x - nr.rx, vz = b.z - nr.rz, vl = Math.hypot(vx, vz); if (vl < nr.seg.hw + 0.8) continue;
      const nx = vx / vl, nz = vz / vl, mx = nr.rx + nx * (nr.seg.hw + 0.78) + nr.seg.ux * 2.2, mz = nr.rz + nz * (nr.seg.hw + 0.78) + nr.seg.uz * 2.2;
      if (!clearSpot(mx, mz, 0.45, 1.2) || nearBlocker(mx, mz, 7.5) || nearAny(placedBoxes, mx, mz, 6.5)) continue;
      emitMailbox(buckets, mx, ty(mx, mz), mz, Math.atan2(-nx, -nz)); placedBoxes.push(mx, mz); mailboxes++;
    }

    const surfTy = createTerrainSurfaceSampler(vp, ty), roadEdgeSampler = createRoadEdgeSampler(vp, surfTy, fx, fz, STREAM_RADIUS);
    const parks = populatePocketParks(buckets, sp, cars, ty, fx, fz, sea, r2, clearSpot, corridors, cpBounds, roadYAt, surfTy, roadEdgeSampler, lotReg?.planterObbs || null);
    publishPocketParks(parks.list); publishParkEntryCutsFromParks(parks.list); streetTrees += parks.parkTrees;
    const extCtx = { sp, surfTy, fx, fz, sea, r2, clearSpot, nearBlocker, placedTrees, roadSampler: roadEdgeSampler, parksList: parks.list };
    streetTrees += populateSharedNeighborhoodGreens(buckets, extCtx).treesAdded; populateMountainBackslopes(buckets, extCtx);
    while (rootGroup.children.length) { const ch = rootGroup.children.pop(); if (ch.geometry) ch.geometry.dispose(); }
    let drawCalls = 0, tris = 0;
    for (const key of BUCKET_KEYS) {
      const b = buckets[key]; if (!b.pos.length) continue;
      const geo = new THREE.BufferGeometry();
      geo.setAttribute('position', new THREE.Float32BufferAttribute(b.pos, 3)); geo.setAttribute('uv', new THREE.Float32BufferAttribute(b.uv, 2)); geo.setAttribute('color', new THREE.Float32BufferAttribute(b.col, 3));
      geo.computeVertexNormals();
      const mesh = new THREE.Mesh(geo, mats[key]);
      mesh.name = 'unity-street-' + key; mesh.receiveShadow = true; mesh.castShadow = key !== 'stone'; mesh.frustumCulled = false;
      rootGroup.add(mesh); drawCalls++; tris += Math.floor(b.pos.length / 9);
    }
    lastFx = fx; lastFz = fz; builtOnce = true; lastGen = w?.loadGen ?? 0; lastLotVer = lotReg?.version ?? -1; lastRealRoadRef = w?.realRoadMesh || null;
    lastMeshRef = w?.buildingsMesh || null; lastMetaRef = w?.buildingMeta || null; lastRawRef = w?.buildingsRaw || null; lastBCount = buildings.length;
    lastCarsRef = carsRef; lastCarCount = rawCars.length;
    lastBaseVer = (typeof window !== 'undefined' && window.__zomberaBaseObstaclesVer) || 0; lastBaseRef = (typeof window !== 'undefined' && window.__zomberaBaseObstacles) || null;
    stats = { streetTrees, trafficSignals, stopSigns, streetLamps, hydrants, mailboxes, busStops, pocketParks: parks.pocketParks, drawCalls, tris };
    return getStats();
  }

  const unsubLots = registerLotListener('unity-street-furnishings', () => { if (builtOnce && (getLotRegistry()?.version ?? -1) !== lastLotVer) rebuildNow(lastFx, lastFz); });
  const unsubBase = registerBaseListener('unity-street-furnishings', () => { if (builtOnce) rebuildNow(lastFx, lastFz); });

  function tick() {
    ensureAttached();
    rootGroup.visible = visible && (vp?.layers?.street !== false) && (vp?.layers?.roads !== false);
    if (!rootGroup.visible) return;
    const w = vp?.world, gen = w?.loadGen ?? 0, rRef = w?.roadsGroup || w?.roadSamples || null, rsRef = w?.roadsGroup?.userData?.roadSegments || null, rrRef = w?.realRoadMesh || null;
    const mRef = w?.buildingsMesh || null, metaRef = w?.buildingMeta || null, rawRef = w?.buildingsRaw || null;
    const curB = (Array.isArray(metaRef) ? metaRef.length : 0) || mRef?.count || rawRef?.count || 0;
    const carsRef = vp?.getParkedCars?.() || null, carsCnt = Array.isArray(carsRef) ? carsRef.length : 0;
    const carsChanged = carsCnt !== lastCarCount || (carsCnt > 0 && carsRef !== lastCarsRef);
    const lotChanged = (getLotRegistry()?.version ?? -1) !== lastLotVer;
    const baseVer = (typeof window !== 'undefined' && window.__zomberaBaseObstaclesVer) || 0, baseRef = (typeof window !== 'undefined' && window.__zomberaBaseObstacles) || null;
    const baseChanged = baseVer !== lastBaseVer || baseRef !== lastBaseRef;
    const changed = gen !== lastGen || rRef !== roadRef || rsRef !== roadSegsRef || rrRef !== lastRealRoadRef || mRef !== lastMeshRef || metaRef !== lastMetaRef || rawRef !== lastRawRef || (curB > 0 && lastBCount === 0) || carsChanged || lotChanged || baseChanged;
    const foc = readFocus(vp);
    if (changed || !builtOnce || Math.hypot(foc.x - lastFx, foc.z - lastFz) > REBUILD_MOVE_DIST) rebuildNow(foc.x, foc.z);
  }

  const setVisible = flag => (rootGroup.visible = visible = Boolean(flag));
  const getStats = () => ({ attached: Boolean(vp?.scene && rootGroup.parent === vp.scene), ...stats });
  function dispose() {
    unsubLots(); unsubBase();
    while (rootGroup.children.length) { const ch = rootGroup.children.pop(); if (ch.geometry) ch.geometry.dispose(); }
    if (rootGroup.parent) rootGroup.parent.remove(rootGroup);
    for (const m of Object.values(mats)) m.dispose(); for (const t of textures) t.dispose();
  }
  return { tick, rebuildNow, setVisible, getStats, dispose };
}
