import { describe, it, expect } from 'vitest';
import { evaluateInteriorOracles } from '../sut/interior-oracles.js';

function makeProp(overrides = {}) {
  const min = overrides.min || { x: 0, y: 0, z: 0 };
  const max = overrides.max || { x: 1, y: 1, z: 1 };
  let updated = false;
  return {
    id: overrides.id || 'p1',
    propId: overrides.propId || 'chair',
    floor: overrides.floor ?? 0,
    role: overrides.role || 'furniture',
    parentId: overrides.parentId || null,
    supportY: overrides.supportY ?? 0,
    yaw: overrides.yaw ?? 0,
    wallSnap: overrides.wallSnap || null,
    pairTargetId: overrides.pairTargetId || null,
    worldX: overrides.worldX ?? (min.x + max.x) * 0.5,
    worldZ: overrides.worldZ ?? (min.z + max.z) * 0.5,
    tpl: overrides.tpl || null,
    object: {
      updateMatrixWorld(force) { updated = force === true; }
    },
    box: {
      min: { ...min },
      max: { ...max },
      setFromObject() {
        if (!updated) throw new Error('updateMatrixWorld(true) must precede setFromObject');
      }
    }
  };
}

function makeDressed(placedProps = [], exclusionsByFloor = {}, anchors = []) {
  return {
    buildingId: 'b-1',
    placedProps,
    placedById: new Map(placedProps.map(p => [p.id, p])),
    exclusionsByFloor,
    anchors
  };
}

