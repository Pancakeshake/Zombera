/* roof-seam-merger.js - Strips internal modular roof-tile seam walls and merges coplanar
   tiled roof slopes & undersides into minimal continuous quad surfaces so WebGL never renders
   sub-pixel dotted rectangular outlines across pitched or flat kit roofs. */

const FLAT_ROOF_LIFT = 0.035;
const PITCH_ROOF_LIFT = 0.032;

function triMinEdge(ax, ay, az, bx, by, bz, cx, cy, cz) {
  const e0 = Math.hypot(bx - ax, by - ay, bz - az);
  const e1 = Math.hypot(cx - bx, cy - by, cz - bz);
  const e2 = Math.hypot(ax - cx, ay - cy, az - cz);
  return Math.min(e0, e1, e2);
}

function collectRoofTris(pa, na, count) {
  const tris = [], tops = [];
  for (let i = 0; i + 2 < count; i += 3) {
    const o0 = i * 3, o1 = (i + 1) * 3, o2 = (i + 2) * 3;
    const ax = pa[o0], ay = pa[o0 + 1], az = pa[o0 + 2];
    const bx = pa[o1], by = pa[o1 + 1], bz = pa[o1 + 2];
    const cx = pa[o2], cy = pa[o2 + 1], cz = pa[o2 + 2];
    let nx = (by - ay) * (cz - az) - (bz - az) * (cy - ay);
    let ny = (bz - az) * (cx - ax) - (bx - ax) * (cz - az);
    let nz = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
    const area = 0.5 * Math.hypot(nx, ny, nz);
    if (area < 1e-6) continue;
    const l = Math.hypot(nx, ny, nz) || 1;
    nx /= l; ny /= l; nz /= l;
    const minE = triMinEdge(ax, ay, az, bx, by, bz, cx, cy, cz);
    const rec = {
      i, ax, ay, az, bx, by, bz, cx, cy, cz, nx, ny, nz, area, minE,
      d: nx * ax + ny * ay + nz * az,
      avgNy: (na[o0 + 1] + na[o1 + 1] + na[o2 + 1]) / 3,
      mx: (ax + bx + cx) / 3, my: (ay + by + cy) / 3, mz: (az + bz + cz) / 3,
      minX: Math.min(ax, bx, cx), maxX: Math.max(ax, bx, cx),
      minY: Math.min(ay, by, cy), maxY: Math.max(ay, by, cy),
      minZ: Math.min(az, bz, cz), maxZ: Math.max(az, bz, cz)
    };
    tris.push(rec);
    if (ny > 0.50 && minE >= 0.22) tops.push(rec);
  }
  return { tris, tops };
}

function ptInTriXZ(qx, qz, tp) {
  const d1 = (qx - tp.bx) * (tp.az - tp.bz) - (tp.ax - tp.bx) * (qz - tp.bz);
  const d2 = (qx - tp.cx) * (tp.bz - tp.cz) - (tp.bx - tp.cx) * (qz - tp.cz);
  const d3 = (qx - tp.ax) * (tp.cz - tp.az) - (tp.cx - tp.ax) * (qz - tp.az);
  return !((d1 < -1e-4 || d2 < -1e-4 || d3 < -1e-4) && (d1 > 1e-4 || d2 > 1e-4 || d3 > 1e-4));
}

function findRoofTopY(tops, qx, qz, refY, minDiff = -0.18, maxDiff = 0.42) {
  let best = NaN, bestAbs = Infinity;
  for (let j = 0; j < tops.length; j++) {
    const tp = tops[j];
    if (qx < tp.minX - 0.02 || qx > tp.maxX + 0.02 || qz < tp.minZ - 0.02 || qz > tp.maxZ + 0.02) continue;
    if (!ptInTriXZ(qx, qz, tp)) continue;
    const yAt = (tp.d - tp.nx * qx - tp.nz * qz) / tp.ny;
    const diff = yAt - refY;
    if (diff >= minDiff && diff <= maxDiff && Math.abs(diff) < bestAbs) { bestAbs = Math.abs(diff); best = yAt; }
  }
  return best;
}

