/* unity-street-mountain-verge.js - Uphill mountain road gravel/earth shoulder transition
   and terrain-following hillside outcrops, solitary weathered boulders, and dark scrub
   thickets in calibrated linear RGB. Concentrates outcrops along slope breaks and keeps
   bend scrub low (<= 0.72 m) for open driver sightlines. */
import { clamp, hash01, pushQuad, pushPrism } from './unity-street-furnishings-geo.js';
import { pushCanopyBlob } from './unity-street-trees-geo.js';

const VERGE_RADIUS = 195;
const VERGE_MIN_RISE = 0.36;
const VERGE_WIDTH = 1.45;
const POCKET_STEP = 27.0;
const BACKSLOPE_MIN_SLOPE = 0.175;
// Linear RGB palettes matching Three.js vertexColors (avoiding washed-out sRGB mint/chalk tones)
const SCRUB_PALS = [
  [0.052, 0.122, 0.032],
  [0.078, 0.144, 0.040],
  [0.045, 0.104, 0.030],
  [0.092, 0.132, 0.044]
];
const ROCK_PALS = [
  [0.095, 0.093, 0.084],
  [0.122, 0.116, 0.104],
  [0.082, 0.086, 0.078],
  [0.138, 0.128, 0.112]
];

function sampleGrad(ty, x, z) {
  const gx = (ty(x + 2.2, z) - ty(x - 2.2, z)) / 4.4;
  const gz = (ty(x, z + 2.2) - ty(x, z - 2.2)) / 4.4;
  return { gx, gz, slope: Math.hypot(gx, gz) };
}

function resolveUphillInnerOff(seg, mx, mz, nx, nz, roadSampler) {
  const baseHw = Math.max(2.4, seg.hw);
  const carHw = roadSampler?.findEdgeOffset
    ? roadSampler.findEdgeOffset(mx, mz, nx, nz, seg.ux, seg.uz, baseHw)
    : baseHw;
  const hasVerge = roadSampler?.hasVergeAt ? roadSampler.hasVergeAt(mx, mz, nx, nz, carHw) : (carHw <= 3.35);
  const walkOut = roadSampler?.findWalkOuterOffset
    ? roadSampler.findWalkOuterOffset(mx, mz, nx, nz, carHw, hasVerge)
    : (hasVerge ? 2.25 : 1.75);
  return carHw + Math.max(0.45, walkOut - 0.12);
}

function emitUphillRoadVergeShoulders(buckets, sp, surfTy, fx, fz, sea, clearSpot, roadSampler) {
  const r2 = VERGE_RADIUS * VERGE_RADIUS, segs = sp.nearSegs || [];
  let quads = 0;
  for (let i = 0; i < segs.length; i++) {
    const s = segs[i];
    const mx = (s.ax + s.bx) * 0.5, mz = (s.az + s.bz) * 0.5;
    if ((mx - fx) ** 2 + (mz - fz) ** 2 > r2 || s.len < 0.8) continue;
    const yC = surfTy(mx, mz);
    if (yC <= sea + 4.5) continue;
    for (const side of [-1, 1]) {
      const nx = -s.uz * side, nz = s.ux * side;
      const probeD = s.hw + 4.2;
      const rise = surfTy(mx + nx * probeD, mz + nz * probeD) - yC;
      if (rise < VERGE_MIN_RISE) continue;
      const innerOff = resolveUphillInnerOff(s, mx, mz, nx, nz, roadSampler);
      const outerOff = innerOff + VERGE_WIDTH;
      const steps = clamp(Math.ceil(s.len / 3.2), 1, 8);
      let prevIn = null, prevOut = null;
      for (let k = 0; k <= steps; k++) {
        const f = k / steps, px = s.ax + (s.bx - s.ax) * f, pz = s.az + (s.bz - s.az) * f;
        const ix = px + nx * innerOff, iz = pz + nz * innerOff;
        const ox = px + nx * outerOff, oz = pz + nz * outerOff;
        const midX = (ix + ox) * 0.5, midZ = (iz + oz) * 0.5;
        const blocked = sp.hitsBldg(midX, midZ, 1.4) || !clearSpot(midX, midZ, 0.0, 1.4, 0.0) || sp.hitsRoad(ox, oz, 0.45);
        if (blocked) { prevIn = null; prevOut = null; continue; }
        const swY = roadSampler?.sampleSidewalkY ? roadSampler.sampleSidewalkY(ix, iz) : NaN;
        const yIn = Math.max(surfTy(ix, iz) + 0.044, Number.isFinite(swY) ? swY - 0.015 : -Infinity);
        const yOut = surfTy(ox, oz) + 0.016;
        const curIn = [ix, yIn, iz], curOut = [ox, yOut, oz];
        if (prevIn) {
          const j = (hash01(ix * 0.3, iz * 0.3) - 0.5) * 0.02;
          const r = 0.155 + j, g = 0.145 + j, b = 0.112 + j;
          if (side > 0) pushQuad(buckets.stone, prevIn, prevOut, curOut, curIn, r, g, b, 0.35, 0.86);
          else pushQuad(buckets.stone, prevOut, prevIn, curIn, curOut, r, g, b, 0.35, 0.86);
          quads++;
        }
        prevIn = curIn; prevOut = curOut;
      }
    }
  }
  return quads;
}

