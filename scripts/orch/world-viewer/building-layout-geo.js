/* building-layout-geo.js - Fast procedural Layout-JSON -> merged vertex-colored BufferGeometry builder.
   Used by World Viewer zoom LOD for user-saved custom building layouts and as automatic fallback
   whenever a layout has no pre-baked GLB. Single BufferGeometry output = 1 draw call per layout. */

const PAL = {
  foundation: [0.31, 0.34, 0.38],
  extWall:    [0.82, 0.78, 0.70],
  slab:       [0.52, 0.50, 0.46],
  roofFlat:   [0.34, 0.31, 0.29],
  roofPitch:  [0.45, 0.30, 0.24],
  trim:       [0.19, 0.22, 0.27],
  door:       [0.48, 0.30, 0.20],
  glass:      [0.44, 0.67, 0.78],
  canopy:     [0.27, 0.31, 0.37],
  sign:       [0.18, 0.36, 0.68]
};

function createBuilder() {
  const pos = [];
  const norm = [];
  const col = [];

  function pushQuad(ax, ay, az, bx, by, bz, cx, cy, cz, dx, dy, dz, nx, ny, nz, rgb) {
    const [r, g, b] = rgb;
    pos.push(ax, ay, az, bx, by, bz, cx, cy, cz, ax, ay, az, cx, cy, cz, dx, dy, dz);
    for (let i = 0; i < 6; i++) {
      norm.push(nx, ny, nz);
      col.push(r, g, b);
    }
  }

  function pushBox(w, h, d, cx, cy, cz, rgb) {
    if (w <= 0.02 || h <= 0.02 || d <= 0.02) return;
    const x0 = cx - w * 0.5, x1 = cx + w * 0.5;
    const y0 = cy - h * 0.5, y1 = cy + h * 0.5;
    const z0 = cz - d * 0.5, z1 = cz + d * 0.5;
    pushQuad(x0, y0, z1, x1, y0, z1, x1, y1, z1, x0, y1, z1, 0, 0, 1, rgb);
    pushQuad(x1, y0, z0, x0, y0, z0, x0, y1, z0, x1, y1, z0, 0, 0, -1, rgb);
    pushQuad(x1, y0, z1, x1, y0, z0, x1, y1, z0, x1, y1, z1, 1, 0, 0, rgb);
    pushQuad(x0, y0, z0, x0, y0, z1, x0, y1, z1, x0, y1, z0, -1, 0, 0, rgb);
    pushQuad(x0, y1, z1, x1, y1, z1, x1, y1, z0, x0, y1, z0, 0, 1, 0, rgb);
    pushQuad(x0, y0, z0, x1, y0, z0, x1, y0, z1, x0, y0, z1, 0, -1, 0, rgb);
  }

  function pushPitchedRoof(rcx, rcz, rw, rd, topY, pitchH, rgb) {
    const alongX = rw >= rd;
    const ox = alongX ? 0.35 : 0.3;
    const oz = alongX ? 0.3 : 0.35;
    const x0 = rcx - rw * 0.5 - ox, x1 = rcx + rw * 0.5 + ox;
    const z0 = rcz - rd * 0.5 - oz, z1 = rcz + rd * 0.5 + oz;
    const ridgeY = topY + pitchH;

    if (alongX) {
      const half = (z1 - z0) * 0.5;
      const len = Math.hypot(half, pitchH) || 1;
      const ny = half / len, nz = pitchH / len;
      pushQuad(x0, topY, z1, x1, topY, z1, x1, ridgeY, rcz, x0, ridgeY, rcz, 0, ny, nz, rgb);
      pushQuad(x1, topY, z0, x0, topY, z0, x0, ridgeY, rcz, x1, ridgeY, rcz, 0, ny, -nz, rgb);
      // Gable end triangles
      const gRgb = PAL.extWall;
      pos.push(x0, topY, z0, x0, topY, z1, x0, ridgeY, rcz, x1, topY, z1, x1, topY, z0, x1, ridgeY, rcz);
      norm.push(-1, 0, 0, -1, 0, 0, -1, 0, 0, 1, 0, 0, 1, 0, 0, 1, 0, 0);
      for (let i = 0; i < 6; i++) col.push(gRgb[0], gRgb[1], gRgb[2]);
    } else {
      const half = (x1 - x0) * 0.5;
      const len = Math.hypot(half, pitchH) || 1;
      const ny = half / len, nx = pitchH / len;
      pushQuad(x1, topY, z0, x1, topY, z1, rcx, ridgeY, z1, rcx, ridgeY, z0, nx, ny, 0, rgb);
      pushQuad(x0, topY, z1, x0, topY, z0, rcx, ridgeY, z0, rcx, ridgeY, z1, -nx, ny, 0, rgb);
      const gRgb = PAL.extWall;
      pos.push(x0, topY, z0, x1, topY, z0, rcx, ridgeY, z0, x1, topY, z1, x0, topY, z1, rcx, ridgeY, z1);
      norm.push(0, 0, -1, 0, 0, -1, 0, 0, -1, 0, 0, 1, 0, 0, 1, 0, 0, 1);
      for (let i = 0; i < 6; i++) col.push(gRgb[0], gRgb[1], gRgb[2]);
    }
  }

  return { pos, norm, col, pushBox, pushPitchedRoof };
}

