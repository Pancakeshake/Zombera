// Only mounted, open arch modules with an exterior room connection enter the navigation sidecar.
import { exteriorEdges, onPerimeter } from './kit-door-architecture.mjs';
const metres = (n) => Math.round(n * 1000) / 1000 || 0;

function roomArch(part, level, cx, cz, compound) {
  const result = [];
  for (const o of level.openings ?? []) {
    if (o.kind !== 'arch' || (o.to === 'outside') === (o.from === 'outside')) continue;
    const id = o.to === 'outside' ? o.from : o.to;
    if (!level.rooms?.some((r) => r.id === id)) continue;
    const u = o.start + o.width / 2,
      alongX = o.axis === 'x';
    result.push({
      axis: o.axis,
      roomId: compound ? part.id + '/' + id : id,
      x: metres((alongX ? u : o.line) - cx),
      z: metres(cz - (alongX ? o.line : u)),
      width: o.width,
    });
  }
  return result;
}

function innerEdges(part, positions, axis) {
  const coordinates = new Set();
  for (let i = part.start; i < part.end; i++) coordinates.add(metres(positions[3 * i + axis]));
  const s = [...coordinates].sort((a, b) => a - b);
  // Four parallel planes in an 80 mm frame: two outer faces and two clear aperture faces.
  if (s.length !== 4 || s[1] - s[0] > 0.2 || s[3] - s[2] > 0.2) return null;
  return { left: s[1], right: s[2], span: metres(s[2] - s[1]) };
}

function placedPassage(part, positions, authored, edges) {
  const alongX = part.hi[0] - part.lo[0] > part.hi[2] - part.lo[2],
    axis = alongX ? 'x' : 'z';
  const x = metres((part.lo[0] + part.hi[0]) / 2),
    z = metres((part.lo[2] + part.hi[2]) / 2);
  const width = alongX ? part.hi[0] - part.lo[0] : part.hi[2] - part.lo[2];
  const plan = authored.find(
    (o) => o.axis === axis && Math.hypot(o.x - x, o.z - z) < 0.03 && Math.abs(o.width - width) < 0.025,
  );
  if (!plan) return null;
  const sides = innerEdges(part, positions, alongX ? 0 : 2),
    horizontal = innerEdges(part, positions, 1);
  if (!sides || !horizontal || sides.span < 0.55 || horizontal.span < 1.65) return null;
  const u = metres((sides.left + sides.right) / 2);
  return onPerimeter(
    {
      id: part.name,
      kind: 'arch',
      level: 0,
      roomId: plan.roomId,
      axis,
      x: alongX ? u : x,
      y: horizontal.left,
      z: alongX ? z : u,
      width: sides.span,
      height: horizontal.span,
    },
    edges,
  );
}

export function groundExteriorPassages(layout, cx, cz, parts, positions) {
  const mounted = parts.filter(
    (p) => p.kind === 'opening' && /(?:^|_)Level0_Walls_Exterior_Arch_/.test(p.name),
  );
  if (!mounted.length) return [];
  const sites = Array.isArray(layout.site)
    ? layout.site.filter((s) => s.kind === 'building' && s.levels?.length)
    : [];
  const authored = (sites.length ? sites : [layout]).flatMap((p) =>
    roomArch(p, p.levels[0], cx, cz, sites.length > 0),
  );
  const edges = exteriorEdges(layout, cx, cz, 0);
  return mounted
    .map((p) => placedPassage(p, positions, authored, edges))
    .filter(Boolean)
    .sort((a, b) => a.id.localeCompare(b.id, 'en'));
}
