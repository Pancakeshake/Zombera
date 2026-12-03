// Build the middle-distance shell directly from the assembled components, before adding relief.
// The material slots and authored polygons pass through the same exporters as the full kit.
import { exteriorEdges } from './kit-door-architecture.mjs';

// Boolean-union coplanar rectangle coverage at the source's integer millimetre precision.
// Different sill/head subdivisions can meet along a facade; their T junctions need no extra faces.
export function unionCoplanar(quads) {
  const bins = new Map();
  for (const q of quads) {
    const key = [q.mat, q.plane, q.axis, q.sign].join('|');
    if (!bins.has(key)) bins.set(key, []);
    bins.get(key).push(q);
  }
  return [...bins.values()].flatMap((rects) => {
    if (rects.length < 3) return rects;
    const rows = [...new Set(rects.flatMap((q) => [q.v0, q.v1]))].sort((a, b) => a - b);
    const merged = [];
    let previous = new Map();
    for (let i = 1; i < rows.length; i++) {
      const v0 = rows[i - 1],
        v1 = rows[i],
        spans = [];
      const band = rects.filter((q) => q.v0 <= v0 && q.v1 >= v1).sort((a, b) => a.u0 - b.u0);
      for (const q of band) {
        const last = spans.at(-1);
        if (last && q.u0 <= last[1]) last[1] = Math.max(last[1], q.u1);
        else spans.push([q.u0, q.u1]);
      }
      const active = new Map();
      for (const [u0, u1] of spans) {
        const key = u0 + '|' + u1,
          prior = previous.get(key),
          q = prior ?? { ...rects[0], u0, u1, v0, v1 };
        if (!prior) merged.push(q);
        q.v1 = v1;
        active.set(key, q);
      }
      previous = active;
    }
    return merged.length < rects.length ? merged : rects;
  });
}

function outside(group, q) {
  if (group.sign || q.axis !== group.axis) return group.sign;
  const u = (q.u0 + q.u1) / 2000,
    plane = q.plane / 1000;
  let best = 0.26;
  for (const e of group.edges) {
    const alongX = group.axis === 2;
    const n = alongX ? e.nz : e.nx;
    if (Math.abs(n) < 0.999) continue;
    const p = alongX ? e.x : e.z,
      end = p + (alongX ? e.dx : e.dz);
    if (u < Math.min(p, end) - 0.002 || u > Math.max(p, end) + 0.002) continue;
    const dist = Math.abs(plane - (alongX ? e.z : e.x));
    if (dist < best) {
      best = dist;
      group.sign = Math.sign(n);
      group.edge = e;
    }
  }
  return group.sign;
}

export class ExteriorLod {
  constructor(layout, cx, cz, hasOpenArch, parts) {
    this.layout = layout;
    this.cx = cx;
    this.cz = cz;
    this.storeys = new Map();
    this.quads = [];
    this.tris = [];
    this.doorGroups = new Map();
    this.windows = [];
    this.openings = new Map(parts.filter((p) => p.kind === 'opening').map((p) => [p.name, p]));
    this.hasOpenArch =
      hasOpenArch ||
      (layout.levels ?? []).some((level) =>
        level.openings?.some((o) => o.kind === 'arch' && (o.from === 'outside' || o.to === 'outside')),
      );
  }

  group(line, door) {
    if (line.includes('_Walls_Interior_') || line.includes('_Stairs_')) return { kind: 'interior' };
    if (line.includes('_Ceilings_Ceiling_')) return { kind: 'ceiling' };
    const part = /Level(\d+)_Walls_Exterior_(Door|StorefrontDoor|Window|Storefront|Wall_Ext)_([xz])_/.exec(
      line,
    );
    if (!part) return { kind: 'structure' };
    const level = Number(part[1]);
    if (!this.storeys.has(level))
      this.storeys.set(level, exteriorEdges(this.layout, this.cx, this.cz, level));
    const group = { kind: part[2], axis: part[3] === 'x' ? 2 : 0, edges: this.storeys.get(level), sign: 0 };
    if (group.kind === 'Window') {
      group.bounds = this.openings.get(line.replace(/^o p\d+_/, ''));
      if (!group.bounds) throw Error('Missing authored window extent for ' + line);
      this.windows.push(group);
    }
    if (door) this.doorGroups.set(door.id, group);
    return group;
  }

