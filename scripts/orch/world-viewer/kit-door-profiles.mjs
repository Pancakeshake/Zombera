// Match the placed OBJ part to the approved opening and its two adjoining rooms.
function levelLookup(levels) {
  const result = new Map();
  for (const level of levels ?? []) {
    const rooms = new Map((level.rooms ?? []).map((room) => [room.id, room]));
    for (const o of level.openings ?? []) {
      if (!o.kind.includes('door') && o.kind !== 'storefront') continue;
      const key = [level.level ?? 0, o.axis, o.line].join('|');
      if (!result.has(key)) result.set(key, []);
      result.get(key).push({ ...o, rooms: [rooms.get(o.from), rooms.get(o.to)].filter(Boolean) });
    }
  }
  return result;
}

export function doorLookup(layout) {
  const lookup = new Map([['', levelLookup(layout.levels)]]);
  for (const site of Array.isArray(layout.site) ? layout.site : []) {
    const part = layout.parts?.[site.part];
    if (part) lookup.set(site.id, levelLookup(part.levels ?? [part]));
  }
  return lookup;
}

function profileFor(scope, store, opening, home, width, tall) {
  if (store) return 'storefront';
  const rooms = (opening?.rooms ?? []).map((r) => r.type + ' ' + r.label).join(' ');
  const vehicle = /garage|vehicle.?bay|apparatus bay|loading (dock|bay)|vehicle maintenance/i.test(rooms);
  const publicHall = (opening?.rooms ?? []).some((r) => /^(gym|recreation|dining|assemblyhall|auditorium)$/i.test(r.type));
  if (scope === 'ext' && opening?.kind === 'front_door' && width >= 2.45 && publicHall && !vehicle)
    return 'glazed-entry';
  if ((width >= 2.45 && tall >= 2.4) || (scope === 'ext' && width >= 1.45 && vehicle)) return 'sectional';
  if (scope === 'ext' && home && opening?.kind === 'front_door')
    return home === 'double-hung' ? 'heritage-entry' : home === 'awning' ? 'glazed-entry' : 'modern-entry';
  if (/stair|utility|mechanical|security|store.?room|stockroom|maintenance|garage|plant room/i.test(rooms))
    return 'service';
  if (/bathroom|toilet|shower|change.room|washroom| WC\b/i.test(rooms)) return 'privacy';
  if (home && scope === 'int') return home === 'double-hung' ? 'fielded' : 'shaker';
  if (home && scope === 'ext') return 'shaker';
  if (/entry|reception|lobby|office|clinic|classroom|ward|corridor|dining|lounge/i.test(rooms))
    return scope === 'ext' ? 'glazed-entry' : 'vision';
  return 'service';
}

export function placedDoor(group, lookup, home) {
  const match =
    /^o p\d+_(.*?)Level(\d+)_Walls_(Exterior|Interior)_(Door|StorefrontDoor)_([xz])_([^_]+)_([^_]+)_([^_]+)_y/.exec(
      group
    );
  if (!match) return null;
  const [, site, level, scopeName, part, axis, line, start, width] = match;
  const num = (s) => Number(s.replace('n', '-').replace('p', '.'));
  const u = num(start),
    w = num(width);
  const candidates = lookup.get(site.replace(/_$/, ''))?.get([level, axis, num(line)].join('|')) ?? [];
  const exact = candidates.find((o) => Math.abs(o.start - u) < 0.002 && Math.abs(o.width - w) < 0.002);
  // A storefront opening is assembled from several modules; only its door gets a pull.
  const store = part === 'StorefrontDoor';
  const opening =
    exact ??
    (store
      ? candidates.find(
          (o) => o.kind === 'storefront' && u >= o.start - 0.002 && u + w <= o.start + o.width + 0.002
        )
      : null);
  const scope = scopeName === 'Exterior' ? 'ext' : 'int';
  const profile = profileFor(scope, store, opening, home, w, opening?.head ?? 2.1);
  const leaf = ['sectional', 'service', 'vision', 'storefront', 'glazed-entry'].includes(profile)
    ? 'steel'
    : 'wood';
  return {
    scope,
    profile,
    level: Number(level),
    id: group.replace(/^o p\d+_/, ''),
    kind: opening?.kind ?? (store ? 'storefront' : 'door'),
    isDouble: opening?.kind === 'double_door',
    matched: Boolean(opening),
    faces: [],
    leaf:
      leaf === 'wood'
        ? scope === 'ext'
          ? 'KitSlot_door'
          : 'KitSlot_door_int'
        : 'KitSlot_door_steel_' + scope,
    hardware: 'KitSlot_door_hardware_' + scope,
    casing: 'KitSlot_door_casing_' + scope,
    glass: 'KitSlot_door_glass_' + scope,
  };
}
