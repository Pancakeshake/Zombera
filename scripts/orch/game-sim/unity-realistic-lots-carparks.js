/* unity-realistic-lots-carparks.js - Commercial lot & car park preparation, stall row
   emission, unified ADA footprint orchestration & car park feature placement. */
import {
  clamp, hash01, toW, sampleSafeY, pushQuad, pushLocalBox, sampleGridY,
  pushGridStripe, pointHitsRoad, hitsAnyBuilding, emitAdaStall,
  emitStorefrontWalkway, emitPlanterIsland, planInteriorCarParkBays, emitCarParkLightPole
} from './unity-realistic-lots-details.js';
import {
  planEntranceAprons, isStallInThroat, isStallBlockedBySweptPaths,
  isPointInThroat, isWorldPointInCorridors, clipEdgeByThroats, emitPlannedAprons
} from './unity-realistic-lots-access.js';
import { isWorldBoxBlockedBySweptPaths, emitClippedPerimeterSide } from './unity-realistic-lots-apron-math.js';
import {
  emitCommercialFireLaneMarkings, planInteriorCentralPassages,
  emitInteriorCentralPassages, emitAisleArrows
} from './unity-realistic-lots-passages.js';
import { pointInAdaCrossings, makeLocalObb, makeSegmentObb, obbHitsAny } from './unity-realistic-lots-union.js';
import {
  ADA_BLUE, planRowAdaLayout, chooseCommercialSideBias,
  probePerimeterAdaRoute, findConcreteAdaLanding, emitTransferAisleMarkings,
  emitAdaPedestrianRoute, emitMedianIslandWithBreaks, pruneStallsBlockingAdaCrossings
} from './unity-realistic-lots-ada.js';
import { linkAdjacentAdaFootpaths, alignAdaPairsToWalkways } from './unity-realistic-lots-ada-path.js';
import { emitStorefrontBoulevardExtension } from './unity-realistic-lots-comm-entry.js';
import {
  doesRowBackIntoRoad, planParallelCurbsideRow, emitParallelCurbsideRowAndBuffer,
  sampleRoadClampedLotY, trimCarParkBoundsOffRoad, buildClearPoleCandidates, emitPoleSetbackPad
} from './unity-realistic-lots-parallel.js';

export { planRowAdaLayout, emitMedianIslandWithBreaks };

const normYaw = a => Math.atan2(Math.sin(a), Math.cos(a));

export function emitAsphaltGrid(buckets, cx, cz, cY, sY, w, d, ty, withCurbs, throats, extraCorridors = null, lotId = '', unionCtx = null) {
  const g = [], j = (hash01(cx, cz) - 0.5) * 0.025;
  for (let iz = 0; iz <= 4; iz++) {
    const row = [], lz = (iz / 4 - 0.5) * d;
    for (let ix = 0; ix <= 4; ix++) { const p = toW(cx, cz, cY, sY, (ix / 4 - 0.5) * w, lz); row.push([p[0], sampleRoadClampedLotY(p[0], p[1], ty, unionCtx?.nearSegs, unionCtx?.roadSampler), p[1]]); }
    g.push(row);
  }
  for (let iz = 0; iz < 4; iz++) for (let ix = 0; ix < 4; ix++) pushQuad(buckets.asphalt, g[iz][ix], g[iz + 1][ix], g[iz + 1][ix + 1], g[iz][ix + 1], 0.18 + j, 0.19 + j, 0.22 + j, 0.18, false);
  const hw = w * 0.5, hd = d * 0.5;
  emitClippedPerimeterSide(buckets, [g[0][0], g[1][0], g[2][0], g[3][0], g[4][0]], -2, -hd, hd, withCurbs, throats, extraCorridors, clipEdgeByThroats, lotId, unionCtx);
  emitClippedPerimeterSide(buckets, [g[4][0], g[4][1], g[4][2], g[4][3], g[4][4]], 1, -hw, hw, withCurbs, throats, extraCorridors, clipEdgeByThroats, lotId, unionCtx);
  emitClippedPerimeterSide(buckets, [g[4][4], g[3][4], g[2][4], g[1][4], g[0][4]], 2, hd, -hd, withCurbs, throats, extraCorridors, clipEdgeByThroats, lotId, unionCtx);
  emitClippedPerimeterSide(buckets, [g[0][4], g[0][3], g[0][2], g[0][1], g[0][0]], -1, hw, -hw, withCurbs, throats, extraCorridors, clipEdgeByThroats, lotId, unionCtx);
  return g;
}

export function recordCarParkBound(reg, cx, cz, w, d, yaw, g, lotId) {
  let minY = Infinity, maxY = -Infinity;
  for (let iz = 0; iz <= 4; iz++) for (let ix = 0; ix <= 4; ix++) { const y = g[iz][ix][1]; if (y < minY) minY = y; if (y > maxY) maxY = y; }
  reg.carParkBounds.push({ cx, cz, halfW: w * 0.5, halfD: d * 0.5, yaw: normYaw(yaw), minY, maxY, lotId });
}

function boxHitsRoadOrOtherBldg(cx, cz, cY, sY, w, d, nearSegs, buildings, skipIdx) {
  const hw = w * 0.5, hd = d * 0.5, probes = [[0, 0], [-hw, -hd], [-hw, hd], [hw, hd], [hw, -hd], [0, hd], [0, -hd]];
  for (let p = 0; p < probes.length; p++) {
    const [wx, wz] = toW(cx, cz, cY, sY, probes[p][0], probes[p][1]);
    if (pointHitsRoad(nearSegs, wx, wz, 1.85) || hitsAnyBuilding(buildings, skipIdx, wx, wz, 0.45)) return true;
  }
  return false;
}