  accept(q, group) {
    if (
      group.kind === 'interior' ||
      group.kind === 'Window' ||
      q.mat.endsWith('_int') ||
      q.mat === 'KitSlot_stair'
    )
      return;
    if (group.kind === 'ceiling') {
      // Keep the exposed horizontal top of a setback. Undersides and subdivision seams are inside.
      if (this.hasOpenArch || (q.axis === 1 && q.sign > 0)) this.quads.push(q);
      return;
    }
    if (group.kind === 'structure') {
      this.quads.push(q);
      return;
    }
    if (q.axis !== group.axis) {
      if (group.kind !== 'Wall_Ext') return;
      // These 100 mm thick modular walls are flush with window frames and door casings.
      // Their end caps only face the street at a perimeter corner or an unfilled arch.
      if (!group.edge || this.hasOpenArch) {
        this.quads.push(q);
        return;
      }
      if (q.axis === 1) return;
      const e = group.edge,
        along = q.plane / 1000,
        a = group.axis === 2 ? e.x : e.z;
      const b = a + (group.axis === 2 ? e.dx : e.dz);
      if (Math.min(Math.abs(along - a), Math.abs(along - b)) < 0.12) this.quads.push(q);
      return;
    }
    const sign = outside(group, q);
    // The inside face is visible through an open carport or portico.
    if (sign && q.sign !== sign && !(this.hasOpenArch && group.kind === 'Wall_Ext')) return;
    this.quads.push(q);
  }

  panes() {
    const mm = (v) => Math.round(v * 1000);
    return this.windows.flatMap((g) => {
      // Use the entire authored frame. At a half-millimetre a rotated jamb can triangulate into
      // independent faces and would disappear if the aperture were measured from paired quads.
      const { lo, hi } = g.bounds,
        axis = g.axis,
        along = 2 - axis;
      const q = {
        mat: 'KitSlot_lod_window',
        axis,
        plane: mm((lo[axis] + hi[axis]) * 0.5),
        u0: mm(lo[along]),
        u1: mm(hi[along]),
        v0: mm(lo[1]),
        v1: mm(hi[1]),
      };
      const outward = outside(g, q);
      return (outward ? [outward] : [-1, 1]).map((sign) => ({
        ...q,
        sign,
        plane: mm((sign > 0 ? hi : lo)[axis]),
      }));
    });
  }

  sourceTriangle(tri, group) {
    if (
      group.kind !== 'interior' &&
      group.kind !== 'Window' &&
      !tri.mat.endsWith('_int') &&
      tri.mat !== 'KitSlot_stair'
    )
      this.tris.push(tri);
  }

  door(door, additions) {
    if (door.scope !== 'ext') return;
    const group = this.doorGroups.get(door.id);
    for (const f of door.faces) {
      const sign = outside(group, f);
      if (sign && sign !== f.sign) continue;
      // Rebuild the flat closed leaf around its actual cut-through glazing. Relief and operating
      // hardware stay on the near version; no opaque polygon is placed behind the door lights.
      const lights = additions.filter((q) => q.mat === door.glass && q.axis === f.axis && q.sign === f.sign);
      const rows = [...new Set([f.v0, f.v1, ...lights.flatMap((q) => [q.v0, q.v1])])].sort((a, b) => a - b);
      for (let i = 1; i < rows.length; i++) {
        const v0 = rows[i - 1],
          v1 = rows[i];
        let u0 = f.u0;
        const cuts = lights.filter((q) => q.v0 <= v0 && q.v1 >= v1).sort((a, b) => a.u0 - b.u0);
        for (const cut of cuts) {
          if (cut.u0 > u0) this.quads.push({ ...f, mat: door.leaf, u0, u1: cut.u0, v0, v1 });
          u0 = cut.u1;
        }
        if (f.u1 > u0) this.quads.push({ ...f, mat: door.leaf, u0, v0, v1 });
      }
      for (const light of lights) this.quads.push({ ...light, plane: f.plane });
    }
  }

  detail(t) {
    if (t.nearOnly || t.mat === 'KitSlot_rainwater') return;
    if (t.mat === 'KitSlot_shopfront') {
      const v = t.v,
        a = [0, 1, 2].map((k) => v[3 + k] - v[k]),
        b = [0, 1, 2].map((k) => v[6 + k] - v[k]);
      const area =
        Math.hypot(a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]) * 0.5;
      if (area < 0.022) return;
    }
    this.tris.push(t);
  }
}
