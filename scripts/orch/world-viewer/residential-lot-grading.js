/* residential-lot-grading.js - Caps front-street exposed foundation podium height on
   sloped single-storey residential houses (finishedFloorY <= frontSidewalkY + 0.62m),
   lowering the house floor gently toward the street sidewalk so only 2-3 low front steps
   are needed while the cut steps uphill behind the house in the backyard. */

export const MAX_FRONT_PODIUM_RISE_M = 0.62;
export const SINGLE_STOREY_MAX_H = 6.2;
export const MAX_UPHILL_CUT_M = 1.95;

const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));
const toW = (cx, cz, cY, sY, lx, lz) => [cx + lx * cY + lz * sY, cz - lx * sY + lz * cY];

function findNearestRoadInGrid(roadGrid, cellKey, cellSize, x, z, maxDist = 44) {
  if (!roadGrid || !roadGrid.size) return null;
  const rCells = Math.ceil(maxDist / cellSize) + 1;
  const gx = Math.floor(x / cellSize), gz = Math.floor(z / cellSize);
  let best = null, bestD2 = maxDist * maxDist;
  for (let dz = -rCells; dz <= rCells; dz++) {
    for (let dx = -rCells; dx <= rCells; dx++) {
      const list = roadGrid.get(cellKey(gx + dx, gz + dz));
      if (!list) continue;
      for (let i = 0; i < list.length; i++) {
        const s = list[i];
        const sx = s.dx !== undefined ? s.dx : (s.bx - s.ax);
        const sz = s.dz !== undefined ? s.dz : (s.bz - s.az);
        const inv = s.invLenSq !== undefined ? s.invLenSq : (sx * sx + sz * sz > 1e-4 ? 1 / (sx * sx + sz * sz) : 0);
        const t = inv > 0 ? clamp(((x - s.ax) * sx + (z - s.az) * sz) * inv, 0, 1) : 0;
        const rx = s.ax + sx * t, rz = s.az + sz * t;
        const d2 = (x - rx) ** 2 + (z - rz) ** 2;
        if (d2 < bestD2) { bestD2 = d2; best = { x: rx, z: rz, hw: s.hw || 3.5, dist: Math.sqrt(d2) }; }
      }
    }
  }
  return best;
}

export function computeGradedSingleStoreyFloorY(b, ty, road) {
  if (!b || !road || typeof ty !== 'function') return null;
  if (b.district !== 0 || b.h > SINGLE_STOREY_MAX_H || b.w * b.d >= 240) return null;
  const cY0 = Math.cos(b.yaw || 0), sY0 = Math.sin(b.yaw || 0);
  const dx = road.x - b.x, dz = road.z - b.z;
  const px = dx * cY0 - dz * sY0, pz = dx * sY0 + dz * cY0;
  const k = Math.abs(px) - b.w * 0.5 > Math.abs(pz) - b.d * 0.5 ? (px >= 0 ? 1 : 3) : (pz >= 0 ? 0 : 2);
  const yaw = (b.yaw || 0) + k * Math.PI * 0.5, swap = (k & 1) === 1;
  const lotW = swap ? b.d : b.w, lotD = swap ? b.w : b.d;
  const cY = Math.cos(yaw), sY = Math.sin(yaw);
  const hw = lotW * 0.5, hd = lotD * 0.5;
  const roadEdgeOff = Math.max(1.2, (road.dist || 12) - hd - (road.hw || 3.5) - 1.1);
  const frontProbeD = clamp(roadEdgeOff, 1.5, 5.2);
  const pSwC = toW(b.x, b.z, cY, sY, 0, hd + frontProbeD);
  const pSwL = toW(b.x, b.z, cY, sY, -hw * 0.65, hd + frontProbeD);
  const pSwR = toW(b.x, b.z, cY, sY, hw * 0.65, hd + frontProbeD);
  const frontSwY = ty(pSwC[0], pSwC[1]) * 0.5 + ty(pSwL[0], pSwL[1]) * 0.25 + ty(pSwR[0], pSwR[1]) * 0.25;
  const cFL = toW(b.x, b.z, cY, sY, -hw, hd), cFC = toW(b.x, b.z, cY, sY, 0, hd), cFR = toW(b.x, b.z, cY, sY, hw, hd);
  const cBL = toW(b.x, b.z, cY, sY, -hw, -hd), cBR = toW(b.x, b.z, cY, sY, hw, -hd);
  const hFL = ty(cFL[0], cFL[1]), hFC = ty(cFC[0], cFC[1]), hFR = ty(cFR[0], cFR[1]);
  const hBL = ty(cBL[0], cBL[1]), hBR = ty(cBR[0], cBR[1]);
  const frontWallAvg = (hFL + hFC + hFR) / 3;
  const minCornerY = Math.min(hFL, hFR, hBL, hBR);
  const maxCornerY = Math.max(hFL, hFR, hBL, hBR);
  // Idempotent rise check: uses max(b.y, ungraded terrain-max floor) so repeated calls agree identically.
  const ungradedRefY = Math.max(Number.isFinite(b.y) ? b.y : -1e9, maxCornerY + 0.06);
  if (ungradedRefY - frontSwY <= MAX_FRONT_PODIUM_RISE_M + 0.03) return null;
  if (maxCornerY - frontSwY > MAX_UPHILL_CUT_M + MAX_FRONT_PODIUM_RISE_M + 0.6) return null;
  const minDoorClearY = Math.max(frontSwY + 0.28, Math.min(frontWallAvg + 0.32, hFC + 0.32));
  const maxAllowedY = frontSwY + MAX_FRONT_PODIUM_RISE_M;
  const minByUphill = maxCornerY - MAX_UPHILL_CUT_M;
  const targetY = clamp(Math.max(minDoorClearY, minByUphill), frontSwY + 0.26, maxAllowedY);
  if (targetY >= ungradedRefY - 0.12) return null;
  return {
    gradedY: targetY,
    frontSwY,
    frontPodiumRise: targetY - frontSwY,
    uphillCut: Math.max(0, maxCornerY - targetY),
    minCornerY,
    maxCornerY
  };
}

