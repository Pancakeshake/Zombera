/* unity-street-greenspace.js - Shared residential neighborhood greenspace dressing:
   grouped neighborhood tree/shrub planting islands and connecting gravel footpaths
   explaining the scale of open block greens beyond plot-capped private backyards. */
import { hash01, pushQuad, pushPrism, emitStreetTree, extendParkPathToSidewalk } from './unity-street-furnishings-geo.js';
import { pushCanopyBlob } from './unity-street-trees-geo.js';
import { emitParkWalkway } from './unity-street-park-paths.js';

const GREEN_STEP = 18, MAX_GREENS = 12, MIN_GREEN_SPACE_SQ = 28 * 28;
const HOUSE_PLOT_CLEAR = 11.8, PATH_HALF_W = 0.72;
const SHRUB_PALS = [[0.068, 0.145, 0.040], [0.092, 0.172, 0.048], [0.058, 0.128, 0.036], [0.108, 0.162, 0.052]];

function isOutsideHousePlots(nearBldgs, x, z, pad = HOUSE_PLOT_CLEAR) {
  for (let i = 0; i < nearBldgs.length; i++) {
    const b = nearBldgs[i];
    const r = Math.max(b.w, b.d) * 0.5 + pad;
    const dx = x - b.x, dz = z - b.z;
    if (dx * dx + dz * dz < r * r) return false;
  }
  return true;
}

function countNearbyResHouses(nearBldgs, x, z, radius = 48) {
  let n = 0;
  const r2 = radius * radius;
  for (let i = 0; i < nearBldgs.length; i++) {
    const b = nearBldgs[i];
    if (b.district === 0 && b.h < 12.2 && (b.x - x) ** 2 + (b.z - z) ** 2 <= r2) n++;
  }
  return n;
}

function nearAnyPark(parksList, x, z, minDist) {
  const d2 = minDist * minDist;
  for (let i = 0; parksList && i < parksList.length; i++) {
    const px = parksList[i].px ?? parksList[i].x, pz = parksList[i].pz ?? parksList[i].z;
    if ((px - x) ** 2 + (pz - z) ** 2 < d2) return true;
  }
  return false;
}

function emitShrubCluster(buckets, x, z, surfTy, seed) {
  const n = 3 + Math.floor(hash01(seed, x) * 3);
  for (let i = 0; i < n; i++) {
    const ang = (i / n) * Math.PI * 2 + hash01(x + i, z - i) * 1.1;
    const rad = i === 0 ? 0 : (0.55 + hash01(z + i, x) * 0.75);
    const sx = x + Math.cos(ang) * rad, sz = z + Math.sin(ang) * rad;
    const sy = surfTy(sx, sz), r = 0.58 + hash01(sx, sz) * 0.42, h = 0.52 + hash01(sz, sx) * 0.38;
    const pal = SHRUB_PALS[(Math.floor(hash01(sx + 3.1, sz - 1.7) * 4) + i) & 3];
    pushCanopyBlob(buckets.foliage, sx, sy + h * 0.42, sz, r, h * 0.65, r * 0.92, pal, seed + i * 7.3);
  }
  // Subtle dark earthy mulch bed + muted mossy border stones anchoring the grouped planting island
  const by = surfTy(x, z);
  pushPrism(buckets.wood, x, z, by - 0.14, by + 0.040, 1.80, 1.66, 7, 0.27, 0.22, 0.16, true, seed);
  for (let k = 0; k < 2; k++) {
    const a = seed * 3.1 + k * 2.65, rx = x + Math.cos(a) * 1.45, rz = z + Math.sin(a) * 1.45;
    const ry = surfTy(rx, rz);
    pushPrism(buckets.stone, rx, rz, ry - 0.22, ry + 0.20 + hash01(rx, rz) * 0.12, 0.34, 0.22, 5, 0.14, 0.135, 0.12, true, a);
  }
}