function pushWeatheredStone(buckets, bx, bz, surfTy, rBot, rH, seed) {
  const by = surfTy(bx, bz);
  const rTop = rBot * (0.38 + hash01(bz + seed, bx) * 0.30);
  const pal = ROCK_PALS[Math.floor(hash01(bx * 0.73 + seed, bz * 0.41) * 4) & 3];
  const j = (hash01(bx * 0.9, bz * 0.9) - 0.5) * 0.018;
  const sides = hash01(seed, bx + bz) > 0.45 ? 6 : 5;
  pushPrism(buckets.stone, bx, bz, by - 0.55, by + rH, rBot, rTop, sides, pal[0] + j, pal[1] + j, pal[2] + j, true, bx * 0.7 + seed);
}

// Archetype A: Elongated stepped basalt outcrop ledge anchored along steep hillside slope breaks
function emitSlopeBreakOutcrop(buckets, wx, wz, cx, cz, ux, uz, nearCurve, sp, surfTy, seed) {
  const nLedge = 3 + Math.floor(hash01(seed + 2.1, wz) * 4);
  const span = 4.6 + hash01(wx, seed) * 4.2;
  for (let k = 0; k < nLedge; k++) {
    const u = nLedge > 1 ? (k / (nLedge - 1) - 0.5) : 0;
    const along = u * span + (hash01(wx + k * 3.1, wz + seed) - 0.5) * 1.45;
    const cross = (hash01(wz + k * 2.7, wx + seed) - 0.5) * 2.15;
    const bx = wx + cx * along + ux * cross, bz = wz + cz * along + uz * cross;
    if (sp.hitsRoad(bx, bz, 3.0) || sp.hitsBldg(bx, bz, 4.2)) continue;
    const endTaper = 1.0 - Math.abs(u) * (0.35 + hash01(seed, k) * 0.25);
    const rBot = (0.85 + hash01(bx, bz) * 0.95) * endTaper;
    const maxH = nearCurve ? 0.64 : 1.18;
    const rH = clamp((0.44 + hash01(bx + 4.3, bz) * 0.72) * endTaper, 0.26, maxH);
    pushWeatheredStone(buckets, bx, bz, surfTy, rBot, rH, seed + k * 1.9);
  }
  const nTufts = 2 + Math.floor(hash01(wz, seed + 5.1) * 2);
  for (let s = 0; s < nTufts; s++) {
    const along = (hash01(wx + s * 6.3, wz) - 0.5) * (span * 0.95);
    const cross = -0.9 - hash01(wz + s * 4.1, wx) * 1.3;
    const sx = wx + cx * along + ux * cross, sz = wz + cz * along + uz * cross;
    if (sp.hitsRoad(sx, sz, 2.8) || sp.hitsBldg(sx, sz, 4.0)) continue;
    const sy = surfTy(sx, sz), bh = clamp(0.36 + hash01(sx, sz) * 0.44, 0.34, nearCurve ? 0.66 : 0.86);
    const br = 0.72 + hash01(sz, sx) * 0.68;
    const pal = SCRUB_PALS[(Math.floor(hash01(sx * 1.3, sz * 1.7) * 4) + s) & 3];
    pushCanopyBlob(buckets.foliage, sx, sy + bh * 0.34, sz, br, bh * 0.60, br * 0.86, pal, seed + s * 7.1);
  }
}

