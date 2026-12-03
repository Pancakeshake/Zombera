import test from 'node:test';
import assert from 'node:assert/strict';
import { architecturalFeatures } from './kit-architectural-features.mjs';

function project(parts, quads = []) {
  return {
    name: 'documented-shop',
    sashStyle: null,
    parts,
    quads,
    tris: [],
    envelope: { lo: [-3, 0, -3], hi: [3, 5, 3] },
    layout: { street: 'south', exterior: { signBands: [{ id: 'shop', axis: 'x' }] } },
    architecture: { windows: [], doors: [{ axis: 'x', x: 0, y: 0.5, z: 2, nx: 0, nz: 1 }] },
  };
}

test('raised canopy support bears on the actual deck, and an already supported post is preserved', () => {
  const post = { kind: 'canopyPost', lo: [1, 0.5, 1], hi: [1.15, 3, 1.15] };
  const deck = { axis: 1, sign: 1, plane: 250, u0: 900, u1: 1200, v0: 900, v1: 1200 };
  const ctx = project([post], [deck]);
  assert.equal(architecturalFeatures(ctx).groundedPosts, 1);
  const heights = ctx.tris.flatMap((tri) => [tri.v[1], tri.v[4], tri.v[7]]);
  assert.equal(Math.min(...heights), 0.25);
  assert.equal(Math.max(...heights), 0.5);
  assert.equal(architecturalFeatures(project([post], [{ ...deck, plane: 500 }])).groundedPosts, 0);
});

test('sign typography uses the visible area below a projecting canopy edge', () => {
  const sign = { kind: 'sign', name: 'shop', lo: [-2, 2.5, 2], hi: [2, 3.5, 2.1] };
  const cover = {
    mat: 'KitSlot_canopy',
    axis: 2,
    sign: 1,
    plane: 2170,
    u0: -2100,
    u1: 2100,
    v0: 3250,
    v1: 4000,
  };
  const ctx = project([sign], [cover]);
  assert.equal(architecturalFeatures(ctx).fasciaSigns, 1);
  const printable = ctx.architecture.signs[0];
  assert.ok(printable.y + printable.height / 2 < 3.25);
  assert.equal(printable.width, 3.8);
  assert.equal(printable.z, 2.1);
});
