/* unity-street-furnishings-geo.js - Batched 3D civil-engineering geometry primitives & materials
   for boulevard trees, traffic signals, STOP signs, cobra streetlamps, hydrants, mailboxes,
   bus-stop shelters, park benches, and pocket-park stone plazas. Strictly <= 4 buckets. */
import { TREE_PAL, pushCanopyBlob, emitStreetTree as emitTreeGeo, emitParkTrees } from './unity-street-trees-geo.js';
import { extendParkPathToSidewalk, emitParkWalkway } from './unity-street-park-paths.js';
export { extendParkPathToSidewalk };

export const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));
export const hash01 = (x, z) => { const s = Math.sin(x * 12.9898 + z * 78.233) * 43758.5453; return s - Math.floor(s); };
export const toW = (cx, cz, cY, sY, lx, lz) => [cx + lx * cY + lz * sY, cz - lx * sY + lz * cY];

function makeGrainTexture(THREE, kind) {
  if (typeof document === 'undefined' || !document.createElement) return null;
  const c = document.createElement('canvas'); c.width = 128; c.height = 128;
  const ctx = c.getContext?.('2d'); if (!ctx) return null;
  const isWood = kind === 'wood';
  ctx.fillStyle = isWood ? '#dfd8ce' : '#e0deda'; ctx.fillRect(0, 0, 128, 128);
  let seed = isWood ? 613 : 419;
  const rnd = () => { seed = (seed * 1664525 + 1013904223) >>> 0; return seed / 4294967296; };
  for (let i = 0; i < (isWood ? 360 : 720); i++) {
    const s = (isWood ? 190 : 184) + Math.floor(rnd() * 62);
    ctx.fillStyle = `rgb(${s},${s - (isWood ? 4 : 2)},${s - (isWood ? 9 : 4)})`;
    ctx.fillRect(Math.floor(rnd() * 128), Math.floor(rnd() * 128), isWood ? 2 : 3, isWood ? 12 + Math.floor(rnd() * 16) : 3);
  }
  const tex = new THREE.CanvasTexture(c); tex.wrapS = tex.wrapT = THREE.RepeatWrapping;
  if (THREE.SRGBColorSpace) tex.colorSpace = THREE.SRGBColorSpace;
  return tex;
}

export function createFurnishingMaterials(THREE) {
  const wTex = makeGrainTexture(THREE, 'wood'), sTex = makeGrainTexture(THREE, 'stone');
  const mats = {
    metal: new THREE.MeshStandardMaterial({ color: 0xffffff, vertexColors: true, roughness: 0.46, metalness: 0.36 }),
    wood: new THREE.MeshStandardMaterial({ color: 0xffffff, map: wTex || null, vertexColors: true, roughness: 0.88, metalness: 0.04 }),
    foliage: new THREE.MeshStandardMaterial({ color: 0xffffff, vertexColors: true, roughness: 0.86, metalness: 0.02, flatShading: true }),
    stone: new THREE.MeshStandardMaterial({ color: 0xffffff, map: sTex || null, vertexColors: true, roughness: 0.92, metalness: 0.02, polygonOffset: true, polygonOffsetFactor: -2, polygonOffsetUnits: -2 })
  };
  return { mats, textures: [wTex, sTex].filter(Boolean) };
}

function pushTri(b, a, c, d, r0, g0, b0, r1, g1, b1, r2, g2, b2, uS = 0.4) {
  b.pos.push(a[0], a[1], a[2], c[0], c[1], c[2], d[0], d[1], d[2]);
  b.uv.push(a[0] * uS, a[2] * uS, c[0] * uS, c[2] * uS, d[0] * uS, d[2] * uS);
  b.col.push(r0, g0, b0, r1, g1, b1, r2, g2, b2);
}

export function pushQuad(b, p0, p1, p2, p3, r, g, bl, uS = 0.4, botS = 1) {
  const br = r * botS, bg = g * botS, bb = bl * botS;
  b.pos.push(p0[0], p0[1], p0[2], p1[0], p1[1], p1[2], p2[0], p2[1], p2[2], p0[0], p0[1], p0[2], p2[0], p2[1], p2[2], p3[0], p3[1], p3[2]);
  b.uv.push(p0[0] * uS, p0[2] * uS, p1[0] * uS, p1[2] * uS, p2[0] * uS, p2[2] * uS, p0[0] * uS, p0[2] * uS, p2[0] * uS, p2[2] * uS, p3[0] * uS, p3[2] * uS);
  b.col.push(r, g, bl, br, bg, bb, br, bg, bb, r, g, bl, br, bg, bb, r, g, bl);
}

export function pushBox(b, cx, cz, cY, sY, x0, x1, z0, z1, yBot, yTop, r, g, bl, capBot = false) {
  const pts = [toW(cx, cz, cY, sY, x0, z0), toW(cx, cz, cY, sY, x0, z1), toW(cx, cz, cY, sY, x1, z1), toW(cx, cz, cY, sY, x1, z0)];
  const top = pts.map(p => [p[0], yTop, p[1]]), bot = pts.map(p => [p[0], yBot, p[1]]);
  pushQuad(b, top[0], top[1], top[2], top[3], r * 1.04, g * 1.04, bl * 1.04, 0.35, 1);
  const sh = [0.92, 0.84, 0.96, 0.80];
  for (let i = 0; i < 4; i++) { const n = (i + 1) & 3, s = sh[i]; pushQuad(b, top[i], bot[i], bot[n], top[n], r * s, g * s, bl * s, 0.45, 0.88); }
  if (capBot) pushQuad(b, bot[3], bot[2], bot[1], bot[0], r * 0.68, g * 0.68, bl * 0.68, 0.35, 1);
}