// Archetype E: Asymmetric compact triangular/L-shaped boulder mound (non-linear silhouette)
function emitBoulderMound(buckets, wx, wz, cx, cz, ux, uz, nearCurve, sp, surfTy, seed) {
  if (sp.hitsRoad(wx, wz, 3.0) || sp.hitsBldg(wx, wz, 4.2)) return;
  const rMain = 1.05 + hash01(wx * 0.61, wz * 0.43) * 0.78;
  const hMain = clamp(0.56 + hash01(wx + 2.9, wz) * 0.62, 0.36, nearCurve ? 0.68 : 1.16);
  pushWeatheredStone(buckets, wx, wz, surfTy, rMain, hMain, seed + 0.7);
  const nFlank = 2 + Math.floor(hash01(seed + 4.3, wx) * 2);
  const baseA = hash01(wz * 0.7, wx * 0.5) * Math.PI * 2;
  for (let k = 0; k < nFlank; k++) {
    const a = baseA + k * (1.85 + hash01(seed, k * 3.7) * 0.95);
    const rad = rMain * (0.95 + hash01(wx + k, wz - k) * 0.95);
    const bx = wx + (cx * Math.cos(a) + ux * Math.sin(a)) * rad;
    const bz = wz + (cz * Math.cos(a) + uz * Math.sin(a)) * rad;
    if (sp.hitsRoad(bx, bz, 2.8) || sp.hitsBldg(bx, bz, 4.0)) continue;
    const rF = rMain * (0.36 + hash01(bx, bz + k) * 0.34);
    const hF = clamp(hMain * (0.38 + hash01(bz, bx + k) * 0.36), 0.24, nearCurve ? 0.56 : 0.78);
    pushWeatheredStone(buckets, bx, bz, surfTy, rF, hF, seed + 5.1 + k * 2.3);
  }
}

// Archetype B: Pure asymmetric hillside dark-olive scrub thicket (ZERO rocks)
function emitScrubThicket(buckets, wx, wz, cx, cz, ux, uz, nearCurve, sp, surfTy, seed) {
  const nScrub = 3 + Math.floor(hash01(seed + 1.3, wz) * 4);
  const driftLen = 3.2 + hash01(wx * 0.7, wz) * 4.4;
  for (let s = 0; s < nScrub; s++) {
    const along = ((s / Math.max(1, nScrub - 1)) - 0.5) * driftLen + (hash01(wx + s, wz) - 0.5) * 1.1;
    const cross = (hash01(wz + s * 3.1, wx) - 0.5) * 2.8;
    const sx = wx + cx * along + ux * cross, sz = wz + cz * along + uz * cross;
    if (sp.hitsRoad(sx, sz, 2.6) || sp.hitsBldg(sx, sz, 4.0)) continue;
    const sy = surfTy(sx, sz), maxH = nearCurve ? 0.70 : 1.24;
    const bh = clamp(0.38 + hash01(sx, sz) * 0.78, 0.36, maxH);
    const br = 0.68 + hash01(sz, sx) * 1.05;
    const pal = SCRUB_PALS[(Math.floor(hash01(sx * 1.3, sz * 1.7) * 4) + s) & 3];
    pushCanopyBlob(buckets.foliage, sx, sy + bh * 0.34, sz, br, bh * 0.64, br * 0.82, pal, seed + s * 5.7);
  }
}

// Archetype C: Solitary weathered dark-slate boulder (0.6x-1.6x scale, ZERO scrub)
function emitSolitaryBoulder(buckets, wx, wz, cx, cz, ux, uz, nearCurve, sp, surfTy, seed) {
  if (sp.hitsRoad(wx, wz, 2.8) || sp.hitsBldg(wx, wz, 4.0)) return;
  const rBot = 0.58 + hash01(wx * 0.5, wz * 0.7) * 1.05;
  const rH = clamp(0.32 + hash01(wx + 3.1, wz) * 0.58, 0.28, nearCurve ? 0.62 : 0.92);
  pushWeatheredStone(buckets, wx, wz, surfTy, rBot, rH, seed);
  if (hash01(wz + 1.9, wx) > 0.45) {
    const ox = wx + cx * (rBot * 0.95) - ux * (rBot * 0.45), oz = wz + cz * (rBot * 0.95) - uz * (rBot * 0.45);
    if (!sp.hitsRoad(ox, oz, 2.6) && !sp.hitsBldg(ox, oz, 4.0)) pushWeatheredStone(buckets, ox, oz, surfTy, rBot * 0.46, rH * 0.48, seed + 11.3);
  }
}