function seamProbeRefY(r) {
  // For pitched vertical side walls, probe near the upper edge at (mx, mz) rather than the lower slab centroid.
  const hi1 = Math.max(r.ay, r.by, r.cy);
  const lo1 = Math.min(r.ay, r.by, r.cy);
  if (hi1 - lo1 <= 0.35) return hi1;
  return r.my + Math.min(0.18, (hi1 - r.my) * 0.35);
}

function isInternalRoofSeam(r, tops) {
  if (Math.abs(r.ny) > 0.62 && r.minE >= 0.22) return false;
  const hl = Math.hypot(r.nx, r.nz);
  if (hl < 0.25) return false;
  const hnx = r.nx / hl, hnz = r.nz / hl, probe = 0.08;
  const refY = seamProbeRefY(r);
  const yf = findRoofTopY(tops, r.mx + hnx * probe, r.mz + hnz * probe, refY);
  if (!Number.isFinite(yf)) return false;
  const yb = findRoofTopY(tops, r.mx - hnx * probe, r.mz - hnz * probe, refY);
  return Number.isFinite(yb) && Math.abs(yf - yb) < 0.34;
}

function buildPlaneBasis(nx, ny, nz) {
  let ux, uy, uz;
  if (Math.abs(ny) > 0.995) { ux = 1; uy = 0; uz = 0; }
  else {
    const hl = Math.hypot(nx, nz) || 1;
    ux = -nz / hl; uy = 0; uz = nx / hl;
  }
  return { ux, uy, uz, vx: ny * uz - nz * uy, vy: nz * ux - nx * uz, vz: nx * uy - ny * ux };
}

function snapSorted(vals, eps = 0.012) {
  vals.sort((a, b) => a - b);
  const out = [];
  for (let i = 0; i < vals.length; i++) {
    if (!out.length || vals[i] - out[out.length - 1] > eps) out.push(vals[i]);
  }
  return out;
}

function ptInTri2D(px, py, t) {
  const d1 = (px - t[2]) * (t[1] - t[3]) - (t[0] - t[2]) * (py - t[3]);
  const d2 = (px - t[4]) * (t[3] - t[5]) - (t[2] - t[4]) * (py - t[5]);
  const d3 = (px - t[0]) * (t[5] - t[1]) - (t[4] - t[0]) * (py - t[1]);
  const neg = d1 < -1e-6 || d2 < -1e-6 || d3 < -1e-6;
  const pos = d1 > 1e-6 || d2 > 1e-6 || d3 > 1e-6;
  return !(neg && pos);
}

function isAxisAlignedTri2D(t) {
  const e0 = Math.abs(t[2] - t[0]) < 0.015 || Math.abs(t[3] - t[1]) < 0.015;
  const e1 = Math.abs(t[4] - t[2]) < 0.015 || Math.abs(t[5] - t[3]) < 0.015;
  const e2 = Math.abs(t[0] - t[4]) < 0.015 || Math.abs(t[1] - t[5]) < 0.015;
  return (e0 ? 1 : 0) + (e1 ? 1 : 0) + (e2 ? 1 : 0) >= 2;
}

function fillOccupancyGrid(us, vs, tris2) {
  const nu = us.length - 1, nv = vs.length - 1;
  const grid = new Uint8Array(nu * nv);
  let gridArea = 0;
  for (let iu = 0; iu < nu; iu++) {
    const um = (us[iu] + us[iu + 1]) * 0.5, du = us[iu + 1] - us[iu];
    for (let iv = 0; iv < nv; iv++) {
      const vm = (vs[iv] + vs[iv + 1]) * 0.5, dv = vs[iv + 1] - vs[iv];
      for (let k = 0; k < tris2.length; k++) {
        if (ptInTri2D(um, vm, tris2[k])) { grid[iu * nv + iv] = 1; gridArea += du * dv; break; }
      }
    }
  }
  return { grid, gridArea, nu, nv };
}

