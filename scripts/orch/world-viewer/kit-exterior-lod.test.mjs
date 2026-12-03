import assert from 'node:assert/strict';
import test from 'node:test';
import { ExteriorLod, unionCoplanar } from './kit-exterior-lod.mjs';

const rect = (u0, u1, v0, v1) => ({ mat: 'KitSlot_wall', axis: 2, sign: 1, plane: 50, u0, u1, v0, v1 });

test('coplanar union dissolves overlapping subdivisions and preserves a physical opening', () => {
  const original = [rect(0, 2, 0, 1), rect(1, 4, 0, 1), rect(0, 1, 1, 2), rect(3, 4, 1, 2), rect(0, 4, 2, 3)];
  const result = unionCoplanar(original);
  const inside = (set, u, v) => set.some((q) => u >= q.u0 && u < q.u1 && v >= q.v0 && v < q.v1);
  for (let u = 0.5; u < 4; u++)
    for (let v = 0.5; v < 3; v++) assert.equal(inside(result, u, v), inside(original, u, v));
  assert.ok(result.length < original.length);
  assert.equal(inside(result, 1.5, 1.5), false);
});

test('distant window keeps one outward quad spanning the real frame', () => {
  const layout = {
    levels: [
      {
        outline: [
          [0, 0],
          [4, 0],
          [4, 4],
          [0, 4],
        ],
      },
    ],
  };
  const name = 'Level0_Walls_Exterior_Window_x_0_1_2_y0.9';
  const lod = new ExteriorLod(layout, 0, 0, false, [
    { kind: 'opening', name, lo: [1, 0.9, -0.05], hi: [3, 2.1, 0.05] },
  ]);
  const window = lod.group('o p1_' + name, null);
  const frame = { ...rect(1000, 1080, 900, 2100), mat: 'KitSlot_frame' };
  for (const sign of [-1, 1]) {
    lod.accept({ ...frame, sign, plane: sign * 50 }, window);
    // A missing paired quad on the opposite stile must not narrow the authored opening.
    lod.accept(
      { ...frame, u0: 1080, u1: 2920, v0: 980, v1: 2020, mat: 'KitSlot_glass', sign, plane: sign * 10 },
      window,
    );
  }
  assert.deepEqual(lod.panes(), [{ ...frame, mat: 'KitSlot_lod_window', u1: 3000 }]);
});
