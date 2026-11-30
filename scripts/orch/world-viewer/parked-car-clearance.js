/* parked-car-clearance.js - Full oriented-bounding-box (OBB) validation and stall snapping
   for parked vehicles in world-dressing.js. Rejects any vehicle whose corners/edges intersect
   building footprints/podiums, commercial or residential entrance stairs & landings, planter
   islands, ADA transfer aisles, driveway corridors, yellow curbs, or sidewalks. */

import { vehicleFootprintHitsObbs, extractAdaTransferExclusions } from './dressing-clip.js';
import {
  inDrivewayCorridor, findCarParkBound, isWideVehiclePrefab, pickSpacedStall
} from './dressing-geo.js';

const MOTO_RE = /harley|moto|bike/i;
export const SIDEWALK_CLEAR_ROADSIDE_M = 2.45;
export const SIDEWALK_CLEAR_LOT_M = 2.10;
export const BLDG_CLEAR_ROADSIDE_M = 1.25;
export const BLDG_CLEAR_LOT_M = 0.55;

export function sampleVehicleObbPoints(cx, cz, yaw, halfW, halfL) {
  const cv = Math.cos(yaw || 0), sv = Math.sin(yaw || 0);
  const rx = halfW * cv, rz = -halfW * sv;
  const fx = halfL * sv, fz = halfL * cv;
  return [
    [cx, cz],
    [cx + rx + fx, cz + rz + fz],
    [cx - rx + fx, cz - rz + fz],
    [cx + rx - fx, cz + rz - fz],
    [cx - rx - fx, cz - rz - fz],
    [cx + fx, cz + fz],
    [cx - fx, cz - fz],
    [cx + rx, cz + rz],
    [cx - rx, cz - rz]
  ];
}

export function vehicleObbHitsRoad(cx, cz, yaw, halfW, halfL, roadGrid, isNearRoad, pad) {
  if (!roadGrid?.size) return false;
  const pts = sampleVehicleObbPoints(cx, cz, yaw, halfW, halfL);
  for (let i = 0; i < pts.length; i++) {
    if (isNearRoad(roadGrid, pts[i][0], pts[i][1], pad)) return true;
  }
  return false;
}

export function vehicleObbHitsBuilding(cx, cz, yaw, halfW, halfL, bldgGrid, isInsideBuilding, pad) {
  if (!bldgGrid?.size) return false;
  const pts = sampleVehicleObbPoints(cx, cz, yaw, halfW, halfL);
  for (let i = 0; i < pts.length; i++) {
    if (isInsideBuilding(bldgGrid, pts[i][0], pts[i][1], pad)) return true;
  }
  return false;
}

export function vehicleObbHitsCorridor(cx, cz, yaw, halfW, halfL, corridors, pad = 0) {
  if (!Array.isArray(corridors) || !corridors.length) return false;
  const pts = sampleVehicleObbPoints(cx, cz, yaw, halfW, halfL);
  for (let i = 0; i < pts.length; i++) {
    if (inDrivewayCorridor(corridors, pts[i][0], pts[i][1], pad)) return true;
  }
  return false;
}

export function isParkedVehiclePoseClear(cx, cz, yaw, halfW, halfL, ctx) {
  const inLot = Boolean(ctx.inLot);
  const adaObbs = ctx.adaObbs;
  if (adaObbs?.length && vehicleFootprintHitsObbs(cx, cz, yaw, halfW, halfL, adaObbs, inLot ? 0.25 : 0.35))
    return false;
  if (ctx.entryStairs?.length && vehicleFootprintHitsObbs(cx, cz, yaw, halfW, halfL, ctx.entryStairs, inLot ? 0.40 : 0.55))
    return false;
  if (ctx.planters?.length && vehicleFootprintHitsObbs(cx, cz, yaw, halfW, halfL, ctx.planters, inLot ? 0.30 : 0.45))
    return false;
  if (vehicleObbHitsBuilding(cx, cz, yaw, halfW, halfL, ctx.bldgGrid, ctx.isInsideBuilding, inLot ? BLDG_CLEAR_LOT_M : BLDG_CLEAR_ROADSIDE_M))
    return false;
  if (vehicleObbHitsRoad(cx, cz, yaw, halfW, halfL, ctx.roadGrid, ctx.isNearRoad, inLot ? SIDEWALK_CLEAR_LOT_M : SIDEWALK_CLEAR_ROADSIDE_M))
    return false;
  if (!inLot && vehicleObbHitsCorridor(cx, cz, yaw, halfW, halfL, ctx.corridors, 0))
    return false;
  return true;
}

export function isInitialParkedCarClear(it, isMoto, rawCarParks, roadGrid, bldgGrid, isInsideCarPark, isNearRoad, isInsideBuilding) {
  const halfW = isMoto ? 0.55 : 0.95, halfL = isMoto ? 1.20 : 2.35;
  const yawRad = (it.yaw || 0) * Math.PI / 180;
  const inRawLot = isInsideCarPark(rawCarParks, it.x, it.z);
  if (vehicleObbHitsBuilding(it.x, it.z, yawRad, halfW, halfL, bldgGrid, isInsideBuilding, inRawLot ? BLDG_CLEAR_LOT_M : BLDG_CLEAR_ROADSIDE_M))
    return false;
  if (vehicleObbHitsRoad(it.x, it.z, yawRad, halfW, halfL, roadGrid, isNearRoad, inRawLot ? SIDEWALK_CLEAR_LOT_M : SIDEWALK_CLEAR_ROADSIDE_M))
    return false;
  if (!inRawLot && roadGrid?.size && !isNearRoad(roadGrid, it.x, it.z, 11.5))
    return false;
  return true;
}

