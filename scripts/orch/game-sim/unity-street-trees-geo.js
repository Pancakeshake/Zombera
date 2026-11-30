/* unity-street-trees-geo.js - Multi-species low-poly procedural tree archetypes (broad oak,
   pyramidal conifer, pale-bark upright birch, compact twin-stem maple) and organic pocket-park
   planting-group layout with non-repeating neighbor silhouettes and jittered spacing. */

export const TREE_PAL = [
  [0.13, 0.29, 0.10], [0.18, 0.34, 0.12], [0.15, 0.27, 0.13],
  [0.22, 0.33, 0.11], [0.24, 0.35, 0.14]
];

const OAK_PAL = [[0.14, 0.30, 0.10], [0.19, 0.35, 0.11], [0.22, 0.34, 0.12]];
const CONIFER_PAL = [[0.08, 0.22, 0.12], [0.10, 0.26, 0.14], [0.12, 0.27, 0.13]];
const BIRCH_PAL = [[0.25, 0.40, 0.14], [0.29, 0.43, 0.15], [0.21, 0.37, 0.14]];
const MAPLE_PAL = [[0.26, 0.34, 0.10], [0.33, 0.30, 0.11], [0.19, 0.33, 0.11]];
const PARK_ARCHETYPES = ['oak', 'conifer', 'birch', 'maple'];
const PARK_HEIGHT_TIERS = [0.76, 0.94, 1.14, 1.32];

const hash01 = (x, z) => { const s = Math.sin(x * 12.9898 + z * 78.233) * 43758.5453; return s - Math.floor(s); };

function pushTri(b, a, c, d, r0, g0, b0, r1, g1, b1, r2, g2, b2, uS = 0.25) {
  b.pos.push(a[0], a[1], a[2], c[0], c[1], c[2], d[0], d[1], d[2]);
  b.uv.push(a[0] * uS, a[2] * uS, c[0] * uS, c[2] * uS, d[0] * uS, d[2] * uS);
  b.col.push(r0, g0, b0, r1, g1, b1, r2, g2, b2);
}

function pushQuad(b, p0, p1, p2, p3, r, g, bl, uS = 0.45, botS = 0.92) {
  const br = r * botS, bg = g * botS, bb = bl * botS;
  b.pos.push(
    p0[0], p0[1], p0[2], p1[0], p1[1], p1[2], p2[0], p2[1], p2[2],
    p0[0], p0[1], p0[2], p2[0], p2[1], p2[2], p3[0], p3[1], p3[2]
  );
  b.uv.push(
    p0[0] * uS, p0[2] * uS, p1[0] * uS, p1[2] * uS, p2[0] * uS, p2[2] * uS,
    p0[0] * uS, p0[2] * uS, p2[0] * uS, p2[2] * uS, p3[0] * uS, p3[2] * uS
  );
  b.col.push(r, g, bl, br, bg, bb, br, bg, bb, r, g, bl, br, bg, bb, r, g, bl);
}

function pushLeaningPrism(b, x0, z0, y0, x1, z1, y1, rBot, rTop, sides, r, g, bl, rot = 0) {
  const step = (Math.PI * 2) / sides, top = [], bot = [];
  for (let i = 0; i < sides; i++) {
    const a = rot + i * step, ca = Math.cos(a), sa = Math.sin(a);
    top.push([x1 + ca * rTop, y1, z1 + sa * rTop]);
    bot.push([x0 + ca * rBot, y0, z0 + sa * rBot]);
  }
  for (let i = 0; i < sides; i++) {
    const n = (i + 1) % sides, sh = 0.84 + 0.16 * Math.cos(rot + i * step - 0.7);
    pushQuad(b, top[i], top[n], bot[n], bot[i], r * sh, g * sh, bl * sh, 0.5, 0.92);
    pushTri(b, [x1, y1, z1], top[n], top[i], r * 1.04, g * 1.04, bl * 1.04, r, g, bl, r, g, bl, 0.4);
  }
}

