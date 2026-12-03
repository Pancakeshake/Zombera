import { test } from 'node:test';
import assert from 'node:assert/strict';
import { fitEntryLights } from './kit-entry-lights.mjs';

function entrance(axis, sign, profile) {
  const door = {
    x: 0,
    y: 0,
    z: 0,
    nx: axis === 'x' ? 0 : sign,
    nz: axis === 'x' ? sign : 0,
    width: 0.9,
    axis,
    profile,
    kind: 'front_door',
  };
  return {
    architecture: { doors: [door] },
    sashStyle: 'shaker',
    tris: [],
    parts: [],
    envelope: { lo: [-2, 0, -2], hi: [2, 3, 2] },
    quads: [
      {
        mat: 'KitSlot_wall',
        axis: axis === 'x' ? 2 : 0,
        plane: 70 * sign,
        sign,
        u0: 500,
        u1: 1600,
        v0: 0,
        v1: 2500,
      },
    ],
  };
}

test('lanterns and oval lenses sit on all four facade orientations, including the button backing', () => {
  for (const axis of ['x', 'z'])
    for (const sign of [-1, 1])
      for (const profile of ['heritage-entry', 'modern-entry']) {
        const ctx = entrance(axis, sign, profile),
          normal = axis === 'x' ? 2 : 0;
        const count = fitEntryLights(ctx);
        assert.equal(count.entryButtons, 1);
        assert.equal(count.entryBulkheads + count.entryLanterns, 1);
        assert.ok(
          ctx.tris.every((t) => t.nearOnly && t.v.every((v, i) => i % 3 !== normal || sign * v >= 0.069)),
        );
        assert.ok(ctx.tris.some((t) => t.mat === 'KitSlot_entry_diffuser'));
        const [light] = ctx.architecture.entryLights;
        assert.equal(light.kind, profile === 'heritage-entry' ? 'lantern' : 'bulkhead');
        assert.deepEqual([light.nx, light.ny, light.nz], axis === 'x' ? [0, 0, sign] : [sign, 0, 0]);
        const center = [light.x, light.y, light.z];
        assert.equal(center[axis === 'x' ? 0 : 2], 0.7);
        assert.equal(light.y, profile === 'heritage-entry' ? 1.771 : 1.9);
        assert.ok(Math.abs(sign * center[normal] - (profile === 'heritage-entry' ? 0.2865 : 0.155)) < 0.00001);
        const edge = Math.max(...ctx.tris.flatMap((t) => t.v.filter((_, i) => i % 3 === normal).map((v) => v * sign)));
        assert.ok(sign * center[normal] + light.push > edge);
      }
});

test('open glazing, occupied sign space and missing headroom do not acquire floating fittings', () => {
  for (const change of [
    (c) => (c.quads[0].mat = 'KitSlot_glass'),
    (c) => c.parts.push({ kind: 'sign', lo: [0.35, 1, 0.055], hi: [1.5, 2.2, 0.3] }),
    (c) => (c.envelope.hi[1] = 1.5),
  ]) {
    const ctx = entrance('x', 1, 'heritage-entry');
    change(ctx);
    fitEntryLights(ctx);
    assert.equal(ctx.tris.length, 0);
    assert.equal(ctx.architecture.entryLights, undefined);
  }
});

test('a glazed storefront can mount a recessed lamp only on a solid canopy underside', () => {
  const ctx = entrance('x', 1, 'storefront');
  ctx.architecture.doors[0].kind = 'storefront';
  ctx.quads.length = 0;
  ctx.parts.push({ kind: 'canopy', lo: [-0.2, 2.65, 0.5], hi: [0.2, 2.8, 0.9] });
  assert.equal(fitEntryLights(ctx).entryDownlights, 0);
  ctx.quads.push({ axis: 1, sign: -1, plane: 2650, u0: -200, u1: 200, v0: 500, v1: 900 });
  assert.equal(fitEntryLights(ctx).entryDownlights, 1);
  assert.ok(ctx.tris.every((t) => t.nearOnly && t.v.every((v, i) => i % 3 !== 1 || v <= 2.65)));
  assert.deepEqual(ctx.architecture.entryLights, [
    { x: 0, y: 2.623, z: 0.7, nx: 0, ny: -1, nz: 0, push: 0.09, kind: 'downlight' },
  ]);
});

test('fixture anchors deduplicate coincident door records and keep coordinate order', () => {
  const ctx = entrance('x', 1, 'modern-entry');
  ctx.quads[0].u0 = -1600;
  const front = ctx.architecture.doors[0], other = { ...front, x: -1.5 };
  ctx.architecture.doors.push(other, front);
  fitEntryLights(ctx);
  assert.deepEqual(ctx.architecture.entryLights.map((l) => l.x), [-0.8, 0.7]);
});
