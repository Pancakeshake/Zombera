import assert from 'node:assert/strict';
import test from 'node:test';
import { hospitalStairRepair, drawHospitalStairs, slabQuads } from './kit-hospital-stairs.mjs';

const level = (n) => ({
  level: n,
  stairs: [],
  rooms: [
    { id: 'l' + n + '_west', type: 'Stairwell', rects: [[0, 0, 6, 6]] },
    { id: 'corridor', type: 'Hallway' },
  ],
  openings: [{ kind: 'double_door', axis: 'x', line: 6, from: 'l' + n + '_west', to: 'corridor' }],
});
const tile = (kind, level, loY, hiY) => ({
  group: kind + level,
  kind,
  level,
  lo: [0, loY, 0],
  hi: [6, hiY, 6],
});

test('fits two straight rises and a half-landing to the aligned real well and cuts both slab faces', () => {
  const parts = [
    tile('floor', 0, 0.4, 0.5),
    tile('ceiling', 0, 4.35, 4.4),
    tile('floor', 1, 4.4, 4.5),
    tile('ceiling', 1, 8.45, 8.5),
  ];
  const fix = hospitalStairRepair({ levels: [level(0), level(1)] }, parts, 0, 6);
  const [s] = fix.stairs;
  assert.deepEqual(
    s.segments.map((g) => [g.bottom[1], g.top[1]]),
    [
      [0.5, 2.5],
      [2.5, 4.5],
    ],
  );
  assert.equal(s.top[2], s.bottom[2]);
  assert.ok(s.top[0] > s.bottom[0]);
  const landing = s.landings[0];
  assert.equal(landing.y, 2.5);
  assert.equal(landing.rect[1], s.segments[0].top[2]);
  assert.deepEqual([...fix.replacements.keys()].sort(), ['ceiling0', 'floor1']);
  for (const pieces of fix.replacements.values()) {
    const remaining = pieces.reduce((a, p) => a + (p.hi[0] - p.lo[0]) * (p.hi[2] - p.lo[2]), 0);
    assert.ok(Math.abs(remaining + (s.rect[2] - s.rect[0]) * (s.rect[3] - s.rect[1]) - 36) < 1e-6);
    for (const p of pieces) assert.equal(slabQuads(p, 'KitSlot_floor').length, 6);
  }
  const ctx = { tris: [], envelope: { lo: [0, 0, 0], hi: [6, 9, 6] } };
  drawHospitalStairs(ctx, fix.stairs);
  assert.ok(ctx.tris.some((t) => t.mat === 'KitSlot_trim'));
  assert.ok(ctx.tris.some((t) => t.mat === 'KitSlot_stair'));
  assert.ok(
    ctx.tris.every((t) => t.v.every((v, i) => v >= ctx.envelope.lo[i % 3] && v <= ctx.envelope.hi[i % 3])),
  );
});

test('preserves existing flights and rejects a stairwell that no longer opens onto the specified corridor', () => {
  const lower = level(0),
    upper = level(1),
    parts = [tile('floor', 0, 0.4, 0.5), tile('floor', 1, 4.4, 4.5)];
  lower.stairs.push({});
  assert.equal(hospitalStairRepair({ levels: [lower, upper] }, parts, 0, 6), null);
  lower.stairs = [];
  upper.openings = [];
  assert.throws(
    () => hospitalStairRepair({ levels: [lower, upper] }, parts, 0, 6),
    /Unsupported hospital stairwell/,
  );
});
