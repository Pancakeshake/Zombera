import { describe, it, expect } from 'vitest';
import {
  APRON_INWARD_SWEEP,
  APRON_SWEEP_PAD,
  buildApronSweptCorridor,
  stallHitsCorridorWorld,
  isStallBlockedBySweptPaths,
  isWorldBoxBlockedBySweptPaths,
  collectLotApronCorridors,
  computeLotEdgeJoin,
  isApronGeometryAcceptable,
  emitCurbCornerFillet,
  filterSegsWithRoadDeck,
  isPointInAnyBound,
  emitTaperedCurbSegment,
  emitApronJoinFillets,
  emitClippedPerimeterSide,
  projectRoadEdgeFull,
  detectCurvedMouth
} from '../sut/unity-realistic-lots-apron-math.js';

function makeBuckets() {
  const b = () => ({ pos: [], norm: [], col: [], uv: [], idx: [] });
  return { concrete: b(), retaining: b(), asphalt: b() };
}

function expectArrClose(actual, expected, digits = 3) {
  expect(actual.length).toBe(expected.length);
  for (let i = 0; i < expected.length; i++) expect(actual[i]).toBeCloseTo(expected[i], digits);
}

describe('apron-math: swept corridors, rotated oblique OBBs, and stall blocking', () => {
  it('builds swept corridors and tests oblique rotated OBB separation on all 4 SAT axes', () => {
    const thEdge = { edgePt: [10, 4], s0x: 99, s0z: 99, endCx: 14, endCz: 4, ux: 0.6, uz: 0.8, apronHalfW: 2.5 };
    const cor1 = buildApronSweptCorridor(thEdge);
    expect(cor1).toEqual({
      x0: 10.3, z0: 4.4,
      x1: 10 - 0.6 * APRON_INWARD_SWEEP, z1: 4 - 0.8 * APRON_INWARD_SWEEP,
      halfW: 2.5 + APRON_SWEEP_PAD
    });

    const cor2 = buildApronSweptCorridor({ s0x: 5, s0z: 2, ux: 0.8, uz: -0.6 }, 6, 1);
    expect(cor2.x0).toBeCloseTo(5.4, 5);
    expect(cor2.z0).toBeCloseTo(1.7, 5);
    expect(cor2.x1).toBeCloseTo(0.2, 5);
    expect(cor2.z1).toBeCloseTo(5.6, 5);
    expect(cor2.halfW).toBeCloseTo(3.6, 5);

    // Rotated lot (cY=0.8, sY=0.6) with stall sx=5, stallW=2 (ah0=1), sz=[-1..3] (zm=1, ah1=2)
    // World stall center: acx = 2 + 5*0.8 + 1*0.6 = 6.6, acz = 3 - 5*0.6 + 1*0.8 = 0.8
    // Stall axes: a0=(0.8,-0.6), a1=(0.6,0.8)
    // Oblique corridor along (0.6, 0.8) centered at (6.6, 0.8), len=6 (bh0=3), halfW=1.2 (bh1=1.2)
    // Corridor normal b1=(-0.8, 0.6) -> aligned with -a0!
    // Separating distance along b1=(-0.8,0.6) is ah0 + bh1 = 1.0 + 1.2 = 2.2!
    // Separating distance along b0=(0.6,0.8) is ah1 + bh0 = 2.0 + 3.0 = 5.0!
    const cY = 0.8, sY = 0.6;
    const makeOblCap = (mx, mz, halfLen = 3, hw = 1.2) => ({
      x0: mx - 0.6 * halfLen, z0: mz - 0.8 * halfLen,
      x1: mx + 0.6 * halfLen, z1: mz + 0.8 * halfLen,
      halfW: hw
    });
    // Shift along b1=(-0.8,0.6) by 2.15 (HIT) vs 2.25 (MISS)
    expect(stallHitsCorridorWorld(2, 3, cY, sY, 5, 2, -1, 3, makeOblCap(6.6 - 0.8 * 2.15, 0.8 + 0.6 * 2.15))).toBe(true);
    expect(stallHitsCorridorWorld(2, 3, cY, sY, 5, 2, -1, 3, makeOblCap(6.6 - 0.8 * 2.25, 0.8 + 0.6 * 2.25))).toBe(false);
    // extraPad=0.2 turns 2.25 into HIT (2.25 <= 2.4)!
    expect(stallHitsCorridorWorld(2, 3, cY, sY, 5, 2, -1, 3, makeOblCap(6.6 - 0.8 * 2.25, 0.8 + 0.6 * 2.25), 0.2)).toBe(true);
    // Shift along b0=(0.6,0.8) by 4.95 (HIT) vs 5.05 (MISS)
    expect(stallHitsCorridorWorld(2, 3, cY, sY, 5, 2, -1, 3, makeOblCap(6.6 + 0.6 * 4.95, 0.8 + 0.8 * 4.95))).toBe(true);
    expect(stallHitsCorridorWorld(2, 3, cY, sY, 5, 2, -1, 3, makeOblCap(6.6 + 0.6 * 5.05, 0.8 + 0.8 * 5.05))).toBe(false);

    // Non-orthogonal oblique corridor (ux=0, uz=1) tests cross-axis projection (a0 vs b0/b1)!
    // Along X: rA = 1*0.8 + 2*0.6 = 2.0, rB = 1.0 -> sep at dx = 3.0
    expect(stallHitsCorridorWorld(2, 3, cY, sY, 5, 2, -1, 3, { x0: 9.55, z0: -1, x1: 9.55, z1: 3, halfW: 1.0 })).toBe(true);
    expect(stallHitsCorridorWorld(2, 3, cY, sY, 5, 2, -1, 3, { x0: 9.65, z0: -1, x1: 9.65, z1: 3, halfW: 1.0 })).toBe(false);

    // Zero-length corridor fallback: default halfW=2.6, b0=(1,0), b1=(0,1), bh0=0, bh1=2.6
    // On stall axis a0=(0.8,-0.6): sep along Z at dz=4.267; on b0=(1,0): rA=2.0, rB=0 -> sep along X at dx=2.0!
    expect(stallHitsCorridorWorld(2, 3, cY, sY, 5, 2, -1, 3, { x0: 6.6, z0: 5.0, x1: 6.6, z1: 5.0 })).toBe(true);
    expect(stallHitsCorridorWorld(2, 3, cY, sY, 5, 2, -1, 3, { x0: 6.6, z0: 5.1, x1: 6.6, z1: 5.1 })).toBe(false);
    expect(stallHitsCorridorWorld(2, 3, cY, sY, 5, 2, -1, 3, { x0: 8.55, z0: 0.8, x1: 8.55, z1: 0.8 })).toBe(true);
    expect(stallHitsCorridorWorld(2, 3, cY, sY, 5, 2, -1, 3, { x0: 8.65, z0: 0.8, x1: 8.65, z1: 0.8 })).toBe(false);

    // isStallBlockedBySweptPaths + extraCorridors default halfW branches (isSwept default 4.0 vs non-swept default 2.6+pad)
    const th = { edgePt: [10, 0], s0x: 10, s0z: 0, endCx: 15, endCz: 0, ux: 1, uz: 0 };
    expect(isStallBlockedBySweptPaths([th], [], 0, 0, 1, 0, 13, 2, -1, 1)).toBe(true);
    expect(isWorldBoxBlockedBySweptPaths([th], [], 0, 0, 1, 0, 3, 5, -1, 1)).toBe(true);
    expect(isWorldBoxBlockedBySweptPaths([th], [], 0, 0, 1, 0, 3, 5, 10, 12)).toBe(false);
    // extraCorridor swept default halfW=4.0 (stall z=[4.9..6.9] -> center 5.9, ah1=1 -> 5.9-1=4.9 > 4.0 MISS; z=[3.9..5.9] -> HIT!)
    const swDef = { x0: 0, z0: 0, x1: 10, z1: 0, isApron: true, isSwept: true };
    expect(isStallBlockedBySweptPaths([], [swDef], 0, 0, 1, 0, 5, 2, 3.9, 5.9)).toBe(true);
    expect(isStallBlockedBySweptPaths([], [swDef], 0, 0, 1, 0, 5, 2, 4.1, 6.1)).toBe(false);
    // extraCorridor non-swept default apronHalfW=2.6 + APRON_SWEEP_PAD(1.4) = 4.0 vs explicit apronHalfW=1.0 -> 2.4
    const nsExp = { x0: 0, z0: 0, x1: 10, z1: 0, isApron: true, isSwept: false, apronHalfW: 1.0 };
    expect(isStallBlockedBySweptPaths([], [nsExp], 0, 0, 1, 0, 5, 2, 2.3, 4.3)).toBe(true);
    expect(isStallBlockedBySweptPaths([], [nsExp], 0, 0, 1, 0, 5, 2, 2.5, 4.5)).toBe(false);
    const nsDef = { x0: 0, z0: 0, x1: 10, z1: 0, isApron: true, isSwept: false };
    expect(isStallBlockedBySweptPaths([], [nsDef], 0, 0, 1, 0, 5, 2, 3.9, 5.9)).toBe(true);
    expect(isStallBlockedBySweptPaths([], [nsDef], 0, 0, 1, 0, 5, 2, 4.1, 6.1)).toBe(false);

    const extras = [];
    collectLotApronCorridors([th], extras, 'lot-A');
    expect(extras[0]).toMatchObject({ x0: 10, z0: 0, x1: 15, z1: 0, isApron: true, apronHalfW: undefined, lotId: 'lot-A' });
    expect(extras[0].halfW).toBeCloseTo(3.15, 5);
    expect(extras[1]).toMatchObject({ isApron: true, isSwept: true, lotId: 'lot-A', halfW: 2.6 + APRON_SWEEP_PAD });
  });
});