describe('interior-oracles: floatingProp and tabletopOverhang', () => {
  it('flags |min.y - supportY| > 0.03m and passes at <= 0.03m', () => {
    const okProp = makeProp({ id: 'ok', min: { x: 0, y: 0.03, z: 0 }, max: { x: 1, y: 1, z: 1 }, supportY: 0 });
    const highProp = makeProp({ id: 'hi', propId: 'mug', min: { x: 3, y: 0.031, z: 0 }, max: { x: 4, y: 1, z: 1 }, supportY: 0 });
    const sunkProp = makeProp({ id: 'lo', propId: 'vase', min: { x: 6, y: -0.04, z: 0 }, max: { x: 7, y: 1, z: 1 }, supportY: 0 });

    const r = evaluateInteriorOracles(makeDressed([okProp, highProp, sunkProp]), [], { loadedCount: 3, failedIds: [] });
    expect(r.ok).toBe(false);
    expect(r.floatingPropCount).toBe(2);
    expect(r.uniqueLoadedProps).toBe(3);
    expect(r.placedPropCount).toBe(3);
    expect(r.buildingId).toBe('b-1');
    expect(r.violations).toEqual([
      { oracle: 'floatingProp', id: 'hi', propId: 'mug', dy: 0.031 },
      { oracle: 'floatingProp', id: 'lo', propId: 'vase', dy: 0.04 }
    ]);
  });

  it('checks rotated flatTopBounds on all 4 corners and exact overhangM plus box fallback', () => {
    // Yaw = atan2(0.6, 0.8): cos=0.8, sin=0.6 at world (5, -3), asymmetric flatTopBounds [-0.4..0.6] x [-0.2..0.8]
    // Corners:
    //  (-0.4,-0.2) -> wx=5-0.32-0.12=4.56, wz=-3+0.24-0.16=-2.92
    //  ( 0.6,-0.2) -> wx=5+0.48-0.12=5.36, wz=-3-0.36-0.16=-3.52 (minZ!)
    //  (-0.4, 0.8) -> wx=5-0.32+0.48=5.16, wz=-3+0.24+0.64=-2.12 (maxZ!)
    //  ( 0.6, 0.8) -> wx=5+0.48+0.48=5.96, wz=-3-0.36+0.64=-2.72 (maxX!)
    // Bounds: minX=4.56, maxX=5.96, minZ=-3.52, maxZ=-2.12
    const angHost = makeProp({
      id: 'ang', worldX: 5, worldZ: -3, yaw: Math.atan2(0.6, 0.8),
      min: { x: 2, y: 0, z: -6 }, max: { x: 8, y: 0.8, z: 0 },
      tpl: { surfaces: { flatTopBounds: { minX: -0.4, maxX: 0.6, minZ: -0.2, maxZ: 0.8 } } }
    });
    const insideExact = makeProp({ id: 'inOk', parentId: 'ang', supportY: 0.8, min: { x: 4.521, y: 0.8, z: -3.559 }, max: { x: 5.999, y: 1.0, z: -2.081 } });
    const overMinX = makeProp({ id: 'oxMin', parentId: 'ang', supportY: 0.8, min: { x: 4.46, y: 0.8, z: -3.2 }, max: { x: 5.2, y: 1.0, z: -2.5 } }); // over=0.100
    const overMaxX = makeProp({ id: 'oxMax', parentId: 'ang', supportY: 0.8, min: { x: 5.0, y: 0.8, z: -3.2 }, max: { x: 6.08, y: 1.0, z: -2.5 } }); // over=0.120
    const overMinZ = makeProp({ id: 'ozMin', parentId: 'ang', supportY: 0.8, min: { x: 5.0, y: 0.8, z: -3.65 }, max: { x: 5.4, y: 1.0, z: -2.8 } }); // over=0.130
    const overMaxZ = makeProp({ id: 'ozMax', parentId: 'ang', supportY: 0.8, min: { x: 5.0, y: 0.8, z: -2.8 }, max: { x: 5.4, y: 1.0, z: -1.98 } }); // over=0.140

    const plainHost = makeProp({ id: 'plain', min: { x: 30, y: 0, z: 30 }, max: { x: 31, y: 0.8, z: 31 }, tpl: {} }); // tpl without surfaces kills optional-chain mutant (L22)!
    const plainOver = makeProp({ id: 'pOver', parentId: 'plain', supportY: 0.8, min: { x: 30.5, y: 0.8, z: 30.5 }, max: { x: 31.10, y: 1.0, z: 30.9 } });
    // Exact over === 0.04 (0 - (-0.04) === 0.04 exact, NOT > 0.04) kills over >= tol (L67)!
    const exactHost = makeProp({ id: 'exH', min: { x: 0, y: 0, z: 40 }, max: { x: 1, y: 0.8, z: 41 } });
    const exactOver = makeProp({ id: 'exO', parentId: 'exH', supportY: 0.8, min: { x: -0.04, y: 0.8, z: 40 }, max: { x: 0.9, y: 1.0, z: 41 } });
    // Verify setFromObject is actually invoked to populate box (kills L53 CallExpression -> ;)
    const dynProp = makeProp({ id: 'dyn', supportY: 0, min: { x: 40, y: 0, z: 40 }, max: { x: 41, y: 1, z: 41 } });
    const origSet = dynProp.box.setFromObject;
    dynProp.box.setFromObject = () => { origSet(); dynProp.box.min.y = 0.2; };
    const orphan = makeProp({ id: 'orph', parentId: 'missing', supportY: 0.8, min: { x: 50, y: 0.8, z: 50 }, max: { x: 51, y: 1.0, z: 51 } });

    const r = evaluateInteriorOracles(
      makeDressed([angHost, insideExact, overMinX, overMaxX, overMinZ, overMaxZ, plainHost, plainOver, exactHost, exactOver, dynProp, orphan]),
      [], {}
    );
    expect(r.floatingPropCount).toBe(6);
    expect(r.violations).toEqual([
      { oracle: 'tabletopOverhang', id: 'oxMin', hostId: 'ang', overhangM: 0.1 },
      { oracle: 'tabletopOverhang', id: 'oxMax', hostId: 'ang', overhangM: 0.12 },
      { oracle: 'tabletopOverhang', id: 'ozMin', hostId: 'ang', overhangM: 0.13 },
      { oracle: 'tabletopOverhang', id: 'ozMax', hostId: 'ang', overhangM: 0.14 },
      { oracle: 'tabletopOverhang', id: 'pOver', hostId: 'plain', overhangM: 0.1 },
      { oracle: 'floatingProp', id: 'dyn', propId: 'chair', dy: 0.2 }
    ]);
  });
});

