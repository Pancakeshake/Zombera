import assert from 'node:assert/strict';
import test from 'node:test';
import { addStoreys, flightObstruction, hasUpperLevels, storeyGroup } from './kit-storeys.mjs';

const room = (id) => ({ id, type: 'Bedroom', rects: [[0, 0, 4, 2]] });
const source = {
  id: 'two-floor',
  levels: [0, 1].map((level) => ({
    level,
    floorY: level * 3,
    rooms: [room('room' + level)],
    openings: [],
    outline: [
      [0, 0],
      [4, 0],
      [4, 2],
      [0, 2],
    ],
    stairs: [],
  })),
};

test('uses measured floor and ceiling surfaces and selects only that level’s authored rooms', () => {
  const parts = [];
  for (const i of [0, 1]) {
    const y = 0.5 + i * 3;
    parts.push({ kind: 'floor', level: i, lo: [-2, y - 0.1, -1], hi: [2, y, 1] });
    parts.push({ kind: 'ceiling', level: i, lo: [-2, y + 2.8, -1], hi: [2, y + 2.85, 1] });
  }
  const info = { rooms: [{ id: 'legacy' }] };
  addStoreys(info, source, parts, [], [], [], 2, 1);
  assert.deepEqual(info.rooms, [{ id: 'legacy' }]);
  assert.equal(info.groundY, 0.5);
  const [floor] = info.upperFloors;
  assert.equal(floor.baseY, 3.5);
  assert.equal(floor.ceilingY, 6.3);
  assert.deepEqual(floor.floorRects, [[-2, -1, 2, 1]]);
  assert.deepEqual(
    floor.rooms.map((r) => r.id),
    ['room1'],
  );
  assert.deepEqual(info.stairs, []);
  assert.ok(!hasUpperLevels({ levels: [{}] }));
  assert.equal(storeyGroup('o p12_Fencing_Rails', 7), null);
  assert.deepEqual(storeyGroup('o p12_Stairs_Flights_Stair_L0_to_L1_3', 7), {
    kind: 'stair',
    id: 'Stairs_Flights_Stair_L0_to_L1_3',
    level: 0,
    to: 1,
    start: 7,
  });
});

test('requires a clear physical aperture and a slab under both landings in both directions', () => {
  for (const sign of [-1, 1]) {
    const s = {
      fromLevel: 0,
      toLevel: 1,
      rect: [-2, -0.5, 2, 0.5],
      bottom: [-2 * sign, 0.5, 0],
      top: [2 * sign, 3.5, 0],
      bottomLanding: sign > 0 ? [-3, -1, -2, 1] : [2, -1, 3, 1],
      topLanding: sign > 0 ? [2, -1, 3, 1] : [-3, -1, -2, 1],
    };
    const floor = new Map([
        [0, [s.bottomLanding]],
        [1, [s.topLanding]],
      ]),
      ceiling = new Map([[0, []]]);
    assert.equal(flightObstruction(s, floor, ceiling), null);
    assert.equal(
      flightObstruction(
        s,
        new Map([
          [0, []],
          [1, [s.topLanding]],
        ]),
        ceiling,
      ),
      'lower-landing',
    );
    assert.equal(
      flightObstruction(
        s,
        new Map([
          [0, [s.bottomLanding]],
          [1, []],
        ]),
        ceiling,
      ),
      'upper-landing',
    );
    assert.equal(flightObstruction(s, floor, new Map([[0, [s.rect]]])), 'lower-ceiling');
    floor.get(1).push(s.rect);
    assert.equal(flightObstruction(s, floor, ceiling), 'upper-slab');
    const narrow = sign > 0 ? [2, -1, 2.5, 1] : [-2.5, -1, -2, 1];
    assert.equal(
      flightObstruction(
        { ...s, topLanding: narrow },
        new Map([
          [0, [s.bottomLanding]],
          [1, [narrow]],
        ]),
        ceiling,
      ),
      null,
    );
  }
});