export function pushPrism(b, cx, cz, yBot, yTop, rBot, rTop, sides, r, g, bl, capTop = true, rot = 0) {
  const step = (Math.PI * 2) / sides, top = [], bot = [];
  for (let i = 0; i < sides; i++) {
    const a = rot + i * step, ca = Math.cos(a), sa = Math.sin(a);
    top.push([cx + ca * rTop, yTop, cz + sa * rTop]);
    bot.push([cx + ca * rBot, yBot, cz + sa * rBot]);
  }
  for (let i = 0; i < sides; i++) {
    const n = (i + 1) % sides, s = 0.84 + 0.16 * Math.cos(rot + i * step - 0.7);
    pushQuad(b, top[i], top[n], bot[n], bot[i], r * s, g * s, bl * s, 0.5, 0.92);
    if (capTop) pushTri(b, [cx, yTop, cz], top[n], top[i], r * 1.05, g * 1.05, bl * 1.05, r * 1.02, g * 1.02, bl * 1.02, r * 1.02, g * 1.02, bl * 1.02, 0.4);
  }
}

export function pushBeam(b, ax, ay, az, bx, by, bz, r0, r1, r, g, bl) {
  const dx = bx - ax, dy = by - ay, dz = bz - az, len = Math.hypot(dx, dy, dz);
  if (len < 0.01) return;
  const fx = dx / len, fy = dy / len, fz = dz / len;
  const ux0 = Math.abs(fy) > 0.9 ? 1 : 0, uy0 = Math.abs(fy) > 0.9 ? 0 : 1;
  let rx = uy0 * fz, ry = -ux0 * fz, rz = ux0 * fy - uy0 * fx;
  const rl = Math.hypot(rx, ry, rz) || 1; rx /= rl; ry /= rl; rz /= rl;
  const vx = fy * rz - fz * ry, vy = fz * rx - fx * rz, vz = fx * ry - fy * rx;
  const mk = (px, py, pz, rad) => [
    [px + (rx + vx) * rad, py + (ry + vy) * rad, pz + (rz + vz) * rad],
    [px + (-rx + vx) * rad, py + (-ry + vy) * rad, pz + (-rz + vz) * rad],
    [px + (-rx - vx) * rad, py + (-ry - vy) * rad, pz + (-rz - vz) * rad],
    [px + (rx - vx) * rad, py + (ry - vy) * rad, pz + (rz - vz) * rad]
  ];
  const A = mk(ax, ay, az, r0), B = mk(bx, by, bz, r1), sh = [1.04, 0.88, 0.74, 0.92];
  for (let i = 0; i < 4; i++) { const n = (i + 1) & 3, s = sh[i]; pushQuad(b, A[i], A[n], B[n], B[i], r * s, g * s, bl * s, 0.45, 1); }
  pushQuad(b, B[0], B[1], B[2], B[3], r * 0.9, g * 0.9, bl * 0.9, 0.45, 1);
}

export function emitStreetTree(buckets, x, y, z, scale = 1, seed = 0.5, withGrate = true, archetype = null) {
  emitTreeGeo(buckets, x, y, z, scale, seed, withGrate, archetype, pushBox);
}

function pushSignalHead(b, cx, cz, cY, sY, yMid, redLit) {
  pushBox(b, cx, cz, cY, sY, -0.17, 0.17, -0.14, 0.14, yMid - 0.50, yMid + 0.50, 0.14, 0.15, 0.17, true);
  const lenses = [
    [yMid + 0.28, redLit ? [1.30, 0.18, 0.12] : [0.34, 0.08, 0.07]],
    [yMid, [0.42, 0.28, 0.07]],
    [yMid - 0.28, redLit ? [0.08, 0.26, 0.12] : [0.16, 1.25, 0.40]]
  ];
  for (let i = 0; i < 3; i++) pushBox(b, cx, cz, cY, sY, -0.10, 0.10, 0.13, 0.17, lenses[i][0] - 0.10, lenses[i][0] + 0.10, lenses[i][1][0], lenses[i][1][1], lenses[i][1][2]);
}

export function emitTrafficSignal(buckets, x, y, z, armYaw, faceYaw, redLit = false) {
  const m = buckets.metal, cA = Math.cos(armYaw), sA = Math.sin(armYaw), cF = Math.cos(faceYaw), sF = Math.sin(faceYaw);
  pushBox(m, x, z, cA, sA, -0.28, 0.28, -0.28, 0.28, y - 0.15, y + 0.18, 0.20, 0.22, 0.25);
  pushPrism(m, x, z, y - 0.15, y + 6.2, 0.16, 0.10, 6, 0.22, 0.24, 0.27, true, 0.3);
  pushBeam(m, x, y + 5.75, z, x + sA * 3.8, y + 5.88, z + cA * 3.8, 0.10, 0.065, 0.22, 0.24, 0.27);
  pushBeam(m, x, y + 4.95, z, x + sA * 1.15, y + 5.78, z + cA * 1.15, 0.055, 0.045, 0.20, 0.22, 0.25);
  pushSignalHead(m, x + sA * 1.85, z + cA * 1.85, cF, sF, y + 5.26, redLit);
  pushSignalHead(m, x + sA * 3.45, z + cA * 3.45, cF, sF, y + 5.32, redLit);
  pushSignalHead(m, x + sF * 0.24, z + cF * 0.24, cF, sF, y + 3.15, redLit);
}