describe('apron-math: computeLotEdgeJoin, acceptability, filterSegs, and bounds', () => {
  it('computes exact rotated Z-side and X-side edge joins with oblique aprons', () => {
    // Rotated lot (cY=0.8, sY=0.6) Z-side (sideKey=1, w=20, d=16, lx=1, lz=8, ox=0, oz=1)
    // owx=0.6, owz=0.8; ux=0.28, uz=0.96 -> uDotOut = 0.28*0.6 + 0.96*0.8 = 0.936
    // uLocX = 0.28*0.8 - 0.96*0.6 = -0.352, uLocZ = 0.28*0.6 + 0.96*0.8 = 0.936
    // nx=-0.96, nz=0.28 -> nLocX = -0.96*0.8 - 0.28*0.6 = -0.936, nLocZ = -0.96*0.6 + 0.28*0.8 = -0.352
    // rawTL (sign=-1): rOx=1+2.808=3.808, rOz=8+1.056=9.056 -> 3.808 + (-1.056/0.936)*(-0.352) = 4.205128
    // rawTR (sign=+1): rOx=1-2.808=-1.808, rOz=8-1.056=6.944 -> -1.808 + (1.056/0.936)*(-0.352) = -2.205128
    const cY = 0.8, sY = 0.6;
    const jz = computeLotEdgeJoin(10, 20, cY, sY, 20, 16, 1, 1, 8, 0, 1, 0.28, 0.96, -0.96, 0.28, 3.0);
    expect(jz.sideHalf).toBe(10);
    expect(jz.lotJoinTL).toBeCloseTo(4.2051, 3);
    expect(jz.lotJoinTR).toBeCloseTo(-2.2051, 3);
    expect(jz.cornerClear).toBeCloseTo(10 - 4.2051, 3);
    expect(jz.edgeTMin).toBeCloseTo(-2.2051, 3);
    expect(jz.edgeTMax).toBeCloseTo(4.2051, 3);
    expectArrClose(jz.lotEdgeOut, [0.6, 0.8], 4);
    expectArrClose(jz.lotJoinL, [10 + 4.2051 * 0.8 + 8 * 0.6, 20 - 4.2051 * 0.6 + 8 * 0.8], 3);
    expectArrClose(jz.lotTuckL, [10 + 4.2051 * 0.8 + 7.5 * 0.6, 20 - 4.2051 * 0.6 + 7.5 * 0.8], 3);
    expectArrClose(jz.lotJoinR, [10 - 2.2051 * 0.8 + 8 * 0.6, 20 + 2.2051 * 0.6 + 8 * 0.8], 3);
    expectArrClose(jz.lotTuckR, [10 - 2.2051 * 0.8 + 7.5 * 0.6, 20 + 2.2051 * 0.6 + 7.5 * 0.8], 3);

    // Rotated X-side (sideKey=2, w=12, d=10 -> sideHalf=5.0 < 5.2 -> lim=4.85) with shallow angle clamping uDotOut to 0.28!
    // ox=1, oz=0 -> owx=0.8, owz=-0.6; ux=-0.6, uz=-0.8 -> ux*owx+uz*owz = 0 -> uDotOut clamped to 0.28!
    // Let's use ux=0.1, uz=0.995 -> ux*owx+uz*owz = 0.08 - 0.597 < 0.28 -> clamped to 0.28!
    const jx = computeLotEdgeJoin(5, -4, cY, sY, 12, 10, 2, 6, 1, 1, 0, 0.6, -0.8, 0.8, 0.6, 2.0);
    // ow=(0.8,-0.6), u=(0.6,-0.8) -> uDotOut = 0.48 + 0.48 = 0.96
    // uLocX = 0.6*0.8 - (-0.8)*0.6 = 0.96, uLocZ = 0.6*0.6 + (-0.8)*0.8 = -0.28
    // nLocX = 0.8*0.8 - 0.6*0.6 = 0.28, nLocZ = 0.8*0.6 + 0.6*0.8 = 0.96
    // rawTL (sign=-1): rOx=6-0.56=5.44, rOz=1-1.92=-0.92 -> -0.92 + (0.56/0.96)*(-0.28) = -1.0833
    // rawTR (sign=+1): rOx=6+0.56=6.56, rOz=1+1.92=2.92 -> 2.92 + (-0.56/0.96)*(-0.28) = 3.0833
    expect(jx.sideHalf).toBe(5);
    expect(jx.lotJoinTL).toBeCloseTo(-1.0833, 3);
    expect(jx.lotJoinTR).toBeCloseTo(3.0833, 3);
    expectArrClose(jx.lotEdgeOut, [0.8, -0.6], 4);
    expectArrClose(jx.lotJoinL, [5 + 6 * 0.8 - 1.0833 * 0.6, -4 - 6 * 0.6 - 1.0833 * 0.8], 3);
    expectArrClose(jx.lotTuckL, [5 + 5.5 * 0.8 - 1.0833 * 0.6, -4 - 5.5 * 0.6 - 1.0833 * 0.8], 3);

    // SideKey=-1 (Z-side lim clamp: sideHalf=5.2 -> 5.2-0.5=4.7 vs sideHalf=5.19 -> 5.19-0.15=5.04) and uDotOut clamp (0.28)
    const jWideLim = computeLotEdgeJoin(0, 0, 1, 0, 10.4, 8, -1, 0, -4, 0, -1, 0, -1, 1, 0, 6.0);
    expect(jWideLim.lotJoinTR).toBeCloseTo(4.7, 4);
    const jNarrowLim = computeLotEdgeJoin(0, 0, 1, 0, 10.38, 8, -1, 0, -4, 0, -1, 0, -1, 1, 0, 6.0);
    expect(jNarrowLim.lotJoinTR).toBeCloseTo(5.04, 4);
    const jShallow = computeLotEdgeJoin(0, 0, 1, 0, 20, 20, 1, 0, 10, 0, 1, 0.98, 0.199, -0.199, 0.98, 1.0);
    // uDotOut = max(0.28, 0.199) = 0.28 -> rawTR = -0.199 + (-0.98 / 0.28) * 0.98 = -3.629
    expect(jShallow.lotJoinTR).toBeCloseTo(-3.629, 2);
  });

  it('validates every cosine, oblique dot product, and cornerClear tier of isApronGeometryAcceptable', () => {
    const ok = { sideHalf: 8, cornerClear: 2.2 };
    expect(isApronGeometryAcceptable(ok, 0.6, 0.8, 0.6, 0.8, -0.6, -0.8, true)).toBe(true);
    expect(isApronGeometryAcceptable(null, 0, 1, 0, 1, 0, -1, true)).toBe(true);

    const a65 = Math.acos(0.65), a60 = Math.acos(0.60);
    expect(isApronGeometryAcceptable(ok, Math.sin(a65), Math.cos(a65), 0, 1, 0, -1, true)).toBe(false);
    expect(isApronGeometryAcceptable(ok, Math.sin(a65), Math.cos(a65), 0, 1, -Math.sin(a65), -Math.cos(a65), false)).toBe(true);
    expect(isApronGeometryAcceptable(ok, Math.sin(a60), Math.cos(a60), 0, 1, -Math.sin(a60), -Math.cos(a60), false)).toBe(false);

    expect(isApronGeometryAcceptable(ok, 0, 1, 0, 1, Math.sin(a65), -Math.cos(a65), true)).toBe(false);
    expect(isApronGeometryAcceptable(ok, 0, 1, 0, 1, Math.sin(a65), -Math.cos(a65), false)).toBe(true);

    expect(isApronGeometryAcceptable(ok, 0.5, 0.866, 0, 1, -0.9165, -0.40, true)).toBe(false);
    expect(isApronGeometryAcceptable(ok, 0.5, 0.866, 0, 1, -0.9165, -0.40, false)).toBe(true);
    expect(isApronGeometryAcceptable(ok, 0.5, 0.866, 0, 1, -0.9539, -0.30, false)).toBe(false);

    expect(isApronGeometryAcceptable({ sideHalf: 5.19, cornerClear: -5 }, 0, 1, 0, 1, 0, -1, true)).toBe(true);
    expect(isApronGeometryAcceptable({ sideHalf: 5.2, cornerClear: 0.84 }, 0, 1, 0, 1, 0, -1, true)).toBe(false);
    expect(isApronGeometryAcceptable({ sideHalf: 5.2, cornerClear: 0.85 }, 0, 1, 0, 1, 0, -1, true)).toBe(true);
    expect(isApronGeometryAcceptable({ sideHalf: 6.49, cornerClear: 0.34 }, 0, 1, 0, 1, 0, -1, false)).toBe(false);
    expect(isApronGeometryAcceptable({ sideHalf: 6.49, cornerClear: 0.35 }, 0, 1, 0, 1, 0, -1, false)).toBe(true);
    expect(isApronGeometryAcceptable({ sideHalf: 6.5, cornerClear: 1.39 }, 0, 1, 0, 1, 0, -1, false)).toBe(false);
    expect(isApronGeometryAcceptable({ sideHalf: 6.5, cornerClear: 1.40 }, 0, 1, 0, 1, 0, -1, false)).toBe(true);
    expect(isApronGeometryAcceptable({ sideHalf: 6.5, cornerClear: 2.19 }, 0, 1, 0, 1, 0, -1, true)).toBe(false);
  });

  it('filters segments with roadSampler and tests rotated isPointInAnyBound on all 4 OBB faces', () => {
    const segs = [0, 2, 10, 6, 3.0, 40, 10, 50, 14, 1.0];
    expect(filterSegsWithRoadDeck(segs, null)).toBe(segs);
    expect(filterSegsWithRoadDeck([1, 2, 3, 4], { hasDeckMesh: true })).toEqual([1, 2, 3, 4]);
    const called = [];
    const mockSampler = {
      hasDeckMesh: true,
      hasDeckNear(mx, mz, r) { called.push([mx, mz, r]); return mx < 20; }
    };
    expect(filterSegsWithRoadDeck(segs, mockSampler)).toEqual([0, 2, 10, 6, 3.0]);
    expect(called).toEqual([[5, 4, 3.9], [45, 12, 2.6]]);

    // Rotated bound at (10, 5) with yaw=atan2(0.6,0.8) -> c=0.8, s=0.6, halfW=4, halfD=2, pad=0.5 -> limW=4.5, limD=2.5
    // Local coords: lx = dx*0.8 - dz*0.6, lz = dx*0.6 + dz*0.8
    // World offset from local (lx, lz): dx = lx*0.8 + lz*0.6, dz = -lx*0.6 + lz*0.8
    const b = [{ lotId: 'L1', cx: 10, cz: 5, halfW: 4, halfD: 2, yaw: Math.atan2(0.6, 0.8) }];
    const pt = (lx, lz) => [10 + lx * 0.8 + lz * 0.6, 5 - lx * 0.6 + lz * 0.8];
    expect(isPointInAnyBound(b, ...pt(4.49, 2.49))).toBe(true);
    expect(isPointInAnyBound(b, ...pt(-4.49, -2.49))).toBe(true);
    expect(isPointInAnyBound(b, ...pt(4.51, 0))).toBe(false);
    expect(isPointInAnyBound(b, ...pt(-4.51, 0))).toBe(false);
    expect(isPointInAnyBound(b, ...pt(0, 2.51))).toBe(false);
    expect(isPointInAnyBound(b, ...pt(0, -2.51))).toBe(false);
    expect(isPointInAnyBound(b, ...pt(0, 0), 0.5, 'L1')).toBe(false);
  });
});

