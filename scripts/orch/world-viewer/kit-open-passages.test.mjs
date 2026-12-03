import test from 'node:test';
import assert from 'node:assert/strict';
import { groundExteriorPassages } from './kit-open-passages.mjs';
import { doorLookup, placedDoor } from './kit-door-profiles.mjs';

const opening = { kind: 'arch', axis: 'x', line: 0, start: 2, width: 4, head: 3, from: 'outside', to: 'post' };
const level = {
  outline: [
    [0, 0],
    [8, 0],
    [8, 4],
    [0, 4],
  ],
  rooms: [{ id: 'post', type: 'Entry' }],
  openings: [opening],
};
const positions = [0, 0.5, 2, -2, 0.5, 2, -1.92, 3.42, 2, 1.92, 3.5, 2, 2, 0.58, 2];
const mounted = {
  kind: 'opening',
  name: 'gate_Level0_Walls_Exterior_Arch_x_0_2_4_y0',
  start: 1,
  end: 5,
  lo: [-2, 0.5, 1.95],
  hi: [2, 3.5, 2.05],
};

test('open arch uses the measured frame on the exterior edge and the qualified site room', () => {
  const layout = { site: [{ kind: 'building', id: 'gate', levels: [level] }] };
  const [door] = groundExteriorPassages(layout, 4, 2, [mounted], positions);
  assert.deepEqual(
    [door.roomId, door.x, door.y, door.z, door.nx, door.nz, door.width, door.height],
    ['gate/post', 0, 0.58, 2, 0, 1, 3.84, 2.84],
  );
  assert.deepEqual(
    groundExteriorPassages(layout, 4, 2, [{ ...mounted, name: 'gate_Level1_Walls_Exterior_Arch' }], positions),
    [],
  );
  assert.deepEqual(
    groundExteriorPassages(
      { levels: [{ ...level, openings: [{ ...opening, from: 'other' }] }] },
      4,
      2,
      [mounted],
      positions,
    ),
    [],
  );
});

test('a broad glazed public front door keeps its two leaves while a vehicle door stays sectional', () => {
  const profile = (type, kind) =>
    placedDoor(
      'o p2_Level0_Walls_Exterior_Door_x_0_2_2p5_y0',
      doorLookup({
        levels: [
          { ...level, rooms: [{ id: 'post', type }], openings: [{ ...opening, kind, width: 2.5, head: 2.5 }] },
        ],
      }),
      null,
    ).profile;
  for (const publicUse of ['Gym', 'Dining', 'Recreation'])
    assert.equal(profile(publicUse, 'front_door'), 'glazed-entry');
  assert.equal(profile('VehicleBay', 'front_door'), 'sectional');
  assert.equal(profile('Garage', 'double_door'), 'sectional');
});