function pushOctagonFace(b, cx, cy, cz, cY, sY, rad, zOff, r, g, bl, back = false) {
  const cW = toW(cx, cz, cY, sY, 0, zOff), center = [cW[0], cy, cW[1]], ring = [];
  for (let i = 0; i < 8; i++) {
    const a = (i + 0.5) * Math.PI * 0.25, p = toW(cx, cz, cY, sY, Math.cos(a) * rad, zOff);
    ring.push([p[0], cy + Math.sin(a) * rad, p[1]]);
  }
  for (let i = 0; i < 8; i++) {
    const n = (i + 1) & 7;
    if (back) pushTri(b, center, ring[n], ring[i], r, g, bl, r, g, bl, r, g, bl, 0.5);
    else pushTri(b, center, ring[i], ring[n], r, g, bl, r, g, bl, r, g, bl, 0.5);
  }
}

export function emitStopSign(buckets, x, y, z, faceYaw) {
  const m = buckets.metal, cY = Math.cos(faceYaw), sY = Math.sin(faceYaw), sy = y + 2.12;
  pushPrism(m, x, z, y - 0.15, y + 2.82, 0.042, 0.036, 4, 0.62, 0.65, 0.69, true, faceYaw);
  pushOctagonFace(m, x, sy, z, cY, sY, 0.40, 0.055, 0.94, 0.95, 0.96, false);
  pushOctagonFace(m, x, sy, z, cY, sY, 0.34, 0.068, 0.88, 0.11, 0.11, false);
  pushOctagonFace(m, x, sy, z, cY, sY, 0.40, 0.030, 0.58, 0.60, 0.63, true);
  pushBox(m, x, z, cY, sY, -0.22, 0.22, 0.065, 0.082, sy - 0.055, sy + 0.055, 0.96, 0.96, 0.96);
  pushBox(m, x, z, cY, sY, -0.44, 0.44, -0.025, 0.025, y + 2.58, y + 2.75, 0.10, 0.44, 0.22, true);
  pushBox(m, x, z, cY, sY, -0.34, 0.34, -0.032, 0.032, y + 2.64, y + 2.69, 0.92, 0.94, 0.92);
  pushBox(m, x, z, cY, sY, -0.025, 0.025, -0.44, 0.44, y + 2.76, y + 2.93, 0.10, 0.44, 0.22, true);
  pushBox(m, x, z, cY, sY, -0.032, 0.032, -0.34, 0.34, y + 2.82, y + 2.87, 0.92, 0.94, 0.92);
}

export function emitStreetLamp(buckets, x, y, z, reachYaw) {
  const m = buckets.metal, cY = Math.cos(reachYaw), sY = Math.sin(reachYaw);
  pushBox(m, x, z, cY, sY, -0.18, 0.18, -0.18, 0.18, y - 0.15, y + 0.42, 0.19, 0.21, 0.24);
  pushPrism(m, x, z, y - 0.15, y + 6.8, 0.125, 0.072, 6, 0.23, 0.25, 0.29, true, reachYaw);
  const mx = x + sY * 0.72, mz = z + cY * 0.72, tx = x + sY * 1.56, tz = z + cY * 1.56;
  pushBeam(m, x, y + 6.32, z, mx, y + 6.76, mz, 0.06, 0.05, 0.24, 0.26, 0.30);
  pushBeam(m, mx, y + 6.76, mz, tx, y + 6.88, tz, 0.05, 0.045, 0.24, 0.26, 0.30);
  pushBox(m, tx, tz, cY, sY, -0.15, 0.15, -0.22, 0.34, y + 6.76, y + 6.94, 0.28, 0.31, 0.35, true);
  pushBox(m, tx, tz, cY, sY, -0.11, 0.11, -0.12, 0.26, y + 6.71, y + 6.77, 1.32, 1.26, 1.06, true);
}

export function emitFireHydrant(buckets, x, y, z, yaw) {
  const m = buckets.metal, cY = Math.cos(yaw), sY = Math.sin(yaw);
  pushPrism(m, x, z, y - 0.15, y + 0.09, 0.18, 0.16, 6, 0.68, 0.12, 0.10, true, yaw);
  pushPrism(m, x, z, y + 0.06, y + 0.62, 0.125, 0.115, 6, 0.86, 0.13, 0.11, true, yaw);
  pushPrism(m, x, z, y + 0.58, y + 0.66, 0.155, 0.145, 6, 0.88, 0.15, 0.12, true, yaw);
  pushPrism(m, x, z, y + 0.65, y + 0.78, 0.12, 0.045, 6, 0.82, 0.14, 0.11, true, yaw);
  pushBox(m, x, z, cY, sY, -0.21, 0.21, -0.055, 0.055, y + 0.42, y + 0.53, 0.78, 0.74, 0.58, true);
  pushBox(m, x, z, cY, sY, -0.06, 0.06, 0.08, 0.19, y + 0.36, y + 0.49, 0.78, 0.74, 0.58, true);
}

export function emitMailbox(buckets, x, y, z, streetYaw) {
  const cY = Math.cos(streetYaw), sY = Math.sin(streetYaw);
  pushBox(buckets.wood, x, z, cY, sY, -0.055, 0.055, -0.055, 0.055, y - 0.15, y + 1.06, 0.48, 0.35, 0.24);
  pushBox(buckets.wood, x, z, cY, sY, -0.08, 0.08, -0.18, 0.22, y + 0.99, y + 1.06, 0.46, 0.34, 0.23, true);
  pushBox(buckets.metal, x, z, cY, sY, -0.11, 0.11, -0.22, 0.26, y + 1.06, y + 1.24, 0.21, 0.24, 0.29, true);
  pushBox(buckets.metal, x, z, cY, sY, -0.08, 0.08, -0.22, 0.26, y + 1.24, y + 1.31, 0.24, 0.27, 0.33);
  pushBox(buckets.metal, x, z, cY, sY, 0.11, 0.14, 0.06, 0.13, y + 1.14, y + 1.36, 0.88, 0.14, 0.12, true);
}