export function prepareCommercialLot(b, f, nearSegs, buildings, selfIdx, roadSampler) {
  const wantD = clamp(7.5 + (f.lotW - 8) * 0.16, 7.5, 10.6), candidates = [];
  if (f.roadClear >= 9.6) candidates.push({ yaw: f.yaw, w: Math.max(f.lotW + 2.8, 12.2), d: clamp(f.roadClear - 2.6, 6.8, wantD), lx: 0, lz: f.lotD * 0.5 + 2.05, spanW: f.lotW + 2.2 });
  const sidePref = hash01(b.x + 7, b.z - 3) > 0.5 ? 1 : -1;
  for (const sgn of [sidePref, -sidePref]) candidates.push({ yaw: f.yaw + sgn * Math.PI * 0.5, w: Math.max(f.lotD + 1.8, 12.2), d: wantD, lx: sgn * (f.lotW * 0.5 + 2.05), lz: 0, side: sgn, spanW: f.lotD + 2.2 });
  for (let k = 0; k < candidates.length; k++) {
    const c = candidates[k], cY = Math.cos(c.yaw), sY = Math.sin(c.yaw);
    const off = c.side ? toW(b.x, b.z, f.cY, f.sY, c.lx + c.side * c.d * 0.5, 0) : toW(b.x, b.z, f.cY, f.sY, 0, c.lz + c.d * 0.5);
    if (boxHitsRoadOrOtherBldg(off[0], off[1], cY, sY, c.w, c.d, nearSegs, buildings, selfIdx)) continue;
    const hd = c.d * 0.5, aisleZ = ((-hd + 0.55 + Math.min(4.8, c.d - 1.7)) + (hd - 0.88)) * 0.5;
    const lotId = 'comm-' + selfIdx;
    const plans = planEntranceAprons(off[0], off[1], cY, sY, c.w, c.d, nearSegs, buildings, selfIdx, true, 1, aisleZ, roadSampler);
    return { kind: 'commercial', cx: off[0], cz: off[1], yaw: c.yaw, cY, sY, w: c.w, d: c.d, spanW: c.spanW, lotId, plans, selfIdx };
  }
  return null;
}

function medianClusterYaw(cl) {
  let sx = 0, sz = 0;
  for (let i = 0; i < cl.length; i++) { const a = (Number(cl[i].yaw) || 0) * 2; sx += Math.cos(a); sz += Math.sin(a); }
  const ref = Math.atan2(sz, sx) * 0.5, diffs = [];
  for (let i = 0; i < cl.length; i++) { const da = ((Number(cl[i].yaw) || 0) - ref) * 2; diffs.push(Math.atan2(Math.sin(da), Math.cos(da)) * 0.5); }
  diffs.sort((a, b) => a - b);
  return ref + diffs[diffs.length >> 1];
}

function computeCarParkAisleZs(w, d) {
  if (d < 15.5) return false;
  const interior = planInteriorCarParkBays(w, d);
  if (interior?.aisles?.length) return interior.aisles;
  return [0];
}

export function prepareCarPark(cl, clusterIdx, nearSegs, buildings, roadSampler = null) {
  const yaw = medianClusterYaw(cl), cY = Math.cos(yaw), sY = Math.sin(yaw), ox = cl[0].x, oz = cl[0].z;
  let minX = Infinity, maxX = -Infinity, minZ = Infinity, maxZ = -Infinity;
  for (let i = 0; i < cl.length; i++) {
    const dx = cl[i].x - ox, dz = cl[i].z - oz, lx = dx * cY - dz * sY, lz = dx * sY + dz * cY;
    if (lx < minX) minX = lx; if (lx > maxX) maxX = lx; if (lz < minZ) minZ = lz; if (lz > maxZ) maxZ = lz;
  }
  const { x0, x1, z0, z1 } = trimCarParkBoundsOffRoad(minX, maxX, minZ, maxZ, ox, oz, cY, sY, nearSegs, buildings);
  let w = clamp(x1 - x0, 4.2, 66), d = clamp(z1 - z0, 4.2, 66);
  const [cx, cz] = toW(ox, oz, cY, sY, (x0 + x1) * 0.5, (z0 + z1) * 0.5);
  let lotYaw = yaw, lotCY = cY, lotSY = sY;
  // Normalize extreme narrow elongated parking strips (e.g. 8.4x52.6m) so stalls & wheel stops line the long axis.
  if (d > w * 2.2 && w < 11.5) {
    lotYaw = normYaw(yaw + Math.PI * 0.5);
    lotCY = Math.cos(lotYaw); lotSY = Math.sin(lotYaw);
    const tmp = w; w = d; d = tmp;
  }
  const lotId = 'carpark-' + clusterIdx;
  const plans = planEntranceAprons(cx, cz, lotCY, lotSY, w, d, nearSegs, buildings, -1, false, (w >= 18 || d >= 18) ? 2 : 1, computeCarParkAisleZs(w, d), roadSampler);
  return { kind: 'carpark', cl, cx, cz, yaw: lotYaw, cY: lotCY, sY: lotSY, w, d, lotId, plans };
}

function collectKeptSlots(prep, rowCfg, extraCorridors) {
  const { cx, cz, cY, sY, w, d, plans } = prep;
  const kept = [];
  for (let i = 0; i < rowCfg.nStalls; i++) {
    const sx = rowCfg.x0 + (i + 0.5) * rowCfg.stallW;
    if (!isStallInThroat(plans, sx, rowCfg.stallW, rowCfg.sz0, rowCfg.sz1, w, d) &&
        !isStallBlockedBySweptPaths(plans, extraCorridors, cx, cz, cY, sY, sx, rowCfg.stallW, rowCfg.sz0, rowCfg.sz1)) {
      kept.push({ i, sx });
    }
  }
  return kept;
}

