/* unity-base-garden-pad.js - Terrain-conforming compacted-gravel work pad, weathered timber
   curbing, and connecting spur walkway linking the starter garden beds to the nearby park path
   or boulevard sidewalk. Zero external URLs, strictly low-poly batched geometry. */

function makeGravelTexture(THREE) {
  if (typeof document === 'undefined' || !document.createElement) return null;
  const c = document.createElement('canvas'); c.width = 128; c.height = 128;
  const ctx = c.getContext?.('2d'); if (!ctx) return null;
  ctx.fillStyle = '#c4b69e'; ctx.fillRect(0, 0, 128, 128);
  let seed = 827;
  const rnd = () => { seed = (seed * 1664525 + 1013904223) >>> 0; return seed / 4294967296; };
  for (let i = 0; i < 1100; i++) {
    const shade = 152 + Math.floor(rnd() * 76);
    const warm = Math.floor(rnd() * 14);
    ctx.fillStyle = `rgb(${shade + warm},${shade + (warm >> 1)},${Math.max(100, shade - 14)})`;
    const sz = 1 + (rnd() > 0.72 ? 2 : 1);
    ctx.fillRect(Math.floor(rnd() * 128), Math.floor(rnd() * 128), sz, sz);
  }
  const tex = new THREE.CanvasTexture(c);
  tex.wrapS = tex.wrapT = THREE.RepeatWrapping;
  if (THREE.SRGBColorSpace) tex.colorSpace = THREE.SRGBColorSpace;
  tex.anisotropy = 4; tex.needsUpdate = true;
  return tex;
}