describe('interior-oracles: doorStairBlocked, propOverlap, and backwardsFacing', () => {
  it('enforces strict > 0.04m 2D exclusion overlap, ignores rugs/parented props, and breaks after first match', () => {
    const blocking = makeProp({ id: 'blk', min: { x: 0, y: 0, z: 0 }, max: { x: 1, y: 1, z: 1 } });
    const exactX = makeProp({ id: 'exX', min: { x: 0, y: 0, z: 10 }, max: { x: 0.04, y: 1, z: 11 } });
    const exactZ = makeProp({ id: 'exZ', min: { x: 10, y: 0, z: 0 }, max: { x: 11, y: 1, z: 0.04 } });
    const rug = makeProp({ id: 'rug', role: 'rug', min: { x: 0, y: 0, z: 0 }, max: { x: 1, y: 0.01, z: 1 } });
    const child = makeProp({ id: 'lamp', parentId: 'missing', min: { x: 0, y: 0, z: 0 }, max: { x: 1, y: 1, z: 1 } });

    const exclusions = {
      0: [
        { kind: 'door', minX: 0.5, maxX: 1.5, minZ: 0.5, maxZ: 1.5 },
        { kind: 'stair', minX: 0.4, maxX: 1.4, minZ: 0.4, maxZ: 1.4 },
        { kind: 'door', minX: 0, maxX: 1.0, minZ: 10.0, maxZ: 11.0 }, // ox = 0.04 - 0 === 0.04 exact!
        { kind: 'door', minX: 10.0, maxX: 11.0, minZ: 0, maxZ: 1.0 }  // oz = 0.04 - 0 === 0.04 exact!
      ]
    };

    const r = evaluateInteriorOracles(makeDressed([blocking, exactX, exactZ, rug, child], exclusions), [], {});
    expect(r.ok).toBe(false);
    expect(r.doorStairBlockedCount).toBe(1);
    expect(r.violations).toEqual([{ oracle: 'doorStairBlocked', id: 'blk', exKind: 'door', ox: 0.5, oz: 0.5 }]);
  });

  it('requires strict > 0.03m overlap on ALL 3 axes independently and same floor', () => {
    // 0.25 - 0.22 === 0.03 in IEEE-754!
    const base = makeProp({ id: 'a', floor: 0, min: { x: 0, y: 0, z: 0 }, max: { x: 0.25, y: 0.25, z: 0.25 } });
    const hit = makeProp({ id: 'hit', floor: 0, min: { x: 0.21, y: 0.21, z: 0.21 }, max: { x: 1, y: 1, z: 1 }, supportY: 0.21 });
    const exactX = makeProp({ id: 'exX', floor: 0, min: { x: 0.22, y: 0, z: 0 }, max: { x: 1, y: 0.20, z: 0.20 } });
    const exactY = makeProp({ id: 'exY', floor: 0, min: { x: 0, y: 0.22, z: 0 }, max: { x: 0.20, y: 1, z: 0.20 }, supportY: 0.22 });
    const exactZ = makeProp({ id: 'exZ', floor: 0, min: { x: 0, y: 0, z: 0.22 }, max: { x: 0.20, y: 0.20, z: 1 } });
    const otherFloor = makeProp({ id: 'f1', floor: 1, min: { x: 0, y: 0, z: 0 }, max: { x: 1, y: 1, z: 1 } });

    const r = evaluateInteriorOracles(makeDressed([base, hit, exactX, exactY, exactZ, otherFloor]), [], {});
    expect(r.ok).toBe(false);
    expect(r.propOverlapCount).toBe(1);
    expect(r.violations).toEqual([{ oracle: 'propOverlap', a: 'a', b: 'hit', ox: 0.04, oz: 0.04 }]);
  });

  it('checks all 4 wall inward normals (dot < 0.5) and paired target dot (< 0.65) including unknown wallSnap', () => {
    const nBad = makeProp({ id: 'nBad', wallSnap: 'N', yaw: Math.PI, min: { x: 0, y: 0, z: 0 }, max: { x: 0.5, y: 1, z: 0.5 } });
    const sBad = makeProp({ id: 'sBad', wallSnap: 'S', yaw: 0, min: { x: 2, y: 0, z: 0 }, max: { x: 2.5, y: 1, z: 0.5 } });
    const eBad = makeProp({ id: 'eBad', wallSnap: 'E', yaw: Math.PI / 2, min: { x: 4, y: 0, z: 0 }, max: { x: 4.5, y: 1, z: 0.5 } });
    const wBad = makeProp({ id: 'wBad', wallSnap: 'W', yaw: -Math.PI / 2, min: { x: 6, y: 0, z: 0 }, max: { x: 6.5, y: 1, z: 0.5 } });
    const nEdgeOk = makeProp({ id: 'nOk', wallSnap: 'N', yaw: Math.acos(0.51), min: { x: 8, y: 0, z: 0 }, max: { x: 8.5, y: 1, z: 0.5 } });
    const unknownWall = makeProp({ id: 'uWall', wallSnap: 'X', yaw: Math.PI, min: { x: 20, y: 0, z: 0 }, max: { x: 20.5, y: 1, z: 0.5 } });

    const table = makeProp({ id: 'tbl', worldX: 10, worldZ: 12, min: { x: 9.5, y: 0, z: 11.5 }, max: { x: 10.5, y: 1, z: 12.5 } });
    // Exact dot === 0.65 (dx=6.5, len=10, fx=1, fz=0 -> 6.5/10 === 0.65 exact, NOT < 0.65! Kills L119 <= 0.65!)
    const chExact = makeProp({ id: 'chExact', pairTargetId: 'tbl', worldX: 3.5, worldZ: 12 - Math.sqrt(100 - 42.25), yaw: Math.PI / 2, min: { x: 3, y: 0, z: 4 }, max: { x: 4, y: 1, z: 5 } });
    const chMissPair = makeProp({ id: 'chMiss', pairTargetId: 'missing-tbl', worldX: 0, worldZ: 0, yaw: 0, min: { x: 25, y: 0, z: 25 }, max: { x: 26, y: 1, z: 26 } });
    const chBad = makeProp({ id: 'chBad', pairTargetId: 'tbl', worldX: 10, worldZ: 14, yaw: 0, min: { x: 11.5, y: 0, z: 13.5 }, max: { x: 12.5, y: 1, z: 14.5 } });
    const chZero = makeProp({ id: 'chZero', pairTargetId: 'tbl', worldX: 10, worldZ: 12, yaw: 0, min: { x: 15, y: 0, z: 15 }, max: { x: 15.5, y: 1, z: 15.5 } });

    const r = evaluateInteriorOracles(makeDressed([nBad, sBad, eBad, wBad, nEdgeOk, unknownWall, table, chExact, chMissPair, chBad, chZero]), [], {});
    expect(r.ok).toBe(false);
    expect(r.backwardsFacingCount).toBe(6);
    expect(r.violations.map(v => v.id)).toEqual(['nBad', 'sBad', 'eBad', 'wBad', 'chBad', 'chZero']);
    expect(r.violations[0]).toEqual({ oracle: 'backwardsFacing', id: 'nBad', reason: 'facing into N wall' });
    expect(r.violations[4]).toEqual({ oracle: 'backwardsFacing', id: 'chBad', target: 'tbl', dot: -1 });
  });
});