export function applyParkedCarSnapping(ctx) {
  const { itemMeshes, corridors, stalls, bounds, reg, roadGrid, bldgGrid, isNearRoad, isInsideBuilding, detHash, mixHash, hideInst, composeItem } = ctx;
  const { aisles: adaAisles, all: adaAll } = extractAdaTransferExclusions(reg);
  const entryStairs = Array.isArray(reg?.entryStairCorridors) ? reg.entryStairCorridors : [];
  const planters = Array.isArray(reg?.planterObbs) ? reg.planterObbs : [];
  const cars = [];

  for (const rec of itemMeshes) {
    if (!rec.isCar) continue;
    const isMoto = MOTO_RE.test(String(rec.prefab || '')), isWide = !isMoto && isWideVehiclePrefab(rec.prefab);
    for (let i = 0; i < rec.items.length; i++) {
      const it = rec.items[i], cp = findCarParkBound(bounds, it.x, it.z, 4.0);
      let lotId = cp ? cp.lotId : null, inLot = Boolean(cp), nearSq = Infinity;
      if (stalls.length) {
        const ns = pickSpacedStall(stalls, null, it.x, it.z, lotId, inLot ? Infinity : 36, isWide, detHash(it.x, it.z), !isMoto);
        if (ns >= 0) {
          nearSq = (stalls[ns].x - it.x) ** 2 + (stalls[ns].z - it.z) ** 2;
          if (!inLot) { inLot = true; lotId = stalls[ns].lotId; }
        }
      }
      cars.push({ rec, i, it, cp, lotId, inLot, nearSq, isWide, isMoto });
    }
  }

  cars.sort((a, b) => (Number(b.inLot && b.isWide) - Number(a.inLot && a.isWide)) || (a.nearSq - b.nearSq));
  const used = new Uint8Array(stalls.length);

  for (const c of cars) {
    const { rec, i, it, isMoto } = c;
    const halfW = isMoto ? 0.55 : 0.95, halfL = isMoto ? 1.20 : 2.35;
    const baseCtx = { entryStairs, planters, corridors, roadGrid, bldgGrid, isNearRoad, isInsideBuilding };

    if (c.inLot) {
      const maxSq = c.lotId != null ? Infinity : ((Math.max(c.cp?.halfW || 20, c.cp?.halfD || 20) + 8) ** 2);
      const si = pickSpacedStall(stalls, used, it.x, it.z, c.lotId, maxSq, c.isWide, detHash(it.x, it.z), !isMoto);
      if (si < 0) { hideInst(rec.mesh, i, it.x, it.y, it.z); continue; }
      const st = stalls[si], sy = Number.isFinite(st.y) ? st.y : it.y, stYaw = Number(st.yaw) || 0;
      const flip = mixHash(st.x, st.z, 17) < 0.35 ? Math.PI : 0;
      const nearAda = st.isAda || vehicleFootprintHitsObbs(st.x, st.z, stYaw, halfW + 0.35, halfL + 0.35, adaAisles, 0.35);
      const latJ = nearAda ? 0 : (mixHash(st.x, st.z, 31) * 2 - 1) * 0.06;
      const lonJ = nearAda ? 0 : (mixHash(st.x, st.z, 47) * 2 - 1) * 0.16;
      const yawJ = nearAda ? 0 : (mixHash(st.x, st.z, 61) * 2 - 1) * 0.035;
      const cs = Math.cos(stYaw), sn = Math.sin(stYaw);
      let px = st.x + cs * latJ + sn * lonJ, pz = st.z - sn * latJ + cs * lonJ, pYaw = stYaw + flip + yawJ;
      const lotCtx = { ...baseCtx, inLot: true, adaObbs: isMoto ? adaAll : adaAisles };
      if (!isParkedVehiclePoseClear(px, pz, pYaw, halfW, halfL, lotCtx)) { px = st.x; pz = st.z; pYaw = stYaw + flip; }
      if (!isParkedVehiclePoseClear(px, pz, pYaw, halfW, halfL, lotCtx)) {
        hideInst(rec.mesh, i, it.x, it.y, it.z);
      } else {
        used[si] = c.isWide ? 2 : 1;
        composeItem(rec.mesh, i, px, sy, pz, pYaw + rec.yawOff, it.sx * rec.ps, it.sy * rec.ps, it.sz * rec.ps);
      }
      continue;
    }

    const roadCtx = { ...baseCtx, inLot: false, adaObbs: adaAll };
    const offCorridor = roadGrid?.size && !isNearRoad(roadGrid, it.x, it.z, 11.5);
    if (offCorridor || !isParkedVehiclePoseClear(it.x, it.z, it.yawRad, halfW, halfL, roadCtx)) {
      hideInst(rec.mesh, i, it.x, it.y, it.z);
    } else {
      composeItem(rec.mesh, i, it.x, it.y, it.z, it.yawRad, it.sx * rec.ps, it.sy * rec.ps, it.sz * rec.ps);
    }
  }
  for (const rec of itemMeshes) if (rec.isCar) rec.mesh.instanceMatrix.needsUpdate = true;
}
