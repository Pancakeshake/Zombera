import assert from 'node:assert/strict';
import test from 'node:test';
import { doorLookup, placedDoor } from './kit-door-profiles.mjs';
import { assembleDoor } from './residential-door-details.mjs';
import { kitArchitecture } from './kit-door-architecture.mjs';

const layout = {
  levels: [
    {
      level: 0,
      outline: [
        [0, 0],
        [4, 0],
        [4, 4],
        [0, 4],
      ],
      rooms: [{ id: 'garage', type: 'Garage', label: 'Garage' }],
      openings: [
        { kind: 'double_door', axis: 'x', line: 0, start: 1, width: 2, from: 'garage', to: 'outside' },
      ],
    },
  ],
};

function doorAt(profile = 'sectional') {
  const door = placedDoor('o p1_Level0_Walls_Exterior_Door_x_0_1_2_y0', doorLookup(layout), 'sliding');
  const face = { axis: 2, plane: 2030, sign: 1, u0: -920, u1: 920, v0: 580, v1: 2520 };
  door.faces = [face, { ...face, sign: -1, plane: 1970 }];
  door.profile = profile;
  return door;
}

test('shop visibility marks follow both pane faces and stay off the frame and the housing doors', () => {
  for (const profile of ['storefront', 'glazed-entry', 'service']) {
    const door = doorAt(profile), quads = [];
    assembleDoor(quads, [], door, [3000, 4000, 3000]);
    const marks = quads.filter(q => q.mat.startsWith('KitSlot_door_frit'));
    if (profile !== 'storefront') { assert.equal(marks.length, 0); continue; }
    assert.ok(marks.length >= 8);
    for (const m of marks) {
      assert.ok(quads.some(p => p.mat === door.glass && p.sign === m.sign && p.axis === m.axis &&
        (m.plane - p.plane) * m.sign === 2 && p.u0 <= m.u0 && p.u1 >= m.u1 && p.v0 <= m.v0 && p.v1 >= m.v1));
    }
    assert.deepEqual([...new Set(marks.map(m => m.sign))].sort(), [-1, 1]);
  }
});

test('an authored garage connects to the correct exterior edge and has one overhead leaf', () => {
  const door = doorAt();
  const kit = kitArchitecture(layout, 2, 2, [door]);
  assert.equal(kit.doors.length, 1);
  const [gate] = kit.doors;
  assert.deepEqual(
    [gate.x, gate.y, gate.z, gate.nx, gate.nz, gate.width, gate.height, gate.segment, gate.split],
    [0, 0.58, 2, 0, 1, 1.84, 1.94, 0, null]
  );
  assert.equal(door.profile, 'sectional');
});

test('glazing replaces the opaque leaf on both sides and hardware stays inside the kit envelope', () => {
  const door = doorAt('storefront'),
    quads = [],
    tris = [];
  assert.ok(assembleDoor(quads, tris, door, [2100, 0, 2060]));
  const glass = quads.filter((q) => q.mat === door.glass);
  assert.equal(glass.length, 4);
  for (const pane of glass) {
    const u = (pane.u0 + pane.u1) / 2,
      v = (pane.v0 + pane.v1) / 2;
    assert.ok(
      !quads.some(
        (q) => q.axis === pane.axis && q.mat === door.leaf && u > q.u0 && u < q.u1 && v > q.v0 && v < q.v1
      )
    );
  }
  assert.ok(quads.filter((q) => q.axis === 2 && q.mat === door.hardware).every((q) => q.plane <= 2060));
  assert.ok(tris.every((tri) => tri.v.every(Number.isFinite) && tri.n.every(Number.isFinite)));
});