function collectRowStallObbs(prep, rowCfg, adaTransferRects, adaFeatureObbs, parkedStallObbs, allStallObbs) {
  if (!rowCfg?.kept) return;
  const { cx, cz, cY, sY, lotId } = prep, hw = rowCfg.stallW * 0.5;
  for (let k = 0; k < rowCfg.kept.length; k++) {
    const slot = rowCfg.kept[k], obb = makeLocalObb(cx, cz, cY, sY, slot.sx - hw, slot.sx + hw, rowCfg.sz0, rowCfg.sz1);
    const isAda = Boolean(rowCfg.ada?.adaSet?.has(slot.i)), isAisle = Boolean(rowCfg.ada?.aisleSet?.has(slot.i));
    const item = { ...obb, lotId, isAda, isAisle };
    allStallObbs.push(item);
    if (isAda || isAisle) adaFeatureObbs.push(item);
    if (isAisle) {
      const pair = rowCfg.ada?.pairs?.find(pr => pr.aisle?.i === slot.i);
      const cl = pair?.crosswalkLanding;
      const trX0 = cl ? cl.aisleX0 : (slot.sx - hw), trX1 = cl ? cl.aisleX1 : (slot.sx + hw);
      const tr = makeLocalObb(cx, cz, cY, sY, trX0 - 0.045, trX1 + 0.045, rowCfg.sz0 - 0.18, rowCfg.sz1 + 0.18);
      adaTransferRects.push({ ...tr, lotId });
    }
    if (!isAisle) parkedStallObbs.push(item);
  }
}

export function collectLotStallAndAdaObbs(commPreps, carParkPreps) {
  const adaTransferRects = [], adaFeatureObbs = [], parkedStallObbs = [], allStallObbs = [];
  for (let i = 0; commPreps && i < commPreps.length; i++) collectRowStallObbs(commPreps[i], commPreps[i].commRowPlan, adaTransferRects, adaFeatureObbs, parkedStallObbs, allStallObbs);
  for (let i = 0; carParkPreps && i < carParkPreps.length; i++) {
    const p = carParkPreps[i], plan = p.carParkPlan;
    if (!plan) continue;
    for (let r = 0; r < plan.rowPlans.length; r++) collectRowStallObbs(p, plan.rowPlans[r], adaTransferRects, adaFeatureObbs, parkedStallObbs, allStallObbs);
    for (let r = 0; plan.interiorRows && r < plan.interiorRows.length; r++) collectRowStallObbs(p, plan.interiorRows[r], adaTransferRects, adaFeatureObbs, parkedStallObbs, allStallObbs);
  }
  return { adaTransferRects, adaFeatureObbs, parkedStallObbs, allStallObbs };
}

function appendRouteCrossings(route, adaCrossings, crosswalkObbs) {
  const list = route?.crossings || (route?.crossing ? [route.crossing] : []);
  for (let i = 0; i < list.length; i++) {
    const cr = list[i];
    if (!cr) continue;
    adaCrossings.push(cr);
    if (!cr.isCurbBreakOnly) {
      const obb = makeSegmentObb([cr.x0, cr.z0], [cr.x1, cr.z1], cr.halfW || 0.95, 0);
      if (obb) crosswalkObbs.push({ ...obb, lotId: cr.lotId || '', kind: cr.kind || 'ada-crossing' });
    }
  }
}