function pushQuad(b, p0, p1, p2, p3, r, g, bl, uS = 0.45, botS = 1) {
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

function pushCurbBeam(b, ax, az, bx, bz, halfW, hTop, hBot, sampleY, r, g, bl) {
  const dx = bx - ax, dz = bz - az, len = Math.hypot(dx, dz);
  if (len < 0.18) return;
  const steps = Math.max(1, Math.ceil(len / 1.8));
  const nx = (-dz / len) * halfW, nz = (dx / len) * halfW;
  for (let i = 0; i < steps; i++) {
    const t0 = i / steps, t1 = (i + 1) / steps;
    const x0 = ax + dx * t0, z0 = az + dz * t0, x1 = ax + dx * t1, z1 = az + dz * t1;
    const y0 = sampleY(x0, z0), y1 = sampleY(x1, z1);
    const tl0 = [x0 - nx, y0 + hTop, z0 - nz], tr0 = [x0 + nx, y0 + hTop, z0 + nz];
    const tl1 = [x1 - nx, y1 + hTop, z1 - nz], tr1 = [x1 + nx, y1 + hTop, z1 + nz];
    const bl0 = [x0 - nx, y0 - hBot, z0 - nz], br0 = [x0 + nx, y0 - hBot, z0 + nz];
    const bl1 = [x1 - nx, y1 - hBot, z1 - nz], br1 = [x1 + nx, y1 - hBot, z1 + nz];
    pushQuad(b, tl0, tr0, tr1, tl1, r * 1.04, g * 1.04, bl * 1.04, 0.5, 1);
    pushQuad(b, tr0, br0, br1, tr1, r * 0.86, g * 0.86, bl * 0.86, 0.5, 0.85);
    pushQuad(b, tl1, bl1, bl0, tl0, r * 0.82, g * 0.82, bl * 0.82, 0.5, 0.85);
    if (i === 0) pushQuad(b, tl0, bl0, br0, tr0, r * 0.78, g * 0.78, bl * 0.78, 0.5, 0.85);
    if (i === steps - 1) pushQuad(b, tr1, br1, bl1, tl1, r * 0.78, g * 0.78, bl * 0.78, 0.5, 0.85);
  }
}

function collectGardenProps(farmEntries, powerEntries) {
  const farms = [];
  for (const e of farmEntries.values()) {
    if (Number.isFinite(e.x) && Number.isFinite(e.z)) farms.push({ x: e.x, z: e.z, r: 1.38 });
  }
  if (!farms.length) return [];
  let cx = 0, cz = 0;
  for (const f of farms) { cx += f.x; cz += f.z; }
  cx /= farms.length; cz /= farms.length;
  const props = farms.slice();
  for (const e of powerEntries.values()) {
    if (!Number.isFinite(e.x) || !Number.isFinite(e.z)) continue;
    if ((e.x - cx) ** 2 + (e.z - cz) ** 2 <= 16 * 16) props.push({ x: e.x, z: e.z, r: 1.05 });
  }
  return props;
}

function computePadFrame(props, safe) {
  const ux = Number.isFinite(safe?.ux) && Math.hypot(safe.ux, safe.uz) > 0.5 ? safe.ux : 1;
  const uz = Number.isFinite(safe?.uz) && Math.hypot(safe.ux, safe.uz) > 0.5 ? safe.uz : 0;
  const ul = Math.hypot(ux, uz) || 1;
  const ax = ux / ul, az = uz / ul, bx = -az, bz = ax;
  let cx = 0, cz = 0;
  for (const p of props) { cx += p.x; cz += p.z; }
  cx /= props.length; cz /= props.length;
  let u0 = Infinity, u1 = -Infinity, v0 = Infinity, v1 = -Infinity;
  const margin = 0.85;
  for (const p of props) {
    const dx = p.x - cx, dz = p.z - cz;
    const u = dx * ax + dz * az, v = dx * bx + dz * bz;
    u0 = Math.min(u0, u - p.r - margin); u1 = Math.max(u1, u + p.r + margin);
    v0 = Math.min(v0, v - p.r - margin); v1 = Math.max(v1, v + p.r + margin);
  }
  const toW = (u, v) => [cx + ax * u + bx * v, cz + az * u + bz * v];
  return { cx, cz, ax, az, bx, bz, u0, u1, v0, v1, toW };
}

function spurCrossesRoad(ax, az, bx, bz, roadSrc) {
  const segs = roadSrc?.segs, st = roadSrc?.stride || 6;
  if (!segs || segs.length < st) return false;
  for (let k = 1; k <= 6; k++) {
    const f = k / 7, x = ax + (bx - ax) * f, z = az + (bz - az) * f;
    for (let i = 0; i + st - 1 < segs.length; i += st) {
      const s0x = segs[i], s0z = segs[i + 1], s1x = segs[i + 2], s1z = segs[i + 3], pad = (Number(segs[i + 4]) || 3.5) + 0.55;
      if (Math.abs((s0x + s1x) * 0.5 - x) > pad + 35 || Math.abs((s0z + s1z) * 0.5 - z) > pad + 35) continue;
      const dx = s1x - s0x, dz = s1z - s0z, l2 = dx * dx + dz * dz;
      const t = l2 > 1e-4 ? Math.max(0, Math.min(1, ((x - s0x) * dx + (z - s0z) * dz) / l2)) : 0;
      if ((s0x + dx * t - x) ** 2 + (s0z + dz * t - z) ** 2 < pad * pad) return true;
    }
  }
  return false;
}

function findSpurTarget(pad, roadSrc) {
  const parks = typeof window !== 'undefined' && Array.isArray(window.__zomberaPocketParks) ? window.__zomberaPocketParks : [];
  let best = null, bestD2 = 26 * 26;
  const tryCand = (tx, tz, targetYOff, kind) => {
    const d2 = (tx - pad.cx) ** 2 + (tz - pad.cz) ** 2;
    if (d2 >= bestD2 || spurCrossesRoad(pad.cx, pad.cz, tx, tz, roadSrc)) return;
    bestD2 = d2; best = { x: tx, z: tz, targetYOff, kind };
  };
  for (const pk of parks) {
    if (!pk || !Number.isFinite(pk.px) || !Number.isFinite(pk.pz)) continue;
    const dx = pad.cx - pk.px, dz = pad.cz - pk.pz, d = Math.hypot(dx, dz) || 1;
    const rimR = (Number(pk.rOut) || 5.55) + 0.08;
    tryCand(pk.px + (dx / d) * rimR, pk.pz + (dz / d) * rimR, 0.132, 'park');
    for (const p of (pk.paths || [])) {
      const proj = Math.max(rimR, Math.min(p.len - 0.5, dx * p.ux + dz * p.uz));
      const cx = pk.px + p.ux * proj, cz = pk.pz + p.uz * proj;
      const ox = pad.cx - cx, oz = pad.cz - cz, od = Math.hypot(ox, oz) || 1;
      tryCand(cx + (ox / od) * 1.32, cz + (oz / od) * 1.32, 0.132, 'park');
    }
  }
  const segs = roadSrc?.segs, st = roadSrc?.stride || 6;
  if (!segs || segs.length < st) return best;
  for (let i = 0; i + st - 1 < segs.length; i += st) {
    const x0 = segs[i], z0 = segs[i + 1], x1 = segs[i + 2], z1 = segs[i + 3];
    const dx = x1 - x0, dz = z1 - z0, l2 = dx * dx + dz * dz; if (l2 < 1e-4) continue;
    const t = Math.max(0, Math.min(1, ((pad.cx - x0) * dx + (pad.cz - z0) * dz) / l2));
    const rx = x0 + dx * t, rz = z0 + dz * t, dist = Math.hypot(pad.cx - rx, pad.cz - rz);
    if (dist < 1 || dist > 26) continue;
    const edgeR = Math.min(dist, (Number(segs[i + 4]) || 3.5) + 1.35);
    tryCand(rx + ((pad.cx - rx) / dist) * edgeR, rz + ((pad.cz - rz) / dist) * edgeR, 0.085, 'road');
  }
  return best;
}

function projectSpurAnchorOnPad(pad, target) {
  const dx = target.x - pad.cx, dz = target.z - pad.cz;
  const tu = dx * pad.ax + dz * pad.az, tv = dx * pad.bx + dz * pad.bz;
  const cu = Math.max(pad.u0, Math.min(pad.u1, tu));
  const cv = Math.max(pad.v0, Math.min(pad.v1, tv));
  const dists = [
    { side: 0, d: Math.abs(tu - pad.u0), u: pad.u0, v: cv },
    { side: 1, d: Math.abs(tu - pad.u1), u: pad.u1, v: cv },
    { side: 2, d: Math.abs(tv - pad.v0), u: cu, v: pad.v0 },
    { side: 3, d: Math.abs(tv - pad.v1), u: cu, v: pad.v1 }
  ];
  let pick = dists[0];
  for (let i = 1; i < dists.length; i++) if (dists[i].d < pick.d) pick = dists[i];
  const [sx, sz] = pad.toW(pick.u, pick.v);
  return { ...pick, sx, sz };
}

function collectNearbyParkGeom(pad) {
  const parks = typeof window !== 'undefined' && Array.isArray(window.__zomberaPocketParks) ? window.__zomberaPocketParks : [];
  const plazas = [], paths = [];
  for (const pk of parks) {
    if (!pk || !Number.isFinite(pk.px) || !Number.isFinite(pk.pz)) continue;
    if ((pk.px - pad.cx) ** 2 + (pk.pz - pad.cz) ** 2 > 42 * 42) continue;
    const rOut = Number(pk.rOut) || 5.55;
    plazas.push({ x: pk.px, z: pk.pz, r: rOut });
    for (const p of (pk.paths || [])) {
      if (!p || !Number.isFinite(p.ux) || !Number.isFinite(p.uz) || !(p.len > 1)) continue;
      paths.push({ ox: pk.px, oz: pk.pz, ux: p.ux, uz: p.uz, len: p.len, rIn: Math.max(1.8, rOut - 0.8), halfW: 1.25 });
    }
  }
  return { plazas, paths };
}

function minDistToParkWalk(x, z, parkGeom) {
  let best = Infinity;
  for (const pl of parkGeom.plazas) {
    const d = Math.hypot(x - pl.x, z - pl.z) - pl.r;
    if (d < best) best = d;
  }
  for (const p of parkGeom.paths) {
    const dx = x - p.ox, dz = z - p.oz;
    const proj = Math.max(p.rIn, Math.min(p.len + 0.8, dx * p.ux + dz * p.uz));
    const px = p.ox + p.ux * proj, pz = p.oz + p.uz * proj;
    const d = Math.hypot(x - px, z - pz) - p.halfW;
    if (d < best) best = d;
  }
  return best;
}

export function pointHitsPocketPark(x, z, pad = 0.55) {
  const parks = typeof window !== 'undefined' && Array.isArray(window.__zomberaPocketParks) ? window.__zomberaPocketParks : [];
  for (let i = 0; i < parks.length; i++) {
    const pk = parks[i];
    if (!pk || !Number.isFinite(pk.px) || !Number.isFinite(pk.pz)) continue;
    const rOut = Number(pk.rOut) || 5.55;
    if ((x - pk.px) ** 2 + (z - pk.pz) ** 2 <= (rOut + pad) ** 2) return true;
    const rIn = Math.max(1.8, rOut - 0.8), halfW = 1.25 + pad;
    for (const p of (pk.paths || [])) {
      if (!p || !Number.isFinite(p.ux) || !Number.isFinite(p.uz) || !(p.len > 1)) continue;
      const dx = x - pk.px, dz = z - pk.pz;
      const proj = Math.max(rIn, Math.min(p.len + 0.8, dx * p.ux + dz * p.uz));
      if ((dx - p.ux * proj) ** 2 + (dz - p.uz * proj) ** 2 <= halfW * halfW) return true;
    }
  }
  return false;
}

export function isCampClusterClear(cx, cz, ux, uz, nx, nz, hitsFn) {
  const samples = [
    [0, 0, 1.8], [3.6, 0.8, 1.8], [-3.4, 0.8, 1.6],
    [-1.5, 3.0, 2.0], [1.4, 3.0, 2.0], [-1.5, 5.9, 2.0], [1.4, 5.9, 2.0],
    [-4.2, -1.5, 1.0], [4.4, -1.5, 1.0], [-4.2, 7.6, 1.0], [4.4, 7.6, 1.0]
  ];
  for (let i = 0; i < samples.length; i++) {
    const [su, sn, r] = samples[i];
    if (hitsFn(cx + ux * su + nx * sn, cz + uz * su + nz * sn, r)) return false;
  }
  return true;
}

export function findSafeCampFallback(anchor, nr, prefSide, sampleY, hitsFn) {
  const y0 = sampleY(anchor.x, anchor.z);
  let best = null, bestSc = Infinity;
  for (const off of [6.0, 10.5, 16.0, 22.0, 28.0]) for (const along of [24, -24, 30, -30, 36, -36]) for (const side of [prefSide, -prefSide]) {
    const d = nr.hw + off, cx = nr.rx + nr.nx * side * d + nr.ux * along, cz = nr.rz + nr.nz * side * d + nr.uz * along;
    if (!isCampClusterClear(cx, cz, nr.ux, nr.uz, nr.nx * side, nr.nz * side, hitsFn)) continue;
    const sc = Math.hypot(cx - anchor.x, cz - anchor.z) + Math.abs(sampleY(cx, cz) - y0) * 2.5;
    if (sc < bestSc) { bestSc = sc; best = { x: cx, z: cz, shifted: true, ux: nr.ux, uz: nr.uz, nx: nr.nx * side, nz: nr.nz * side }; }
  }
  if (best) return best;
  const parkOnly = (px, pz, r) => pointHitsPocketPark(px, pz, r + 0.65);
  for (const rad of [12, 18, 25, 33, 42]) for (let k = 0; k < 16; k++) {
    const a = (k / 16) * Math.PI * 2, cx = anchor.x + Math.cos(a) * rad, cz = anchor.z + Math.sin(a) * rad;
    const snx = Math.cos(a), snz = Math.sin(a), sux = -snz, suz = snx;
    if (isCampClusterClear(cx, cz, sux, suz, snx, snz, parkOnly)) return { x: cx, z: cz, shifted: true, ux: sux, uz: suz, nx: snx, nz: snz };
  }
  return { x: nr.rx - nr.nx * prefSide * (nr.hw + 8.5), z: nr.rz - nr.nz * prefSide * (nr.hw + 8.5), shifted: true, ux: nr.ux, uz: nr.uz, nx: -nr.nx * prefSide, nz: -nr.nz * prefSide };
}

export function campEntriesHitPark(farmEntries, powerEntries, safe) {
  if (!safe) return false;
  const parks = typeof window !== 'undefined' && Array.isArray(window.__zomberaPocketParks) ? window.__zomberaPocketParks : [];
  if (!parks.length) return false;
  for (const e of farmEntries.values()) if (Number.isFinite(e.x) && pointHitsPocketPark(e.x, e.z, 1.95)) return true;
  for (const e of powerEntries.values()) if (Number.isFinite(e.x) && pointHitsPocketPark(e.x, e.z, 1.65)) return true;
  if (!isCampClusterClear(safe.x, safe.z, safe.ux, safe.uz, safe.nx, safe.nz, (x, z, r) => pointHitsPocketPark(x, z, r + 0.55))) return true;
  const props = collectGardenProps(farmEntries, powerEntries);
  if (!props.length) return false;
  const pad = computePadFrame(props, safe);
  for (const [u, v] of [[pad.u0, pad.v0], [pad.u1, pad.v0], [pad.u1, pad.v1], [pad.u0, pad.v1], [(pad.u0 + pad.u1) * 0.5, pad.v0], [(pad.u0 + pad.u1) * 0.5, pad.v1]]) {
    const [wx, wz] = pad.toW(u, v);
    if (pointHitsPocketPark(wx, wz, 0.25)) return true;
  }
  return false;
}

function emitPadSurface(b, pad, sampleY, parkGeom) {
  const nu = Math.max(3, Math.ceil((pad.u1 - pad.u0) / 1.45));
  const nv = Math.max(3, Math.ceil((pad.v1 - pad.v0) / 1.45));
  const grid = Array.from({ length: nu + 1 }, (_, iu) => {
    const u = pad.u0 + ((pad.u1 - pad.u0) * iu) / nu;
    return Array.from({ length: nv + 1 }, (_, iv) => {
      const v = pad.v0 + ((pad.v1 - pad.v0) * iv) / nv;
      const [wx, wz] = pad.toW(u, v);
      const dWalk = minDistToParkWalk(wx, wz, parkGeom);
      // Grade smoothly up to meet the +0.138m pale park path at its border, tucking 8mm under its center to avoid z-fighting.
      const lift = dWalk <= 0 ? 0.128 : (dWalk < 0.85 ? 0.132 - (0.132 - 0.085) * (dWalk / 0.85) : 0.085);
      return [wx, sampleY(wx, wz) + lift, wz];
    });
  });
  for (let iu = 0; iu < nu; iu++) {
    for (let iv = 0; iv < nv; iv++) {
      const tint = ((iu + iv) & 1) ? 0.985 : 1.015;
      pushQuad(b, grid[iu][iv], grid[iu][iv + 1], grid[iu + 1][iv + 1], grid[iu + 1][iv], 0.72 * tint, 0.67 * tint, 0.58 * tint, 0.42, 1);
    }
  }
  const emitSkirt = (pA, pB) => {
    if (minDistToParkWalk((pA[0] + pB[0]) * 0.5, (pA[2] + pB[2]) * 0.5, parkGeom) <= 0.25) return;
    pushQuad(b, pA, pB, [pB[0], pB[1] - 0.36, pB[2]], [pA[0], pA[1] - 0.36, pA[2]], 0.45, 0.41, 0.35, 0.45, 0.85);
  };
  for (let iv = 0; iv < nv; iv++) { emitSkirt(grid[0][iv], grid[0][iv + 1]); emitSkirt(grid[nu][iv + 1], grid[nu][iv]); }
  for (let iu = 0; iu < nu; iu++) { emitSkirt(grid[iu + 1][0], grid[iu][0]); emitSkirt(grid[iu][nv], grid[iu + 1][nv]); }
}

function clipCurbSegsByPark(segs, pad, s, parkGeom) {
  if (!parkGeom.paths.length && !parkGeom.plazas.length) return segs;
  const out = [];
  for (const [a, b] of segs) {
    const len = b - a;
    if (len < 0.25) continue;
    const n = Math.max(4, Math.ceil(len / 0.20));
    let run0 = null;
    for (let k = 0; k <= n; k++) {
      const t = a + (len * k) / n;
      const [wx, wz] = s.isU ? pad.toW(t, s.fixed) : pad.toW(s.fixed, t);
      const blocked = minDistToParkWalk(wx, wz, parkGeom) <= 0.26;
      if (!blocked && run0 === null) run0 = t;
      if ((blocked || k === n) && run0 !== null) {
        const endT = blocked ? a + (len * Math.max(0, k - 1)) / n : t;
        if (endT - run0 >= 0.32) out.push([run0, endT]);
        run0 = null;
      }
    }
  }
  return out;
}

function emitPadCurbing(curbB, pad, anchor, sampleY, parkGeom) {
  const sides = [
    { side: 0, fixed: pad.u0, a: pad.v0, b: pad.v1, isU: false },
    { side: 1, fixed: pad.u1, a: pad.v0, b: pad.v1, isU: false },
    { side: 2, fixed: pad.v0, a: pad.u0, b: pad.u1, isU: true },
    { side: 3, fixed: pad.v1, a: pad.u0, b: pad.u1, isU: true }
  ];
  const gapHalf = 1.15;
  for (const s of sides) {
    let segs = [];
    if (anchor && anchor.side === s.side) {
      const c = s.isU ? anchor.u : anchor.v;
      if (c - gapHalf > s.a + 0.3) segs.push([s.a, c - gapHalf]);
      if (c + gapHalf < s.b - 0.3) segs.push([c + gapHalf, s.b]);
    } else segs.push([s.a, s.b]);
    segs = clipCurbSegsByPark(segs, pad, s, parkGeom);
    for (const [t0, t1] of segs) {
      const p0 = s.isU ? pad.toW(t0, s.fixed) : pad.toW(s.fixed, t0);
      const p1 = s.isU ? pad.toW(t1, s.fixed) : pad.toW(s.fixed, t1);
      pushCurbBeam(curbB, p0[0], p0[1], p1[0], p1[1], 0.085, 0.165, 0.24, sampleY, 0.48, 0.36, 0.24);
    }
  }
}

function emitSpurPath(gravelB, curbB, anchor, target, sampleY) {
  const dx = target.x - anchor.sx, dz = target.z - anchor.sz, len = Math.hypot(dx, dz);
  if (len < 0.35 || len > 30) return [];
  const ux = dx / len, uz = dz / len, halfW = 1.02;
  const nx = -uz * halfW, nz = ux * halfW;
  const sx = anchor.sx - ux * 0.45, sz = anchor.sz - uz * 0.45;
  const totLen = len + 0.45, steps = Math.max(2, Math.ceil(totLen / 1.25));
  let prevL = null, prevR = null;
  for (let i = 0; i <= steps; i++) {
    const f = i / steps, d = totLen * f;
    const cx = sx + ux * d, cz = sz + uz * d;
    const yOff = 0.086 + (target.targetYOff - 0.086) * f;
    const pL = [cx - nx, sampleY(cx - nx, cz - nz) + yOff, cz - nz];
    const pR = [cx + nx, sampleY(cx + nx, cz + nz) + yOff, cz + nz];
    if (prevL) {
      pushQuad(gravelB, prevR, pR, pL, prevL, 0.70, 0.66, 0.58, 0.40, 1);
      pushQuad(gravelB, prevR, [prevR[0], prevR[1] - 0.36, prevR[2]], [pR[0], pR[1] - 0.36, pR[2]], pR, 0.46, 0.43, 0.38, 0.45, 0.85);
      pushQuad(gravelB, pL, [pL[0], pL[1] - 0.36, pL[2]], [prevL[0], prevL[1] - 0.36, prevL[2]], prevL, 0.46, 0.43, 0.38, 0.45, 0.85);
    }
    prevL = pL; prevR = pR;
  }
  const ex = anchor.sx + ux * Math.max(0.2, len - 0.65), ez = anchor.sz + uz * Math.max(0.2, len - 0.65);
  pushCurbBeam(curbB, anchor.sx - nx * 1.04, anchor.sz - nz * 1.04, ex - nx * 1.04, ez - nz * 1.04, 0.075, 0.145, 0.24, sampleY, 0.56, 0.53, 0.48);
  pushCurbBeam(curbB, anchor.sx + nx * 1.04, anchor.sz + nz * 1.04, ex + nx * 1.04, ez + nz * 1.04, 0.075, 0.145, 0.24, sampleY, 0.56, 0.53, 0.48);
  const obs = [];
  for (let d = 1.6; d < len - 1.4; d += 2.4) obs.push({ x: anchor.sx + ux * d, z: anchor.sz + uz * d, r: 1.55, kind: 'garden_pad' });
  return obs;
}

function buildBucketMesh(THREE, b, mat, name) {
  if (!b.pos.length) return null;
  const geo = new THREE.BufferGeometry();
  geo.setAttribute('position', new THREE.Float32BufferAttribute(b.pos, 3));
  geo.setAttribute('uv', new THREE.Float32BufferAttribute(b.uv, 2));
  geo.setAttribute('color', new THREE.Float32BufferAttribute(b.col, 3));
  geo.computeVertexNormals();
  const mesh = new THREE.Mesh(geo, mat);
  mesh.name = name; mesh.receiveShadow = true; mesh.castShadow = name.includes('curb'); mesh.frustumCulled = false;
  return mesh;
}

export function createGardenWorkPadLayer(THREE) {
  const group = new THREE.Group(); group.name = 'unity-base-garden-pad';
  const gravelTex = makeGravelTexture(THREE);
  const gravelMat = new THREE.MeshStandardMaterial({
    color: 0xffffff, map: gravelTex || null, vertexColors: true, roughness: 0.94, metalness: 0.02,
    polygonOffset: true, polygonOffsetFactor: -2, polygonOffsetUnits: -2
  });
  const curbMat = new THREE.MeshStandardMaterial({ color: 0xffffff, vertexColors: true, roughness: 0.88, metalness: 0.04 });
  let lastSig = '', padObstacles = [];

  function clearMeshes() {
    while (group.children.length) { const ch = group.children.pop(); if (ch.geometry) ch.geometry.dispose(); }
  }

  function sync(farmEntries, powerEntries, safe, roadSrc, sampleY) {
    const props = collectGardenProps(farmEntries, powerEntries);
    if (!props.length) { clearMeshes(); padObstacles = []; lastSig = ''; return; }
    const pkVer = (typeof window !== 'undefined' && window.__zomberaPocketParksVer) || 0;
    const sig = props.map(p => `${p.x.toFixed(1)},${p.z.toFixed(1)}`).join('|') + '#' + pkVer + '#' + (roadSrc?.version || 0);
    if (sig === lastSig) return;
    lastSig = sig;
    clearMeshes();

    const pad = computePadFrame(props, safe);
    const parkGeom = collectNearbyParkGeom(pad);
    const corners = [pad.toW(pad.u0, pad.v0), pad.toW(pad.u1, pad.v0), pad.toW(pad.u1, pad.v1), pad.toW(pad.u0, pad.v1), [pad.cx, pad.cz]];
    const touchesPark = corners.some(pt => minDistToParkWalk(pt[0], pt[1], parkGeom) <= 0.45);
    const target = touchesPark ? null : findSpurTarget(pad, roadSrc);
    const anchor = target ? projectSpurAnchorOnPad(pad, target) : null;
    const gravelB = { pos: [], uv: [], col: [] }, curbB = { pos: [], uv: [], col: [] };

    emitPadSurface(gravelB, pad, sampleY, parkGeom);
    emitPadCurbing(curbB, pad, anchor, sampleY, parkGeom);
    const spurObs = (target && anchor) ? emitSpurPath(gravelB, curbB, anchor, target, sampleY) : [];

    const mPad = buildBucketMesh(THREE, gravelB, gravelMat, 'unity-garden-gravel-pad');
    const mCurb = buildBucketMesh(THREE, curbB, curbMat, 'unity-garden-timber-curb');
    if (mPad) group.add(mPad);
    if (mCurb) group.add(mCurb);

    let padVertsInPark = 0;
    for (let i = 0; i + 2 < gravelB.pos.length; i += 3) if (minDistToParkWalk(gravelB.pos[i], gravelB.pos[i + 2], parkGeom) <= 0.0) padVertsInPark++;
    const propsInPark = props.filter(p => minDistToParkWalk(p.x, p.z, parkGeom) <= p.r + 0.55).length;
    if (typeof window !== 'undefined') window.__zomberaBaseParkClearance = { propsInPark, padVertsInPark, cx: pad.cx, cz: pad.cz, pkVer };

    padObstacles = [{ x: pad.cx, z: pad.cz, r: Math.max((pad.u1 - pad.u0) * 0.45, (pad.v1 - pad.v0) * 0.45), kind: 'garden_pad' }, ...spurObs];
  }

  return { group, sync, getObstacles: () => padObstacles };
}
