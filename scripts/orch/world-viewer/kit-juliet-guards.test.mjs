import test from 'node:test';
import assert from 'node:assert/strict';
import { guardJulietOpenings } from './kit-juliet-guards.mjs';

function example() {
  return {
    cx: 0,
    cz: 0,
    envelope: { lo: [-2, 0, -2.075], hi: [2, 8, 2.075] },
    tris: [],
    layout: {
      parts: { balc: { kind: 'balcony' } },
      site: [{ part: 'balc', level: 1, rect: [-1, -3.5, 1, -2] }],
    },
    architecture: {
      upperFloors: [
        {
          baseY: 3.5,
          floorRects: [[-2, -2, 2, 2]],
          doors: [{ x: 0, z: 2, width: 1, level: 1, axis: 'x', nx: 0, nz: 1 }],
        },
      ],
    },
  };
}
test('fits only within the envelope at a planned balcony with no actual landing slab', () => {
  const ctx = example();
  assert.equal(guardJulietOpenings(ctx), 1);
  assert.ok(ctx.tris.length > 0 && ctx.tris.every((t) => t.v.every((n, i) => n <= ctx.envelope.hi[i % 3])));
  assert.ok(ctx.tris.some((t) => t.nearOnly) && ctx.tris.some((t) => !t.nearOnly));
  const real = example();
  real.architecture.upperFloors[0].floorRects.push([-1, 2, 1, 3.5]);
  assert.equal(guardJulietOpenings(real), 0);
  const wrong = example();
  wrong.layout.site[0].level = 2;
  assert.equal(guardJulietOpenings(wrong), 0);
});
