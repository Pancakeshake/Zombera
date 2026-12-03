// Storeys use the actual top of each floor slab and underside of each ceiling in kit metres.
import { kitArchitecture } from './kit-door-architecture.mjs';
import { kitRooms } from './kit-room-layouts.mjs';
import { unionCoplanar } from './kit-exterior-lod.mjs';

const metres = (n) => Math.round(n * 1000) / 1000 || 0;
const localRect = ([x, z, u, v], cx, cz) => [x - cx, cz - v, u - cx, cz - z].map(metres);
const direction = { N: [0, -1], S: [0, 1], E: [1, 0], W: [-1, 0] };

function sitesOf(layout) {
  const sites = Array.isArray(layout.site)
    ? layout.site.filter((p) => p.kind === 'building' && p.levels?.length)
    : [];
  return sites.length ? sites : [layout];
}

export function hasUpperLevels(layout) {
  return sitesOf(layout).some((p) => p.levels?.length > 1);
}

// Record group boundaries without retaining any extra vertex buffers.
export function storeyGroup(name, start) {
  const match = /^(?:o p\d+_)(.*?)Level(\d+)_(Floors_Floor|Ceilings_Ceiling)_/.exec(name);
  if (match) return { kind: match[3] === 'Floors_Floor' ? 'floor' : 'ceiling', level: +match[2], start };
  const flight = /^o p\d+_(.*?Stairs_Flights_Stair_L(\d+)_to_L(\d+)_\d+)$/.exec(name);
  return flight ? { kind: 'stair', id: flight[1], level: +flight[2], to: +flight[3], start } : null;
}

function slabSurface(parts, kind, level, kit) {
  const slabs = parts.filter((p) => p.kind === kind && p.level === level);
  if (!slabs.length) throw Error(`No ${kind} slab geometry at ${kit} level ${level}`);
  const planes = new Set(slabs.map((p) => metres((kind === 'floor' ? p.hi : p.lo)[1])));
  if (kind === 'floor' && planes.size !== 1)
    throw Error(`Multiple walkable elevations at ${kit} level ${level}`);
  return { y: Math.min(...planes), planes, slabs };
}

function slabRects(slabs) {
  const tiles = slabs.map(({ lo, hi }) => ({
    axis: 1,
    sign: 1,
    plane: 0,
    u0: metres(lo[0]),
    u1: metres(hi[0]),
    v0: metres(lo[2]),
    v1: metres(hi[2]),
  }));
  return unionCoplanar(tiles).map((q) => [q.u0, q.v0, q.u1, q.v1]);
}

function fitFlight(part, plans, positions, heights, cx, cz) {
  const rect = [part.lo[0], part.lo[2], part.hi[0], part.hi[2]].map(metres);
  const candidates = plans.filter((s) => s.toLevel === part.to && s.fromLevel === part.level);
  const spec = candidates.find((s) => localRect(s.rect, cx, cz).every((v, i) => Math.abs(v - rect[i]) < 0.11));
  if (!spec) throw Error(`No matching source stair footprint for ${part.id}`);
  const [dx, dz] = direction[spec.up];
  const bottomY = heights.get(part.level),
    topY = heights.get(part.to);
  if (Math.abs(part.lo[1] - bottomY) > 0.01 || Math.abs(part.hi[1] - topY) > 0.01)
    throw Error(`Stair does not meet its floor slabs: ${part.id}`);
  const x = (rect[0] + rect[2]) / 2,
    z = (rect[1] + rect[3]) / 2;
  const run = dx ? rect[2] - rect[0] : rect[3] - rect[1];
  // The highest actual tread must occupy the expected uphill end of its plan.
  let maxProjection = -Infinity,
    minProjection = Infinity;
  for (let i = part.start; i < part.end; i++) {
    if (Math.abs(positions[3 * i + 1] - topY) > 0.001) continue;
    const projection = (positions[3 * i] - x) * dx + (positions[3 * i + 2] - z) * dz;
    maxProjection = Math.max(maxProjection, projection);
    minProjection = Math.min(minProjection, projection);
  }
  if (maxProjection < run / 2 - 0.005 || minProjection < run / 4)
    throw Error(`Highest stair tread disagrees with plan direction: ${part.id}`);
  return {
    id: part.id,
    fromLevel: part.level,
    toLevel: part.to,
    rect,
    bottom: [metres(x - (dx * run) / 2), bottomY, metres(z - (dz * run) / 2)],
    top: [metres(x + (dx * run) / 2), topY, metres(z + (dz * run) / 2)],
    bottomLanding: localRect(spec.bottomLanding, cx, cz),
    topLanding: localRect(spec.topLanding, cx, cz),
  };
}