export function emitParkBench(buckets, x, y, z, yaw, len = 1.9) {
  const cY = Math.cos(yaw), sY = Math.sin(yaw), hw = len * 0.5;
  const xs = len > 2.0 ? [-hw + 0.14, 0, hw - 0.14] : [-hw + 0.14, hw - 0.14];
  for (let i = 0; i < xs.length; i++) {
    const lx = xs[i];
    pushBox(buckets.metal, x, z, cY, sY, lx - 0.04, lx + 0.04, -0.24, 0.24, y - 0.15, y + 0.45, 0.18, 0.20, 0.23);
    pushBox(buckets.metal, x, z, cY, sY, lx - 0.035, lx + 0.035, -0.26, -0.18, y + 0.45, y + 0.88, 0.18, 0.20, 0.23);
  }
  pushBox(buckets.wood, x, z, cY, sY, -hw, hw, -0.22, 0.26, y + 0.44, y + 0.51, 0.56, 0.39, 0.24, true);
  pushBox(buckets.wood, x, z, cY, sY, -hw, hw, -0.26, -0.18, y + 0.66, y + 0.87, 0.53, 0.37, 0.22, true);
}

export function emitBusShelter(buckets, x, y, z, streetYaw) {
  const m = buckets.metal, cY = Math.cos(streetYaw), sY = Math.sin(streetYaw);
  pushBox(buckets.stone, x, z, cY, sY, -1.82, 1.82, -0.86, 0.86, y - 0.22, y + 0.06, 0.62, 0.61, 0.58);
  for (const [cx0, cz0] of [[-1.62, -0.64], [1.62, -0.64], [-1.62, 0.54], [1.62, 0.54]]) {
    pushBox(m, x, z, cY, sY, cx0 - 0.055, cx0 + 0.055, cz0 - 0.055, cz0 + 0.055, y - 0.20, y + 2.52, 0.19, 0.22, 0.26);
  }
  pushBox(m, x, z, cY, sY, -1.80, 1.80, -0.82, 0.94, y + 2.46, y + 2.60, 0.22, 0.25, 0.30, true);
  pushBox(m, x, z, cY, sY, -1.56, 1.56, -0.67, -0.61, y + 0.28, y + 2.34, 0.22, 0.29, 0.37, true);
  pushBox(m, x, z, cY, sY, -1.65, -1.59, -0.64, 0.52, y + 0.28, y + 2.34, 0.23, 0.30, 0.38, true);
  const bP = toW(x, z, cY, sY, 0, -0.24), sP = toW(x, z, cY, sY, 2.22, 0.42);
  emitParkBench(buckets, bP[0], y + 0.04, bP[1], streetYaw, 2.25);
  pushPrism(m, sP[0], sP[1], y - 0.15, y + 2.75, 0.045, 0.04, 4, 0.60, 0.63, 0.67, true, streetYaw);
  pushBox(m, sP[0], sP[1], cY, sY, -0.24, 0.24, -0.03, 0.03, y + 2.15, y + 2.68, 0.13, 0.39, 0.78, true);
  pushBox(m, sP[0], sP[1], cY, sY, -0.17, 0.17, -0.04, 0.04, y + 2.44, y + 2.60, 0.94, 0.96, 0.98);
}

export function emitParkShrubBed(buckets, x, z, yaw, len, ty) {
  const cY = Math.cos(yaw), sY = Math.sin(yaw), hl = len * 0.5, hw = 0.78;
  const y0 = ty(x, z);
  pushBox(buckets.wood, x, z, cY, sY, -hl, hl, -hw, hw, y0 - 0.18, y0 + 0.30, 0.44, 0.31, 0.20);
  pushBox(buckets.stone, x, z, cY, sY, -hl + 0.10, hl - 0.10, -hw + 0.10, hw - 0.10, y0 + 0.24, y0 + 0.32, 0.23, 0.17, 0.12);
  const count = Math.max(2, Math.round(len / 1.15));
  for (let i = 0; i < count; i++) {
    const t = count === 1 ? 0 : ((i / (count - 1)) - 0.5) * (len - 0.75);
    const p = toW(x, z, cY, sY, t, (hash01(x + i * 3, z - i) - 0.5) * 0.26);
    const pal = TREE_PAL[Math.floor(hash01(p[0], p[1] + i * 7) * TREE_PAL.length) % TREE_PAL.length];
    const rad = 0.48 + hash01(p[1], p[0] + i * 5) * 0.18;
    pushCanopyBlob(buckets.foliage, p[0], ty(p[0], p[1]) + 0.56, p[1], rad * 1.12, rad * 0.74, rad * 1.05, pal, hash01(p[0] * 0.3, p[1] * 0.3));
  }
}

