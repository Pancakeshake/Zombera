import test from 'node:test';
import assert from 'node:assert/strict';
import { splitScupperFace } from './kit-roof-outlets.mjs';

test('through-opening clips each parapet face without removing its support or surrounding masonry', () => {
  const q = { axis: 2, sign: 1, plane: 1100, u0: 2000, u1: 5000, v0: 4100, v1: 5000, mat: 'KitSlot_wall' };
  const cuts = splitScupperFace(q, 2600, 2830, 4110, 4265);
  const area = (f) => (f.u1 - f.u0) * (f.v1 - f.v0);
  assert.equal(cuts.length, 4);
  assert.equal(
    cuts.reduce((sum, r) => sum + area(r), 0),
    area(q) - 230 * 155,
  );
  assert.ok(cuts.every((r) => r.mat === q.mat && r.plane === q.plane));
  assert.deepEqual(splitScupperFace(q, 1900, 2100, 4100, 4350), []);
});