export function planAllLotAdaAndCrossings(commPreps, carParkPreps, allBounds, allPreCorridors, nearSegs, buildings, roadSampler) {
  const adaCrossings = [], crosswalkObbs = [], stallW = 3.05;
  // Pass 1A: Plan kept stall rows and ADA pairs for ALL commercial lots & car parks (outer + interior).
  for (let p = 0; p < commPreps.length; p++) {
    const prep = commPreps[p], hd = prep.d * 0.5;
    const nStalls = clamp(Math.floor((prep.w - 1.2) / stallW), 2, 14), x0 = -nStalls * stallW * 0.5;
    const sz0 = -hd + 0.55, sz1 = sz0 + Math.min(4.8, prep.d - 1.7);
    const roadBack = doesRowBackIntoRoad(prep, sz0, sz1, false, nearSegs, allBounds, buildings);
    if (roadBack) { prep.commRowPlan = planParallelCurbsideRow(prep, roadBack.roadSide, allPreCorridors, true, false, buildings, nearSegs); continue; }
    const maxAda = nStalls >= 10 ? 2 : (nStalls >= 4 ? 1 : 0);
    const kept = collectKeptSlots(prep, { nStalls, x0, stallW, sz0, sz1 }, allPreCorridors);
    const ada = planRowAdaLayout(kept, maxAda, 0);
    for (const pair of ada.pairs) {
      const ax0 = pair.aisle.sx - stallW * 0.5, ax1 = pair.aisle.sx + stallW * 0.5;
      pair.route = { kind: 'storefront-ramp', ax0, ax1, zBack: sz0, walkZ: -hd + 0.08, crossing: null };
    }
    prep.commRowPlan = { nStalls, x0, stallW, sz0, sz1, kept, ada };
  }
  for (let p = 0; p < carParkPreps.length; p++) {
    const prep = carParkPreps[p], { w, d, yaw } = prep;
    const nStalls = clamp(Math.floor((w - 1.4) / stallW), 2, 22), x0 = -nStalls * stallW * 0.5;
    const isTwoRow = d >= 15.5, interior = isTwoRow ? planInteriorCarParkBays(w, d) : null;
    const rowDefs = isTwoRow
      ? [[-d * 0.5 + 0.75, -d * 0.5 + 5.75, false, yaw, 1], [d * 0.5 - 5.75, d * 0.5 - 0.75, true, yaw + Math.PI, 0]]
      : [[-Math.min(2.6, d * 0.5 - 0.75), Math.min(2.6, d * 0.5 - 0.75), false, yaw, 1]];
    const preferSide = chooseCommercialSideBias(prep, allBounds), rowPlans = [];
    let lotHasAda = false;
    for (let ri = 0; ri < rowDefs.length; ri++) {
      let [sz0, sz1, backAtZ1, rowYaw, baseMaxAda] = rowDefs[ri];
      const maxAda = baseMaxAda > 0 ? baseMaxAda : ((!lotHasAda && ri === 1) ? 1 : 0);
      let kept = collectKeptSlots(prep, { nStalls, x0, stallW, sz0, sz1 }, allPreCorridors);
      if (!isTwoRow && kept.length < 2 && d >= 6.8) {
        const span = Math.min(4.8, d - 1.6);
        const alts = [
          [-d * 0.5 + 0.55, -d * 0.5 + 0.55 + span, false, yaw],
          [d * 0.5 - 0.55 - span, d * 0.5 - 0.55, true, yaw + Math.PI]
        ];
        for (const [a0, a1, aBack, aYaw] of alts) {
          const ak = collectKeptSlots(prep, { nStalls, x0, stallW, sz0: a0, sz1: a1 }, allPreCorridors);
          if (ak.length > kept.length) { kept = ak; sz0 = a0; sz1 = a1; backAtZ1 = aBack; rowYaw = aYaw; }
        }
      }
      const roadBack = doesRowBackIntoRoad(prep, sz0, sz1, backAtZ1, nearSegs, allBounds, buildings);
      if (roadBack) { rowPlans.push(planParallelCurbsideRow(prep, roadBack.roadSide, allPreCorridors, false, isTwoRow, buildings, nearSegs)); continue; }
      const ada = planRowAdaLayout(kept, maxAda, preferSide);
      if (ada.pairs.length) lotHasAda = true;
      rowPlans.push({ nStalls, x0, stallW, sz0, sz1, backAtZ1, rowYaw, maxAda, kept, ada });
    }
    const interiorRows = [];
    if (interior) {
      const hi = interior.islandW * 0.5;
      for (const zc of interior.bays) {
        const rA = { nStalls: interior.nStalls, x0: interior.bayX0, stallW: interior.stallW, sz0: zc - hi - interior.stallLen, sz1: zc - hi, backAtZ1: true, rowYaw: yaw + Math.PI, maxAda: 0 };
        const rB = { nStalls: interior.nStalls, x0: interior.bayX0, stallW: interior.stallW, sz0: zc + hi, sz1: zc + hi + interior.stallLen, backAtZ1: false, rowYaw: yaw, maxAda: 0 };
        interiorRows.push({ ...rA, kept: collectKeptSlots(prep, rA, allPreCorridors), ada: planRowAdaLayout([], 0, 0) });
        interiorRows.push({ ...rB, kept: collectKeptSlots(prep, rB, allPreCorridors), ada: planRowAdaLayout([], 0, 0) });
      }
    }
    prep.carParkPlan = { isTwoRow, interior, rowPlans, interiorRows, medianBreaks: new Map() };
  }
  // Pass 1B & 1C: Collect ALL stalls/ADA transfer aisles, then resolve continuous pedestrian routes.
  const preObbs = collectLotStallAndAdaObbs(commPreps, carParkPreps);
  const routeCtx = { commPreps, allBounds, allPreCorridors, nearSegs, buildings, roadSampler, parkedStallObbs: preObbs.parkedStallObbs, adaTransferRects: preObbs.adaTransferRects };
  for (let p = 0; p < carParkPreps.length; p++) {
    const prep = carParkPreps[p], { isTwoRow, rowPlans } = prep.carParkPlan;
    for (let ri = 0; ri < rowPlans.length; ri++) {
      const rp = rowPlans[ri];
      for (const pair of rp.ada.pairs) {
        const nearPerim = isTwoRow || Math.abs((rp.backAtZ1 ? rp.sz1 : rp.sz0) - (rp.backAtZ1 ? prep.d * 0.5 : -prep.d * 0.5)) <= 1.2;
        pair.route = nearPerim
          ? probePerimeterAdaRoute(prep, pair.aisle, rp.sz0, rp.sz1, rp.backAtZ1, rp.stallW, routeCtx, pair)
          : findConcreteAdaLanding(prep, pair.aisle, rp.sz0, rp.sz1, rp.backAtZ1, rp.stallW, routeCtx);
        if (pair.route?.targetPair && pair.route?.targetLanding) {
          pair.route.targetPair.crosswalkLanding = pair.route.targetLanding;
          if (pair.route.targetPair.route) pair.route.targetPair.route.crosswalkLanding = pair.route.targetLanding;
        }
        appendRouteCrossings(pair.route, adaCrossings, crosswalkObbs);
      }
    }
  }
  pruneStallsBlockingAdaCrossings(carParkPreps, adaCrossings);
  linkAdjacentAdaFootpaths(carParkPreps, nearSegs, buildings);
  alignAdaPairsToWalkways(carParkPreps);
  planInteriorCentralPassages(carParkPreps, allBounds, nearSegs, buildings, roadSampler, adaCrossings, crosswalkObbs);
  const finalObbs = collectLotStallAndAdaObbs(commPreps, carParkPreps);
  const arrowExclusions = [...finalObbs.allStallObbs, ...crosswalkObbs];
  return { adaCrossings, adaTransferRects: finalObbs.adaTransferRects, adaFeatureObbs: finalObbs.adaFeatureObbs, allStallObbs: finalObbs.allStallObbs, crosswalkObbs, arrowExclusions };
}

