import { describe, it, expect, vi } from 'vitest';
import { pruneDanglingFenceSlots } from '../sut/fence-termination.js';

function segSlot(idx, x0, z0, x1, z1, extra = {}) {
  return {
    idx,
    slot: {
      x: (x0 + x1) * 0.5,
      y: extra.y ?? 10,
      z: (z0 + z1) * 0.5,
      x0, z0, x1, z1,
      step: Math.hypot(x1 - x0, z1 - z0),
      pitch: extra.pitch ?? 0
    }
  };
}

function makeFenceMesh(slots, overrides = {}) {
  return {
    isFence: true,
    isCliff: false,
    _activeSlots: slots,
    mesh: { instanceMatrix: { needsUpdate: false } },
    ...overrides
  };
}

describe('fence-termination: filtering, chains, building anchors, and oblique paired gates', () => {
  it('ignores non-fence/cliff/tiny slots and joins collinear forward & reversed chains', () => {
    expect(pruneDanglingFenceSlots([
      makeFenceMesh([], { isFence: false }),
      makeFenceMesh([segSlot(0, 0, 0, 5, 0)], { isCliff: true }),
      makeFenceMesh([segSlot(0, 0, 0, 0.19, 0)])
    ])).toEqual({ total: 0, pruned: 0, trimmed: 0 });

    // 3-segment diagonal chain (ux=0.8, uz=0.6) with middle reversed: 8m + 8m + 6m = 22m (>20m -> kept!)
    const revChain = makeFenceMesh([
      segSlot(0, 0, 0, 6.4, 4.8),
      segSlot(1, 12.8, 9.6, 6.4, 4.8),
      segSlot(2, 12.8, 9.6, 17.6, 13.2)
    ]);
    // Isolated 20.0m chain (<= 20m -> culled!)
    const culled20 = makeFenceMesh([
      segSlot(0, 0, 50, 10, 50),
      segSlot(1, 20, 50, 10, 50)
    ]);
    const res = pruneDanglingFenceSlots([revChain, culled20], { hideInst: () => {}, composePoly: () => {} });
    expect(res).toEqual({ total: 5, pruned: 2, trimmed: 0 });
    expect(revChain._prunedSet.size).toBe(0);
    expect(culled20._prunedSet.size).toBe(2);
    expect(culled20.mesh.instanceMatrix.needsUpdate).toBe(true);
  });

  it('anchors via building forward probe (+1.4m, pad=2.2) and oblique paired gates with exact min/max/lat bounds', () => {
    // Diagonal fence (ux=0.8, uz=0.6) from (0,0) to (3.2, 2.4) (len=4m).
    // End 0 outward dir ox=-0.8, oz=-0.6 -> forward probe at (-1.12, -0.84) with pad=2.2 hits building center (-2.4, -1.8) (dist=1.6 <= 2.2)!
    // End 1 outward dir ox=0.8, oz=0.6 -> forward probe at (4.32, 3.24) hits building center (5.6, 4.2) (dist=1.6 <= 2.2)!
    const probeKeep = makeFenceMesh([segSlot(0, 0, 0, 3.2, 2.4)]);
    const shortStub = makeFenceMesh([segSlot(0, 0, 20, 5.5, 20)]); // exact 5.5 <= 5.5 (1 bldg + 1 loose) -> culled
    const longBldg = makeFenceMesh([segSlot(0, 0, 40, 5.6, 40)]);  // 5.6 > 5.5 -> kept

    const ctx = {
      isInsideBuilding(x, z, pad) {
        if (Math.hypot(x + 2.4, z + 1.8) <= pad || Math.hypot(x - 5.6, z - 4.2) <= pad) return true;
        if (Math.abs(z - 20) < 0.5 && Math.abs(x) <= pad) return true;
        if (Math.abs(z - 40) < 0.5 && Math.abs(x) <= pad) return true;
        return false;
      }
    };
    const r = pruneDanglingFenceSlots([probeKeep, shortStub, longBldg], ctx);
    expect(probeKeep._prunedSet.size).toBe(0);
    expect(shortStub._prunedSet.has(0)).toBe(true);
    expect(longBldg._prunedSet.size).toBe(0);
    expect(r.pruned).toBe(1);

    // Oblique paired gates (ux=0.8, uz=0.6): gap along=4.0 -> midpoint checked by driveway/stair/frontGate/building(<=4.6)
    const drvL = makeFenceMesh([segSlot(0, 0, 0, 3.2, 2.4)]);
    const drvR = makeFenceMesh([segSlot(0, 6.4, 4.8, 9.6, 7.2)]); // along=4.0, mid=(4.8, 3.6)
    const stL = makeFenceMesh([segSlot(0, 0, 20, 4, 20)]);
    const stR = makeFenceMesh([segSlot(0, 5.4, 20, 9.4, 20)]); // along=1.4 >= 1.35 -> kept
    const fgL = makeFenceMesh([segSlot(0, 0, 40, 4, 40)]);
    const fgR = makeFenceMesh([segSlot(0, 11.7, 40, 15.7, 40)]); // along=7.7 <= 7.8 -> kept
    const blL = makeFenceMesh([segSlot(0, 0, 60, 4, 60)]);
    const blR = makeFenceMesh([segSlot(0, 8.6, 60, 12.6, 60)]); // along=4.6 <= 4.6 -> kept
    const blTooWideL = makeFenceMesh([segSlot(0, 0, 80, 4, 80)]);
    const blTooWideR = makeFenceMesh([segSlot(0, 8.7, 80, 12.7, 80)]); // along=4.7 > 4.6 -> culled!
    const badLatL = makeFenceMesh([segSlot(0, 0, 100, 4, 100)]);
    const badLatR = makeFenceMesh([segSlot(0, 7, 101.4, 11, 101.4)]); // lat=1.4 > 1.35 -> culled!
    const tooCloseL = makeFenceMesh([segSlot(0, 0, 120, 4, 120)]);
    const tooCloseR = makeFenceMesh([segSlot(0, 5.3, 120, 15.3, 120)]); // near=1.3 < 1.35, far=11.3 > 7.8 -> culled!
    const tooFarL = makeFenceMesh([segSlot(0, 0, 140, 4, 140)]);
    const tooFarR = makeFenceMesh([segSlot(0, 11.9, 140, 15.9, 140)]); // along=7.9 > 7.8 -> culled!

    const gateCtx = {
      isInsideBuilding: (x, z, pad) =>
        (Math.hypot(x, z) <= pad || Math.hypot(x - 9.6, z - 7.2) <= pad) ||
        (Math.abs(z - 20) < 1 && (Math.abs(x) <= pad || Math.abs(x - 9.4) <= pad)) ||
        (Math.abs(z - 40) < 1 && (Math.abs(x) <= pad || Math.abs(x - 15.7) <= pad)) ||
        (Math.abs(z - 60) < 1 && (Math.abs(x) <= pad || Math.abs(x - 12.6) <= pad || (Math.abs(x - 6.3) < 1 && pad >= 9))) ||
        (Math.abs(z - 80) < 1 && (Math.abs(x) <= pad || Math.abs(x - 12.7) <= pad || (Math.abs(x - 6.35) < 1 && pad >= 9))) ||
        (Math.abs(z - 100) < 2 && (Math.abs(x) <= pad || Math.abs(x - 11) <= pad)) ||
        (Math.abs(z - 120) < 1 && (Math.abs(x) <= pad || Math.abs(x - 15.3) <= pad)) ||
        (Math.abs(z - 140) < 1 && (Math.abs(x) <= pad || Math.abs(x - 15.9) <= pad)),
      inDriveway: (mx, mz) => Math.hypot(mx - 4.8, mz - 3.6) < 0.2 || Math.abs(mz - 100.7) < 1 || Math.abs(mz - 120) < 1 || Math.abs(mz - 140) < 1,
      inEntryStair: (mx, mz) => Math.abs(mz - 20) < 0.5 && Math.abs(mx - 4.7) < 0.2,
      isFrontGate: (mx, mz) => Math.abs(mz - 40) < 0.5 && Math.abs(mx - 7.85) < 0.2
    };
    pruneDanglingFenceSlots([drvL, drvR, stL, stR, fgL, fgR, blL, blR, blTooWideL, blTooWideR, badLatL, badLatR, tooCloseL, tooCloseR, tooFarL, tooFarR], gateCtx);
    expect(drvL._prunedSet.size).toBe(0);
    expect(stL._prunedSet.size).toBe(0);
    expect(fgL._prunedSet.size).toBe(0);
    expect(blL._prunedSet.size).toBe(0);
    expect(blTooWideL._prunedSet.has(0)).toBe(true);
    expect(badLatL._prunedSet.has(0)).toBe(true);
    expect(tooCloseL._prunedSet.has(0)).toBe(true);
    expect(tooFarL._prunedSet.has(0)).toBe(true);
  });
});