function liftRingBand(a, b, ty, lift = 0.12) {
  for (let i = 0; i < a.length; i++) {
    const n = (i + 1) % a.length, mx = (a[i][0] + a[n][0] + b[i][0] + b[n][0]) * 0.25, mz = (a[i][2] + a[n][2] + b[i][2] + b[n][2]) * 0.25;
    const def = Math.max(0, ty(mx, mz) + lift - Math.min((a[i][1] + b[n][1]) * 0.5, (a[n][1] + b[i][1]) * 0.5));
    a[i][1] += def; a[n][1] += def; b[i][1] += def; b[n][1] += def;
  }
}
export function emitPocketParkStone(buckets, px, pz, paths, ty, isLarge = false) {
  const st = buckets.stone, sides = 16, step = (Math.PI * 2) / sides;
  const cBase = ty(px, pz) + 0.14, pTopY = cBase + 0.48, pBotY = cBase - 0.35, soilY = cBase + 0.36;
  const ring = rad => Array.from({ length: sides }, (_, i) => { const a = i * step, wx = px + Math.cos(a) * rad, wz = pz + Math.sin(a) * rad; return [wx, ty(wx, wz) + 0.14, wz]; });
  const flatRing = (rad, y) => Array.from({ length: sides }, (_, i) => [px + Math.cos(i * step) * rad, y, pz + Math.sin(i * step) * rad]);
  const rIn = isLarge ? 1.95 : 1.65, rMid = isLarge ? 6.20 : 5.15, rOut = isLarge ? 6.65 : 5.55;
  const r0 = ring(rIn), rA = ring((rIn + rMid) * 0.5), r1 = ring(rMid), r2 = ring(rOut);
  liftRingBand(r0, rA, ty); liftRingBand(rA, r1, ty); liftRingBand(r1, r2, ty);
  const pOutT = flatRing(rIn, pTopY), pOutB = flatRing(rIn, pBotY), pInT = flatRing(rIn - 0.33, pTopY), pSoil = flatRing(rIn - 0.33, soilY);
  for (let i = 0; i < sides; i++) {
    const n = (i + 1) % sides, sh = 0.86 + 0.14 * Math.cos(i * step - 0.7);
    pushQuad(st, r0[i], r0[n], rA[n], rA[i], 0.68, 0.64, 0.57, 0.26, 0.97);
    pushQuad(st, rA[i], rA[n], r1[n], r1[i], 0.68, 0.64, 0.57, 0.26, 0.97);
    pushQuad(st, r1[i], r1[n], r2[n], r2[i], 0.54, 0.52, 0.49, 0.35, 0.95);
    pushQuad(st, r2[i], r2[n], [r2[n][0], r2[n][1] - 0.45, r2[n][2]], [r2[i][0], r2[i][1] - 0.45, r2[i][2]], 0.42, 0.41, 0.39, 0.4, 0.85);
    pushQuad(st, pOutT[i], pOutT[n], pOutB[n], pOutB[i], 0.64 * sh, 0.61 * sh, 0.56 * sh, 0.42, 0.88);
    pushQuad(st, pInT[i], pInT[n], pOutT[n], pOutT[i], 0.75, 0.72, 0.66, 0.36, 0.98);
    pushQuad(st, pInT[n], pInT[i], pSoil[i], pSoil[n], 0.48, 0.46, 0.42, 0.42, 0.86);
    pushTri(st, [px, soilY + 0.08, pz], pSoil[n], pSoil[i], 0.22, 0.16, 0.11, 0.18, 0.13, 0.09, 0.18, 0.13, 0.09, 0.35);
  }
  const sPal = TREE_PAL[Math.floor(hash01(px * 0.2, pz * 0.2) * TREE_PAL.length) % TREE_PAL.length];
  pushCanopyBlob(buckets.foliage, px, soilY + 0.48, pz, isLarge ? 0.96 : 0.78, isLarge ? 0.62 : 0.52, isLarge ? 0.92 : 0.76, sPal, hash01(px, pz));
  if (isLarge) for (let i = 0; i < 3; i++) {
    const a = i * 2.09 + hash01(px + i, pz) * 0.8;
    pushCanopyBlob(buckets.foliage, px + Math.cos(a) * 0.72, soilY + 0.38, pz + Math.sin(a) * 0.72, 0.58, 0.42, 0.56, TREE_PAL[(i + 1) % TREE_PAL.length], hash01(px - i, pz + i));
  }
  const startD = isLarge ? 5.65 : 4.65, pathHalf = isLarge ? 1.25 : 1.1;
  if (!paths.length) {
    const lIn = ring(rOut + 1.0), lOut = ring(rOut + 2.4); liftRingBand(lIn, lOut, ty);
    for (let i = 0; i < sides; i++) {
      const n = (i + 1) % sides;
      pushQuad(st, lIn[i], lIn[n], lOut[n], lOut[i], 0.65, 0.62, 0.55, 0.28, 0.98);
      pushQuad(st, lOut[i], lOut[n], [lOut[n][0], lOut[n][1] - 0.45, lOut[n][2]], [lOut[i][0], lOut[i][1] - 0.45, lOut[i][2]], 0.45, 0.44, 0.41, 0.4, 0.88);
    }
    for (const k of [0, sides >> 1]) { const n = (k + 1) % sides; pushQuad(st, r2[k], r2[n], lIn[n], lIn[k], 0.65, 0.62, 0.55, 0.28, 0.98); }
    return;
  }
  for (const path of paths) emitParkWalkway(st, px, pz, path, startD, pathHalf, ty, pushQuad);
}
function emitParkBenchesAndBeds(buckets, site, hitsPath, sp, cars, ty, clearSpot, corridors, cpBounds) {
  const { px, pz, gx, gz, paths, isLarge } = site;
  const baseA = paths.length ? Math.atan2(paths[0].uz, paths[0].ux) : hash01(gx * 7, gz * 13) * Math.PI * 2;
  const benchAng = [], maxBench = isLarge ? 4 : 3, bRad = isLarge ? 5.25 : 4.35;
  for (let i = 0; i < 8 && benchAng.length < maxBench; i++) {
    const a = baseA + 0.44 + i * (Math.PI * 0.25) + (hash01(gx + i * 3, gz - i) - 0.5) * 0.22;
    if (paths.some(p => Math.cos(a) * p.ux + Math.sin(a) * p.uz > 0.76) || benchAng.some(pa => Math.cos(a - pa) > 0.35)) continue;
    const bx = px + Math.cos(a) * bRad, bz = pz + Math.sin(a) * bRad;
    if (!hitsPath(bx, bz, 2.45) && !sp.hitsRoad(bx, bz, 2.95) && !cars.inCarPark(bx, bz, 0) && !cars.nearParkedCar(bx, bz, 3.6) && !pointInDrivewayCorridor(corridors, bx, bz, 0.5) && !pointInCarParkBounds(cpBounds, bx, bz, 1) && !hitsBaseObstacle(bx, bz, 0.8)) {
      emitParkBench(buckets, bx, ty(bx, bz) + 0.14, bz, Math.atan2(px - bx, pz - bz), 1.85); benchAng.push(a);
    }
  }
  const bedClear = (sx, sz, yaw, len) => {
    const cY = Math.cos(yaw), sY = Math.sin(yaw), hl = len * 0.5 + 0.35;
    return !hitsPath(sx, sz, 2.55) && !hitsPath(sx - cY * hl, sz + sY * hl, 2.20) && !hitsPath(sx + cY * hl, sz - sY * hl, 2.20);
  };
  const nBeds = isLarge ? 4 : 2, bedRad = paths.length ? (isLarge ? 7.65 : 6.45) : (isLarge ? 9.85 : 8.75), radLen = isLarge ? 3.2 : 2.4;
  for (let i = 0; i < nBeds; i++) {
    const a = baseA + 0.78 + (i * Math.PI * 2) / nBeds, sx = px + Math.cos(a) * bedRad, sz = pz + Math.sin(a) * bedRad;
    const yaw = Math.atan2(px - sx, pz - sz);
    if (bedClear(sx, sz, yaw, radLen) && clearSpot(sx, sz, 2.95, 3.2)) emitParkShrubBed(buckets, sx, sz, yaw, radLen, ty);
  }
  if (!paths.length || paths[0].len < 13) return;
  const p0 = paths[0], d = Math.min(p0.len - 4.2, isLarge ? 12.5 : 9.5), flankYaw = Math.atan2(-p0.uz, p0.ux);
  for (const sgn of [-1, 1]) {
    const sx = px + p0.ux * d - p0.uz * sgn * 3.05, sz = pz + p0.uz * d + p0.ux * sgn * 3.05;
    if (bedClear(sx, sz, flankYaw, 2.8) && clearSpot(sx, sz, 2.95, 3.0)) emitParkShrubBed(buckets, sx, sz, flankYaw, 2.8, ty);
  }
}