function extractMaxRects(grid, nu, nv, us, vs) {
  const used = new Uint8Array(nu * nv), rects = [];
  for (let iu = 0; iu < nu; iu++) {
    for (let iv = 0; iv < nv; iv++) {
      if (!grid[iu * nv + iv] || used[iu * nv + iv]) continue;
      let ivEnd = iv;
      while (ivEnd + 1 < nv && grid[iu * nv + ivEnd + 1] && !used[iu * nv + ivEnd + 1]) ivEnd++;
      let iuEnd = iu;
      while (iuEnd + 1 < nu) {
        let rowOk = true;
        for (let j = iv; j <= ivEnd; j++) if (!grid[(iuEnd + 1) * nv + j] || used[(iuEnd + 1) * nv + j]) { rowOk = false; break; }
        if (!rowOk) break;
        iuEnd++;
      }
      for (let i = iu; i <= iuEnd; i++) for (let j = iv; j <= ivEnd; j++) used[i * nv + j] = 1;
      rects.push([us[iu], us[iuEnd + 1], vs[iv], vs[ivEnd + 1]]);
    }
  }
  return rects;
}

function emitMergedRects(outP, outN, rects, nx, ny, nz, planeD, b, yLift) {
  for (let r = 0; r < rects.length; r++) {
    const [u0, u1, v0, v1] = rects[r];
    const p00 = [planeD * nx + u0 * b.ux + v0 * b.vx, planeD * ny + u0 * b.uy + v0 * b.vy + yLift, planeD * nz + u0 * b.uz + v0 * b.vz];
    const p10 = [planeD * nx + u1 * b.ux + v0 * b.vx, planeD * ny + u1 * b.uy + v0 * b.vy + yLift, planeD * nz + u1 * b.uz + v0 * b.vz];
    const p11 = [planeD * nx + u1 * b.ux + v1 * b.vx, planeD * ny + u1 * b.uy + v1 * b.vy + yLift, planeD * nz + u1 * b.uz + v1 * b.vz];
    const p01 = [planeD * nx + u0 * b.ux + v1 * b.vx, planeD * ny + u0 * b.uy + v1 * b.vy + yLift, planeD * nz + u0 * b.uz + v1 * b.vz];
    outP.push(...p00, ...p10, ...p11, ...p00, ...p11, ...p01);
    for (let k = 0; k < 6; k++) outN.push(nx, ny, nz);
  }
}

function tryMergePlaneGroup(tris, outP, outN, liftPlanes) {
  if (tris.length < 4) return tris;
  let nx = 0, ny = 0, nz = 0, dSum = 0, aSum = 0;
  for (let i = 0; i < tris.length; i++) {
    const t = tris[i];
    nx += t.nx * t.area; ny += t.ny * t.area; nz += t.nz * t.area; aSum += t.area;
  }
  const nl = Math.hypot(nx, ny, nz) || 1;
  nx /= nl; ny /= nl; nz /= nl;
  for (let i = 0; i < tris.length; i++) dSum += (nx * tris[i].ax + ny * tris[i].ay + nz * tris[i].az) * tris[i].area;
  const planeD = dSum / (aSum || 1);
  const b = buildPlaneBasis(nx, ny, nz);
  const uVals = [], vVals = [], axis2 = [], leftover = [];
  let axisArea = 0;

  for (let i = 0; i < tris.length; i++) {
    const t = tris[i];
    const t2 = [
      t.ax * b.ux + t.ay * b.uy + t.az * b.uz, t.ax * b.vx + t.ay * b.vy + t.az * b.vz,
      t.bx * b.ux + t.by * b.uy + t.bz * b.uz, t.bx * b.vx + t.by * b.vy + t.bz * b.vz,
      t.cx * b.ux + t.cy * b.uy + t.cz * b.uz, t.cx * b.vx + t.cy * b.vy + t.cz * b.vz
    ];
    if (isAxisAlignedTri2D(t2)) { axis2.push(t2); axisArea += t.area; uVals.push(t2[0], t2[2], t2[4]); vVals.push(t2[1], t2[3], t2[5]); }
    else leftover.push(t);
  }
  if (axis2.length < 4) return tris;
  const us = snapSorted(uVals), vs = snapSorted(vVals);
  if (us.length < 2 || vs.length < 2 || (us.length - 1) * (vs.length - 1) > 4096) return tris;
  const { grid, gridArea, nu, nv } = fillOccupancyGrid(us, vs, axis2);
  if (gridArea < 0.05 || gridArea > axisArea + Math.max(0.08, axisArea * 0.04)) return tris;
  if (axisArea > gridArea * 1.45 && Math.abs(gridArea - axisArea) > 0.5) return tris;
  const rects = extractMaxRects(grid, nu, nv, us, vs);
  if (!rects.length) return tris;
  const yLift = ny > 0.94 ? FLAT_ROOF_LIFT : (ny > 0.50 ? PITCH_ROOF_LIFT : 0);
  if (yLift > 0) liftPlanes.push({ nx, ny, nz, d: planeD, lift: yLift });
  emitMergedRects(outP, outN, rects, nx, ny, nz, planeD, b, yLift);
  return leftover;
}