function pushConeTier(b, cx, yBot, yTop, cz, rBot, sides, col, seed) {
  const step = (Math.PI * 2) / sides, pTop = [cx, yTop, cz], pMid = [cx, yBot + 0.08, cz], ring = [];
  for (let i = 0; i < sides; i++) {
    const a = i * step + seed * 6.28, j = 0.90 + hash01(seed * 17 + i, yBot) * 0.20;
    ring.push([cx + Math.cos(a) * rBot * j, yBot, cz + Math.sin(a) * rBot * j]);
  }
  const [cr, cg, cb] = col;
  for (let i = 0; i < sides; i++) {
    const n = (i + 1) % sides, sh = 0.84 + 0.22 * Math.cos(i * step + seed * 6.28 - 0.6);
    pushTri(b, pTop, ring[n], ring[i], cr * 1.16, cg * 1.15, cb * 1.08, cr * sh, cg * sh, cb * sh, cr * sh, cg * sh, cb * sh, 0.25);
    pushTri(b, pMid, ring[i], ring[n], cr * 0.58, cg * 0.62, cb * 0.65, cr * 0.76, cg * 0.78, cb * 0.80, cr * 0.76, cg * 0.78, cb * 0.80, 0.25);
  }
}

export function pushCanopyBlob(b, cx, cy, cz, rx, ry, rz, col, seed) {
  const sides = 6, step = (Math.PI * 2) / sides, pTop = [cx, cy + ry * 0.92, cz], pBot = [cx, cy - ry * 0.68, cz], U = [], L = [];
  for (let i = 0; i < sides; i++) {
    const aU = i * step + seed * 6.28, aL = aU + 0.34;
    const jU = 0.88 + hash01(seed * 19 + i, cy) * 0.24, jL = 0.88 + hash01(cy, seed * 23 + i) * 0.24;
    U.push([cx + Math.cos(aU) * rx * 0.84 * jU, cy + ry * 0.40, cz + Math.sin(aU) * rz * 0.84 * jU]);
    L.push([cx + Math.cos(aL) * rx * 1.02 * jL, cy - ry * 0.24, cz + Math.sin(aL) * rz * 1.02 * jL]);
  }
  const [cr, cg, cb] = col;
  const tR = cr * 1.18, tG = cg * 1.16, tB = cb * 1.10, uR = cr * 1.04, uG = cg * 1.04, uB = cb * 1.02;
  const lR = cr * 0.84, lG = cg * 0.85, lB = cb * 0.88, bR = cr * 0.62, bG = cg * 0.65, bB = cb * 0.68;
  for (let i = 0; i < sides; i++) {
    const n = (i + 1) % sides;
    pushTri(b, pTop, U[n], U[i], tR, tG, tB, uR, uG, uB, uR, uG, uB, 0.25);
    pushTri(b, U[i], U[n], L[n], uR, uG, uB, uR, uG, uB, lR, lG, lB, 0.25);
    pushTri(b, U[i], L[n], L[i], uR, uG, uB, lR, lG, lB, lR, lG, lB, 0.25);
    pushTri(b, pBot, L[i], L[n], bR, bG, bB, lR, lG, lB, lR, lG, lB, 0.25);
  }
}