function polyBounds(pts) {
  let minX = Infinity, minZ = Infinity, maxX = -Infinity, maxZ = -Infinity;
  for (const p of pts || []) {
    const x = Number(p[0] || 0), z = Number(p[1] || 0);
    if (x < minX) minX = x; if (x > maxX) maxX = x;
    if (z < minZ) minZ = z; if (z > maxZ) maxZ = z;
  }
  return isFinite(minX) ? { minX, minZ, maxX, maxZ } : { minX: 0, minZ: 0, maxX: 10, maxZ: 10 };
}

function extractEdges(outline) {
  const out = [];
  const pts = outline || [];
  for (let i = 0; i < pts.length; i++) {
    const a = pts[i], b = pts[(i + 1) % pts.length];
    const ax = Number(a[0] || 0), az = Number(a[1] || 0);
    const bx = Number(b[0] || 0), bz = Number(b[1] || 0);
    if (Math.abs(az - bz) <= 0.06 && Math.abs(bx - ax) > 0.06) {
      out.push({ axis: 'x', line: az, s0: Math.min(ax, bx), s1: Math.max(ax, bx) });
    } else if (Math.abs(ax - bx) <= 0.06 && Math.abs(bz - az) > 0.06) {
      out.push({ axis: 'z', line: ax, s0: Math.min(az, bz), s1: Math.max(az, bz) });
    }
  }
  return out;
}

function openingsOnEdge(openings, edge) {
  const hits = [];
  for (const op of openings || []) {
    if (String(op.axis || 'x').toLowerCase() !== edge.axis) continue;
    if (Math.abs(Number(op.line || 0) - edge.line) > 0.35) continue;
    const a = Number(op.start || 0);
    const b = a + Math.max(0.4, Number(op.width || 1));
    const ca = Math.max(edge.s0, a), cb = Math.min(edge.s1, b);
    if (cb - ca > 0.15) hits.push({ start: ca, end: cb, op });
  }
  hits.sort((u, v) => u.start - v.start);
  return hits;
}

