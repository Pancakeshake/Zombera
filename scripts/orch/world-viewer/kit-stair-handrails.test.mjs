import test from 'node:test';
import assert from 'node:assert/strict';
import { fitStairHandrails } from './kit-stair-handrails.mjs';

function stair(width) {
  const rect = [0, 0, 3, width],
    s = { rect, bottom: [0, 0.5, width / 2], top: [3, 2.5, width / 2] };
  const quads = Array.from({ length: 12 }, (_, i) => ({
    mat: 'KitSlot_stair',
    axis: 1,
    sign: 1,
    plane: Math.round(500 + (2000 * (i + 1)) / 12),
    u0: i * 250,
    u1: (i + 1) * 250,
    v0: 0,
    v1: width * 1000,
  }));
  return {
    architecture: { stairs: [s] },
    quads,
    tris: [],
    envelope: { lo: [-0.5, 0, -0.5], hi: [3.5, 5, width + 0.5] },
  };
}

test('fits supported continuous rails on true tread elevations and preserves narrow flights', () => {
  for (const [width, number] of [
    [0.75, 0],
    [0.95, 1],
    [1.5, 2],
  ]) {
    const ctx = stair(width);
    assert.equal(fitStairHandrails(ctx).inclinedRails, number);
    assert.ok(ctx.tris.every((t) => t.nearOnly && t.mat === 'KitSlot_handrail_int'));
    if (number) assert.ok(ctx.tris.every((t) => t.v.every((x, i) => i % 3 !== 0 || (x > 0 && x < 3))));
  }
});

test('avoids overlapping stairs with existing bend rails and avoids the wall side of a straight flight', () => {
  const ctx = stair(1.5);
  ctx.quads.push({ mat: 'KitSlot_wall_int', axis: 2, plane: 74, sign: 1, u0: 0, u1: 3000, v0: 300, v1: 4000 });
  assert.equal(fitStairHandrails(ctx).inclinedRails, 1);
  ctx.architecture.stairs[0].segments = [{}];
  assert.equal(fitStairHandrails(ctx).inclinedRails, 0);
  const none = stair(1.5);
  none.quads = [];
  assert.equal(fitStairHandrails(none).inclinedRails, 0);
});