// Archetype D: Compact uphill roadside talus pair tucked near steeper cut banks
function emitRoadsideTalus(buckets, wx, wz, cx, cz, ux, uz, nearCurve, sp, surfTy, seed) {
  const r1 = 0.62 + hash01(wx, wz + 2.3) * 0.55;
  pushWeatheredStone(buckets, wx, wz, surfTy, r1, clamp(r1 * 0.58, 0.28, 0.58), seed + 3.7);
  const bx2 = wx + cx * (1.25 + hash01(wx, seed) * 0.9), bz2 = wz + cz * (1.25 + hash01(wx, seed) * 0.9);
  if (!sp.hitsRoad(bx2, bz2, 2.6) && !sp.hitsBldg(bx2, bz2, 4.0)) {
    pushWeatheredStone(buckets, bx2, bz2, surfTy, r1 * 0.56, clamp(r1 * 0.36, 0.20, 0.42), seed + 8.9);
  }
  const sx = wx - cx * 1.05 - ux * 0.55, sz = wz - cz * 1.05 - uz * 0.55;
  if (!sp.hitsRoad(sx, sz, 2.6) && !sp.hitsBldg(sx, sz, 4.0)) {
    const sy = surfTy(sx, sz), bh = clamp(0.34 + hash01(sx, sz) * 0.26, 0.30, nearCurve ? 0.58 : 0.66);
    pushCanopyBlob(buckets.foliage, sx, sy + bh * 0.34, sz, 0.72, bh * 0.58, 0.64, SCRUB_PALS[1], seed + 13.1);
  }
}

const ROCK_ARCHS = ['outcrop', 'mound', 'solitary', 'talus'];
const MIN_CLUSTER_SEP_SQ = 55 * 55;
const MIN_YAW_SEP = Math.PI / 4;

function angleDiffPi(a, b) {
  const d = Math.abs(a - b) % Math.PI;
  return Math.min(d, Math.PI - d);
}

function pickAntiRepeatRockCluster(placed, wx, wz, isSlopeBreak, nearRoad, baseYaw, archRoll) {
  const near = placed.filter(p => p.isRock && (p.wx - wx) ** 2 + (p.wz - wz) ** 2 < MIN_CLUSTER_SEP_SQ);
  const usedArch = new Set(near.map(p => p.arch));
  const order = isSlopeBreak
    ? ['outcrop', 'mound', 'solitary', 'talus']
    : (nearRoad ? ['talus', 'solitary', 'mound', 'outcrop'] : ['mound', 'solitary', 'outcrop', 'talus']);
  const rotStart = Math.floor(archRoll * order.length) % order.length;
  let arch = order[rotStart];
  for (let step = 0; step < order.length; step++) {
    const cand = order[(rotStart + step) % order.length];
    if (!usedArch.has(cand)) { arch = cand; break; }
  }
  let yaw = ((baseYaw % Math.PI) + Math.PI) % Math.PI;
  if (near.length) {
    let bestYaw = yaw, bestMinSep = -1;
    for (let k = 0; k < 16; k++) {
      const candYaw = (yaw + k * (Math.PI / 16)) % Math.PI;
      let minSep = Math.PI;
      for (let i = 0; i < near.length; i++) minSep = Math.min(minSep, angleDiffPi(candYaw, near[i].yaw));
      if (minSep > bestMinSep) { bestMinSep = minSep; bestYaw = candYaw; }
    }
    yaw = bestYaw;
  }
  return { arch, yaw };
}