function buildExteriorWall(b, edge, openings, floorY, wallH, thick) {
  const cuts = openingsOnEdge(openings, edge);
  let cursor = edge.s0;
  const place = (a, z, y0, y1, rgb, t = thick) => {
    const len = z - a, h = y1 - y0;
    if (len <= 0.03 || h <= 0.03) return;
    const mid = (a + z) * 0.5, cy = (y0 + y1) * 0.5;
    if (edge.axis === 'x') b.pushBox(len, h, t, mid, cy, edge.line, rgb);
    else b.pushBox(t, h, len, edge.line, cy, mid, rgb);
  };

  for (const cut of cuts) {
    if (cut.start > cursor + 0.03) place(cursor, cut.start, floorY, floorY + wallH, PAL.extWall);
    const kind = String(cut.op.kind || 'door').toLowerCase();
    const isWin = kind.includes('win') || kind.includes('shop');
    const isArch = kind.includes('arch');
    const sill = isWin ? Math.max(0.2, Number(cut.op.sill ?? (kind.includes('shop') ? 0.4 : 0.9))) : 0;
    const head = Math.min(wallH - 0.15, Math.max(sill + 0.5, Number(cut.op.head || (isArch ? 2.4 : 2.1))));

    if (sill > 0.03) place(cut.start, cut.end, floorY, floorY + sill, PAL.extWall);
    if (wallH - head > 0.03) place(cut.start, cut.end, floorY + head, floorY + wallH, PAL.extWall);

    const fT = thick + 0.05;
    place(cut.start, cut.end, floorY + head - 0.08, floorY + head, PAL.trim, fT);
    if (isWin) {
      place(cut.start, cut.end, floorY + sill, floorY + sill + 0.08, PAL.trim, fT + 0.04);
      place(cut.start + 0.06, cut.end - 0.06, floorY + sill + 0.08, floorY + head - 0.08, PAL.glass, 0.08);
    } else if (!isArch) {
      place(cut.start + 0.06, cut.end - 0.06, floorY, floorY + head - 0.08, PAL.door, 0.1);
    }
    cursor = Math.max(cursor, cut.end);
  }
  if (edge.s1 > cursor + 0.03) place(cursor, edge.s1, floorY, floorY + wallH, PAL.extWall);
}

function detectPitchedRoof(layout) {
  const roofs = Array.isArray(layout.roofs) ? layout.roofs : [];
  for (const r of roofs) {
    const sh = String(r && (r.shape || r.style || '')).toLowerCase();
    if (sh.includes('gable') || sh.includes('hip') || sh.includes('pitch')) return true;
  }
  const spec = String(layout.spec || '').toLowerCase();
  return spec.includes('gable') || spec.includes('pitched') || spec.includes('hip roof');
}