export function gradeResidentialBuildingsInPlace(rawData, stride, count, terrain, hAt, roadGrid, cellKey, cellSize) {
  if (!rawData || !terrain || typeof hAt !== 'function' || !roadGrid?.size || count <= 0) return 0;
  const ty = (x, z) => hAt(terrain, x, z);
  const gradedMap = typeof window !== 'undefined' ? (window.__zomberaGradedBuildings = new Map()) : null;
  let graded = 0;
  for (let i = 0; i < count; i++) {
    const o = i * stride;
    const h = rawData[o + 5], w = rawData[o + 3], d = rawData[o + 4];
    const dist = Math.abs(Math.round(rawData[o + 7] || 0)) % 5;
    if (dist !== 0 || h > SINGLE_STOREY_MAX_H || w * d >= 240) continue;
    const b = { x: rawData[o], y: rawData[o + 1], z: rawData[o + 2], w, d, h, yaw: rawData[o + 6], district: dist };
    const road = findNearestRoadInGrid(roadGrid, cellKey, cellSize, b.x, b.z, 44);
    if (!road) continue;
    const res = computeGradedSingleStoreyFloorY(b, ty, road);
    if (!res) continue;
    rawData[o + 1] = res.gradedY;
    if (stride >= 10) {
      rawData[o + 9] = Math.min(rawData[o + 9] || 0, Math.max(0.32, res.gradedY - res.minCornerY + 0.22));
    }
    if (gradedMap) gradedMap.set(`${Math.round(b.x * 2)},${Math.round(b.z * 2)}`, res);
    graded++;
  }
  return graded;
}

export function lookupGradedBuilding(b) {
  if (!b || typeof window === 'undefined' || !(window.__zomberaGradedBuildings instanceof Map)) return null;
  return window.__zomberaGradedBuildings.get(`${Math.round(b.x * 2)},${Math.round(b.z * 2)}`) || null;
}

export function syncBuildingMeshesToRawData(THREE, bResult) {
  if (!bResult || !bResult.rawData || !bResult.count) return;
  const { mesh, plinthMesh, rawData, stride, count, centers } = bResult;
  const m4 = new THREE.Matrix4(), pos = new THREE.Vector3(), quat = new THREE.Quaternion(), scl = new THREE.Vector3();
  const yUp = new THREE.Vector3(0, 1, 0);
  if (mesh?.instanceMatrix) {
    for (let i = 0; i < count; i++) {
      const o = i * stride, h = rawData[o + 5];
      pos.set(rawData[o], rawData[o + 1] + h * 0.5, rawData[o + 2]);
      quat.setFromAxisAngle(yUp, rawData[o + 6]);
      scl.set(rawData[o + 3], h, rawData[o + 4]);
      mesh.setMatrixAt(i, m4.compose(pos, quat, scl));
      if (centers) centers[i * 4 + 1] = rawData[o + 1];
    }
    mesh.instanceMatrix.needsUpdate = true;
  }
  const idxList = plinthMesh?.userData?.plinthIndices;
  if (plinthMesh?.instanceMatrix && Array.isArray(idxList)) {
    for (let k = 0; k < idxList.length; k++) {
      const o = idxList[k] * stride, pl = stride >= 10 ? Math.max(0.05, rawData[o + 9]) : 0.05;
      pos.set(rawData[o], rawData[o + 1] - pl * 0.5, rawData[o + 2]);
      quat.setFromAxisAngle(yUp, rawData[o + 6]);
      scl.set(rawData[o + 3], pl, rawData[o + 4]);
      plinthMesh.setMatrixAt(k, m4.compose(pos, quat, scl));
    }
    plinthMesh.instanceMatrix.needsUpdate = true;
  }
}