describe('fence-termination: spurs, planter stubs, and floating L-stubs (both orientations & 3-way T guard)', () => {
  it('culls spurs on both aKind/bKind orientations and planter stubs on epA/epB boundaries', () => {
    const spine = makeFenceMesh([segSlot(0, 0, -10, 0, 25), segSlot(1, 0, 25, 0, 60)]);
    const spur115 = makeFenceMesh([segSlot(0, 0, 0, 11.5, 0)]);       // aKind=corner, bKind=loose, 11.5 <= 11.5 -> culled
    const spurRev = makeFenceMesh([segSlot(0, 15.5, 15, 0, 15)]);     // aKind=loose, bKind=corner, 15.5 <= 15.5 near road -> culled
    const spurRoadTooLong = makeFenceMesh([segSlot(0, 15.6, 30, 0, 30)]); // 15.6 > 15.5 near road -> kept!
    const spurBackKeep = makeFenceMesh([segSlot(0, 0, 45, 11.6, 45)]);    // 11.6 > 11.5 not near road -> kept!

    const planter2Culled = makeFenceMesh([segSlot(0, 60, 0, 86, 0)]);     // loose-loose 26.0 <= 26 -> culled (epB in planter)
    const planter2Kept = makeFenceMesh([segSlot(0, 60, 20, 86.1, 20)]);   // loose-loose 26.1 > 26 -> kept!
    const planter1A = makeFenceMesh([segSlot(0, 72.5, 40, 60, 40)]);      // aKind=loose in planter, bKind=bldg, 12.5 <= 12.5 -> culled!
    const planter1Keep = makeFenceMesh([segSlot(0, 60, 60, 72.6, 60)]);   // 12.6 > 12.5 -> kept!

    const ctx = {
      isInsideBuilding: (x, z, pad) =>
        (Math.abs(x) < 1 && (Math.abs(z + 10) <= pad || Math.abs(z - 60) <= pad)) ||
        (Math.abs(x - 60) <= pad && (Math.abs(z - 40) < 1 || Math.abs(z - 60) < 1)),
      isNearRoad: (x, z, r) => (Math.abs(z - 15) < 1 || Math.abs(z - 30) < 1) && r >= 13.5,
      inPlanter: (x, z) =>
        (Math.abs(x - 86) < 0.2 && Math.abs(z) < 1) ||
        (Math.abs(x - 86.1) < 0.2 && Math.abs(z - 20) < 1) ||
        (Math.abs(x - 72.5) < 0.2 && Math.abs(z - 40) < 1) ||
        (Math.abs(x - 72.6) < 0.2 && Math.abs(z - 60) < 1)
    };
    pruneDanglingFenceSlots([spine, spur115, spurRev, spurRoadTooLong, spurBackKeep, planter2Culled, planter2Kept, planter1A, planter1Keep], ctx);
    expect(spine._prunedSet.size).toBe(0);
    expect(spur115._prunedSet.has(0)).toBe(true);
    expect(spurRev._prunedSet.has(0)).toBe(true);
    expect(spurRoadTooLong._prunedSet.size).toBe(0);
    expect(spurBackKeep._prunedSet.size).toBe(0);
    expect(planter2Culled._prunedSet.has(0)).toBe(true);
    expect(planter2Kept._prunedSet.size).toBe(0);
    expect(planter1A._prunedSet.has(0)).toBe(true);
    expect(planter1Keep._prunedSet.size).toBe(0);
  });

  it('prunes floating L-stubs in both end orientations, respects 20m/34m limits, and preserves 3-way junctions', () => {
    // 1. Floating L-stub exact sum 34.0m (17+17), corner at end 0 on both -> CULLED!
    const lEqA = makeFenceMesh([segSlot(0, 0, 0, 17, 0)]);
    const lEqB = makeFenceMesh([segSlot(0, 0, 0, 0, 17)]);
    // 2. Floating L-stub with corner at END 1 on both (14+20 = 34.0m) -> CULLED!
    const lRevA = makeFenceMesh([segSlot(0, 64, 0, 50, 0)]);
    const lRevB = makeFenceMesh([segSlot(0, 50, 20, 50, 0)]);
    // 3. Sum 34.1m (17 + 17.1) -> KEPT!
    const lSumOverA = makeFenceMesh([segSlot(0, 100, 0, 117, 0)]);
    const lSumOverB = makeFenceMesh([segSlot(0, 100, 0, 100, 17.1)]);
    // 4. Leg B > 20m (12 + 20.1 = 32.1 <= 34, but leg B > 20) -> KEPT!
    const lLegBA = makeFenceMesh([segSlot(0, 150, 0, 162, 0)]);
    const lLegBB = makeFenceMesh([segSlot(0, 150, 0, 150, 20.1)]);
    // 5. 3 chains meeting at one vertex (match >= 0 && match !== ci -> returns -1) -> ALL 3 KEPT!
    const triA = makeFenceMesh([segSlot(0, 200, 0, 214, 0)]);
    const triB = makeFenceMesh([segSlot(0, 200, 0, 200, 14)]);
    const triC = makeFenceMesh([segSlot(0, 200, 0, 190, -10)]); // 3rd non-collinear chain at (200,0)!

    const res = pruneDanglingFenceSlots([lEqA, lEqB, lRevA, lRevB, lSumOverA, lSumOverB, lLegBA, lLegBB, triA, triB, triC], {});
    expect(res.pruned).toBe(4);
    expect(lEqA._prunedSet.has(0)).toBe(true);
    expect(lEqB._prunedSet.has(0)).toBe(true);
    expect(lRevA._prunedSet.has(0)).toBe(true);
    expect(lRevB._prunedSet.has(0)).toBe(true);
    expect(lSumOverA._prunedSet.size).toBe(0);
    expect(lSumOverB._prunedSet.size).toBe(0);
    expect(lLegBA._prunedSet.size).toBe(0);
    expect(lLegBB._prunedSet.size).toBe(0);
    expect(triA._prunedSet.size).toBe(0);
    expect(triB._prunedSet.size).toBe(0);
    expect(triC._prunedSet.size).toBe(0);
  });
});