function emitOakTree(buckets, x, y, z, s, seed, bTint) {
  const trunkH = (2.15 + hash01(z * 0.7, x * 0.7) * 0.65) * s;
  const a0 = seed * 6.28, leanX = Math.cos(a0) * 0.16 * s, leanZ = Math.sin(a0) * 0.16 * s;
  pushLeaningPrism(buckets.wood, x, z, y - 0.15, x + leanX, z + leanZ, y + trunkH + 0.35 * s, 0.27 * s, 0.15 * s, 6, 0.30 * bTint, 0.21 * bTint, 0.14 * bTint, a0);
  const pal = OAK_PAL[Math.floor(hash01(x + 7, z - 5) * OAK_PAL.length) % OAK_PAL.length];
  const tx = x + leanX, tz = z + leanZ, ty0 = y + trunkH;
  pushCanopyBlob(buckets.foliage, tx, ty0 + 0.72 * s, tz, 2.38 * s, 1.62 * s, 2.26 * s, [pal[0] * 0.94, pal[1] * 0.95, pal[2] * 0.96], seed + 0.11);
  pushCanopyBlob(buckets.foliage, tx + Math.cos(a0 + 0.9) * 1.28 * s, ty0 + 0.85 * s, tz + Math.sin(a0 + 0.9) * 1.28 * s, 1.56 * s, 1.28 * s, 1.48 * s, pal, seed + 0.33);
  pushCanopyBlob(buckets.foliage, tx + Math.cos(a0 + 3.2) * 1.22 * s, ty0 + 1.05 * s, tz + Math.sin(a0 + 3.2) * 1.22 * s, 1.48 * s, 1.24 * s, 1.52 * s, [pal[0] * 1.05, pal[1] * 1.04, pal[2] * 1.02], seed + 0.59);
  pushCanopyBlob(buckets.foliage, tx + Math.cos(a0 + 5.1) * 0.88 * s, ty0 + 1.65 * s, tz + Math.sin(a0 + 5.1) * 0.88 * s, 1.52 * s, 1.18 * s, 1.44 * s, [pal[0] * 1.10, pal[1] * 1.08, pal[2] * 1.03], seed + 0.83);
}

function emitConiferTree(buckets, x, y, z, s, seed, bTint) {
  const h = (5.8 + hash01(x * 0.5, z * 0.9) * 1.35) * s;
  const a0 = seed * 6.28, lx = Math.cos(a0) * 0.08 * s, lz = Math.sin(a0) * 0.08 * s;
  pushLeaningPrism(buckets.wood, x, z, y - 0.15, x + lx, z + lz, y + h * 0.72, 0.21 * s, 0.07 * s, 6, 0.28 * bTint, 0.18 * bTint, 0.12 * bTint, a0);
  const pal = CONIFER_PAL[Math.floor(hash01(x - 11, z + 3) * CONIFER_PAL.length) % CONIFER_PAL.length];
  const tiers = [
    [0.20, 0.52, 1.85, 0.92],
    [0.39, 0.70, 1.48, 1.00],
    [0.57, 0.86, 1.08, 1.06],
    [0.74, 1.02, 0.68, 1.14]
  ];
  for (let i = 0; i < tiers.length; i++) {
    const [f0, f1, rad, mul] = tiers[i];
    pushConeTier(buckets.foliage, x + lx * f0, y + h * f0, y + h * f1, z + lz * f0, rad * s, 7, [pal[0] * mul, pal[1] * mul, pal[2] * mul], seed + i * 0.23);
  }
}

function emitBirchTree(buckets, x, y, z, s, seed, bTint) {
  const trunkH = (2.7 + hash01(x * 0.9, z * 0.4) * 0.85) * s;
  const a0 = seed * 6.28, lx = Math.cos(a0) * 0.22 * s, lz = Math.sin(a0) * 0.22 * s;
  pushLeaningPrism(buckets.wood, x, z, y - 0.15, x + lx * 0.25, z + lz * 0.25, y + 0.75 * s, 0.17 * s, 0.14 * s, 6, 0.36 * bTint, 0.33 * bTint, 0.30 * bTint, a0);
  pushLeaningPrism(buckets.wood, x + lx * 0.25, z + lz * 0.25, y + 0.72 * s, x + lx, z + lz, y + trunkH + 0.85 * s, 0.14 * s, 0.08 * s, 6, 0.72 * bTint, 0.70 * bTint, 0.65 * bTint, a0 + 0.4);
  const pal = BIRCH_PAL[Math.floor(hash01(x + 13, z + 7) * BIRCH_PAL.length) % BIRCH_PAL.length];
  const tx = x + lx, tz = z + lz, ty0 = y + trunkH;
  pushCanopyBlob(buckets.foliage, tx, ty0 + 0.35 * s, tz, 1.18 * s, 1.48 * s, 1.14 * s, [pal[0] * 0.95, pal[1] * 0.96, pal[2] * 0.96], seed + 0.17);
  pushCanopyBlob(buckets.foliage, tx + Math.cos(a0 + 2.1) * 0.42 * s, ty0 + 1.42 * s, tz + Math.sin(a0 + 2.1) * 0.42 * s, 1.06 * s, 1.42 * s, 1.02 * s, pal, seed + 0.49);
  pushCanopyBlob(buckets.foliage, tx + Math.cos(a0 + 4.4) * 0.28 * s, ty0 + 2.38 * s, tz + Math.sin(a0 + 4.4) * 0.28 * s, 0.82 * s, 1.12 * s, 0.80 * s, [pal[0] * 1.09, pal[1] * 1.07, pal[2] * 1.03], seed + 0.79);
}