function overlap(a, b) {
  return (
    Math.max(0, Math.min(a[2], b[2]) - Math.max(a[0], b[0])) *
    Math.max(0, Math.min(a[3], b[3]) - Math.max(a[1], b[1]))
  );
}

function approachPad(end, dx, dz, halfWidth) {
  // Some source switchbacks turn sideways on real half-metre landings.
  const near = 0.015,
    far = 0.45;
  const x = end[0],
    z = end[2];
  const xa = x + dx * near,
    xb = x + dx * far,
    za = z + dz * near,
    zb = z + dz * far;
  return [
    Math.min(xa, xb) - Math.abs(dz) * halfWidth,
    Math.min(za, zb) - Math.abs(dx) * halfWidth,
    Math.max(xa, xb) + Math.abs(dz) * halfWidth,
    Math.max(za, zb) + Math.abs(dx) * halfWidth,
  ];
}

function supported(pad, landing, tiles) {
  const area = overlap(pad, pad);
  return (
    overlap(pad, landing) >= area - 0.001 &&
    tiles.reduce((sum, tile) => sum + overlap(pad, tile), 0) >= area - 0.001
  );
}

export function flightObstruction(s, floor, ceiling) {
  const dx = Math.sign(s.top[0] - s.bottom[0]),
    dz = Math.sign(s.top[2] - s.bottom[2]);
  const width = dx ? s.rect[3] - s.rect[1] : s.rect[2] - s.rect[0];
  const halfWidth = Math.min(0.35, width / 2 - 0.015);
  const low = approachPad(s.bottom, -dx, -dz, halfWidth),
    high = approachPad(s.top, dx, dz, halfWidth);
  if (!supported(low, s.bottomLanding, floor.get(s.fromLevel))) return 'lower-landing';
  if (!supported(high, s.topLanding, floor.get(s.toLevel))) return 'upper-landing';
  const [x0, z0, x1, z1] = s.rect;
  const inside = [x0 + 0.015, z0 + 0.015, x1 - 0.015, z1 - 0.015];
  if (floor.get(s.toLevel).some((tile) => overlap(inside, tile) > 0.0001)) return 'upper-slab';
  if (ceiling.get(s.fromLevel).some((tile) => overlap(inside, tile) > 0.0001)) return 'lower-ceiling';
  return null;
}

export function addStoreys(architecture, layout, parts, positions, doors, glazing, cx, cz) {
  const plans = sitesOf(layout).flatMap((site) => site.levels ?? []);
  const levels = [...new Set(plans.map((p) => p.level))].sort((a, b) => a - b);
  if (!levels.some((n) => n > 0)) return;
  const heights = new Map(),
    floorRects = new Map(),
    ceilingRects = new Map();
  const upperFloors = [];
  for (const level of levels) {
    const floor = slabSurface(parts, 'floor', level, layout.id);
    heights.set(level, floor.y);
    const ceiling = slabSurface(parts, 'ceiling', level, layout.id);
    floorRects.set(level, slabRects(floor.slabs));
    ceilingRects.set(level, slabRects(ceiling.slabs));
    if (level === 0) continue;
    const floorInfo = kitArchitecture(
      layout,
      cx,
      cz,
      doors,
      glazing.filter((w) => w.level === level),
      level,
    );
    const ceilingBands =
      ceiling.planes.size === 1
        ? []
        : [...ceiling.planes]
            .sort((a, b) => a - b)
            .map((y) => ({ y, rects: slabRects(ceiling.slabs.filter((p) => metres(p.lo[1]) === y)) }));
    upperFloors.push({
      level,
      baseY: floor.y,
      ceilingY: ceiling.y,
      floorRects: floorRects.get(level),
      ...(ceilingBands.length > 1 ? { ceilingBands } : {}),
      ...floorInfo,
      rooms: kitRooms(layout, cx, cz, level),
    });
  }
  const flights = plans.flatMap((p) => (p.stairs ?? []).map((s) => ({ ...s, fromLevel: p.level })));
  const actual = parts
    .filter((p) => p.kind === 'stair')
    .map((p) => fitFlight(p, flights, positions, heights, cx, cz));
  if (actual.length !== flights.length)
    throw Error(`Authored stair count differs from geometry for ${layout.id}`);
  const stairs = [],
    blocked = [];
  for (const s of actual) {
    const reason = flightObstruction(s, floorRects, ceilingRects);
    if (reason) blocked.push({ ...s, reason });
    else stairs.push(s);
  }
  Object.assign(architecture, { groundY: heights.get(0), upperFloors, stairs });
  if (blocked.length) architecture.blockedStairs = blocked;
}