describe('apron-math: exact curb fillets, tapered curbs, join fillets, and 3D clipped perimeter', () => {
  it('emits exact oblique curb corner fillets, diagonal tapered curbs, and oblique join fillets', () => {
    // Oblique lotIn=[0.8, 0.6], aprIn=[-0.6, 0.8]: mx=0.2, mz=1.4, mLen=sqrt(2)
    // pO=[2, 10.12, 3], p1=[2.224, 10.12, 3.168], p2=[1.832, 10.12, 3.224], pM=[2+0.2/sqrt2*0.28, 10.12, 3+1.4/sqrt2*0.28]
    // cy = (0.168)*(-0.168) - (0.224)*(0.224) = -0.0784 < 0 -> a=p2, b=p1!
    const bNeg = makeBuckets();
    emitCurbCornerFillet(bNeg, [2, 10, 3], 10, 0.12, [0.8, 0.6], [-0.6, 0.8]);
    const bPos = makeBuckets();
    emitCurbCornerFillet(bPos, [2, 10, 3], 10, 0.12, [-0.6, 0.8], [0.8, 0.6]);
    expect(bNeg.concrete.pos.length).toBe(54);
    expectArrClose(bNeg.concrete.pos, bPos.concrete.pos, 5);
    // Verify exact first quad vertices: pO, a(=p2), pM, b(=p1) and yBot=9.96 in side quads
    const pM_x = 2 + (0.2 / Math.SQRT2) * 0.28, pM_z = 3 + (1.4 / Math.SQRT2) * 0.28;
    expectArrClose(bNeg.concrete.pos.slice(0, 9), [2, 10.12, 3, 1.832, 10.12, 3.224, pM_x, 10.12, pM_z], 4);
    expectArrClose(bNeg.concrete.pos.slice(15, 18), [2.224, 10.12, 3.168], 4);
    expect(Math.min(...bNeg.concrete.pos.filter((_, i) => i % 3 === 1))).toBeCloseTo(9.96, 4);

    // Early exits: curbH<=0.02, mLen<0.05
    const bSkip = makeBuckets();
    emitCurbCornerFillet(bSkip, [0, 10, 0], 10, 0.02, [1, 0], [0, 1]);
    emitCurbCornerFillet(bSkip, [0, 10, 0], 10, 0.12, [1, 0], [-0.99, 0.02]); // mLen=0.022 < 0.05
    expect(bSkip.concrete.pos.length).toBe(0);

    // Diagonal tapered curb [1,10,2] -> [4,11,6]: tx=3, tz=4, len=5, inv=0.056, ix=0.224, iz=-0.168
    const bCaps = makeBuckets();
    emitTaperedCurbSegment(bCaps, [1, 10, 2], [4, 11, 6], 0.10, 0.08, true, true);
    expect(bCaps.concrete.pos.length).toBe(90);
    // Quad 0: oA=[1,10.1,2], oC=[4,11.08,6], iC=[4.224,11.08,5.832], iA=[1.224,10.1,1.832]
    expectArrClose(bCaps.concrete.pos.slice(0, 18), [
      1, 10.1, 2, 4, 11.08, 6, 4.224, 11.08, 5.832,
      1, 10.1, 2, 4.224, 11.08, 5.832, 1.224, 10.1, 1.832
    ], 4);
    // Cap boundaries: hA=0.025 (no cap) vs 0.026 (cap), hC=0.025 (no cap) vs 0.026 (cap)
    const bNoCaps = makeBuckets();
    emitTaperedCurbSegment(bNoCaps, [0, 10, 0], [3, 10, 4], 0.025, 0.025, true, true);
    expect(bNoCaps.concrete.pos.length).toBe(54);
    const bLowA = makeBuckets();
    emitTaperedCurbSegment(bLowA, [0, 10, 0], [3, 10, 4], 0.015, 0.03, true, true);
    expect(bLowA.concrete.pos.length).toBe(72); // only capC emitted!
    // Outer face drop at A is 0.03 (9.97) and at C is 0.12 (9.88)
    expect(bLowA.concrete.pos[22]).toBeCloseTo(9.97, 4);
    expect(bLowA.concrete.pos[25]).toBeCloseTo(9.88, 4);

    // Oblique emitApronJoinFillets verifying BOTH sides, exact yBase-0.012, exact normals, and length/blocked gates
    const bBoth = makeBuckets();
    emitApronJoinFillets(
      bBoth,
      { pL: [-2, 10, 1], pR: [2, 10.5, 1] },
      { pL: [1, 10, 5], pR: [5, 10.5, 5] }, // rdx=3, rdz=4 (rLen=5 -> [0.8,-0.6]); ldx=-3, ldz=-4 (lLen=5 -> [-0.8,0.6])
      [0.6, 0.8], true, true, () => false
    );
    expect(bBoth.concrete.pos.length).toBe(108); // 54 (R) + 54 (L)!
    expect(bBoth.concrete.pos[1]).toBeCloseTo(10.5 - 0.012 + 0.11, 4); // R yTop!
    expect(bBoth.concrete.pos[55]).toBeCloseTo(10.0 - 0.012 + 0.11, 4); // L yTop!
    // Check R blocked vs L too short (<= 0.04)
    const bFilt = makeBuckets();
    emitApronJoinFillets(
      bFilt,
      { pL: [-2, 10, 1], pR: [2, 10, 1] },
      { pL: [-2, 10, 1.039], pR: [2, 10, 5] },
      [0, 1], true, true, (x) => x > 0
    );
    expect(bFilt.concrete.pos.length).toBe(0);
  });

  it('clips 3D perimeter sides with exact cut heights, minKeep tiers, joined ends, grid cuts, and reversed dir', () => {
    // Curved 3D pts spanning s=[0..20] with varying X, Y, Z!
    const pts = [[0, 10, 0], [5, 10.4, 1], [10, 11.0, 2], [15, 11.8, 3], [20, 12.8, 4]];
    const throats = [
      null,
      { sideKey: 2, joinCurbL: true, lotJoinTL: 6.0 },
      { sideKey: 1, joinCurbL: true, lotJoinTL: 6.0, joinCurbR: true, lotJoinTR: 12.0 }
    ];

    // 1. Joined end tolerance (6.07 joined, 6.09 NOT joined), single-drop minKeep=0.65, double-drop minKeep=0.85, joined minKeep=0.18
    const bFwd = makeBuckets();
    emitClippedPerimeterSide(
      bFwd, pts, 1, 0, 20, true, throats, [],
      () => ({ spans: [[0, 6.07], [7.0, 7.84], [9.0, 9.86], [12.0, 12.19], [14.0, 18.0]], breakMarks: [18.0] })
    );
    const cxs = bFwd.concrete.pos.filter((_, i) => i % 3 === 0);
    // [0..6.07] kept (joined at 6.07 -> interior grid cut at 5.0!)
    expect(cxs.some(x => Math.abs(x - 5.0) < 0.02)).toBe(true);
    // [7.0..7.84] len=0.84 < 0.85 double-drop -> SKIPPED concrete, but retaining emitted!
    expect(cxs.some(x => x > 6.9 && x < 7.9)).toBe(false);
    // [9.0..9.86] len=0.86 >= 0.85 double-drop -> KEPT!
    expect(cxs.some(x => Math.abs(x - 9.0) < 0.02)).toBe(true);
    // [12.0..12.19] len=0.19 >= 0.18 joined at 12.0 -> KEPT!
    expect(cxs.some(x => Math.abs(x - 12.0) < 0.02)).toBe(true);
    // [14.0..18.0]: dropA at 14 (+0.85=14.85), interior grid cut at 15.0, breakC at 18 (-0.36=17.64)!
    expect(cxs.some(x => Math.abs(x - 14.85) < 0.02)).toBe(true);
    expect(cxs.some(x => Math.abs(x - 15.0) < 0.02)).toBe(true);
    expect(cxs.some(x => Math.abs(x - 17.64) < 0.02)).toBe(true);

    // 2. Single-drop minKeep=0.65: span [0..0.64] skipped, [0..0.66] kept; span [19.36..20] skipped, [19.34..20] kept!
    const bSingle = makeBuckets();
    emitClippedPerimeterSide(bSingle, pts, 1, 0, 20, true, [], [], () => [[0, 0.64], [19.36, 20]]);
    expect(bSingle.concrete.pos.length).toBe(0);
    const bSingleOk = makeBuckets();
    emitClippedPerimeterSide(bSingleOk, pts, 1, 0, 20, true, [], [], () => [[0, 0.66]]);
    expect(bSingleOk.concrete.pos.length).toBeGreaterThan(0);

    // 3. Reversed dir (s0=20, s1=0) verifies reversed cut sorting & exact 3D interpolation + ramp height hAt(s)!
    const bRev = makeBuckets();
    emitClippedPerimeterSide(bRev, pts, 1, 20, 0, true, [], [], () => [[4, 10]]);
    // cuts in descending order: 10, 9.15, 5, 4.85, 4 -> first concrete quad starts at s=10 (x=10, y=11+0.014=11.014, z=2)!
    expect(bRev.concrete.pos[0]).toBeCloseTo(10.0, 3);
    expect(bRev.concrete.pos[1]).toBeCloseTo(11.014, 3);
    expect(bRev.concrete.pos[2]).toBeCloseTo(2.0, 3);
    // Second endpoint of first segment is s=9.15 (full curb height 0.014+0.096=0.110 above sampleP(9.15).y!)
    // sampleP(9.15): u = (9.15-20)/(-20)*4 = 2.17 -> idx=2, t=0.17 -> pts[2..3] = [10..15, 11.0..11.8, 2..3] -> y = 11.136 -> top = 11.246!
    expect(bRev.concrete.pos[3]).toBeCloseTo(10.85, 3);
    expect(bRev.concrete.pos[4]).toBeCloseTo(11.246, 3);
    // Retaining wall drops exactly 0.75 below pA.y (= 11.0 - 0.75 = 10.25)!
    expect(bRev.retaining.pos[4]).toBeCloseTo(10.25, 3);
  });
});