function vertexTopLift(x, y, z, liftPlanes) {
  for (let i = 0; i < liftPlanes.length; i++) {
    const lp = liftPlanes[i];
    if (Math.abs(lp.nx * x + lp.ny * y + lp.nz * z - lp.d) <= 0.02) return lp.lift;
  }
  return 0;
}

function weldRoofPositions(arr) {
  const cell = 0.01, tol2 = 0.006 * 0.006, buckets = new Map();
  for (let o = 0; o < arr.length; o += 3) {
    const x = arr[o], y = arr[o + 1], z = arr[o + 2];
    const gx = Math.round(x / cell), gy = Math.round(y / cell), gz = Math.round(z / cell);
    let found = null;
    for (let dx = -1; dx <= 1 && !found; dx++) {
      for (let dy = -1; dy <= 1 && !found; dy++) {
        for (let dz = -1; dz <= 1 && !found; dz++) {
          const list = buckets.get(`${gx + dx},${gy + dy},${gz + dz}`);
          if (!list) continue;
          for (let k = 0; k < list.length; k++) {
            const p = list[k];
            if ((p[0] - x) ** 2 + (p[1] - y) ** 2 + (p[2] - z) ** 2 <= tol2) { found = p; break; }
          }
        }
      }
    }
    if (found) { arr[o] = found[0]; arr[o + 1] = found[1]; arr[o + 2] = found[2]; }
    else {
      const k = `${gx},${gy},${gz}`, list = buckets.get(k);
      if (list) list.push([x, y, z]); else buckets.set(k, [[x, y, z]]);
    }
  }
}

export function cleanAndMergeRoofGeometry(THREE, pos, nrm) {
  const pa = pos.array, na = nrm.array;
  const { tris, tops } = collectRoofTris(pa, na, pos.count);
  const planes = new Map(), passthrough = [];

  for (let i = 0; i < tris.length; i++) {
    const r = tris[i];
    if (tops.length && isInternalRoofSeam(r, tops)) continue;
    if (Math.abs(r.ny) > 0.50 && r.minE >= 0.22) {
      const k = `${Math.round(r.nx * 50)},${Math.round(r.ny * 50)},${Math.round(r.nz * 50)}|${Math.round(r.d * 25)}`;
      const arr = planes.get(k);
      if (arr) arr.push(r); else planes.set(k, [r]);
    } else passthrough.push(r);
  }

  const outP = [], outN = [], liftPlanes = [];
  for (const grp of planes.values()) {
    const rem = tryMergePlaneGroup(grp, outP, outN, liftPlanes);
    for (let i = 0; i < rem.length; i++) passthrough.push(rem[i]);
  }
  for (let i = 0; i < passthrough.length; i++) {
    const r = passthrough[i], src = r.i * 3;
    const baseLift = r.avgNy > 0.94 ? FLAT_ROOF_LIFT : 0;
    for (let v = 0; v < 3; v++) {
      const vo = src + v * 3;
      const vx = pa[vo], vy = pa[vo + 1], vz = pa[vo + 2];
      const vLift = baseLift || (r.ny >= -0.45 ? vertexTopLift(vx, vy, vz, liftPlanes) : 0);
      outP.push(vx, vy + vLift, vz);
      outN.push(na[vo], na[vo + 1], na[vo + 2]);
    }
  }

  const posArr = new Float32Array(outP), nrmArr = new Float32Array(outN);
  weldRoofPositions(posArr);
  return { pos: new THREE.BufferAttribute(posArr, 3), nrm: new THREE.BufferAttribute(nrmArr, 3) };
}