function paintKeptStallRow(buckets, cx, cz, cY, sY, g, w, d, rowCfg, throats, reg, extraCorridors = null, ty = null, adaTransferRects = null, emittedPaintBarObbs = null) {
  const { nStalls, x0, stallW, sz0, sz1, backAtZ1, addStops, yaw, lotId, maxAda, col, prePlan = null } = rowCfg;
  const kept = prePlan ? prePlan.kept : (() => {
    const out = [];
    for (let i = 0; i < nStalls; i++) {
      const sx = x0 + (i + 0.5) * stallW;
      if (!isStallInThroat(throats, sx, stallW, sz0, sz1, w, d) && !isStallBlockedBySweptPaths(throats, extraCorridors, cx, cz, cY, sY, sx, stallW, sz0, sz1)) out.push({ i, sx });
    }
    return out;
  })();
  const ada = prePlan ? prePlan.ada : planRowAdaLayout(kept, maxAda, 0);
  const zBack = backAtZ1 ? sz1 : sz0, len = Math.abs(sz1 - sz0), zm = (sz0 + sz1) * 0.5;
  const blueEdges = new Set();
  for (const idx of ada.adaSet) { blueEdges.add(idx); blueEdges.add(idx + 1); }
  for (const idx of ada.aisleSet) { blueEdges.add(idx); blueEdges.add(idx + 1); }
  const drawn = new Set();
  let stallCount = 0;
  for (let k = 0; k < kept.length; k++) {
    const { i, sx } = kept[k], lx0 = x0 + i * stallW, lx1 = lx0 + stallW;
    if (ada.aisleSet.has(i)) continue; // Reserved ADA transfer aisle: NEVER pushed to parkingStalls!
    const isAda = ada.adaSet.has(i), lineCol = isAda ? ADA_BLUE : col, lineW = isAda ? 0.088 : 0.068, lift = isAda ? 0.040 : 0.035;
    if (!drawn.has(i) && (isAda || !blueEdges.has(i))) { pushGridStripe(buckets, cx, cz, cY, sY, g, w, d, lx0, sz0, lx0, sz1, lineW, lift, lineCol); drawn.add(i); }
    if (!drawn.has(i + 1) && (isAda || !blueEdges.has(i + 1))) { pushGridStripe(buckets, cx, cz, cY, sY, g, w, d, lx1, sz0, lx1, sz1, lineW, lift, lineCol); drawn.add(i + 1); }
    pushGridStripe(buckets, cx, cz, cY, sY, g, w, d, lx0, zBack, lx1, zBack, lineW, lift, lineCol);
    const zStop = backAtZ1 ? sz1 - 0.72 : sz0 + 0.72;
    const stopClear = !isWorldBoxBlockedBySweptPaths(throats, extraCorridors, cx, cz, cY, sY, sx - 0.85, sx + 0.85, zStop - 0.12, zStop + 0.12);
    if (addStops && stopClear) {
      const wy = sampleGridY(g, w, d, sx, zStop);
      pushLocalBox(buckets.concrete, cx, cz, cY, sY, sx - 0.82, sx + 0.82, zStop - 0.09, zStop + 0.09, wy + 0.13, wy - 0.18, 0.73, 0.72, 0.69);
    }
    if (isAda) emitAdaStall(buckets, cx, cz, cY, sY, g, w, d, sx, sz0, sz1, !addStops && stopClear, backAtZ1);
    const wp = toW(cx, cz, cY, sY, sx, zm), usableWid = Math.max(2.35, stallW - 0.44);
    reg.parkingStalls.push({ x: wp[0], y: sampleGridY(g, w, d, sx, zm), z: wp[1], yaw: normYaw(yaw), len, wid: usableWid, isAda, lotId });
    stallCount++;
  }
  for (let p = 0; p < ada.pairs.length; p++) {
    const pair = ada.pairs[p], cl = pair.crosswalkLanding || null;
    const ax0 = cl ? cl.aisleX0 : (pair.aisle.sx - stallW * 0.5), ax1 = cl ? cl.aisleX1 : (pair.aisle.sx + stallW * 0.5);
    const openHead = Boolean(pair.route && (pair.route.kind !== 'walkway-crosswalk' || pair.route.perimFootpath));
    if (!cl) emitTransferAisleMarkings(buckets, cx, cz, cY, sY, g, w, d, ax0, ax1, sz0, sz1, backAtZ1, openHead);
    if (!cl && reg?.adaTransferRects) {
      const tr = makeLocalObb(cx, cz, cY, sY, ax0 - 0.045, ax1 + 0.045, sz0 - 0.18, sz1 + 0.18);
      reg.adaTransferRects.push({ ...tr, lotId });
    }
    if (pair.route && ty) emitAdaPedestrianRoute(buckets, cx, cz, cY, sY, g, w, d, pair.route, ty, adaTransferRects, emittedPaintBarObbs);
  }
  return { stalls: stallCount, adaStalls: ada.adaSet.size };
}

function computeStorefrontWalkEdgeZ(prep, commRowPlan) {
  const hd = prep.d * 0.5;
  if (commRowPlan?.kept?.length > 0) return -hd + 0.42;
  let maxZ = -hd + clamp(prep.d * 0.22, 1.38, 1.65);
  for (const th of (prep.plans || [])) {
    if (!th) continue;
    if (th.sideKey === 2 || th.sideKey === -2) {
      const tMin = Number.isFinite(th.edgeTMin) ? th.edgeTMin : (th.lz - (th.apronHalfW || 2.6));
      maxZ = Math.min(maxZ, Math.max(-hd + 1.32, tMin - 0.30));
    }
  }
  return maxZ;
}

