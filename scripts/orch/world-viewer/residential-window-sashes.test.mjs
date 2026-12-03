import assert from 'node:assert/strict';
import { test } from 'node:test';
import { appendWindowSashes, residentialSashStyle } from './residential-window-sashes.mjs';

test('sashes fit both faces of an exterior pane after millimetre quantisation', () => {
  for (const axis of [0, 2]) {
    const front = { axis, sign: 1, plane: 10, u0: -1182, u1: 657, v0: 1480, v1: 2520 };
    const back = { ...front, sign: -1, plane: -10, u0: -1183 };
    for (const style of ['double-hung', 'awning', 'sliding']) {
      const faces = [];
      assert.equal(appendWindowSashes(faces, [[back, front]], style), 1);
      assert.ok(faces.every(f => f.mat === 'KitSlot_frame' && f.u1 > f.u0 && f.v1 > f.v0));
      for (const f of faces.filter(f => f.axis === axis)) {
        assert.ok(f.u0 >= front.u0 && f.u1 <= front.u1 && f.v0 >= front.v0 && f.v1 <= front.v1);
        assert.ok(Math.abs(f.plane) > 10 && Math.abs(f.plane) < 50);
      }
    }
    assert.equal(appendWindowSashes([], [[front]], 'awning'), 0);
    assert.equal(appendWindowSashes([], [[front, {...back, u0: -1250}]], 'awning'), 0);
  }
});

test('residential construction uses the kit name and architectural brief', () => {
  assert.equal(residentialSashStyle('terrace-row', ''), 'double-hung');
  assert.equal(residentialSashStyle('house-annex-flat', 'weatherboard'), 'double-hung');
  assert.equal(residentialSashStyle('apartment', ''), 'awning');
  assert.equal(residentialSashStyle('townhouse-row-six', ''), 'sliding');
  assert.equal(residentialSashStyle('greenhouse-extension', 'weatherboard'), null);
});