function traceGreenPathDir(px, pz, ux, uz, sp, clearSpot, surfTy, sea, roadSampler, nearBldgs) {
  let prevY = surfTy(px, pz);
  for (let d = 3.5; d <= 48; d += 1.2) {
    const wx = px + ux * d, wz = pz + uz * d, wy = surfTy(wx, wz);
    if (Math.abs(wy - prevY) > 0.30 || wy <= sea + 0.6) return null;
    prevY = wy;
    if (sp.hitsBldg(wx, wz, 2.8) || !isOutsideHousePlots(nearBldgs, wx, wz, 9.5)) return null;
    if (sp.hitsRoad(wx, wz, 1.30)) {
      if (d < 6.0) return null;
      return extendParkPathToSidewalk(px, pz, ux, uz, d, sp.hitsRoad, roadSampler, PATH_HALF_W, surfTy);
    }
    if (!clearSpot(wx, wz, 0.4, 2.4, 0.6)) return null;
  }
  return null;
}

function emitGreenConnectingPaths(buckets, px, pz, sp, clearSpot, surfTy, sea, roadSampler, nearBldgs, parksList) {
  const rds = sp.collectRoadsWithin(px, pz, 48);
  if (!rds.length) return 0;
  const dirs = [];
  for (let i = 0; i < rds.length && dirs.length < 2; i++) {
    const dx = rds[i].rx - px, dz = rds[i].rz - pz, l = Math.hypot(dx, dz);
    if (l < 6) continue;
    const ux = dx / l, uz = dz / l;
    if (dirs.some(d => Math.abs(d.ux * ux + d.uz * uz) > 0.78)) continue;
    const hit = traceGreenPathDir(px, pz, ux, uz, sp, clearSpot, surfTy, sea, roadSampler, nearBldgs);
    if (hit) dirs.push({ ux, uz, ...hit });
  }
  // If a nearby pocket park exists within 55 m across clear open grass, link directly toward it
  if (dirs.length < 2 && parksList?.length) {
    for (let i = 0; i < parksList.length; i++) {
      const pk = parksList[i], pkx = pk.px ?? pk.x, pkz = pk.pz ?? pk.z, dx = pkx - px, dz = pkz - pz, l = Math.hypot(dx, dz);
      if (l < 16 || l > 58) continue;
      const ux = dx / l, uz = dz / l;
      if (dirs.some(d => d.ux * ux + d.uz * uz > 0.65)) continue;
      let ok = true;
      for (let t = 4; t < l - 4; t += 2.2) {
        const wx = px + ux * t, wz = pz + uz * t;
        if (sp.hitsRoad(wx, wz, 1.2) || sp.hitsBldg(wx, wz, 2.5) || !isOutsideHousePlots(nearBldgs, wx, wz, 9.0)) { ok = false; break; }
      }
      if (ok) { dirs.push({ ux, uz, len: l - 3.5, onSidewalk: false, swY: NaN, swYL: NaN, swYR: NaN }); break; }
    }
  }
  if (dirs.length < 2) return 0;
  // Only emit a through-path connecting two genuinely opposite destinations (>=110° apart and >=18m end separation);
  // never emit a narrow V-pair or dead-end stub converging onto an empty patch of grass!
  const dot01 = dirs[0].ux * dirs[1].ux + dirs[0].uz * dirs[1].uz;
  const e0x = px + dirs[0].ux * dirs[0].len, e0z = pz + dirs[0].uz * dirs[0].len;
  const e1x = px + dirs[1].ux * dirs[1].len, e1z = pz + dirs[1].uz * dirs[1].len;
  if (dot01 > -0.35 || Math.hypot(e1x - e0x, e1z - e0z) < 18.0) return 0;
  // Emit a compact central stone stepping pad joining the two opposite through-path branches
  const cy = surfTy(px, pz);
  pushPrism(buckets.stone, px, pz, cy - 0.16, cy + 0.055, 1.65, 1.55, 8, 0.70, 0.68, 0.64, true, px * 0.1);
  for (let i = 0; i < dirs.length; i++) {
    emitParkWalkway(buckets.stone, px, pz, dirs[i], 1.15, PATH_HALF_W, surfTy, pushQuad);
  }
  return dirs.length;
}

