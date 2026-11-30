/* fence-plot-cap.js - Caps overly deep residential baseline fence spans to realistic
   house-plot scale (~16 m around occupied building footprints) and suppresses detached
   orphan fence/boundary components in empty open hillsides across all seeds. */

const PLOT_FENCE_RE = /sheet|paling|wood|picket|fence|hedge/i;
const PROBE_OFF = 6.0;
const PROBE_PAD = 6.6;
const ANCHOR_OFF = 5.2;
const ANCHOR_PAD = 6.0;
const COMP_GAP_SQ = 2.4 * 2.4;

function isNearOccupiedBuilding(x, z, off, pad, isInsideBuilding) {
  if (isInsideBuilding(x, z, pad)) return true;
  if (isInsideBuilding(x + off, z, pad)) return true;
  if (isInsideBuilding(x - off, z, pad)) return true;
  if (isInsideBuilding(x, z + off, pad)) return true;
  if (isInsideBuilding(x, z - off, pad)) return true;
  return false;
}

function segsConnect(a, b) {
  const ptsA = [[a.ax, a.az], [a.bx, a.bz]];
  const ptsB = [[b.ax, b.az], [b.bx, b.bz]];
  for (let i = 0; i < 2; i++) {
    for (let j = 0; j < 2; j++) {
      const dx = ptsA[i][0] - ptsB[j][0], dz = ptsA[i][1] - ptsB[j][1];
      if (dx * dx + dz * dz <= COMP_GAP_SQ) return true;
    }
  }
  return false;
}

function cullDetachedOrphanComponents(segs, isInsideBuilding) {
  const cell = 10, grid = new Map(), aliveIds = [];
  const addPt = (x, z, idx) => {
    const k = `${Math.floor(x / cell)},${Math.floor(z / cell)}`, arr = grid.get(k);
    if (arr) arr.push(idx); else grid.set(k, [idx]);
  };
  for (let i = 0; i < segs.length; i++) {
    const s = segs[i];
    if (!s || !s.alive) continue;
    aliveIds.push(i);
    addPt(s.ax, s.az, i); addPt(s.bx, s.bz, i);
  }
  const visited = new Uint8Array(segs.length);
  let pruned = 0;
  for (let idx = 0; idx < aliveIds.length; idx++) {
    const seed = aliveIds[idx];
    if (visited[seed]) continue;
    const comp = [seed];
    visited[seed] = 1;
    let anchored = false;
    for (let head = 0; head < comp.length; head++) {
      const cur = segs[comp[head]];
      const mx = (cur.ax + cur.bx) * 0.5, mz = (cur.az + cur.bz) * 0.5;
      if (!anchored && (
        isNearOccupiedBuilding(mx, mz, ANCHOR_OFF, ANCHOR_PAD, isInsideBuilding)
        || isNearOccupiedBuilding(cur.ax, cur.az, ANCHOR_OFF, ANCHOR_PAD, isInsideBuilding)
        || isNearOccupiedBuilding(cur.bx, cur.bz, ANCHOR_OFF, ANCHOR_PAD, isInsideBuilding)
      )) anchored = true;
      for (const [px, pz] of [[cur.ax, cur.az], [cur.bx, cur.bz]]) {
        const cx = Math.floor(px / cell), cz = Math.floor(pz / cell);
        for (let dx = -1; dx <= 1; dx++) for (let dz = -1; dz <= 1; dz++) {
          const list = grid.get(`${cx + dx},${cz + dz}`);
          if (!list) continue;
          for (let k = 0; k < list.length; k++) {
            const j = list[k];
            if (!visited[j] && segs[j].alive && segsConnect(cur, segs[j])) {
              visited[j] = 1; comp.push(j);
            }
          }
        }
      }
    }
    if (!anchored) {
      for (let k = 0; k < comp.length; k++) { segs[comp[k]].alive = false; pruned++; }
    }
  }
  return pruned;
}

export function cullOversizedResidentialFences(segs, ctx) {
  const isInsideBuilding = ctx?.isInsideBuilding;
  if (!Array.isArray(segs) || !segs.length || typeof isInsideBuilding !== 'function') return 0;
  let pruned = 0;
  for (let i = 0; i < segs.length; i++) {
    const seg = segs[i];
    if (!seg || !seg.alive) continue;
    const pref = String(seg.rec?.prefab || '');
    if (pref && !PLOT_FENCE_RE.test(pref)) continue;
    const mx = (seg.ax + seg.bx) * 0.5, mz = (seg.az + seg.bz) * 0.5;
    if (isNearOccupiedBuilding(mx, mz, PROBE_OFF, PROBE_PAD, isInsideBuilding)) continue;
    seg.alive = false;
    pruned++;
  }
  return pruned + cullDetachedOrphanComponents(segs, isInsideBuilding);
}