export function emitParkDressing(buckets, site, sp, cars, ty, clearSpot, corridors, cpBounds) {
  const { px, pz, paths, isLarge } = site;
  emitPocketParkStone(buckets, px, pz, paths, ty, isLarge);
  const hitsPath = (x, z, pad) => paths.some(p => {
    const dx = x - px, dz = z - pz, proj = dx * p.ux + dz * p.uz;
    return proj > 4.2 && proj < p.len + 1.2 && Math.abs(dx * -p.uz + dz * p.ux) < pad;
  });
  emitParkBenchesAndBeds(buckets, site, hitsPath, sp, cars, ty, clearSpot, corridors, cpBounds);
  return emitParkTrees(buckets, site, hitsPath, hitsBaseObstacle, ty, clearSpot);
}

let lastParksSig = '';
export function publishPocketParks(list) {
  if (typeof window === 'undefined' || !Array.isArray(list)) return;
  const sig = list.map(p => `${p.px.toFixed(1)},${p.pz.toFixed(1)},${(p.rOut || 5.5).toFixed(1)}:${(p.paths || []).map(pt => `${pt.ux.toFixed(2)},${pt.uz.toFixed(2)},${pt.len.toFixed(1)}`).join(';')}`).join('|');
  if (sig === lastParksSig && Array.isArray(window.__zomberaPocketParks)) return;
  lastParksSig = sig;
  const ver = (window.__zomberaPocketParksVer || 0) + 1;
  window.__zomberaPocketParks = list; window.__zomberaPocketParksVer = ver;
  const cbs = Array.isArray(window.__zomberaParkListeners) ? window.__zomberaParkListeners.slice() : [];
  for (const fn of cbs) { try { if (typeof fn === 'function') fn(list, ver); } catch { } }
}

function registerWindowListener(key, owner, fn) {
  if (typeof window === 'undefined' || typeof fn !== 'function') return () => {};
  const list = (window[key] = Array.isArray(window[key]) ? window[key] : []);
  for (let i = list.length - 1; i >= 0; i--) if (list[i]?._zomberaOwner === owner) list.splice(i, 1);
  fn._zomberaOwner = owner; list.push(fn);
  return () => { const idx = list.indexOf(fn); if (idx >= 0) list.splice(idx, 1); };
}
export const getBaseObstacles = () => (typeof window !== 'undefined' && Array.isArray(window.__zomberaBaseObstacles)) ? window.__zomberaBaseObstacles : [];
export function hitsBaseObstacle(x, z, pad = 0) {
  for (const o of getBaseObstacles()) {
    if (!o) continue;
    const lim = (Number(o.r) || 0) + pad;
    if ((x - o.x) ** 2 + (z - o.z) ** 2 < lim * lim) return true;
  }
  return false;
}
export const registerBaseListener = (owner, fn) => registerWindowListener('__zomberaBaseListeners', owner, fn);
export const getLotRegistry = () => (typeof window !== 'undefined' && window.__zomberaLotRegistry) || null;
export const registerLotListener = (owner, fn) => registerWindowListener('__zomberaLotListeners', owner, fn);