describe('fence-termination: rotated yardFenceZones OBBs and oblique/near-miss T-junction overhang trims', () => {
  it('clips diagonal fences against rotated yardFenceZones OBBs with exact coordinates and mid-cut longer-side retention', () => {
    // Diagonal fence (ux=0.8, uz=0.6) from (0,0) to (16,12) (len=20m)
    // Rotated OBB aligned with fence (cos=0.8, sin=-0.6 so local X along fence (0.8,0.6), local Z along (-0.6,0.8))!
    // Wait: segObbHitInterval uses ox=dx*c - dz*s, oz=dx*s + dz*c -> for vx=ux*c-uz*s=1, c=0.8, s=-0.6!
    // Center at t=14 -> (11.2, 8.4), halfW=1.85 (+pad 0.15 = 2.0) -> hits t=[12..16]!
    // Left kept [0..12] (12m) >= Right kept [16..20] (4m) -> trims keepHi to 12.0 -> end at (9.6, 7.2)!
    const diagKeepLeft = makeFenceMesh([segSlot(0, 0, 0, 16, 12, { y: 10, pitch: Math.atan(0.1) })]);
    // Same diagonal fence with OBB at t=5 -> (4, 3), halfW=1.85 (+pad=2.0) -> hits t=[3..7]!
    // Left kept [0..3] (3m) < Right kept [7..20] (13m) -> trims keepLo to 7.0 -> start at (5.6, 4.2)!
    const diagKeepRight = makeFenceMesh([segSlot(0, 0, 40, 16, 52)]);
    // Axis-parallel inside OBB (full wipe: hit[0]<=0.2 && hit[1]>=len-0.2 -> pruned!)
    const fullWipe = makeFenceMesh([segSlot(0, 0, 80, 4, 80)]);
    // Axis-parallel outside OBB laterally (|oz| > halfD + pad -> untouched!)
    const missParallel = makeFenceMesh([segSlot(0, 0, 100, 10, 100)]);
    // Remaining stub < MIN_TRIM_STUB (0.55) -> pruned!
    const tinyRem = makeFenceMesh([segSlot(0, 0, 120, 6, 120)]);

    const zones = [
      null,
      { cx: 11.2, cz: 8.4, cos: 0.8, sin: -0.6, halfW: 1.85, halfD: 1.0 },
      { cx: 4.0, cz: 43.0, cos: 0.8, sin: -0.6, halfW: 1.85, halfD: 1.0 },
      { cx: 2.0, cz: 80.0, cos: 1, sin: 0, halfW: 3.0, halfD: 1.0 },
      { cx: 5.0, cz: 102.0, cos: 1, sin: 0, halfW: 3.0, halfD: 1.0 }, // lat dist 2.0 > 1.15 -> miss
      { cx: 3.3, cz: 120.0, cos: 1, sin: 0, halfW: 2.7, halfD: 1.0 }  // hits [0.45..6.15] -> left 0.45 < 0.55 -> pruned!
    ];
    const ctx = {
      yardFenceZones: zones,
      isInsideBuilding: (x, z, pad) =>
        (Math.hypot(x, z) <= pad || Math.hypot(x - 9.6, z - 7.2) <= pad) ||
        (Math.hypot(x - 5.6, z - 44.2) <= pad || Math.hypot(x - 16, z - 52) <= pad) ||
        (Math.abs(z - 100) < 1 && (Math.abs(x) <= pad || Math.abs(x - 10) <= pad))
    };
    const r = pruneDanglingFenceSlots([diagKeepLeft, diagKeepRight, fullWipe, missParallel, tinyRem], ctx);
    expect(r.pruned).toBe(2);
    expect(r.trimmed).toBe(2);
    expect(fullWipe._prunedSet.has(0)).toBe(true);
    expect(tinyRem._prunedSet.has(0)).toBe(true);
    expect(missParallel._prunedSet.size).toBe(0);
    expect(missParallel._activeSlots[0].slot.step).toBeCloseTo(10, 3);
    // Exact trimmed geometry + sloped Y on diagKeepLeft: t=[0..12], shift=(0+12)/2 - 10 = -4 -> ny = 10 - 0.4 = 9.6!
    const sL = diagKeepLeft._activeSlots[0].slot;
    expect(sL.x0).toBeCloseTo(0, 3);
    expect(sL.z0).toBeCloseTo(0, 3);
    expect(sL.x1).toBeCloseTo(9.6, 3);
    expect(sL.z1).toBeCloseTo(7.2, 3);
    expect(sL.x).toBeCloseTo(4.8, 3);
    expect(sL.z).toBeCloseTo(3.6, 3);
    expect(sL.y).toBeCloseTo(9.6, 3);
    expect(sL.step).toBeCloseTo(12.0, 3);
    // Exact trimmed start on diagKeepRight: t=[7..20] -> (5.6, 44.2) to (16, 52)
    const sR = diagKeepRight._activeSlots[0].slot;
    expect(sR.x0).toBeCloseTo(5.6, 3);
    expect(sR.z0).toBeCloseTo(44.2, 3);
    expect(sR.step).toBeCloseTo(13.0, 3);
  });

  it('trims oblique & non-intersecting near-miss T-junction overhangs, planter/road overhang tiers, and short-kept fallback', () => {
    // 1. Diagonal crossing chain (ux=0.8, uz=0.6) from (0,0) to (20,15) (len=25m) with reversed middle segment
    // Non-intersecting perpendicular fence ending 0.8m short of t=6 (4.8, 3.6) -> tests checkOtherPt in closestPointOnSeg!
    // And crossing perpendicular fence at t=18 (14.4, 10.8) -> tests exact intersection branch!
    const nearMissCross = makeFenceMesh([segSlot(0, 4.8 + 0.6 * 0.8, 3.6 - 0.8 * 0.8, 4.8 + 0.6 * 12, 3.6 - 0.8 * 12)]);
    const hitCross = makeFenceMesh([segSlot(0, 14.4 - 0.6 * 8, 10.8 + 0.8 * 8, 14.4 + 0.6 * 8, 10.8 - 0.8 * 8)]);
    const diagMain = makeFenceMesh([
      segSlot(0, 0, 0, 3.2, 2.4),                     // [0..4] -> pruned
      segSlot(1, 11.2, 8.4, 3.2, 2.4, { y: 10, pitch: Math.atan(0.1) }), // reversed [4..14] -> trimmed to [6..14]
      segSlot(2, 11.2, 8.4, 16.0, 12.0),              // [14..20] -> trimmed to [14..18]
      segSlot(3, 16.0, 12.0, 20.0, 15.0)              // [20..25] -> pruned
    ]);

    // 2. Planter overhang (17m <= 18m trimmed!) vs Road overhang (15m <= 15.5m trimmed!) vs short-kept fallback (bounds.min <= overB vs > overB)
    const pCross = makeFenceMesh([segSlot(0, 17, 40, 17, 60)]);
    const pMain = makeFenceMesh([segSlot(0, 0, 50, 26, 50)]); // overhang A=17m (inPlanter <=18 -> trimmed to [17..26]!)
    const rCross = makeFenceMesh([segSlot(0, 15, 70, 15, 90)]);
    const rMain = makeFenceMesh([segSlot(0, 0, 80, 24, 80)]); // overhang A=15m (isNearRoad <=15.5 -> trimmed to [15..24]!)
    // Short-kept fallback: totalLen=22m, single T-junction at x=9 (bounds.min=9, bounds.max=9, overB=13): keepHi-keepLo=0 < 2.0!
    // Since bounds.min (9) <= overB (13), keeps [9..22] (keepHi=22)!
    const fbCross1 = makeFenceMesh([segSlot(0, 9, 100, 9, 120)]);
    const fbMain1 = makeFenceMesh([segSlot(0, 0, 110, 22, 110)]);
    // Symmetric fallback: single T-junction at x=13 (bounds.min=13 > overB=9): keeps [0..13] (keepLo=0)!
    const fbCross2 = makeFenceMesh([segSlot(0, 13, 130, 13, 150)]);
    const fbMain2 = makeFenceMesh([segSlot(0, 0, 140, 22, 140)]);

    const hideInst = vi.fn();
    const composePoly = vi.fn();
    const ctx = {
      isInsideBuilding: (x, z, pad) =>
        (Math.hypot(x - (4.8 + 0.6 * 12), z - (3.6 - 0.8 * 12)) <= pad) ||
        (Math.hypot(x - (4.8 + 0.6 * 0.8), z - (3.6 - 0.8 * 0.8)) <= pad) ||
        (Math.hypot(x - (14.4 - 0.6 * 8), z - (10.8 + 0.8 * 8)) <= pad) ||
        (Math.hypot(x - (14.4 + 0.6 * 8), z - (10.8 - 0.8 * 8)) <= pad) ||
        (Math.abs(x - 17) < 1 && (Math.abs(z - 40) <= pad || Math.abs(z - 60) <= pad)) ||
        (Math.abs(x - 26) <= pad && Math.abs(z - 50) < 1) ||
        (Math.abs(x - 15) < 1 && (Math.abs(z - 70) <= pad || Math.abs(z - 90) <= pad)) ||
        (Math.abs(x - 24) <= pad && Math.abs(z - 80) < 1) ||
        (Math.abs(x - 9) < 1 && (Math.abs(z - 100) <= pad || Math.abs(z - 120) <= pad)) ||
        (Math.abs(x - 13) < 1 && (Math.abs(z - 130) <= pad || Math.abs(z - 150) <= pad)),
      inPlanter: (x, z) => Math.abs(x) < 0.5 && Math.abs(z - 50) < 0.5,
      isNearRoad: (x, z) => Math.abs(x) < 0.5 && Math.abs(z - 80) < 0.5,
      hideInst,
      composePoly
    };
    const res = pruneDanglingFenceSlots([nearMissCross, hitCross, diagMain, pCross, pMain, rCross, rMain, fbCross1, fbMain1, fbCross2, fbMain2], ctx);
    expect(diagMain._prunedSet.has(0)).toBe(true);
    expect(diagMain._prunedSet.has(3)).toBe(true);
    expect(diagMain._activeSlots[1].slot.x1).toBeCloseTo(4.8, 2);
    expect(diagMain._activeSlots[1].slot.z1).toBeCloseTo(3.6, 2);
    expect(diagMain._activeSlots[2].slot.x1).toBeCloseTo(14.4, 2);
    expect(diagMain._activeSlots[2].slot.z1).toBeCloseTo(10.8, 2);
    expect(pMain._activeSlots[0].slot.x0).toBeCloseTo(17, 2);
    expect(rMain._activeSlots[0].slot.x0).toBeCloseTo(15, 2);
    expect(fbMain1._activeSlots[0].slot.x0).toBeCloseTo(9, 2);
    expect(fbMain1._activeSlots[0].slot.x1).toBeCloseTo(22, 2);
    expect(fbMain2._activeSlots[0].slot.x0).toBeCloseTo(0, 2);
    expect(fbMain2._activeSlots[0].slot.x1).toBeCloseTo(13, 2);
    expect(res.pruned).toBe(2);
    expect(res.trimmed).toBe(6);
    expect(hideInst).toHaveBeenCalledTimes(2);
    expect(composePoly).toHaveBeenCalled();
  });

  it('kills precision survivors on checkSelfEnd, dead-seg pass-2 isolation, trim guard bounds, and OBB full-wipe boundaries', () => {
    // 1. checkSelfEnd in closestPointOnSeg (L252-253): diagonal chain segment ENDS 0.8m short of a crossing segment,
    //    plus a crossing whose infinite-line intersection has ts<0 / to>len (far away -> MUST NOT trigger false trim!)
    const crossEnd = makeFenceMesh([segSlot(0, 10 - 0.6 * 10, 7.5 + 0.8 * 10, 10 + 0.6 * 10, 7.5 - 0.8 * 10)]); // perpendicular at (10,7.5)
    // Two-segment diagonal chain along (0.8, 0.6): seg0=[0..11.7] (ends 0.8m before (10,7.5)!), seg1=[13.3..25] (gap=1.6 > 1.15 -> separate, wait: keep continuous with joint near crossing!)
    // Better: single chain seg0 (0,0)->(9.28, 6.96) [len=11.6, end is 0.9m from crossEnd at t=12.5] joined to seg1 (9.28, 6.96)->(20, 15) [len=13.4]? No, seg0's bx=9.28 is 0.9m from crossEnd AND seg1 intersects crossEnd!
    // To make checkSelfEnd uniquely win with ZERO intersection: seg0 ends at t=11.6 (0.9m short of crossEnd at t=12.5) and seg1 continues past at t=12.5? No, make crossEnd end at lateral offset 0.8m AND test seg0 ending 0.8m short of crossEnd!
    const nearSelfEndChain = makeFenceMesh([
      segSlot(0, 0, 0, 9.28, 6.96),   // [0..11.6]: end B=(9.28,6.96) is 0.9m from crossEnd!
      segSlot(1, 9.28, 6.96, 17.28, 12.96) // crosses crossEnd at t=0.9 (pos=12.5); wait: checkSelfEnd on seg0 finds ts=11.6 (dist=0.9 <= 1.45)!
    ]);
    // Actually seg0 & seg1 share (9.28,6.96) which is <= 1.45m from crossEnd, so walkHalfChain stops at corner!
    // Instead: a 1-seg diagonal chain whose end B is 0.9m short of crossEnd (hasCornerAt=true -> bKind='corner', aKind='loose'),
    // AND a second crossing perpendicular at t=6m where the crossing ENDS 0.8m short (checkOtherPt) + a distant perpendicular at t=30m (ts>len, dist=5m -> ignored)!
    const farPerp = makeFenceMesh([segSlot(0, 24, 10, 24, 28)]); // line crosses extended chain, dist > 1.45 -> ignored!
    const anchoredBoth = makeFenceMesh([segSlot(0, 0, 40, 20, 40)]); // BOTH ends building-anchored across a T-junction -> MUST NOT trim (L334)!
    const anchoredCross = makeFenceMesh([segSlot(0, 8, 30, 8, 50)]);
    // Overhang > T_OVERHANG_MAX (14m not road/planter) & planter overhang 18.1m (>18m) -> MUST NOT trim (L293/L339)!
    const overNoTrim = makeFenceMesh([segSlot(0, 0, 70, 24, 70)]);
    const overNoTrimCross = makeFenceMesh([segSlot(0, 14, 60, 14, 80)]);
    const overPlanterTooBig = makeFenceMesh([segSlot(0, 0, 100, 26, 100)]);
    const overPlanterCross = makeFenceMesh([segSlot(0, 18.1, 90, 18.1, 110)]);
    // Tiny T-junction at pos=0.50 (<= MIN_TRIM_STUB 0.55 -> ignored, L274!) & kept < T_MIN_KEPT (totalLen=22, T at 20.5 -> kept=1.5 < 2.0 -> ignored, L339!)
    const tinyPosMain = makeFenceMesh([segSlot(0, 0, 130, 22, 130)]);
    const tinyPosCross = makeFenceMesh([segSlot(0, 0.5, 120, 0.5, 140)]);
    // Multi-pass dead-segment isolation (L111/L123/L268/L395/L462): a 3m stub touching a 14m loose chain makes pass-1 see a 'corner' (survives pass 1),
    // then pass-1 culls the 3m stub (because 3 <= 5.5 -> wait: 3m has corner+loose <= 5.5 -> culled on pass 1!),
    // so on pass-2 the 14m chain has ONLY dead neighbor -> becomes loose-loose <= 20m -> culled on pass 2!
    const pass1DeadStub = makeFenceMesh([segSlot(0, 50, 0, 50, 3)]);
    const pass2Cascade = makeFenceMesh([segSlot(0, 50, 0, 64, 0)]);

    // OBB full-wipe boundary (L375): hit=[0.19..11.81] -> FULL WIPE pruned, while hit=[0.25..11.75] on 12m? Wait: hit=[0.25..5.0] trims keepLo=5.0, hit=[7.0..11.75] trims keepHi=7.0!
    // And hit=[0.02..0.04] (t0<=0.05 && t1>=len-0.05 -> untouched, L301!)
    const obbWipeExact = makeFenceMesh([segSlot(0, 0, 160, 12, 160)]);   // zone hits [0.15..11.85] -> <=0.2 && >=11.8 -> full wipe!
    const obbTouchEdge = makeFenceMesh([segSlot(0, 0, 180, 12, 180)]);   // zone hits [11.96..14.0] -> keepLo=0, keepHi=11.96 -> > len-0.05 -> untouched!

    const ctx = {
      yardFenceZones: [
        { cx: 6.0, cz: 160, cos: 1, sin: 0, halfW: 5.7, halfD: 1.0 },  // +0.15 = 5.85 -> [0.15..11.85] -> full wipe!
        { cx: 13.11, cz: 180, cos: 1, sin: 0, halfW: 1.0, halfD: 1.0 } // +0.15 = 1.15 -> [11.96..14.26] -> keepHi=11.96 (> 11.95 -> untouched!)
      ],
      isInsideBuilding: (x, z, pad) =>
        (Math.abs(z - 40) < 1 && (Math.abs(x) <= pad || Math.abs(x - 20) <= pad)) ||
        (Math.abs(x - 8) < 1 && (Math.abs(z - 30) <= pad || Math.abs(z - 50) <= pad)) ||
        (Math.abs(x - 14) < 1 && (Math.abs(z - 60) <= pad || Math.abs(z - 80) <= pad)) ||
        (Math.abs(x - 24) <= pad && Math.abs(z - 70) < 1) ||
        (Math.abs(x - 18.1) < 1 && (Math.abs(z - 90) <= pad || Math.abs(z - 110) <= pad)) ||
        (Math.abs(x - 26) <= pad && Math.abs(z - 100) < 1) ||
        (Math.abs(x - 0.5) < 1 && (Math.abs(z - 120) <= pad || Math.abs(z - 140) <= pad)) ||
        (Math.abs(x - 22) <= pad && Math.abs(z - 130) < 1) ||
        (Math.abs(z - 180) < 1 && (Math.abs(x) <= pad || Math.abs(x - 12) <= pad)) ||
        (Math.hypot(x - 4, z - 15.5) <= pad || Math.hypot(x - 16, z + 0.5) <= pad || (Math.abs(x - 24) < 1 && (Math.abs(z - 10) <= pad || Math.abs(z - 28) <= pad))),
      inPlanter: (x, z) => Math.abs(x) < 0.5 && Math.abs(z - 100) < 0.5
    };
    const r = pruneDanglingFenceSlots(
      [crossEnd, nearSelfEndChain, farPerp, anchoredBoth, anchoredCross, overNoTrim, overNoTrimCross, overPlanterTooBig, overPlanterCross, tinyPosMain, tinyPosCross, pass1DeadStub, pass2Cascade, obbWipeExact, obbTouchEdge],
      ctx
    );
    expect(anchoredBoth._activeSlots[0].slot.step).toBeCloseTo(20, 2);
    expect(overNoTrim._activeSlots[0].slot.step).toBeCloseTo(24, 2);
    expect(overPlanterTooBig._activeSlots[0].slot.step).toBeCloseTo(26, 2);
    expect(tinyPosMain._activeSlots[0].slot.step).toBeCloseTo(22, 2);
    expect(pass1DeadStub._prunedSet.has(0)).toBe(true);
    expect(pass2Cascade._prunedSet.has(0)).toBe(true);
    expect(obbWipeExact._prunedSet.has(0)).toBe(true);
    expect(obbTouchEdge._prunedSet.size).toBe(0);
    expect(obbTouchEdge._activeSlots[0].slot.step).toBeCloseTo(12, 2);
    expect(r.trimmed).toBe(0);
  });

  it('kills remaining precision mutants on checkSelfEnd, findContinuation angle, spur ends, OBB stubs, L-stub guards, and mixed mesh filtering', () => {
    // 1. checkSelfEnd (L252-253) on diagonal non-crossing T-junction:
    //    seg0 (0,0)->(10,0) joins seg1 (10,1.1)->(22,1.1) (gap=1.1 <= 1.15, dot=1.0).
    //    Crossing o passes through (9.04, 1.28) along (0.8, 0.6), normal (-0.6, 0.8):
    //    dist(seg0.bx=(10,0), o) = 1.60m > 1.45m (no corner break in walkHalfChain!),
    //    dist(seg1.ax=(10,1.1), o) = 0.72m <= 1.45m, seg1 never crosses o -> checkSelfEnd(seg1.ax) wins at pos=10.0!
    //    Chain len=22m, aKind=loose (overhang 10.0 <= 13.5), bKind=building -> trims seg0 completely, keeps seg1 [10..22]!
    const selfEndCross = makeFenceMesh([segSlot(0, 9.04 - 0.8 * 12, 1.28 - 0.6 * 12, 9.04 + 0.8 * 12, 1.28 + 0.6 * 12)]);
    const selfEndChain = makeFenceMesh([
      segSlot(0, 0, 0, 10, 0),
      segSlot(1, 10, 1.1, 22, 1.1)
    ]);

    // 2. findContinuation exact collinear dot boundary (0.87 fails vs 0.89 joins) in BOTH forward & reversed orientations (L99, L101)
    //    cos(29.5 deg) = 0.870 < 0.88 -> stays two 11m loose chains -> BOTH culled!
    //    cos(27.0 deg) = 0.891 >= 0.88 -> joins into 22m chain -> KEPT!
    const c87 = Math.cos(29.5 * Math.PI / 180), s87 = Math.sin(29.5 * Math.PI / 180);
    const c89 = Math.cos(27.0 * Math.PI / 180), s89 = Math.sin(27.0 * Math.PI / 180);
    const angFwdFail = makeFenceMesh([segSlot(0, 0, 40, 11, 40), segSlot(1, 11, 40, 11 + 11 * c87, 40 + 11 * s87)]);
    const angFwdJoin = makeFenceMesh([segSlot(0, 0, 70, 11, 70), segSlot(1, 11, 70, 11 + 11 * c89, 70 + 11 * s89)]);
    const angRevFail = makeFenceMesh([segSlot(0, 0, 100, 11, 100), segSlot(1, 11 + 11 * c87, 100 + 11 * s87, 11, 100)]);
    const angRevJoin = makeFenceMesh([segSlot(0, 0, 130, 11, 130), segSlot(1, 11 + 11 * c89, 130 + 11 * s89, 11, 130)]);

    // 3. hasPairedGateAt dot boundary (0.84 rejected vs 0.86 accepted, L125); R legs are 6m+bldg so they stay alive!
    const gDotBadL = makeFenceMesh([segSlot(0, 60, 0, 64, 0)]);
    const gDotBadR = makeFenceMesh([segSlot(0, 68, 0, 68 + 6 * 0.84, 6 * Math.sqrt(1 - 0.84 * 0.84))]);
    const gDotOkL = makeFenceMesh([segSlot(0, 60, 20, 64, 20)]);
    const gDotOkR = makeFenceMesh([segSlot(0, 68, 20, 68 + 6 * 0.86, 20 + 6 * Math.sqrt(1 - 0.86 * 0.86))]);

    // 4. isDanglingFrontSpur BOTH orientations (aKind=corner/bKind=loose AND aKind=loose/bKind=corner) checked strictly at loose endpoint (L209-210)
    const spurSpine = makeFenceMesh([segSlot(0, 100, -10, 100, 40)]);
    const spurFwdRoad = makeFenceMesh([segSlot(0, 100, 5, 114, 5)]);   // aKind=corner, bKind=loose at (114,5) near road -> culled!
    const spurRevRoad = makeFenceMesh([segSlot(0, 114, 25, 100, 25)]); // aKind=loose at (114,25) near road, bKind=corner -> culled!

    // 5. updateSegTJunctionBounds near-END guard pos >= totalLen - 0.55 (L274)
    const endTinyMain = makeFenceMesh([segSlot(0, 140, 0, 162, 0)]);
    const endTinyCross = makeFenceMesh([segSlot(0, 161.5, -10, 161.5, 10)]); // pos=21.5 >= 22-0.55 -> ignored!

    // 6. Floating L-stub with 2-segment leg (chain.set.has(j)), adjacent dead stub (!o.alive), legA=20.1m (cA.totalLen>20), and corner-corner chain (L395/408/412)
    const l2LegA = makeFenceMesh([segSlot(0, 200, 0, 207, 0), segSlot(1, 207, 0, 214, 0)]); // 2-seg leg=14m
    const l2LegB = makeFenceMesh([segSlot(0, 200, 0, 200, 14)]);
    const lDeadAdj = makeFenceMesh([segSlot(0, 200, 0, 197, 0)]); // 3m stub culled pass 1, then dead on pass 2 when L-stub runs!
    const lBigLegA = makeFenceMesh([segSlot(0, 240, 0, 260.1, 0)]); // cA=20.1 > 20 -> kept!
    const lBigLegB = makeFenceMesh([segSlot(0, 240, 0, 240, 12)]);

    // 7. OBB exact boundaries: stub kept (0.56 >= 0.55) vs pruned (0.54 < 0.55), hit span <= 0.02 ignored, and lateral halfD + 0.15 exact (L362/375/379/380)
    const obbKeep56 = makeFenceMesh([segSlot(0, 0, 200, 10, 200)]);  // zone covers [0.56..12] -> keeps [0..0.56] (trimmed!)
    const obbPrune54 = makeFenceMesh([segSlot(0, 0, 220, 10, 220)]); // zone covers [0.54..12] -> keeps 0.54 < 0.55 (pruned!)
    const obbHit25 = makeFenceMesh([segSlot(0, 0, 240, 12, 240)]);   // zone covers [0.25..6.0] -> keeps longer [6..12], NOT full wipe!
    const obbLatHit = makeFenceMesh([segSlot(0, 0, 260, 12, 260)]);  // zone at z=261.10 (halfD=1.0+0.15=1.15 >= 1.10 -> hits!)
    const obbLatMiss = makeFenceMesh([segSlot(0, 0, 280, 12, 280)]); // zone at z=281.20 (> 1.15 -> misses!)

    // 8. Mixed non-fence / cliff / null-_activeSlots entries alongside valid fences with hideInst+composePoly (L466/476)
    const nonFence = { isFence: false, isCliff: false, _activeSlots: [segSlot(0, 0, 300, 5, 300)], mesh: { instanceMatrix: { needsUpdate: false } } };
    const cliffRec = { isFence: true, isCliff: true, _activeSlots: [segSlot(0, 0, 320, 5, 320)], mesh: { instanceMatrix: { needsUpdate: false } } };
    const nullSlots = { isFence: true, isCliff: false, _activeSlots: null, mesh: { instanceMatrix: { needsUpdate: false } } };

    const hideInst = vi.fn();
    const composePoly = vi.fn();
    const ctx = {
      yardFenceZones: [
        { cx: 6.28, cz: 200, cos: 1, sin: 0, halfW: 5.57, halfD: 1.0 }, // 6.28 - 5.72 = 0.56!
        { cx: 6.27, cz: 220, cos: 1, sin: 0, halfW: 5.58, halfD: 1.0 }, // 6.27 - 5.73 = 0.54!
        { cx: 3.125, cz: 240, cos: 1, sin: 0, halfW: 2.725, halfD: 1.0 }, // [0.25..6.0]
        { cx: 10.0, cz: 261.10, cos: 1, sin: 0, halfW: 2.0, halfD: 1.0 }, // lat=1.10 <= 1.15 -> hits [7.85..12]!
        { cx: 10.0, cz: 281.20, cos: 1, sin: 0, halfW: 2.0, halfD: 1.0 }  // lat=1.20 > 1.15 -> misses!
      ],
      isInsideBuilding: (x, z, pad) =>
        (Math.hypot(x - (9.04 - 0.8 * 12), z - (1.28 - 0.6 * 12)) <= pad) ||
        (Math.hypot(x - (9.04 + 0.8 * 12), z - (1.28 + 0.6 * 12)) <= pad) ||
        (Math.hypot(x, z) <= pad) ||
        (Math.abs(x - 60) <= pad && (Math.abs(z) < 1 || Math.abs(z - 20) < 1)) ||
        (Math.hypot(x - (68 + 6 * 0.84), z - 6 * Math.sqrt(1 - 0.84 * 0.84)) <= pad) ||
        (Math.hypot(x - (68 + 6 * 0.86), z - (20 + 6 * Math.sqrt(1 - 0.86 * 0.86))) <= pad) ||
        (Math.abs(x - 100) < 1 && (Math.abs(z + 10) <= pad || Math.abs(z - 40) <= pad)) ||
        (Math.abs(x - 140) <= pad && Math.abs(z) < 1) ||
        (Math.abs(x - 161.5) < 1 && (Math.abs(z + 10) <= pad || Math.abs(z - 10) <= pad)) ||
        (z >= 199 && (Math.abs(x) <= pad || Math.abs(x - 0.56) <= pad || Math.abs(x - 6) <= pad || Math.abs(x - 12) <= pad || Math.abs(x - 7.85) <= pad)),
      inDriveway: (mx, mz) => Math.abs(mx - 66) < 1 && (Math.abs(mz) < 1 || Math.abs(mz - 20) < 1),
      isNearRoad: (x, z) => Math.abs(x - 114) < 0.2 && (Math.abs(z - 5) < 0.2 || Math.abs(z - 25) < 0.2),
      hideInst,
      composePoly
    };

    pruneDanglingFenceSlots([
      selfEndCross, selfEndChain, angFwdFail, angFwdJoin, angRevFail, angRevJoin,
      gDotBadL, gDotBadR, gDotOkL, gDotOkR, spurSpine, spurFwdRoad, spurRevRoad,
      endTinyMain, endTinyCross, l2LegA, l2LegB, lDeadAdj, lBigLegA, lBigLegB,
      obbKeep56, obbPrune54, obbHit25, obbLatHit, obbLatMiss, nonFence, cliffRec, nullSlots
    ], ctx);

    // Pass 1 trims seg1 via checkSelfEnd(seg1.ax)->bounds.max=10 (overB=12<=13.5; without checkSelfEnd overB=14.67>13.5!),
    // then pass 2 trims seg0 to exact intersection at 7.333!
    expect(selfEndChain._prunedSet.has(0)).toBe(false);
    expect(selfEndChain._activeSlots[0].slot.step).toBeCloseTo(7.333, 2);
    expect(selfEndChain._prunedSet.has(1)).toBe(true);
    // Verify findContinuation 0.87 vs 0.89 on both forward & reversed
    expect(angFwdFail._prunedSet.size).toBe(2);
    expect(angFwdJoin._prunedSet.size).toBe(0);
    expect(angRevFail._prunedSet.size).toBe(2);
    expect(angRevJoin._prunedSet.size).toBe(0);
    // Verify gate dot 0.84 vs 0.86
    expect(gDotBadL._prunedSet.has(0)).toBe(true);
    expect(gDotOkL._prunedSet.size).toBe(0);
    // Verify spurs on both orientations
    expect(spurFwdRoad._prunedSet.has(0)).toBe(true);
    expect(spurRevRoad._prunedSet.has(0)).toBe(true);
    // Verify near-end tiny T-junction ignored
    expect(endTinyMain._activeSlots[0].slot.step).toBeCloseTo(22, 2);
    // Verify 2-seg L-stub with dead neighbor pruned, while >20m legA kept
    expect(lDeadAdj._prunedSet.has(0)).toBe(true);
    expect(l2LegA._prunedSet.size).toBe(2);
    expect(l2LegB._prunedSet.has(0)).toBe(true);
    expect(lBigLegA._prunedSet.size).toBe(0);
    // Verify OBB exact boundaries
    expect(obbKeep56._prunedSet.size).toBe(0);
    expect(obbKeep56._activeSlots[0].slot.step).toBeCloseTo(0.56, 2);
    expect(obbPrune54._prunedSet.has(0)).toBe(true);
    expect(obbHit25._prunedSet.size).toBe(0);
    expect(obbHit25._activeSlots[0].slot.x0).toBeCloseTo(6.0, 2);
    expect(obbLatHit._activeSlots[0].slot.x1).toBeCloseTo(7.85, 2);
    expect(obbLatMiss._activeSlots[0].slot.step).toBeCloseTo(12, 2);
    // Verify skipped entries were never assigned _prunedSet or updated
    expect(nonFence._prunedSet).toBeUndefined();
    expect(cliffRec._prunedSet).toBeUndefined();
    expect(nullSlots._prunedSet).toBeUndefined();
    expect(nonFence.mesh.instanceMatrix.needsUpdate).toBe(false);
    expect(cliffRec.mesh.instanceMatrix.needsUpdate).toBe(false);
    expect(nullSlots.mesh.instanceMatrix.needsUpdate).toBe(false);

    // 9. Round-6 kills: closed 14x14 square (corner+corner chains, kills L408 isOneCL), exact OBB wipe vs trim-to-1m (L375/380),
    //    negative-coord spatial grid hash (L20), and exact pos=0.55 / len-0.55 (L274)!
    const sq1 = makeFenceMesh([segSlot(0, -30, -30, -16, -30)]);
    const sq2 = makeFenceMesh([segSlot(0, -16, -30, -16, -16)]);
    const sq3 = makeFenceMesh([segSlot(0, -16, -16, -30, -16)]);
    const sq4 = makeFenceMesh([segSlot(0, -30, -16, -30, -30)]);
    const obbNoWipeLo = makeFenceMesh([segSlot(0, 0, -50, 20, -50)]);  // hits [0.21..19.0] -> keeps [19..20], NOT full wipe!
    const obbNoWipeHi = makeFenceMesh([segSlot(0, 0, -70, 20, -70)]);  // hits [1.0..19.79] -> keeps [0..1], NOT full wipe!
    const obbExact05 = makeFenceMesh([segSlot(0, 0, -90, 20, -90)]);   // hits [0..0.05] -> keepLo=0.05 (NOT > 0.05 -> untouched!)
    const posEq55Main = makeFenceMesh([segSlot(0, 0, -110, 10, -110)]);
    const posEq55CrossA = makeFenceMesh([segSlot(0, 0.55, -120, 0.55, -100)]);
    const posEq55CrossB = makeFenceMesh([segSlot(0, 9.45, -120, 9.45, -100)]);
    const r6 = pruneDanglingFenceSlots(
      [sq1, sq2, sq3, sq4, obbNoWipeLo, obbNoWipeHi, obbExact05, posEq55Main, posEq55CrossA, posEq55CrossB],
      {
        yardFenceZones: [
          { cx: 9.605, cz: -50, cos: 1, sin: 0, halfW: 9.245, halfD: 1 }, // [0.21..19.00]
          { cx: 10.395, cz: -70, cos: 1, sin: 0, halfW: 9.245, halfD: 1 }, // [1.00..19.79]
          { cx: -1.10, cz: -90, cos: 1, sin: 0, halfW: 1.00, halfD: 1 }    // [-2.25..0.05] -> keepLo=0.05 exact!
        ],
        isInsideBuilding: (x, z, pad) =>
          (Math.abs(z + 50) < 1 && (Math.abs(x - 19) <= pad || Math.abs(x - 20) <= pad)) ||
          (Math.abs(z + 70) < 1 && (Math.abs(x) <= pad || Math.abs(x - 1) <= pad)) ||
          (Math.abs(z + 90) < 1 && (Math.abs(x) <= pad || Math.abs(x - 20) <= pad)) ||
          (Math.abs(z + 110) < 1 && Math.abs(x - 10) <= pad) ||
          ((Math.abs(x - 0.55) < 0.2 || Math.abs(x - 9.45) < 0.2) && (Math.abs(z + 120) <= pad || Math.abs(z + 100) <= pad))
      }
    );
    expect(sq1._prunedSet.size + sq2._prunedSet.size + sq3._prunedSet.size + sq4._prunedSet.size).toBe(0);
    expect(obbNoWipeLo._prunedSet.size).toBe(0);
    expect(obbNoWipeLo._activeSlots[0].slot.x0).toBeCloseTo(19.0, 2);
    expect(obbNoWipeHi._prunedSet.size).toBe(0);
    expect(obbNoWipeHi._activeSlots[0].slot.x1).toBeCloseTo(1.0, 2);
    expect(obbExact05._activeSlots[0].slot.step).toBeCloseTo(20.0, 2);
    expect(posEq55Main._activeSlots[0].slot.step).toBeCloseTo(10.0, 2);
    expect(r6.trimmed).toBe(2);
  });
});
