import assert from 'node:assert/strict';
import test from 'node:test';
import { exteriorCarpentry } from './kit-exterior-carpentry.mjs';
import { fitGarageGuides } from './kit-door-surrounds.mjs';
import { assembleDoor } from './residential-door-details.mjs';
import { fitRoomExtracts } from './kit-room-extracts.mjs';

function shell() {
  const quads = [];
  for (const axis of [0, 2])
    for (const sign of [-1, 1])
      for (const depth of [-0.06, 0.06])
        quads.push({
          axis,
          sign: sign * Math.sign(depth),
          plane: sign * (2000 + Math.round(depth * 1000)),
          mat: 'KitSlot_wall',
          u0: -2060,
          u1: 2060,
          v0: 500,
          v1: 3500,
        });
  return {
    name: 'house-trial',
    sashStyle: 'sliding',
    cx: 2,
    cz: 2,
    parts: [],
    tris: [],
    quads,
    lod: { quads: [...quads] },
    envelope: { lo: [-2.7, 0, -2.7], hi: [2.7, 4, 2.7] },
    architecture: { groundY: 0.5, doors: [], rooms: [{ role: 'Kitchen', rects: [[-2, -2, 2, 2]] }] },
    layout: {
      spec: 'Victorian weatherboard cottage',
      levels: [
        {
          floorY: 0,
          outline: [
            [0, 0],
            [4, 0],
            [4, 4],
            [0, 4],
          ],
        },
      ],
    },
  };
}

test('painted corner boards meet both measured faces only on specified weatherboard corners', () => {
  const ctx = shell();
  assert.equal(exteriorCarpentry(ctx).cornerBoardPairs, 4);
  assert.equal(ctx.tris.length, 4 * 2 * 12);
  const brick = shell();
  brick.layout.spec = 'Masonry';
  assert.equal(exteriorCarpentry(brick).cornerBoardPairs, 0);
  ctx.quads = ctx.quads.filter((q) => q.axis === 0);
  assert.equal(exteriorCarpentry(ctx).cornerBoardPairs, 0);
});

test('bearing beams require two real post tops and continuous soffit between them', () => {
  const ctx = shell();
  ctx.layout.exterior = {
    canopies: [
      {
        id: 'porch',
        postPositions: [
          [0.5, 1],
          [3.5, 1],
        ],
      },
    ],
  };
  ctx.parts = [
    { name: 'porch', kind: 'canopy', lo: [-1.65, 3.2, 0.5], hi: [1.65, 3.3, 1.3] },
    ...[-1.5, 1.5].map((x) => ({
      kind: 'canopyPost',
      lo: [x - 0.075, 0.4, 0.925],
      hi: [x + 0.075, 3.2, 1.075],
    })),
  ];
  assert.equal(exteriorCarpentry(ctx).verandahBeams, 1);
  assert.equal(ctx.tris.filter((t) => t.mat === 'KitSlot_verandah_beam').length, 36);
  ctx.parts[0].hi[0] = 0;
  assert.equal(exteriorCarpentry(ctx).verandahBeams, 0);
});

test('kickplates fit each physical service leaf and clear the double-door meeting stile', () => {
  const face = { axis: 2, plane: 30, sign: 1, u0: -750, u1: 750, v0: 580, v1: 2520 };
  const door = {
    scope: 'ext',
    profile: 'service',
    isDouble: true,
    leaf: 'leaf',
    hardware: 'hardware',
    faces: [face, { ...face, sign: -1, plane: -30 }],
  };
  const qs = [];
  assembleDoor(qs, [], door, [2500, 4000, 2500]);
  const plates = qs.filter(
    (q) => q.mat === 'KitSlot_service_kickplate_ext' && q.axis === 2 && q.v1 - q.v0 === 205,
  );
  assert.equal(plates.length, 4);
  assert.ok(plates.every((q) => q.u1 <= -25 || q.u0 >= 25));
  assert.ok(plates.every((q) => q.v0 === 613 && q.sign * q.plane === 33));
  assert.equal(qs.filter((q) => q.mat === 'hardware' && q.v1 - q.v0 === 181).length, 0);
  door.scope = 'int';
  const inside = [];
  assembleDoor(inside, [], door, [2500, 4000, 2500]);
  assert.ok(inside.every((q) => q.mat !== 'KitSlot_service_kickplate_ext'));
});

test('fixed sectional guides stay outside the entire moving clear width and reject a clipped head', () => {
  const ctx = shell();
  ctx.architecture.doors = [
    { profile: 'sectional', width: 2, height: 2, nx: 0, nz: 1, axis: 'x', x: 0, y: 0.5, z: 2 },
  ];
  assert.equal(fitGarageGuides(ctx), 1);
  assert.equal(ctx.tris.length, 86);
  assert.ok(ctx.tris.every((t) => t.nearOnly));
  assert.ok(ctx.tris.slice(0, 72).every((t) => [t.v[0], t.v[3], t.v[6]].every((x) => Math.abs(x) > 1)));
  ctx.envelope.hi[1] = 2.54;
  assert.equal(fitGarageGuides(ctx), 0);
});

test('wet-room cowls cut both measured backing faces and yield to authored openings', () => {
  const ctx = shell();
  assert.equal(fitRoomExtracts(ctx), 1);
  assert.equal(ctx.tris.length, 72);
  assert.deepEqual(ctx.quads, ctx.lod.quads);
  assert.equal(ctx.quads.length, 14);
  const blocked = shell();
  blocked.parts.push({ kind: 'opening', lo: [-3, 0.5, -3], hi: [3, 3.5, 3] });
  assert.equal(fitRoomExtracts(blocked), 0);
  const living = shell();
  living.architecture.rooms[0].role = 'LivingRoom';
  assert.equal(fitRoomExtracts(living), 0);
});