function emitMapleTree(buckets, x, y, z, s, seed, bTint) {
  const trunkH = (1.68 + hash01(z * 0.6, x * 0.8) * 0.45) * s, a0 = seed * 6.28;
  const cx1 = x + Math.cos(a0) * 0.56 * s, cz1 = z + Math.sin(a0) * 0.56 * s;
  const cx2 = x - Math.cos(a0) * 0.48 * s, cz2 = z - Math.sin(a0) * 0.48 * s;
  pushLeaningPrism(buckets.wood, x, z, y - 0.15, x, z, y + trunkH * 0.55, 0.23 * s, 0.18 * s, 6, 0.33 * bTint, 0.24 * bTint, 0.17 * bTint, a0);
  pushLeaningPrism(buckets.wood, x, z, y + trunkH * 0.48, cx1, cz1, y + trunkH + 0.35 * s, 0.14 * s, 0.09 * s, 5, 0.34 * bTint, 0.25 * bTint, 0.18 * bTint, a0);
  pushLeaningPrism(buckets.wood, x, z, y + trunkH * 0.48, cx2, cz2, y + trunkH + 0.12 * s, 0.13 * s, 0.08 * s, 5, 0.34 * bTint, 0.25 * bTint, 0.18 * bTint, a0 + 1.2);
  const pal = MAPLE_PAL[Math.floor(hash01(x - 5, z + 17) * MAPLE_PAL.length) % MAPLE_PAL.length];
  pushCanopyBlob(buckets.foliage, cx1, y + trunkH + 0.62 * s, cz1, 1.72 * s, 1.18 * s, 1.62 * s, [pal[0] * 1.04, pal[1] * 1.02, pal[2] * 1.00], seed + 0.21);
  pushCanopyBlob(buckets.foliage, cx2, y + trunkH + 0.38 * s, cz2, 1.48 * s, 1.02 * s, 1.44 * s, [pal[0] * 0.94, pal[1] * 0.95, pal[2] * 0.96], seed + 0.57);
  pushCanopyBlob(buckets.foliage, x + Math.cos(a0 + 1.5) * 0.45 * s, y + trunkH + 1.24 * s, z + Math.sin(a0 + 1.5) * 0.45 * s, 1.32 * s, 0.94 * s, 1.26 * s, [pal[0] * 1.12, pal[1] * 1.08, pal[2] * 1.04], seed + 0.88);
}

const ARCHETYPE_FN = { oak: emitOakTree, conifer: emitConiferTree, birch: emitBirchTree, maple: emitMapleTree };

export function emitStreetTree(buckets, x, y, z, scale = 1, seed = 0.5, withGrate = true, archetype = null, pushBoxFn = null) {
  const s = scale * (0.86 + hash01(x * 0.3, z * 0.3) * 0.28);
  if (withGrate && pushBoxFn) {
    pushBoxFn(buckets.metal, x, z, 1, 0, -0.58, 0.58, -0.58, 0.58, y - 0.15, y + 0.05, 0.20, 0.21, 0.23);
    pushBoxFn(buckets.stone, x, z, 1, 0, -0.44, 0.44, -0.44, 0.44, y - 0.12, y + 0.07, 0.24, 0.20, 0.15);
  }
  const bTint = 0.88 + hash01(x, z + 3) * 0.22;
  const streetPool = ['oak', 'birch', 'maple'];
  const kind = archetype && ARCHETYPE_FN[archetype]
    ? archetype
    : streetPool[Math.floor(hash01(x * 0.19 + 3, z * 0.23 - 7) * streetPool.length) % streetPool.length];
  (ARCHETYPE_FN[kind] || emitOakTree)(buckets, x, y, z, s, seed, bTint);
}

