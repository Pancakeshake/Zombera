import assert from 'node:assert/strict';
import test from 'node:test';
import { kitRooms } from './kit-room-layouts.mjs';

const living = { id: 'living', type: 'LivingRoom', label: 'Lounge', rects: [[0, 0, 4, 2], [0, 2, 2, 4]] };
const kitchen = { id: 'kitchen', type: 'Kitchen', rects: [[2, 2, 4, 4]] };
const level = {
  rooms: [living, kitchen],
  openings: [
    { kind: 'arch', from: 'living', to: 'kitchen', axis: 'x', line: 2, start: 2.5, width: 1 },
    { kind: 'door', from: 'outside', to: 'living', axis: 'z', line: 0, start: 0.5, width: 1 }
  ]
};

test('exports all ground-floor cells and internal openings in the shell frame', () => {
  const rooms = kitRooms({ levels: [level, { rooms: [living] }] }, 5, 3);
  assert.equal(rooms.length, 2);
  assert.deepEqual(rooms[0], { id: 'living', role: 'LivingRoom', label: 'Lounge',
    rects: [[-5, 1, -1, 3], [-5, -1, -3, 1]], passages: [{ to: 'kitchen', kind: 'arch', x: -2, z: 1 }] });
  assert.deepEqual(rooms[1].passages, []);
});

test('keeps independently occupied buildings and their identically named rooms separate', () => {
  const site = ['east', 'west'].map(id => ({ id, kind: 'building', levels: [level] }));
  const rows = kitRooms({ levels: [level], site }, 0, 0);
  assert.deepEqual(rows.map(room => room.id), ['east/living', 'east/kitchen', 'west/living', 'west/kitchen']);
  assert.equal(rows[0].passages[0].to, 'east/kitchen');
  assert.equal(rows[2].passages[0].to, 'west/kitchen');
});

test('accepts a site without an interior and rejects invalid room geometry', () => {
  assert.deepEqual(kitRooms({ site: [] }, 0, 0), []);
  assert.throws(() => kitRooms({ levels: [{ rooms: [{ id: 'bad', rects: [[2, 0, 1, 2]] }] }] }, 0, 0), /Invalid room rectangle/);
});