function storefrontSegHitsThroat(plans, x0, x1, z0, z1, hw, hd) {
  for (let i = 0; plans && i < plans.length; i++) {
    const th = plans[i];
    if (!th) continue;
    const ahw = (th.apronHalfW || 2.6) + 0.12;
    if (th.sideKey === -1 && Math.abs((x0 + x1) * 0.5 - th.lx) < ahw + (x1 - x0) * 0.5) return true;
    if ((th.sideKey === 2 || th.sideKey === -2) && z1 > (th.edgeTMin ?? (th.lz - ahw)) - 0.15) {
      const nearSide = th.sideKey > 0 ? (x1 >= hw - 1.2) : (x0 <= -hw + 1.2);
      if (nearSide) return true;
    }
  }
  return false;
}

export function emitCommercialLotFromPrep(buckets, prep, ty, nearSegs, roadSampler, reg, unionCtx) {
  const { cx, cz, yaw, cY, sY, w, d, spanW, lotId, plans, commRowPlan } = prep;
  const extraCorridors = unionCtx?.allPreCorridors || null;
  const g = emitAsphaltGrid(buckets, cx, cz, cY, sY, w, d, ty, false, plans, extraCorridors, lotId, unionCtx);
  prep.grid = g;
  recordCarParkBound(reg, cx, cz, w, d, yaw, g, lotId);
  const hw = w * 0.5, hd = d * 0.5, W = [0.90, 0.90, 0.87];
  const zWalkEdge = computeStorefrontWalkEdgeZ(prep, commRowPlan);
  const walkSpan = commRowPlan.kept.length === 0 ? w : spanW;
  const walkBlocked = (x0, x1, z0, z1) => storefrontSegHitsThroat(plans, x0, x1, z0, z1, hw, hd);
  emitStorefrontWalkway(buckets, cx, cz, cY, sY, g, w, d, walkSpan, walkBlocked, zWalkEdge);
  const halfSpan = Math.min(hw, walkSpan * 0.5);
  const walkObb = makeLocalObb(cx, cz, cY, sY, -halfSpan, halfSpan, -hd - 2.10, zWalkEdge + 0.25, 0.50);
  if (reg?.entryStairCorridors) reg.entryStairCorridors.push(walkObb);
  const extObbs = emitStorefrontBoulevardExtension(buckets, prep, g, zWalkEdge, ty, nearSegs, unionCtx?.buildings || null, roadSampler, reg);
  const mk = commRowPlan.isParallel
    ? emitParallelCurbsideRowAndBuffer(buckets, prep, g, commRowPlan, reg, extraCorridors, unionCtx)
    : paintKeptStallRow(buckets, cx, cz, cY, sY, g, w, d, {
      ...commRowPlan, backAtZ1: false, addStops: true, yaw, lotId,
      maxAda: commRowPlan.nStalls >= 10 ? 2 : (commRowPlan.nStalls >= 4 ? 1 : 0), col: W, prePlan: commRowPlan
    }, plans, reg, extraCorridors, ty, unionCtx?.adaTransferRects || null, unionCtx?.emittedPaintBarObbs || null);
  const hz0 = hd - 0.88;
  if (!commRowPlan.isParallel) {
    emitCommercialFireLaneMarkings(buckets, cx, cz, cY, sY, g, w, d, plans, lotId, unionCtx);
    if (hd - commRowPlan.sz1 >= 2.0) {
      const pedExcl = [...(unionCtx?.arrowExclusions || []), walkObb, ...extObbs];
      const baseMinZ = commRowPlan.kept.length ? (commRowPlan.sz1 + 1.32) : (-hd + 1.85);
      const arrowMinZ = Math.max(baseMinZ, zWalkEdge + 1.15);
      const arrowZ = clamp((Math.max(commRowPlan.sz1, zWalkEdge + 0.45) + hz0) * 0.5, arrowMinZ, hz0 - 0.55);
      emitAisleArrows(buckets, cx, cz, cY, sY, g, w, d, arrowZ, plans, {
        isCommercial: true, minZ: arrowMinZ, maxZ: hz0 - 0.55,
        exclusions: pedExcl, emittedOut: unionCtx?.emittedArrows || null
      });
    }
  }
  const apron = emitPlannedAprons(buckets, cx, cz, cY, sY, w, d, g, plans, ty, nearSegs, roadSampler, reg.drivewayCorridors, unionCtx?.otherBounds, lotId, true, { ...unionCtx, isCommercialApron: true, commWalkEdgeZ: zWalkEdge });
  return { stalls: mk.stalls, adaStalls: mk.adaStalls, entranceApron: apron };
}

const clearCars = (cl, wx, wz, dist) => { const m2 = dist * dist; for (let i = 0; i < cl.length; i++) if ((cl[i].x - wx) ** 2 + (cl[i].z - wz) ** 2 < m2) return false; return true; };
const clearPts = (pts, wx, wz, dist) => { const m2 = dist * dist; for (let i = 0; i < pts.length; i++) if ((pts[i][0] - wx) ** 2 + (pts[i][1] - wz) ** 2 < m2) return false; return true; };