export function pointInDrivewayCorridor(corridors, x, z, extraPad = 0) {
  if (!Array.isArray(corridors) || !corridors.length) return false;
  for (let i = 0; i < corridors.length; i++) {
    const c = corridors[i]; if (!c) continue;
    const dx = c.x1 - c.x0, dz = c.z1 - c.z0, len = Math.hypot(dx, dz), r = (Number(c.halfW) || 2.5) + 3.5 + extraPad;
    if (len > 1e-4) {
      const ux = dx / len, uz = dz / len, proj = clamp((x - c.x0) * ux + (z - c.z0) * uz, -2.5, len + 2.5);
      if ((c.x0 + ux * proj - x) ** 2 + (c.z0 + uz * proj - z) ** 2 <= r * r) return true;
    } else if ((x - c.x0) ** 2 + (z - c.z0) ** 2 <= (r + 2.5) ** 2) return true;
  }
  return false;
}
export function pointInCarParkBounds(bounds, x, z, pad = 0) {
  if (!Array.isArray(bounds) || !bounds.length) return false;
  for (let i = 0; i < bounds.length; i++) {
    const b = bounds[i]; if (!b) continue;
    const dx = x - b.cx, dz = z - b.cz, c = Math.cos(b.yaw || 0), s = Math.sin(b.yaw || 0);
    if (Math.abs(dx * c - dz * s) <= (Number(b.halfW) || 0) + pad && Math.abs(dx * s + dz * c) <= (Number(b.halfD) || 0) + pad) return true;
  }
  return false;
}
export function publishRoadSegments(segs, stride, seedId = '') {
  if (typeof window === 'undefined' || !segs || segs.length < stride) return;
  const prev = window.__zomberaRoadSegs, st = Math.max(5, Number(stride) || 6);
  const nextCnt = Math.floor(segs.length / st), prevCnt = prev?.segs ? Math.floor(prev.segs.length / Math.max(5, Number(prev.stride) || 5)) : 0;
  if (prev && (!seedId || !prev.seedId || prev.seedId === seedId) && nextCnt < prevCnt) return;
  window.__zomberaRoadSegs = { segs, stride: st, seedId: seedId || prev?.seedId || '', version: (prev?.version || 0) + 1 };
}

function indexRoadVerts(grid, pos, norm, fx, fz, lim, cell) {
  if (!pos || pos.length < 9) return;
  for (let i = 0; i + 2 < pos.length; i += 3) {
    const vx = pos[i], vy = pos[i + 1], vz = pos[i + 2];
    if (Math.abs(vx - fx) > lim || Math.abs(vz - fz) > lim) continue;
    if (norm && norm[i + 1] < 0.72) continue;
    const k = `${Math.floor(vx / cell)},${Math.floor(vz / cell)}`, a = grid.get(k);
    if (a) a.push(vx, vy, vz); else grid.set(k, [vx, vy, vz]);
  }
}

