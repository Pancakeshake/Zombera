// Local-space perimeter data shares the OBJ-to-glTF transform used by the mesh exporter.
import { doorSplitMm } from './residential-door-details.mjs';
const metres = (v) => Math.round(v * 1000) / 1000 || 0;

function levelLoops(layout, cx, cz, storey = 0) {
  const outlines = [],
    holes = [];
  const sites = Array.isArray(layout.site)
    ? layout.site.filter((site) => site.kind === 'building' && site.levels?.length)
    : [];
  const levels = sites.length ? sites.flatMap((site) => site.levels.slice(storey, storey + 1)) :
    (layout.levels ?? []).slice(storey, storey + 1);
  const local = (points) => points.map(([x, z]) => [metres(x - cx), metres(cz - z)]);
  for (const level of levels) {
    if (level.outline?.length >= 3) outlines.push(local(level.outline));
    for (const hole of level.holes ?? []) {
      if (Array.isArray(hole[0])) holes.push(local(hole));
      else if (hole.length === 4) {
        const [x, z, u, v] = hole;
        holes.push(
          local([
            [x, z],
            [u, z],
            [u, v],
            [x, v],
          ])
        );
      }
    }
  }
  return { outlines, holes };
}

function edgesOf(loop, component, hole) {
  let area = 0;
  for (let i = 0; i < loop.length; i++) {
    const [x, z] = loop[i],
      [u, v] = loop[(i + 1) % loop.length];
    area += x * v - z * u;
  }
  const winding = Math.sign(area) * (hole ? -1 : 1);
  return loop
    .map(([x, z], segment) => {
      const [u, v] = loop[(segment + 1) % loop.length],
        dx = u - x,
        dz = v - z,
        len = Math.hypot(dx, dz);
      return { x, z, dx, dz, len, component, segment, nx: (winding * dz) / len, nz: (-winding * dx) / len };
    })
    .filter((edge) => edge.len > 0);
}

function leafAnchor(door) {
  const [a, b] = door.faces;
  const along = (a.u0 + a.u1) / 2000,
    plane = (a.plane + b.plane) / 2000;
  const x = a.axis === 0 ? plane : along,
    z = a.axis === 0 ? along : plane;
  const split = doorSplitMm(door, a.u1 - a.u0);
  return {
    id: door.id,
    kind: door.kind,
    profile: door.profile,
    level: door.level,
    x: metres(x),
    y: a.v0 / 1000,
    z: metres(z),
    axis: a.axis === 0 ? 'z' : 'x',
    nx: a.axis === 0 ? 1 : 0,
    nz: a.axis === 2 ? 1 : 0,
    width: (a.u1 - a.u0) / 1000,
    height: (a.v1 - a.v0) / 1000,
    split: split === null ? null : split / 1000,
  };
}

export function onPerimeter(anchor, edges) {
  const { x, z } = anchor;
  let nearest = null,
    min = Infinity;
  for (const e of edges) {
    if (Math.abs(anchor.axis === 'z' ? e.nx : e.nz) < 0.99) continue;
    const alongEdge = ((x - e.x) * e.dx + (z - e.z) * e.dz) / e.len;
    const dist = Math.abs((x - e.x) * e.nx + (z - e.z) * e.nz);
    if (alongEdge >= -0.02 && alongEdge <= e.len + 0.02 && dist < min) {
      nearest = e;
      min = dist;
    }
  }
  // A detached outbuilding with no matching submitted footprint cannot provide a safe collision edge.
  if (!nearest || min > 0.18) return null;
  return {
    ...anchor,
    nx: metres(nearest.nx),
    nz: metres(nearest.nz),
    component: nearest.component,
    segment: nearest.segment,
  };
}

function glazingAnchor(window, edges) {
  const [x0, y0, z0] = window.min,
    [x1, y1, z1] = window.max;
  if (!Number.isFinite(x0) || y1 - y0 < 0.1) return null;
  const alongX = x1 - x0 > z1 - z0;
  return onPerimeter(
    {
      id: window.id,
      kind: window.kind,
      climbable: window.kind === 'window',
      axis: alongX ? 'x' : 'z',
      x: metres((x0 + x1) / 2),
      y: metres(y0),
      z: metres((z0 + z1) / 2),
      width: metres(alongX ? x1 - x0 : z1 - z0),
      height: metres(y1 - y0),
    },
    edges
  );
}

export function exteriorEdges(layout, cx, cz, storey) {
  const {outlines,holes}=levelLoops(layout,cx,cz,storey);
  return [...outlines.flatMap((loop,i)=>edgesOf(loop,i,false)),
    ...holes.flatMap((loop,i)=>edgesOf(loop,-i-1,true))];
}

export function kitArchitecture(layout, cx, cz, groups, glazing = [], storey = 0) {
  const { outlines, holes } = levelLoops(layout, cx, cz, storey);
  const edges = [
    ...outlines.flatMap((loop, i) => edgesOf(loop, i, false)),
    ...holes.flatMap((loop, i) => edgesOf(loop, -i - 1, true)),
  ];
  const doors = groups
    .filter((d) => d.scope === 'ext' && d.level === storey)
    .map((d) => onPerimeter(leafAnchor(d), edges))
    .filter(Boolean);
  doors.sort(
    (a, b) =>
      Number(b.kind === 'front_door') - Number(a.kind === 'front_door') || a.id.localeCompare(b.id, 'en')
  );
  const windows = glazing.map((window) => glazingAnchor(window, edges)).filter(Boolean);
  windows.sort((a, b) => a.id.localeCompare(b.id, 'en'));
  return {
    outlines,
    holes,
    doors,
    windows,
    // The original top-level list includes all storeys and is used by saved door state.
    interiorDoors: groups.filter((d) => d.scope === 'int' && (storey === 0 || d.level === storey)).map(leafAnchor),
  };
}