function isIslandBlockedByThroat(throats, ix, zm, wp, e0, e1, extraCorridors, adaCrossings) {
  if (isPointInThroat(throats, ix, zm, 1.6)) return true;
  if (pointInAdaCrossings(adaCrossings, wp[0], wp[1], 0.85) || pointInAdaCrossings(adaCrossings, e0[0], e0[1], 0.65) || pointInAdaCrossings(adaCrossings, e1[0], e1[1], 0.65)) return true;
  for (let i = 0; i < throats.length; i++) {
    const th = throats[i], span = th.apronHalfW / Math.max(0.45, Math.abs(th.cosAngle || 1)) + 3.3;
    if (th.ox !== 0 && Math.sign(ix) === Math.sign(th.ox) && Math.abs(zm - th.lz) < span) return true;
    if (th.oz !== 0 && Math.sign(zm) === Math.sign(th.oz) && Math.abs(ix - th.lx) < span) return true;
  }
  return isWorldPointInCorridors(extraCorridors, wp[0], wp[1], 1.35) || isWorldPointInCorridors(extraCorridors, e0[0], e0[1], 1.25) || isWorldPointInCorridors(extraCorridors, e1[0], e1[1], 1.25);
}

function isFeatureBlockedByAda(cx, cz, cY, sY, lx, lz, hx, hz, adaTransferRects, crosswalkObbs, adaPad = 0.35, crossPad = 0.45) {
  const obb = makeLocalObb(cx, cz, cY, sY, lx - hx, lx + hx, lz - hz, lz + hz);
  return obbHitsAny(obb, adaTransferRects, adaPad) || obbHitsAny(obb, crosswalkObbs, crossPad);
}

function collectMedianAdaBreaks(cx, cz, cY, sY, x0, x1, zc, halfW, baseBreaks, adaTransferRects, crosswalkObbs) {
  const out = baseBreaks ? baseBreaks.map(b => [b[0], b[1]]) : [];
  const step = 0.55;
  let run0 = null;
  for (let lx = x0; lx <= x1 + 0.01; lx += step) {
    const hit = isFeatureBlockedByAda(cx, cz, cY, sY, lx, zc, step * 0.5, halfW, adaTransferRects, crosswalkObbs, 0.35, 0.45);
    if (hit && run0 === null) run0 = lx - step * 0.5;
    if ((!hit || lx + step > x1 + 0.01) && run0 !== null) {
      out.push([Math.max(x0, run0 - 0.15), Math.min(x1, lx + 0.15)]);
      run0 = null;
    }
  }
  return out.length ? out : null;
}

function emitCarParkFeatures(buckets, cx, cz, cY, sY, w, d, g, cl, nearSegs, buildings, throats, interior, extraCorridors, medianBreaks, unionCtx) {
  if (w < 16 || d < 14) return { planterIslands: 0, lightPoles: 0 };
  const adaCrossings = unionCtx?.adaCrossings || null, adaTransferRects = unionCtx?.adaFeatureObbs || unionCtx?.adaTransferRects || null, crosswalkObbs = unionCtx?.crosswalkObbs || null;
  const featureOut = unionCtx?.emittedFeatures || null;
  let planterIslands = 0, lightPoles = 0;
  const mouths = throats.map(th => th.edgePt), rowZs = d >= 15.5 ? [-d * 0.5 + 3.25, d * 0.5 - 3.25] : [0], endX = w * 0.5 - 1.08;
  const perimIslands = [], placed = [];
  for (const zm of rowZs) for (const sgn of [-1, 1]) {
    let ix = sgn * endX;
    if (isFeatureBlockedByAda(cx, cz, cY, sY, ix, zm, 0.80, 2.10, adaTransferRects, crosswalkObbs, 0.35, 0.45)) {
      const shifted = sgn * (w * 0.5 - 0.90);
      if (isFeatureBlockedByAda(cx, cz, cY, sY, shifted, zm, 0.80, 2.10, adaTransferRects, crosswalkObbs, 0.35, 0.45)) continue;
      ix = shifted;
    }
    const wp = toW(cx, cz, cY, sY, ix, zm), e0 = toW(cx, cz, cY, sY, ix, zm - 2.0), e1 = toW(cx, cz, cY, sY, ix, zm + 2.0);
    if (isIslandBlockedByThroat(throats, ix, zm, wp, e0, e1, extraCorridors, adaCrossings) || !clearCars(cl, wp[0], wp[1], 2.0) || !clearCars(cl, e0[0], e0[1], 1.75) || !clearCars(cl, e1[0], e1[1], 1.75)) continue;
    if (pointHitsRoad(nearSegs, wp[0], wp[1], 2.0) || !clearPts(mouths, wp[0], wp[1], 4.2)) continue;
    if (hitsAnyBuilding(buildings, -1, wp[0], wp[1], 3.8) || hitsAnyBuilding(buildings, -1, e0[0], e0[1], 3.2) || hitsAnyBuilding(buildings, -1, e1[0], e1[1], 3.2)) continue;
    emitPlanterIsland(buckets, cx, cz, cY, sY, w, d, g, ix, zm); perimIslands.push([ix, zm]); planterIslands++;
    if (featureOut) featureOut.push({ kind: 'planter', obb: makeLocalObb(cx, cz, cY, sY, ix - 0.80, ix + 0.80, zm - 2.10, zm + 2.10) });
  }
  const tryPole = (lx, lz) => {
    const wp = toW(cx, cz, cY, sY, lx, lz), poleObb = makeLocalObb(cx, cz, cY, sY, lx - 0.45, lx + 0.45, lz - 0.45, lz + 0.45);
    if (isFeatureBlockedByAda(cx, cz, cY, sY, lx, lz, 0.45, 0.45, adaTransferRects, crosswalkObbs, 0.40, 0.55) || obbHitsAny(poleObb, unionCtx?.allStallObbs || null, 0.45)) return false;
    if (isPointInThroat(throats, lx, lz, 1.4) || pointInAdaCrossings(adaCrossings, wp[0], wp[1], 1.0) || isWorldPointInCorridors(extraCorridors, wp[0], wp[1], 1.2) || pointHitsRoad(nearSegs, wp[0], wp[1], 2.0) || hitsAnyBuilding(buildings, -1, wp[0], wp[1], 0.9)) return false;
    if (!clearPts(mouths, wp[0], wp[1], 4.0) || !clearPts(placed, wp[0], wp[1], 4.5)) return false;
    placed.push(wp);
    if (featureOut) featureOut.push({ kind: 'pole', obb: poleObb });
    return true;
  };
  if (interior && interior.bays.length) {
    const bayW = interior.bayX1 - interior.bayX0, cands = bayW >= 24 ? [-bayW * 0.30, 0, bayW * 0.30] : (bayW >= 13 ? [-bayW * 0.28, bayW * 0.28] : [0]);
    for (let bi = 0; bi < interior.bays.length; bi++) {
      const zc = interior.bays[bi], breaks = collectMedianAdaBreaks(cx, cz, cY, sY, interior.bayX0 - 0.14, interior.bayX1 + 0.14, zc, interior.islandW * 0.5, medianBreaks?.get(bi) || null, adaTransferRects, crosswalkObbs);
      const bayPoles = cands.filter(px => (!breaks || breaks.every(b => px < b[0] - 0.95 || px > b[1] + 0.95)) && tryPole(px, zc));
      emitMedianIslandWithBreaks(buckets, cx, cz, cY, sY, w, d, g, interior.bayX0 - 0.14, interior.bayX1 + 0.14, zc, interior.islandW * 0.5, bayPoles, breaks);
      if (featureOut) featureOut.push({ kind: 'planter', obb: makeLocalObb(cx, cz, cY, sY, interior.bayX0 - 0.14, interior.bayX1 + 0.14, zc - interior.islandW * 0.5, zc + interior.islandW * 0.5) });
      planterIslands++;
      for (const px of bayPoles) { emitCarParkLightPole(buckets, cx, cz, cY, sY, w, d, g, px, zc); lightPoles++; }
    }
    return { planterIslands, lightPoles };
  }
  const wantPoles = w >= 24 ? 2 : 1, cands = buildClearPoleCandidates(w, d, perimIslands);
  for (const [px, pz] of cands) { if (lightPoles >= wantPoles) break; if (tryPole(px, pz)) { emitPoleSetbackPad(buckets, cx, cz, cY, sY, w, d, g, px, pz); emitCarParkLightPole(buckets, cx, cz, cY, sY, w, d, g, px, pz); lightPoles++; } }
  return { planterIslands, lightPoles };
}