export function buildLayoutMergedGeometry(THREE, layout) {
  if (!layout || !Array.isArray(layout.levels) || !layout.levels.length) return null;
  const b = createBuilder();
  const levels = layout.levels;
  const defaultH = Math.max(2.4, Number(layout.storeyHeight || 3.0));
  const baseB = polyBounds(levels[0].outline);

  // Foundation plinth
  b.pushBox(baseB.maxX - baseB.minX + 0.3, 0.35, baseB.maxZ - baseB.minZ + 0.3,
    (baseB.minX + baseB.maxX) * 0.5, 0.175, (baseB.minZ + baseB.maxZ) * 0.5, PAL.foundation);

  let topY = 0.35;
  for (let i = 0; i < levels.length; i++) {
    const lvl = levels[i];
    const next = levels[i + 1];
    const fy = (lvl.floorY !== undefined && lvl.floorY !== null ? Number(lvl.floorY) : i * defaultH) + 0.35;
    const sh = next && next.floorY !== undefined ? Math.max(2.4, Number(next.floorY) - Number(lvl.floorY || 0)) : defaultH;
    if (fy + sh > topY) topY = fy + sh;

    const lb = polyBounds(lvl.outline);
    b.pushBox(lb.maxX - lb.minX, 0.22, lb.maxZ - lb.minZ,
      (lb.minX + lb.maxX) * 0.5, fy + 0.11, (lb.minZ + lb.maxZ) * 0.5, PAL.slab);

    for (const edge of extractEdges(lvl.outline)) {
      buildExteriorWall(b, edge, lvl.openings, fy, sh, 0.26);
    }
  }

  // Roof + parapet or gable pitch
  const topLvl = levels[levels.length - 1];
  const tb = polyBounds(topLvl.outline);
  const rw = Math.max(2, tb.maxX - tb.minX), rd = Math.max(2, tb.maxZ - tb.minZ);
  const rcx = (tb.minX + tb.maxX) * 0.5, rcz = (tb.minZ + tb.maxZ) * 0.5;
  b.pushBox(rw + 0.2, 0.22, rd + 0.2, rcx, topY + 0.11, rcz, PAL.roofFlat);

  if (detectPitchedRoof(layout)) {
    const pitchH = Math.min(4.2, Math.max(1.4, Math.min(rw, rd) * 0.26));
    b.pushPitchedRoof(rcx, rcz, rw, rd, topY + 0.18, pitchH, PAL.roofPitch);
  } else {
    for (const edge of extractEdges(topLvl.outline)) {
      const len = edge.s1 - edge.s0, mid = (edge.s0 + edge.s1) * 0.5;
      if (edge.axis === 'x') b.pushBox(len + 0.24, 0.7, 0.24, mid, topY + 0.35, edge.line, PAL.extWall);
      else b.pushBox(0.24, 0.7, len + 0.24, edge.line, topY + 0.35, mid, PAL.extWall);
    }
  }

  // Canopies & sign bands
  const ext = layout.exterior || {};
  for (const c of ext.canopies || []) {
    if (!Array.isArray(c.rect) || c.rect.length < 4) continue;
    const x0 = Math.min(c.rect[0], c.rect[2]), x1 = Math.max(c.rect[0], c.rect[2]);
    const z0 = Math.min(c.rect[1], c.rect[3]), z1 = Math.max(c.rect[1], c.rect[3]);
    const y = Number(c.levelY || 0) + Number(c.height || 2.6) + 0.35;
    b.pushBox(x1 - x0, Math.max(0.18, Number(c.thickness || 0.25)), z1 - z0, (x0 + x1) * 0.5, y, (z0 + z1) * 0.5, PAL.canopy);
    for (const pp of c.postPositions || []) {
      const ph = Math.max(0.5, y - 0.35);
      b.pushBox(0.16, ph, 0.16, Number(pp[0] || 0), 0.35 + ph * 0.5, Number(pp[1] || 0), PAL.trim);
    }
  }
  for (const sb of ext.signBands || []) {
    const axis = String(sb.axis || 'x').toLowerCase();
    const w = Math.max(0.5, Number(sb.width || 2)), h = Math.max(0.3, Number(sb.height || 0.8));
    const y = Number(sb.bottomY || 3) + h * 0.5 + 0.35;
    if (axis === 'x') b.pushBox(w, h, 0.16, Number(sb.start || 0) + w * 0.5, y, Number(sb.line || 0) - 0.12, PAL.sign);
    else b.pushBox(0.16, h, w, Number(sb.line || 0) - 0.12, y, Number(sb.start || 0) + w * 0.5, PAL.sign);
  }

  if (b.pos.length < 9) return null;
  const geo = new THREE.BufferGeometry();
  geo.setAttribute('position', new THREE.Float32BufferAttribute(b.pos, 3));
  geo.setAttribute('normal', new THREE.Float32BufferAttribute(b.norm, 3));
  geo.setAttribute('color', new THREE.Float32BufferAttribute(b.col, 3));
  geo.computeBoundingBox();
  const bb = geo.boundingBox;
  const cx = (bb.min.x + bb.max.x) * 0.5;
  const cz = (bb.min.z + bb.max.z) * 0.5;
  geo.translate(-cx, -bb.min.y, -cz);
  geo.computeBoundingBox();
  geo.computeBoundingSphere();
  const sz = geo.boundingBox.getSize(new THREE.Vector3());
  return { geometry: geo, width: Math.max(1, sz.x), depth: Math.max(1, sz.z), height: Math.max(1, sz.y) };
}
