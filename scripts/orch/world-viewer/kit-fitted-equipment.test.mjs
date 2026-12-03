import test from 'node:test';
import assert from 'node:assert/strict';
import { fittingContext, reserve, fittingFrame } from './kit-fitting-supports.mjs';
import { homeFittings } from './kit-home-fittings.mjs';
import { serviceFittings, vehicleBayFronts } from './kit-service-fittings.mjs';
import { assembleDoor } from './residential-door-details.mjs';

function roomBox(role, label = role) {
  const quads = [];
  for (const sign of [-1, 1])
    for (const side of [-1, 1])
      quads.push({
        mat: 'KitSlot_wall',
        axis: 2,
        sign: sign * side,
        plane: sign * (2000 + 50 * side),
        u0: -2000,
        u1: 2000,
        v0: 500,
        v1: 3500,
      });
  return fittingContext({
    sashStyle: 'double-hung',
    name: 'house-trial',
    layout: {
      spec: 'cottage',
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
    },
    cx: 2,
    cz: 2,
    parts: [],
    tris: [],
    quads,
    lod: { quads: [...quads] },
    envelope: { lo: [-3, 0, -3], hi: [3, 5, 3] },
    architecture: { doors: [], windows: [], rooms: [{ role, label, rects: [[-2, -2, 2, 2]] }] },
  });
}

test('new fittings leave an orthogonal approach to every pedestrian, arch and vehicle door', () => {
  const ctx = roomBox('Garage');
  const door = { x: 0, z: 2, y: 0.58, axis: 'x', nx: 0, nz: 1, width: 1.9, height: 2.1, profile: 'sectional' };
  ctx.architecture.doors = [door];
  ctx.architecture.exteriorPassages = [{ ...door, x: -1, width: 0.9 }];
  const fits = fittingContext(ctx),
    { f } = fittingFrame(door);
  assert.equal(reserve(fits, f, -0.1, 0.1, 0, 0.8, 2.34, 2.55), false);
  assert.equal(reserve(fits, f, -1.32, -1.17, 0, 0.8, 2.34, 2.55), false);
  assert.equal(reserve(fits, f, 1.3, 1.55, 0, 0.8, 2.34, 2.55), true);
});
test('external meter, condenser, and through-wall intake follow the function of the adjoining room', () => {
  assert.equal(homeFittings(roomBox('Utility')).meterCupboards, 1);
  const publicSite = roomBox('Mechanical', 'Generator plant');
  publicSite.sashStyle = null;
  const s = serviceFittings(publicSite);
  assert.equal(s.condensers, 1);
  assert.equal(s.plantIntakes, 1);
  assert.ok(publicSite.quads.length > 4 && publicSite.quads.length === publicSite.lod.quads.length);
  const bedroom = roomBox('Bedroom');
  const absent = serviceFittings(bedroom);
  assert.equal(absent.condensers + absent.plantIntakes, 0);
});
test('letter opening cuts the heritage door on both faces, with a physical sleeve and flaps', () => {
  const f = { axis: 2, sign: 1, plane: 24, u0: -420, u1: 420, v0: 580, v1: 2520 };
  const door = {
    profile: 'heritage-entry',
    scope: 'ext',
    leaf: 'KitSlot_door',
    hardware: 'KitSlot_door_hardware_ext',
    casing: 'KitSlot_door_casing_ext',
    faces: [f, { ...f, sign: -1, plane: -24 }],
  };
  const quads = [],
    tris = [];
  assembleDoor(quads, tris, door, [1300, 2300, 1300]);
  for (const side of [-1, 1]) {
    assert.ok(quads.some((q) => q.mat === 'KitSlot_letterplate_ext' && q.sign === side));
    assert.ok(
      !quads.some(
        (q) => q.mat === door.leaf && q.axis === 2 && q.u0 < 0 && q.u1 > 0 && q.v0 < 1596 && q.v1 > 1596,
      ),
    );
  }
  assert.ok(tris.some((t) => t.mat === 'KitSlot_letterplate_ext'));
  const tight = [];
  assembleDoor(tight, [], door, [1300, 2300, 29]);
  assert.ok(tight.every((q) => q.mat !== 'KitSlot_letterplate_ext'));
});
test('adjoining shutters share outer protection piers while an intervening masonry pier splits two bays', () => {
  const door = {
    axis: 'x',
    nx: 0,
    nz: 1,
    component: 0,
    x: 0,
    y: 0.58,
    z: 2,
    width: 1.84,
    height: 1.94,
    profile: 'sectional',
  };
  const fronts = vehicleBayFronts([
    door,
    { ...door, x: 2 },
    { ...door, x: 6 },
    { ...door, x: 9, profile: 'glazed-entry' },
  ]);
  assert.deepEqual(
    fronts.map((f) => [f.x, Math.round(f.width * 1000)]),
    [
      [1, 3840],
      [6, 1840],
    ],
  );
});