export function emitCarParkFromPrep(buckets, prep, ty, nearSegs, buildings, roadSampler, reg, unionCtx) {
  const { cl, cx, cz, yaw, cY, sY, w, d, lotId, plans, carParkPlan } = prep;
  const extraCorridors = unionCtx?.allPreCorridors || null;
  const g = emitAsphaltGrid(buckets, cx, cz, cY, sY, w, d, ty, true, plans, extraCorridors, lotId, unionCtx);
  prep.grid = g;
  recordCarParkBound(reg, cx, cz, w, d, yaw, g, lotId);
  const W = [0.92, 0.92, 0.90], { isTwoRow, interior, rowPlans, interiorRows, medianBreaks } = carParkPlan;
  let stalls = 0, adaStalls = 0;
  for (let r = 0; r < rowPlans.length; r++) {
    const rp = rowPlans[r];
    const res = rp.isParallel
      ? emitParallelCurbsideRowAndBuffer(buckets, prep, g, rp, reg, extraCorridors, unionCtx)
      : paintKeptStallRow(buckets, cx, cz, cY, sY, g, w, d, {
        ...rp, addStops: !isTwoRow, yaw: rp.rowYaw, lotId, col: W, prePlan: rp
      }, plans, reg, extraCorridors, ty, unionCtx?.adaTransferRects || null, unionCtx?.emittedPaintBarObbs || null);
    stalls += res.stalls; adaStalls += res.adaStalls;
  }
  const arrowOpts = { exclusions: unionCtx?.arrowExclusions || null, emittedOut: unionCtx?.emittedArrows || null };
  if (interior) {
    for (let r = 0; interiorRows && r < interiorRows.length; r++) {
      const ir = interiorRows[r];
      stalls += paintKeptStallRow(buckets, cx, cz, cY, sY, g, w, d, { ...ir, addStops: true, yaw: ir.rowYaw, lotId, col: W, prePlan: ir }, plans, reg, extraCorridors, ty, unionCtx?.adaTransferRects || null, unionCtx?.emittedPaintBarObbs || null).stalls;
    }
    for (const az of interior.aisles) emitAisleArrows(buckets, cx, cz, cY, sY, g, w, d, az, plans, arrowOpts);
  } else if (isTwoRow) emitAisleArrows(buckets, cx, cz, cY, sY, g, w, d, 0, plans, arrowOpts);
  const apron = emitPlannedAprons(buckets, cx, cz, cY, sY, w, d, g, plans, ty, nearSegs, roadSampler, reg.drivewayCorridors, unionCtx?.otherBounds, lotId, true, unionCtx);
  const feat = emitCarParkFeatures(buckets, cx, cz, cY, sY, w, d, g, cl, nearSegs, buildings, plans, interior, extraCorridors, medianBreaks, unionCtx);
  if (!unionCtx?.deferPassages) emitInteriorCentralPassages(buckets, prep, g, ty, unionCtx?.allPreps || null, roadSampler, unionCtx);
  return { stalls, adaStalls, entranceApron: apron, planterIslands: feat.planterIslands, lightPoles: feat.lightPoles };
}