describe('interior-oracles: NPC postures, exact violation strings, and additive totalDefects', () => {
  it('validates every NPC posture rule, exact thresholds, and violation payloads', () => {
    const tallProp = makeProp({ id: 'cab', floor: 0, min: { x: 0, y: 0, z: 0 }, max: { x: 1, y: 1.0, z: 1 } });
    const lowExactProp = makeProp({ id: 'lowEq', floor: 0, min: { x: 3, y: 0, z: 3 }, max: { x: 4, y: 0.18, z: 4 } }); // max.y === floorY + 0.18 -> NOT skipped!
    const lowSkipProp = makeProp({ id: 'mat', floor: 0, min: { x: 5, y: 0, z: 5 }, max: { x: 6, y: 0.179, z: 6 } });
    const invProp = makeProp({ id: 'inv', floor: 0, min: { x: 22, y: 0, z: 22 }, max: { x: 20, y: 1, z: 20 } }); // hi < lo -> midpoint (21,21)
    const upperProp = makeProp({ id: 'up', floor: 1, min: { x: 10, y: 0, z: 10 }, max: { x: 11, y: 1, z: 11 } });

    const npcs = [
      { anchor: { id: 'n0', kind: 'sit', floor: 0, floorY: 0 }, metrics: null },
      { anchor: { id: 'n1', kind: 'sit', floor: 0, floorY: 0 }, metrics: { wornGarmentCount: 2, posture: 'seated', kneeClearanceM: 0.019, clipReasons: ['foot sunk'] } },
      { anchor: { id: 'nDeskBad', kind: 'desk', floor: 0, floorY: 0 }, metrics: { wornGarmentCount: 0, posture: 'seated_desk', kneeClearanceM: 0.015 } },
      { anchor: { id: 'nDeskOk', kind: 'desk', floor: 0, floorY: 0 }, metrics: { wornGarmentCount: 0, posture: 'seated_desk', kneeClearanceM: 0.02 } },
      { anchor: { id: 'nEatBad', kind: 'eat', floor: 0, floorY: 0 }, metrics: { posture: 'seated_eat', kneeClearanceM: 0.01 } },
      { anchor: { id: 'nEatOk', kind: 'eat', floor: 0, floorY: 0 }, metrics: { posture: 'seated_eat', kneeClearanceM: '' } }, // '' < 0.02 is true if typeof check removed (kills L138)!
      { anchor: { id: 'nOtherSeat', kind: 'other', floor: 0, floorY: 0 }, metrics: { posture: 'crouch', kneeClearanceM: -0.5, faceNormalY: 0.1 } }, // non-seated & non-supine ignored (kills L144)!
      { anchor: { id: 'nSupBad', kind: 'bed', floor: 0, floorY: 0 }, metrics: { wornGarmentCount: 1, posture: 'supine', faceNormalY: 0.64, supineContact: { maxHeelLiftM: 0.121, headLiftM: 0.13 } } },
      { anchor: { id: 'nSupOk', kind: 'bed', floor: 0, floorY: 0 }, metrics: { wornGarmentCount: 1, posture: 'supine', faceNormalY: 0.65, supineContact: { maxHeelLiftM: 0.12, headLiftM: 0.12 } } },
      { anchor: { id: 'nSupNoFace', kind: 'bed', floor: 0, floorY: 0 }, metrics: { posture: 'supine', faceNormalY: null } },
      { anchor: { id: 'nStandHit', kind: 'stand', floor: 0, floorY: 0 }, metrics: { posture: 'standing', hipsWorld: { x: 1.13, z: 0.5 } } },
      { anchor: { id: 'nStandLowEq', kind: 'stand', floor: 0, floorY: 0 }, metrics: { posture: 'standing', hipsWorld: { x: 3.5, z: 3.5 } } }, // hits lowExactProp!
      { anchor: { id: 'nStandExact', kind: 'stand', floor: 0, floorY: 0 }, metrics: { posture: 'standing', hipsWorld: { x: -0.14, z: 0.5 } } }, // dist === 0.14 exact (0 - (-0.14) === 0.14 >= 0.18-0.04) -> ok!
      { anchor: { id: 'nBrowseHit', kind: 'browse', floor: 0, floorY: 0 }, metrics: { posture: 'standing_browse', hipsWorld: { x: 21.05, z: 21.05 } } },
      { anchor: { id: 'nLowOk', kind: 'stand', floor: 0, floorY: 0 }, metrics: { posture: 'standing', hipsWorld: { x: 5.5, z: 5.5 } } },
      { anchor: { id: 'nDiffFloor', kind: 'stand', floor: 0, floorY: 0 }, metrics: { posture: 'standing', hipsWorld: { x: 10.5, z: 10.5 } } }
    ];

    const r = evaluateInteriorOracles(
      makeDressed([tallProp, lowExactProp, lowSkipProp, invProp, upperProp], {}, [{ id: 'a1' }]),
      npcs,
      { loadedCount: 5, failedIds: [] }
    );
    expect(r.ok).toBe(false);
    expect(r.anchorCount).toBe(1);
    expect(r.npcCount).toBe(16);
    expect(r.dressedNpcCount).toBe(3);
    expect(r.npcClipCount).toBe(10);
    expect(r.violations).toEqual([
      { oracle: 'npcClip', anchorId: 'n1', kind: 'sit', reason: 'foot sunk' },
      { oracle: 'npcClip', anchorId: 'n1', kind: 'sit', reason: 'seated knee behind cushion front (0.019m)' },
      { oracle: 'npcClip', anchorId: 'nDeskBad', kind: 'desk', reason: 'seated knee behind cushion front (0.015m)' },
      { oracle: 'npcClip', anchorId: 'nEatBad', kind: 'eat', reason: 'seated knee behind cushion front (0.010m)' },
      { oracle: 'npcClip', anchorId: 'nSupBad', kind: 'bed', reason: 'Sleep_Supine not face-up (faceNormalY=0.64)' },
      { oracle: 'npcClip', anchorId: 'nSupBad', kind: 'bed', reason: 'supine heel raised (0.121m)' },
      { oracle: 'npcClip', anchorId: 'nSupBad', kind: 'bed', reason: 'supine head floating (0.130m)' },
      { oracle: 'npcClip', anchorId: 'nStandHit', propId: 'cab', reason: 'standing torso overlaps prop (0.13m)' },
      { oracle: 'npcClip', anchorId: 'nStandLowEq', propId: 'lowEq', reason: 'standing torso overlaps prop (0.00m)' },
      { oracle: 'npcClip', anchorId: 'nBrowseHit', propId: 'inv', reason: 'standing torso overlaps prop (0.07m)' }
    ]);
  });

  it('verifies every defect term in totalDefects is strictly additive (kills + -> - cancellation)', () => {
    const flt = makeProp({ id: 'flt', min: { x: 0, y: 0.1, z: 0 }, max: { x: 1, y: 1, z: 1 }, supportY: 0 });
    const blk = makeProp({ id: 'blk', min: { x: 5, y: 0, z: 0 }, max: { x: 6, y: 1, z: 1 } });
    const ov1 = makeProp({ id: 'ov1', min: { x: 10, y: 0, z: 0 }, max: { x: 11, y: 1, z: 1 } });
    const ov2 = makeProp({ id: 'ov2', min: { x: 10.5, y: 0, z: 0.5 }, max: { x: 11.5, y: 1, z: 1.5 } });
    const bwd = makeProp({ id: 'bwd', wallSnap: 'N', yaw: Math.PI, min: { x: 15, y: 0, z: 0 }, max: { x: 16, y: 1, z: 1 } });
    const ex = { 0: [{ kind: 'door', minX: 5.2, maxX: 5.8, minZ: 0.2, maxZ: 0.8 }] };
    const npc = [{ anchor: { id: 'c', kind: 'sit', floor: 0, floorY: 0 }, metrics: { clipReasons: ['x'] } }];

    // Pairwise equal-1 defect combos: any '+' mutated to '-' cancels to 0 and wrongly returns ok:true!
    expect(evaluateInteriorOracles(makeDressed([flt, blk], ex), [], {}).ok).toBe(false);
    expect(evaluateInteriorOracles(makeDressed([blk, ov1, ov2], ex), [], {}).ok).toBe(false);
    expect(evaluateInteriorOracles(makeDressed([ov1, ov2, bwd]), [], {}).ok).toBe(false);
    expect(evaluateInteriorOracles(makeDressed([bwd]), npc, {}).ok).toBe(false);
    expect(evaluateInteriorOracles(makeDressed([]), npc, { failedIds: ['x'] }).ok).toBe(false);

    // Clean pass -> ok is true
    const clean = evaluateInteriorOracles(makeDressed([ov1]), null, null);
    expect(clean.ok).toBe(true);
    expect(clean.npcCount).toBe(0);
    expect(clean.uniqueLoadedProps).toBe(0);
    expect(clean.failedPropCount).toBe(0);
  });
});