function pickDistinctArchetype(placed, tx, tz, fallbackIdx) {
  const usedNear = new Set();
  for (let i = 0; i < placed.length; i++) {
    const p = placed[i];
    if ((p.x - tx) ** 2 + (p.z - tz) ** 2 <= 13.5 * 13.5) usedNear.add(p.kind);
  }
  for (let step = 0; step < PARK_ARCHETYPES.length; step++) {
    const cand = PARK_ARCHETYPES[(fallbackIdx + step) % PARK_ARCHETYPES.length];
    if (!usedNear.has(cand)) return cand;
  }
  return PARK_ARCHETYPES[fallbackIdx % PARK_ARCHETYPES.length];
}

function placeVariedParkTree(buckets, placed, px, pz, a, tr, pathPad, rPad, bPad, baseScale, prefIdx, hitsPath, hitsBaseObstacle, ty, clearSpot) {
  const badAt = (x, z) => hitsPath(x, z, pathPad) || hitsBaseObstacle(x, z, 1.65);
  const nearTree = (x, z) => placed.some(p => (p.x - x) ** 2 + (p.z - z) ** 2 < 23.04);
  const shifts = badAt(px + Math.cos(a) * tr, pz + Math.sin(a) * tr) ? [0.36, -0.36, 0.68, -0.68] : [0];
  for (const da of shifts) {
    const tx = px + Math.cos(a + da) * tr, tz = pz + Math.sin(a + da) * tr;
    if (badAt(tx, tz) || nearTree(tx, tz) || !clearSpot(tx, tz, rPad, bPad)) continue;
    const kind = pickDistinctArchetype(placed, tx, tz, prefIdx);
    const tierScale = PARK_HEIGHT_TIERS[(placed.length * 3 + prefIdx) % PARK_HEIGHT_TIERS.length];
    emitStreetTree(buckets, tx, ty(tx, tz), tz, baseScale * tierScale, hash01(tx * 0.83, tz * 0.91), false, kind);
    placed.push({ x: tx, z: tz, kind });
    return 1;
  }
  return 0;
}

export function emitParkTrees(buckets, site, hitsPath, hitsBaseObstacle, ty, clearSpot) {
  const { px, pz, gx, gz, paths, isLarge } = site, placed = [];
  const baseA = paths.length ? Math.atan2(paths[0].uz, paths[0].ux) : hash01(gx * 7, gz * 13) * Math.PI * 2;
  const seedShift = Math.floor(hash01(gx * 19, gz * 29) * 4);
  let parkTrees = 0;
  const nInner = isLarge ? 5 : 4 + (hash01(gx * 3, gz * 5) > 0.45 ? 1 : 0);
  for (let i = 0; i < nInner; i++) {
    const aJit = (hash01(gx - i * 5, gz + i * 11) - 0.5) * 0.78;
    const a = baseA + 0.42 + (i * Math.PI * 2) / nInner + aJit;
    const tr = (isLarge ? 8.2 : 6.9) + hash01(gx + i * 7, gz - i * 3) * 4.6;
    parkTrees += placeVariedParkTree(buckets, placed, px, pz, a, tr, 2.75, 2.95, 4.2, 1.05, seedShift + i, hitsPath, hitsBaseObstacle, ty, clearSpot);
  }
  if (!isLarge) return parkTrees;
  for (let i = 0; i < 4; i++) {
    const aJit = (hash01(gx + i * 13, gz + i * 7) - 0.5) * 0.72;
    const a = baseA + 0.25 + i * (Math.PI * 0.5) + aJit;
    const tr = 13.4 + hash01(gx - i * 9, gz + i * 5) * 5.8;
    parkTrees += placeVariedParkTree(buckets, placed, px, pz, a, tr, 2.85, 3.1, 4.5, 1.08, seedShift + i + 2, hitsPath, hitsBaseObstacle, ty, clearSpot);
  }
  return parkTrees;
}