export function populateSharedNeighborhoodGreens(buckets, ctx) {
  const { sp, surfTy, fx, fz, sea, r2, clearSpot, nearBlocker, placedTrees, roadSampler, parksList } = ctx;
  const radius = 210, g0x = Math.floor((fx - radius) / GREEN_STEP), g1x = Math.ceil((fx + radius) / GREEN_STEP);
  const g0z = Math.floor((fz - radius) / GREEN_STEP), g1z = Math.ceil((fz + radius) / GREEN_STEP);
  const cands = [];
  for (let gx = g0x; gx <= g1x; gx++) for (let gz = g0z; gz <= g1z; gz++) {
    const px = (gx + 0.25 + hash01(gx * 4.1, gz * 6.3) * 0.5) * GREEN_STEP;
    const pz = (gz + 0.25 + hash01(gz * 5.7, gx * 3.9) * 0.5) * GREEN_STEP;
    if ((px - fx) ** 2 + (pz - fz) ** 2 > r2 * 0.72) continue;
    const py = surfTy(px, pz);
    if (py <= sea + 1.5) continue;
    const slope = Math.max(Math.abs(surfTy(px + 4, pz) - py), Math.abs(surfTy(px - 4, pz) - py), Math.abs(surfTy(px, pz + 4) - py), Math.abs(surfTy(px, pz - 4) - py)) / 4;
    if (slope > 0.16) continue;
    if (nearAnyPark(parksList, px, pz, 24) || !clearSpot(px, pz, 6.2, 10.2, 2.2) || !isOutsideHousePlots(sp.nearBldgs, px, pz, HOUSE_PLOT_CLEAR)) continue;
    const resCount = countNearbyResHouses(sp.nearBldgs, px, pz, 48);
    if (resCount < 2) continue;
    const nr = sp.nearestRoad(px, pz, 42, 0);
    if (!nr) continue;
    cands.push({ x: px, z: pz, score: resCount * 8 - Math.abs(nr.dist - 20) * 0.4 + hash01(px, pz) * 2 });
  }
  cands.sort((a, b) => b.score - a.score);
  const chosen = [];
  let treesAdded = 0, pathsAdded = 0;
  for (let i = 0; i < cands.length && chosen.length < MAX_GREENS; i++) {
    const c = cands[i];
    if (chosen.some(p => (p.x - c.x) ** 2 + (p.z - c.z) ** 2 < MIN_GREEN_SPACE_SQ)) continue;
    chosen.push(c);
    pathsAdded += emitGreenConnectingPaths(buckets, c.x, c.z, sp, clearSpot, surfTy, sea, roadSampler, sp.nearBldgs, parksList);
    // Place 2 grouped planting islands offset slightly off-center beside the shared green path
    const baseAng = hash01(c.x * 0.7, c.z * 0.9) * Math.PI * 2;
    for (let g = 0; g < 2; g++) {
      const ang = baseAng + g * Math.PI + (hash01(c.x + g, c.z) - 0.5) * 0.7;
      const dist = 4.2 + hash01(c.z + g, c.x) * 3.4;
      const ix = c.x + Math.cos(ang) * dist, iz = c.z + Math.sin(ang) * dist;
      if (!clearSpot(ix, iz, 3.2, 6.2, 1.2) || !isOutsideHousePlots(sp.nearBldgs, ix, iz, 10.5)) continue;
      if (nearBlocker && nearBlocker(ix, iz, 4.5)) continue;
      emitShrubCluster(buckets, ix, iz, surfTy, c.x + g * 19.3);
      for (let t = 0; t < 2; t++) {
        const ta = ang + (t === 0 ? 0.55 : -0.65), td = 1.65 + t * 1.35;
        const tx = ix + Math.cos(ta) * td, tz = iz + Math.sin(ta) * td;
        if (!clearSpot(tx, tz, 3.4, 5.2, 0.8) || (nearBlocker && nearBlocker(tx, tz, 4.5))) continue;
        if (placedTrees) {
          let tooClose = false;
          for (let k = 0; k < placedTrees.length; k += 2) if ((placedTrees[k] - tx) ** 2 + (placedTrees[k + 1] - tz) ** 2 < 20.25) { tooClose = true; break; }
          if (tooClose) continue;
          placedTrees.push(tx, tz);
        }
        emitStreetTree(buckets, tx, surfTy(tx, tz), tz, 0.76 + hash01(tx, tz) * 0.30, hash01(tz, tx), false);
        treesAdded++;
      }
    }
  }
  return { greens: chosen.length, treesAdded, pathsAdded };
}
