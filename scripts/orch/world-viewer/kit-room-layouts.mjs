// Room rectangles use the same centred, Z-flipped metres as the exported GLB and door anchors.
export function kitRooms(layout, cx, cz, storey = 0) {
  const sites = Array.isArray(layout.site)
    ? layout.site.filter((site) => site.kind === 'building' && site.levels?.length)
    : [];
  const parts = sites.length ? sites : [layout];
  const metres = (n) => Math.round(n * 1000) / 1000 || 0;
  const rooms = [];
  for (const part of parts) {
    const level = part.levels?.[storey];
    if (!level) continue;
    const qualify = (id) => sites.length ? `${part.id}/${id}` : id;
    const passages = new Map();
    for (const opening of level.openings ?? []) {
      if (!opening.from || !opening.to || opening.from === 'outside' || opening.to === 'outside') continue;
      const along = opening.start + opening.width / 2;
      const x = opening.axis === 'x' ? along : opening.line;
      const z = opening.axis === 'x' ? opening.line : along;
      const link = { to: qualify(opening.to), kind: opening.kind, x: metres(x - cx), z: metres(cz - z) };
      if (!passages.has(opening.from)) passages.set(opening.from, []);
      passages.get(opening.from).push(link);
    }
    for (const room of level.rooms ?? []) {
      const rects = (room.rects ?? []).map(([x0, z0, x1, z1]) => {
        if (![x0, z0, x1, z1].every(Number.isFinite) || !(x1 > x0 && z1 > z0))
          throw new Error(`Invalid room rectangle in ${layout.id}/${room.id}`);
        return [metres(x0 - cx), metres(cz - z1), metres(x1 - cx), metres(cz - z0)];
      });
      if (!room.id || !rects.length) throw new Error(`Missing room geometry in ${layout.id}`);
      rooms.push({ id: qualify(room.id),
        role: room.type ?? '', label: room.label ?? room.id, rects, passages: passages.get(room.id) ?? [] });
    }
  }
  return rooms;
}