export function createRoadHeightSampler(vp, extra, fx, fz, rad) {
  const cell = 12, lim = rad + 85, grid = new Map(), rMesh = vp?.world?.realRoadMesh;
  if (rMesh?.geometry?.attributes?.position?.array) indexRoadVerts(grid, rMesh.geometry.attributes.position.array, rMesh.geometry.attributes.normal?.array, fx, fz, lim, cell);
  const hasMesh = grid.size > 0;
  if (!hasMesh && vp?.world?.roadsGroup?.children) for (const ch of vp.world.roadsGroup.children) {
    if (ch?.isMesh && ch.geometry?.attributes?.position?.array) indexRoadVerts(grid, ch.geometry.attributes.position.array, null, fx, fz, lim, cell);
  }
  const queryNearest = (qx, qz, maxD2) => {
    const gx = Math.floor(qx / cell), gz = Math.floor(qz / cell); let bestY = NaN, bestD2 = maxD2;
    for (let dx = -1; dx <= 1; dx++) for (let dz = -1; dz <= 1; dz++) {
      const arr = grid.get(`${gx + dx},${gz + dz}`); if (!arr) continue;
      for (let j = 0; j + 2 < arr.length; j += 3) { const d2 = (arr[j] - qx) ** 2 + (arr[j + 2] - qz) ** 2; if (d2 < bestD2) { bestD2 = d2; bestY = arr[j + 1]; } }
    }
    return { y: bestY, dist: bestD2 < maxD2 ? Math.sqrt(bestD2) : Infinity };
  };
  const fn = (qx, qz) => { const ey = extra?.roadYAt?.(qx, qz); return Number.isFinite(ey) ? ey : (grid.size ? queryNearest(qx, qz, 25).y : NaN); };
  fn.hasMesh = hasMesh;
  fn.nearDist = (qx, qz, maxD = 8) => (grid.size ? queryNearest(qx, qz, maxD * maxD).dist : Infinity);
  return fn;
}
function sampleCellTriY(hA, hB, hC, hD, tx, tz, alt) {
  if (alt) return tz >= tx ? hA + (hC - hA) * tz + (hD - hC) * tx : hA + (hB - hA) * tx + (hD - hB) * tz;
  return tx + tz <= 1 ? hA + (hB - hA) * tx + (hC - hA) * tz : hD + (hC - hD) * (1 - tx) + (hB - hD) * (1 - tz);
}
export function createTerrainSurfaceSampler(vp, fallbackTy) {
  const t = vp?.world?.terrain, pos = vp?.world?.terrainApi?.mesh?.geometry?.attributes?.position?.array;
  const hArr = t?.heights, W = t?.W | 0, H = t?.H | 0, cell = Number(t?.cell) || 0, usePos = Boolean(pos && pos.length >= W * H * 3);
  if (!t || W < 2 || H < 2 || cell <= 0 || (!usePos && (!hArr || hArr.length < W * H))) return fallbackTy;
  const ox = Number(t.ox) || 0, oz = Number(t.oz) || 0, sea = Number.isFinite(t.seaLevel) ? t.seaLevel : -1e5, vy = k => (usePos ? pos[k * 3 + 1] : hArr[k]);
  return (x, z) => {
    const fb = fallbackTy ? fallbackTy(x, z) : NaN, fx = clamp((x - ox) / cell - 0.5, 0, W - 1.001), fz = clamp((z - oz) / cell - 0.5, 0, H - 1.001);
    const ix = Math.floor(fx), iz = Math.floor(fz), a = iz * W + ix, hA = vy(a), hB = vy(a + 1), hC = vy(a + W), hD = vy(a + W + 1);
    const alt = Math.min(hA, hB, hC, hD) <= sea + 2.5 && Math.max(hA, hB, hC, hD) >= sea - 2.5 && Math.abs(hA - hD) < Math.abs(hB - hC);
    const triY = sampleCellTriY(hA, hB, hC, hD, fx - ix, fz - iz, alt);
    return Number.isFinite(fb) ? Math.max(fb, triY) : triY;
  };
}
export function isSideGuardrailed(rx, rz, nx, nz, tx, tz, hw, roadY, ty, roadYAt) {
  const sideOff = hw + 1.45;
  for (const sOff of [-3.5, 0, 3.5]) {
    const cx = rx + tx * sOff, cz = rz + tz * sOff, rawS = sOff === 0 ? roadY : (roadYAt ? roadYAt(cx, cz) : NaN);
    const baseY = Number.isFinite(rawS) ? rawS : (ty(cx, cz) + Math.max(0.18, roadY - ty(rx, rz)));
    const sx = cx + nx * sideOff, sz = cz + nz * sideOff, ySide = baseY + 0.13;
    const d26 = ySide - ty(sx + nx * 2.6, sz + nz * 2.6), d35 = ySide - ty(sx + nx * 3.5, sz + nz * 3.5), d55 = ySide - ty(sx + nx * 5.5, sz + nz * 5.5);
    const d90 = ySide - ty(sx + nx * 9.0, sz + nz * 9.0), d140 = ySide - ty(sx + nx * 14.0, sz + nz * 14.0);
    if (d26 > 0.55 || d35 > 0.65 || d55 > 0.72 || d90 > 1.25 || (d55 > 0.48 && d140 > 1.70)) return true;
  }
  return false;
}
export function isParkRoadConnectionSafe(parkY, ux, uz, pathLen, wx, wz, maxStepSlope, nr, ty, roadYAt) {
  if (!nr || nr.seg.cls === 0 || maxStepSlope > 0.24) return false;
  const rx = nr.rx, rz = nr.rz, vx = wx - rx, vz = wz - rz, vl = Math.hypot(vx, vz) || 1, nx = vx / vl, nz = vz / vl, hw = nr.seg.hw, groundY = ty(rx, rz);
  const edgeX = rx + nx * hw, edgeZ = rz + nz * hw, edgeGroundY = ty(edgeX, edgeZ);
  const rawY = roadYAt ? roadYAt(rx, rz) : NaN, rawEdgeY = Number.isFinite(rawY) ? rawY : (roadYAt ? roadYAt(edgeX, edgeZ) : NaN);
  const roadY = Number.isFinite(rawEdgeY) ? rawEdgeY : groundY;
  if (isSideGuardrailed(rx, rz, nx, nz, nr.seg.ux || -nz, nr.seg.uz || nx, hw, roadY, ty, roadYAt)) return false;
  const shoulderY = ty(rx + nx * 3.5, rz + nz * 3.5), outerY = ty(rx + nx * (hw + 3.5), rz + nz * (hw + 3.5));
  if (Math.abs(roadY - groundY) > 0.55 || Math.abs(roadY - shoulderY) > 0.55 || Math.abs(roadY - edgeGroundY) > 0.55 || Math.abs(roadY - ty(wx, wz)) > 0.45) return false;
  if (Math.abs(roadY - outerY) / (hw + 3.5) > 0.16 || Math.abs(edgeGroundY - outerY) / 3.5 > 0.16 || Math.abs(roadY - parkY) / Math.max(1, pathLen) > 0.16) return false;
  return Math.abs(roadY - ty(wx - ux * 4.0, wz - uz * 4.0)) / 4.0 <= 0.16;
}
export function isJunctionBackedByRoadMesh(j, roadYAt) {
  if (!roadYAt?.hasMesh) return true;
  if (roadYAt.nearDist(j.x, j.z, 5.0) > 3.5) return false;
  let validArms = 0;
  for (let i = 0; i < j.arms.length; i++) {
    const a = j.arms[i];
    if (roadYAt.nearDist(j.x + a.ux * 6.5, j.z + a.uz * 6.5, 5.0) <= 3.2 && roadYAt.nearDist(j.x + a.ux * 10.5, j.z + a.uz * 10.5, 5.0) <= 3.2) validArms++;
  }
  return validArms >= 3;
}
export function isJunctionSignSpotValid(j, pick, pt, roadYAt, sp, ty) {
  const maxHw = j.arms.reduce((m, a) => Math.max(m, a.hw), 3.5);
  if (Math.hypot(pt.x - j.x, pt.z - j.z) > maxHw + 6.5) return false;
  const nr = sp.nearestRoad(pt.x, pt.z, 18, 0); if (!nr) return false;
  const edgeDist = nr.dist - nr.seg.hw;
  if (edgeDist < 1.5 || edgeDist > 4.2 || (roadYAt?.hasMesh && roadYAt.nearDist(nr.rx, nr.rz, 5.0) > 3.5)) return false;
  const rry = roadYAt ? roadYAt(nr.rx, nr.rz) : NaN, jry = roadYAt ? roadYAt(j.x, j.z) : NaN;
  if (roadYAt?.hasMesh && !Number.isFinite(rry) && !Number.isFinite(jry)) return false;
  const refY = Number.isFinite(rry) ? rry : (Number.isFinite(jry) ? jry : ty(nr.rx, nr.rz)), py = ty(pt.x, pt.z);
  return Math.abs(py - refY) <= 0.75 && (refY - py) <= 0.55;
}