function emitBackslopeFeatures(buckets, sp, surfTy, fx, fz, sea, clearSpot, nearBlocker) {
  const r2 = VERGE_RADIUS * VERGE_RADIUS, placed = [];
  const g0x = Math.floor((fx - VERGE_RADIUS) / POCKET_STEP), g1x = Math.ceil((fx + VERGE_RADIUS) / POCKET_STEP);
  const g0z = Math.floor((fz - VERGE_RADIUS) / POCKET_STEP), g1z = Math.ceil((fz + VERGE_RADIUS) / POCKET_STEP);
  let features = 0;
  for (let gx = g0x; gx <= g1x; gx++) for (let gz = g0z; gz <= g1z; gz++) {
    const wx = (gx + 0.08 + hash01(gx * 2.3 + 0.7, gz * 9.1) * 0.84) * POCKET_STEP;
    const wz = (gz + 0.08 + hash01(gz * 3.7 - 1.1, gx * 8.3) * 0.84) * POCKET_STEP;
    if ((wx - fx) ** 2 + (wz - fz) ** 2 > r2) continue;
    const wy = surfTy(wx, wz);
    if (wy <= sea + 6.5) continue;
    const grad = sampleGrad(surfTy, wx, wz);
    if (grad.slope < BACKSLOPE_MIN_SLOPE) continue;
    const invG = 1 / Math.max(1e-4, grad.slope);
    const ux = grad.gx * invG, uz = grad.gz * invG;
    const upSlope = sampleGrad(surfTy, wx + ux * 5.0, wz + uz * 5.0).slope;
    const dnSlope = sampleGrad(surfTy, wx - ux * 5.0, wz - uz * 5.0).slope;
    const isSlopeBreak = grad.slope >= 0.235 || Math.abs(upSlope - dnSlope) >= 0.050;
    const spawnRoll = hash01(gx * 7.13 + 1.9, gz * 5.71 - 3.3);
    if (spawnRoll > (isSlopeBreak ? 0.72 : 0.42)) continue;
    const nr = sp.nearestRoad(wx, wz, 62, 0);
    if (!nr || nr.dist < nr.seg.hw + 4.4 || wy < surfTy(nr.rx, nr.rz) + 0.85) continue;
    if (!clearSpot(wx, wz, 3.0, 12.0, 1.5) || (nearBlocker && nearBlocker(wx, wz, 3.5))) continue;
    const nearCurve = nr.dist < nr.seg.hw + 16.0;
    const archRoll = hash01(gx * 13.3 + 4.1, gz * 11.7 - 2.9);
    const seed = wx + wz * 0.37;
    if (!isSlopeBreak && archRoll < 0.34) {
      const a = hash01(wx * 0.37, wz * 0.61) * Math.PI;
      emitScrubThicket(buckets, wx, wz, Math.cos(a), Math.sin(a), -Math.sin(a), Math.cos(a), nearCurve, sp, surfTy, seed);
      placed.push({ wx, wz, arch: 'scrub', yaw: a, isRock: false });
      features++;
      continue;
    }
    const baseYaw = Math.atan2(ux, -uz) + (hash01(wx * 0.37, wz * 0.61) - 0.5) * Math.PI;
    const pick = pickAntiRepeatRockCluster(placed, wx, wz, isSlopeBreak, nr.dist < nr.seg.hw + 24.0, baseYaw, archRoll);
    const cx = Math.cos(pick.yaw), cz = Math.sin(pick.yaw), rx = -cz, rz = cx;
    if (pick.arch === 'outcrop') emitSlopeBreakOutcrop(buckets, wx, wz, cx, cz, rx, rz, nearCurve, sp, surfTy, seed);
    else if (pick.arch === 'mound') emitBoulderMound(buckets, wx, wz, cx, cz, rx, rz, nearCurve, sp, surfTy, seed);
    else if (pick.arch === 'solitary') emitSolitaryBoulder(buckets, wx, wz, cx, cz, rx, rz, nearCurve, sp, surfTy, seed);
    else emitRoadsideTalus(buckets, wx, wz, cx, cz, rx, rz, nearCurve, sp, surfTy, seed);
    placed.push({ wx, wz, arch: pick.arch, yaw: pick.yaw, isRock: true });
    features++;
  }
  return { features, placed };
}

export function populateMountainBackslopes(buckets, ctx) {
  const { sp, surfTy, fx, fz, sea, clearSpot, nearBlocker, roadSampler } = ctx;
  const shoulderQuads = emitUphillRoadVergeShoulders(buckets, sp, surfTy, fx, fz, sea, clearSpot, roadSampler);
  const res = emitBackslopeFeatures(buckets, sp, surfTy, fx, fz, sea, clearSpot, nearBlocker);
  return { shoulderQuads, backslopePockets: res.features, clusters: res.placed };
}