describe('apron-math: oblique projectRoadEdgeFull, findAlignedRoadSeg, and detectCurvedMouth', () => {
  it('verifies oblique projection, aligned switch, unaligned push/stay/minD, and bow vs angle curved mouths', () => {
    // Oblique reversed road (12,16)->(-12,-16) (tangent (-0.6,-0.8), desired rtx=0.6, rtz=0.8, rnx=-0.8, rnz=0.6)
    const oblRev = [12, 16, -12, -16, 2.0]; // hw=2.0 < 2.4 -> clamped to baseHw=2.4!
    const pObl = projectRoadEdgeFull([-4, 3], oblRev, -0.8, 0.6, 0.6, 0.8, 0.5, null);
    expect(pObl.ltx).toBeCloseTo(0.6, 4);
    expect(pObl.ltz).toBeCloseTo(0.8, 4);
    expect(pObl.lnx).toBeCloseTo(-0.8, 4);
    expect(pObl.lnz).toBeCloseTo(0.6, 4);
    expect(pObl.carHw).toBeCloseTo(2.4, 4);
    expect(pObl.x).toBeCloseTo(-0.8 * 2.9, 4);
    expect(pObl.z).toBeCloseTo(0.6 * 2.9, 4);

    // Sampler callback receives exact (rx, rz, lnx, lnz, ltx, ltz, baseHw)
    const args = [];
    const sampler = { findEdgeOffset: (...a) => { args.push(a); return 4.1; } };
    const pSamp = projectRoadEdgeFull([-4, 3], oblRev, -0.8, 0.6, 0.6, 0.8, 0.5, sampler);
    expect(pSamp.carHw).toBeCloseTo(4.1, 4);
    expectArrClose(args[0], [0, 0, -0.8, 0.6, 0.6, 0.8, 2.4], 4);

    // Unaligned nearest road (cross street along (-0.8, 0.6)) WITH aligned road nearby: switches!
    const crossAndAligned = [-16, 12, 16, -12, 3.0, -12, -16, 12, 16, 3.5];
    const pSwitch = projectRoadEdgeFull([-3.2, 2.4], crossAndAligned, -0.8, 0.6, 0.6, 0.8, 0, null);
    expect(pSwitch.ltx).toBeCloseTo(0.6, 4);
    expect(pSwitch.ltz).toBeCloseTo(0.8, 4);
    expect(pSwitch.x).toBeCloseTo(-0.8 * 3.5, 4);

    // Unaligned ONLY on BOTH sides of cross road (verifies lnxU/lnzU flip AND non-flip, plus negative perpOff clamped to 0!)
    const crossObl = [-8, 6, 8, -6, 3.0]; // tangent (0.8,-0.6), normal (0.6,0.8)
    // basePt on positive normal side (1.2, 1.6) -> dist=2.0 < minD=3.5 -> pushed to (2.1, 2.8)!
    const pPushPos = projectRoadEdgeFull([1.2, 1.6], crossObl, -0.8, 0.6, 0.6, 0.8, 0.5, null);
    expect(pPushPos.lnx).toBeCloseTo(0.6, 4);
    expect(pPushPos.lnz).toBeCloseTo(0.8, 4);
    expect(pPushPos.x).toBeCloseTo(2.1, 4);
    expect(pPushPos.z).toBeCloseTo(2.8, 4);
    // basePt on negative normal side (-1.2, -1.6) with negative perpOff=-2 -> minD = 3.0 + max(0,-2) = 3.0 -> pushed to (-1.8, -2.4)!
    const pPushNeg = projectRoadEdgeFull([-1.2, -1.6], crossObl, -0.8, 0.6, 0.6, 0.8, -2.0, null);
    expect(pPushNeg.lnx).toBeCloseTo(-0.6, 4);
    expect(pPushNeg.lnz).toBeCloseTo(-0.8, 4);
    expect(pPushNeg.x).toBeCloseTo(-1.8, 4);
    expect(pPushNeg.z).toBeCloseTo(-2.4, 4);
    // Unaligned stay (dist >= minD) and centerline (dist === 0 < 1e-4)
    const pStay = projectRoadEdgeFull([3.6, 4.8], crossObl, -0.8, 0.6, 0.6, 0.8, 0.5, null);
    expect(pStay.x).toBeCloseTo(3.6, 4);
    expect(pStay.z).toBeCloseTo(4.8, 4);
    const pCenter = projectRoadEdgeFull([0, 0], crossObl, -0.8, 0.6, 0.6, 0.8, 0.5, null);
    expect(pCenter.x).toBeCloseTo(0, 4);

    // No road nearby -> exact fallback
    expect(projectRoadEdgeFull([100, 100], oblRev, -0.8, 0.6, 0.6, 0.8, 0, null))
      .toEqual({ x: 100, z: 100, rx: 100, rz: 100, lnx: -0.8, lnz: 0.6, ltx: 0.6, ltz: 0.8, carHw: 3.5 });

    // Oblique detectCurvedMouth: straight=false; bow on pL only (0.056 true vs 0.054 false); bow on pR only (0.056 true); angle-only (> 0.0018 vs < 0.0018)!
    const straightObl = [-12, -16, 12, 16, 3.5];
    expect(detectCurvedMouth(-2.8, 2.1, -0.8, 0.6, 0.6, 0.8, 4, straightObl, null)).toBe(false);

    // Step pL only by 0.06 along normal (-0.8, 0.6) -> bow=0.06 > 0.055 -> true; 0.05 -> false!
    const stepL = (d) => [-12 - 0.8 * d, -16 + 0.6 * d, -1.2 - 0.8 * d, -1.6 + 0.6 * d, 3.5, -1.2, -1.6, 12, 16, 3.5];
    expect(detectCurvedMouth(-2.8, 2.1, -0.8, 0.6, 0.6, 0.8, 4, stepL(0.06), null)).toBe(true);
    expect(detectCurvedMouth(-2.8, 2.1, -0.8, 0.6, 0.6, 0.8, 4, stepL(0.05), null)).toBe(false);

    // Step pR only by 0.06 along normal (-0.8, 0.6) -> bow=0.06 > 0.055 -> true!
    const stepR = (d) => [-12, -16, 1.2, 1.6, 3.5, 1.2 - 0.8 * d, 1.6 + 0.6 * d, 12 - 0.8 * d, 16 + 0.6 * d, 3.5];
    expect(detectCurvedMouth(-2.8, 2.1, -0.8, 0.6, 0.6, 0.8, 4, stepR(0.06), null)).toBe(true);

    // Pure angle bend where bow <= 0.055 (probeHw=0.5, angle=4 deg -> 1-cos=0.00244 > 0.0018, bow~0.035 <= 0.055)!
    const ang = 4 * Math.PI / 180;
    const t2x = 0.6 * Math.cos(ang) - 0.8 * Math.sin(ang);
    const t2z = 0.6 * Math.sin(ang) + 0.8 * Math.cos(ang);
    const pureAngle = [-12, -16, 0, 0, 3.5, 0, 0, t2x * 20, t2z * 20, 3.5];
    expect(detectCurvedMouth(-2.8, 2.1, -0.8, 0.6, 0.6, 0.8, 0.5, pureAngle, null)).toBe(true);
    // Tiny angle 3 deg (1-cos=0.00137 < 0.0018, bow~0.026 <= 0.055) -> false!
    const angSm = 3 * Math.PI / 180;
    const s2x = 0.6 * Math.cos(angSm) - 0.8 * Math.sin(angSm);
    const s2z = 0.6 * Math.sin(angSm) + 0.8 * Math.cos(angSm);
    const tinyAngle = [-12, -16, 0, 0, 3.5, 0, 0, s2x * 20, s2z * 20, 3.5];
    expect(detectCurvedMouth(-2.8, 2.1, -0.8, 0.6, 0.6, 0.8, 0.5, tinyAngle, null)).toBe(false);
  });

  it('kills precision survivors on tapered inner/cap quads, join fillets, perimeter cut counts, and flipped normal', () => {
    // 1. Exact inner face (c[1]-0.04, a[1]-0.04) and capA/capC (a[1]-dropA, c[1]-dropC) vertices on diagonal tapered curb
    const bCaps = makeBuckets();
    emitTaperedCurbSegment(bCaps, [1, 10, 2], [4, 11, 6], 0.10, 0.08, true, true);
    // Quad 2 (inner face, floats 36..53): iC=[4.224,11.08,5.832], [4.224,10.96,5.832], [1.224,9.96,1.832], iA=[1.224,10.10,1.832]
    expectArrClose(bCaps.concrete.pos.slice(36, 54), [
      4.224, 11.08, 5.832, 4.224, 10.96, 5.832, 1.224, 9.96, 1.832,
      4.224, 11.08, 5.832, 1.224, 9.96, 1.832, 1.224, 10.10, 1.832
    ], 3);
    // Quad 3 (capA, floats 54..71): dropA=0.12 -> yBot=9.88
    expectArrClose(bCaps.concrete.pos.slice(54, 72), [
      1.224, 10.10, 1.832, 1.224, 9.88, 1.832, 1.0, 9.88, 2.0,
      1.224, 10.10, 1.832, 1.0, 9.88, 2.0, 1.0, 10.10, 2.0
    ], 3);
    // Quad 4 (capC, floats 72..89): dropC=0.12 -> yBot=10.88
    expectArrClose(bCaps.concrete.pos.slice(72, 90), [
      4.0, 11.08, 6.0, 4.0, 10.88, 6.0, 4.224, 10.88, 5.832,
      4.0, 11.08, 6.0, 4.224, 10.88, 5.832, 4.224, 11.08, 5.832
    ], 3);

    // 2. emitCurbCornerFillet with asymmetric non-orthogonal vectors verifies exact cy formula
    const bAsym = makeBuckets();
    emitCurbCornerFillet(bAsym, [5, 2, 7], 2, 0.10, [1.0, 0.2], [0.3, 1.0]);
    const bAsymSwap = makeBuckets();
    emitCurbCornerFillet(bAsymSwap, [5, 2, 7], 2, 0.10, [0.3, 1.0], [1.0, 0.2]);
    // cy = (0.2*0.28)*(0.3*0.28) - (1.0*0.28)*(1.0*0.28) < 0 -> a=p2=[5.084, 2.1, 7.28], b=p1=[5.28, 2.1, 7.056]
    expectArrClose(bAsym.concrete.pos.slice(3, 6), [5.084, 2.1, 7.28], 3);
    expectArrClose(bAsym.concrete.pos.slice(15, 18), [5.28, 2.1, 7.056], 3);
    expectArrClose(bAsym.concrete.pos, bAsymSwap.concrete.pos, 4);

    // 3. emitApronJoinFillets: exact joinR-only, joinL-only, exact rLen/lLen=0.04 skip, and exact vertex coords verifying lotIn sign
    const bR = makeBuckets();
    emitApronJoinFillets(bR, { pL: [-2, 10, 1], pR: [2, 10, 1] }, { pL: [1, 10, 5], pR: [5, 10, 5] }, [0.6, 0.8], false, true, () => false);
    expect(bR.concrete.pos.length).toBe(54);
    // lotIn=[-0.6,-0.8], aprIn=[0.8,-0.6] -> p1=[2-0.168, y, 1-0.224]=[1.832, y, 0.776], p2=[2.224, y, 0.832]
    // cy = (-0.224)*(0.224) - (-0.168)*(-0.168) < 0 -> a=p2, b=p1
    expectArrClose(bR.concrete.pos.slice(3, 6), [2.224, 10.098, 0.832], 3);
    expectArrClose(bR.concrete.pos.slice(15, 18), [1.832, 10.098, 0.776], 3);
    const bL = makeBuckets();
    emitApronJoinFillets(bL, { pL: [-2, 10, 1], pR: [2, 10, 1] }, { pL: [1, 10, 5], pR: [5, 10, 5] }, [0.6, 0.8], true, false, () => false);
    expect(bL.concrete.pos.length).toBe(54);
    const bShortR = makeBuckets();
    emitApronJoinFillets(bShortR, { pL: [-2, 10, 0], pR: [2, 10, 0] }, { pL: [-2, 10, 0.04], pR: [2, 10, 0.04] }, [0, 1], true, true, () => false);
    expect(bShortR.concrete.pos.length).toBe(0);

    // 4. emitClippedPerimeterSide: exact quad counts on s0=-10..10 (hi+lo=0 vs hi-lo=20!), dropA/dropC boundaries, ramp suppression on short span, and <0.03 dedup!
    const symPts = [[-10, 10, 0], [-5, 10, 0], [0, 10, 0], [5, 10, 0], [10, 10, 0]];
    // Span [-10..10] full with no drops -> cuts = [-10, -5, 0, 5, 10] -> exactly 4 segments = 72 retaining floats!
    const bFull = makeBuckets();
    emitClippedPerimeterSide(bFull, symPts, 1, -10, 10, true, [], [], () => [[-10, 10]]);
    expect(bFull.retaining.pos.length).toBe(72);
    expect(bFull.concrete.pos.length).toBe(4 * 54);
    // Span [-9.95..9.95] (exact sa===lo+0.05, sb===hi-0.05 -> dropA=false, dropC=false -> still 4 segments, no ramp cuts!)
    const bNoDrop = makeBuckets();
    emitClippedPerimeterSide(bNoDrop, symPts, 1, -10, 10, true, [], [], () => [[-9.95, 9.95]]);
    expect(bNoDrop.retaining.pos.length).toBe(72);
    // Short double-drop span [1.0..1.86]: sa+0.85=1.85 NOT < 1.82 (1.86-0.04) and sb-0.85=1.01 NOT > 1.04 -> NO ramp cuts -> exactly 1 segment (18 retaining floats)!
    const bNoRamp = makeBuckets();
    emitClippedPerimeterSide(bNoRamp, symPts, 1, -10, 10, true, [], [], () => [[1.0, 1.86]]);
    expect(bNoRamp.retaining.pos.length).toBe(18);
    // Ramp cut colliding within 0.025m of grid cut at x=5.0: span [4.13..9.95] -> dropA ramp at 4.98, grid at 5.0 (diff=0.02 < 0.03 skipped!) -> 2 segments = 36 retaining floats!
    const bCloseCut = makeBuckets();
    emitClippedPerimeterSide(bCloseCut, symPts, 1, -10, 10, true, [], [], () => [[4.13, 9.95]]);
    expect(bCloseCut.retaining.pos.length).toBe(36);
    // Non-finite lotJoinTL & joinCurbL=false ignored (span [0..0.30] NOT joined -> skipped concrete!)
    const bBadJoin = makeBuckets();
    emitClippedPerimeterSide(
      bBadJoin, symPts, 1, -10, 10, true,
      [{ sideKey: 1, joinCurbL: false, lotJoinTL: 0 }, { sideKey: 1, joinCurbL: true, lotJoinTL: NaN }, { sideKey: 1, joinCurbR: true, lotJoinTR: 0.08 }],
      [], () => [[0, 0.30]]
    );
    expect(bBadJoin.concrete.pos.length).toBe(0);

    // 5. projectRoadEdgeFull flipped desired normal (lnx*rnx + lnz*rnz < 0 -> kills L483!) + degenerate/unaligned segs in findAlignedRoadSeg (L453!)
    const oblRoad = [-12, -16, 12, 16, 3.0]; // ltx=0.6, ltz=0.8 -> raw lnx=-0.8, lnz=0.6; desired rnx=+0.8, rnz=-0.6 flips it!
    const pFlip = projectRoadEdgeFull([4, -3], oblRoad, 0.8, -0.6, 0.6, 0.8, 0.5, null);
    expect(pFlip.lnx).toBeCloseTo(0.8, 4);
    expect(pFlip.lnz).toBeCloseTo(-0.6, 4);
    expect(pFlip.x).toBeCloseTo(0.8 * 3.5, 4);
    expect(pFlip.z).toBeCloseTo(-0.6 * 3.5, 4);

    // findAlignedRoadSeg skips zero-length segment and dot=0.64 segment, picks dot=0.66 segment!
    const mixedSegs = [
      -20, 0, 20, 0, 3.0,            // nearest cross road (unaligned with rtx=0,rtz=1)
      0, 0, 0, 0, 3.0,               // degenerate l2=0 skipped
      0, -10, 7.68, 0, 3.0,          // dot with (0,1) = 10/12.6 = 0.79? Make dx=7.7, dz=6.4 -> len=10.01, dot=0.639 < 0.65 skipped!
      2, 0, 2 + 7.7, 6.4, 3.0,       // dot=0.639 < 0.65 skipped!
      6, -10, 6, 10, 4.0             // aligned at x=6 -> selected!
    ];
    const pMixed = projectRoadEdgeFull([2.2, 0.1], mixedSegs.slice(0, 10).concat([2, 0, 9.7, 6.4, 3.0, 6, -10, 6, 10, 4.0]), 1, 0, 0, 1, 0, null);
    expect(pMixed.rx).toBeCloseTo(6, 3);
    expect(pMixed.carHw).toBeCloseTo(4.0, 3);

    // 6. Throat-only stall blocking boundary (tests th.apronHalfW + APRON_SWEEP_PAD on L312 specifically!)
    const thOnly = { edgePt: [0, 0], s0x: 20, s0z: 0, endCx: 30, endCz: 0, ux: 1, uz: 0, apronHalfW: 2.0 };
    // Throat halfW = 2.0 + 1.4 = 3.4; stall at x=25, width=2, z=[4.35..6.35] (center 5.35, ah1=1 -> minZ=4.35 > 3.4 MISS); z=[2.35..4.35] (minZ=2.35 <= 3.4 HIT!)
    expect(isStallBlockedBySweptPaths([thOnly], [], 0, 0, 1, 0, 25, 2, 2.35, 4.35)).toBe(true);
    expect(isStallBlockedBySweptPaths([thOnly], [], 0, 0, 1, 0, 25, 2, 4.45, 6.45)).toBe(false);

    // 7. Round-6 exact precision kills: bL exact vertices (L401), retaining pC[1]-0.75 (L442), non-zero r.x/r.z unaligned (L470),
    //    findAlignedRoadSeg 2-candidate dist tie-break (L455), oblique tangent/normal dot (L481/483), and probeHw*rtx vs / (L490/492)!
    // bL: pL=[-2,10,1], lotIn=[-0.6,-0.8], ldx=-3, ldz=-4 -> aprIn=[-0.8, 0.6], p1=[-2.168, 10.098, 0.776], p2=[-2.224, 10.098, 1.168]
    expectArrClose(bL.concrete.pos.slice(3, 6), [-2.168, 10.098, 0.776], 3);
    expectArrClose(bL.concrete.pos.slice(15, 18), [-2.224, 10.098, 1.168], 3);
    // Retaining pC[1]-0.75 on sloped pts
    const bSlope = makeBuckets();
    emitClippedPerimeterSide(bSlope, [[0, 10, 0], [5, 11, 0], [10, 12, 0], [15, 13, 0], [20, 14, 0]], 1, 0, 20, false, [], [], () => [[0, 5]]);
    expect(bSlope.retaining.pos[7]).toBeCloseTo(11 - 0.75, 3);
    // Exact lotJoinTL boundary 0.08 (not < 0.08 -> not joined -> short span [0.08..0.30] skipped!)
    const bExact08 = makeBuckets();
    emitClippedPerimeterSide(bExact08, symPts, 1, -10, 10, true, [{ sideKey: 1, joinCurbL: true, lotJoinTL: 0 }], [], () => [[0.08, 0.30]]);
    expect(bExact08.concrete.pos.length).toBe(0);
    // Unaligned road at non-zero center (10, 8) kills basePt[0] + r.x and / lnxU on L470!
    const crossOff = [2, 14, 18, 2, 3.0]; // center (10,8), tangent (0.8,-0.6), normal (0.6,0.8)
    const pOffPos = projectRoadEdgeFull([11.2, 9.6], crossOff, -0.8, 0.6, 0.6, 0.8, 0.5, null);
    expect(pOffPos.x).toBeCloseTo(12.1, 3);
    expect(pOffPos.z).toBeCloseTo(10.8, 3);
    const pOffNeg = projectRoadEdgeFull([8.8, 6.4], crossOff, -0.8, 0.6, 0.6, 0.8, 0.5, null);
    expect(pOffNeg.x).toBeCloseTo(7.9, 3);
    expect(pOffNeg.z).toBeCloseTo(5.2, 3);
    // findAlignedRoadSeg picks closer of 2 aligned roads around non-zero (10, 8) (L455)
    const twoAligned = [0, 8, 20, 8, 3.0, 13, 0, 13, 16, 3.2, 10, 12, 10, 24, 4.1]; // dist 3 vs 4
    expect(projectRoadEdgeFull([10, 8.1], twoAligned, 1, 0, 0, 1, 0, null).carHw).toBeCloseTo(3.2, 3);
    // Oblique tangent/normal non-collinear dot (rtx=-0.28, rtz=0.96 vs ltx=0.8, ltz=0.6 -> dot=+0.352 > 0, while / flips!)
    const seg86 = [-8, -6, 8, 6, 3.0];
    const pNonCol = projectRoadEdgeFull([0, 4], seg86, -0.96, -0.28, 0.28, 0.96, 0, null);
    expect(pNonCol.ltx).toBeCloseTo(0.8, 3);
    expect(pNonCol.lnx).toBeCloseTo(-0.6, 3);
    // detectCurvedMouth bend placed at s=+2.0 only caught when probeHw*rtx (4*0.6=2.4) > 2.0 (kills rtx/probeHw on L490/492!)
    const farBendR = [-12, -16, 1.2, 1.6, 3.5, 1.2, 1.6, 1.2 + 20 * 0.5, 1.6 + 20 * 0.866, 3.5];
    expect(detectCurvedMouth(-2.8, 2.1, -0.8, 0.6, 0.6, 0.8, 4, farBendR, null)).toBe(true);
    const farBendL = [-1.2 - 20 * 0.5, -1.6 - 20 * 0.866, -1.2, -1.6, 3.5, -1.2, -1.6, 12, 16, 3.5];
    expect(detectCurvedMouth(-2.8, 2.1, -0.8, 0.6, 0.6, 0.8, 4, farBendL, null)).toBe(true);

    // Horizontal road bend at x=+/-2.0 with probeHw=4 (rtx=1, rtz=0): kills rtx/probeHw on L490 & L492!
    const hBendR = [-20, 0, 2, 0, 3.5, 2, 0, 22, 2.5, 3.5];
    expect(detectCurvedMouth(0, 3.5, 0, 1, 1, 0, 4, hBendR, null)).toBe(true);
    const hBendL = [-22, 2.5, -2, 0, 3.5, -2, 0, 20, 0, 3.5];
    expect(detectCurvedMouth(0, 3.5, 0, 1, 1, 0, 4, hBendL, null)).toBe(true);

    // Kills L483 lnx/rnx + lnz*rnz < 0: ltx=0.6,ltz=0.8 -> lnx=-0.8,lnz=0.6; rnx=0.5,rnz=0.866 -> dot=+0.12 > 0, while -0.8/0.5+0.52=-1.08 < 0!
    const pDivNorm = projectRoadEdgeFull([0, 0], [-12, -16, 12, 16, 3.0], 0.5, 0.866, 0.6, 0.8, 0, null);
    expect(pDivNorm.lnx).toBeCloseTo(-0.8, 3);
    expect(pDivNorm.lnz).toBeCloseTo(0.6, 3);

    // Kill all 5 NoCoverage defaults: collectLotApronCorridors default lotId='', emitTaperedCurbSegment default caps=false, emitClippedPerimeterSide empty clipFn {}!
    const defOut = [];
    collectLotApronCorridors([{ s0x: 0, s0z: 0, endCx: 5, endCz: 0, ux: 1, uz: 0 }], defOut);
    expect(defOut[0].lotId).toBe('');
    const bDefCaps = makeBuckets();
    emitTaperedCurbSegment(bDefCaps, [0, 10, 0], [4, 10, 0], 0.10, 0.08);
    expect(bDefCaps.concrete.pos.length).toBe(54);
    const bEmptyClip = makeBuckets();
    emitClippedPerimeterSide(bEmptyClip, symPts, 1, -10, 10, true, [], [], () => ({}));
    expect(bEmptyClip.retaining.pos.length).toBe(0);
    const bNoBreaks = makeBuckets();
    emitClippedPerimeterSide(bNoBreaks, symPts, 1, -10, 10, true, [], [], () => ({ spans: [[-5, 5]] }));
    expect(bNoBreaks.retaining.pos.length).toBeGreaterThan(0);
  });
});
