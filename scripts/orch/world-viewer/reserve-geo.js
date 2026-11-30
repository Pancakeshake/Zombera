/* reserve-geo.js - Procedural vertex-colored geometries for Community Nature Reserve /
   Greenbelt Park dressing (compacted gravel walking trails, octagonal lookout clearings
   with planter & radial benches, and terrain-hugging meadow/wildflower ground-cover patches). */

function paintGeo(THREE, geo, hex) {
  const g = geo.index ? geo.toNonIndexed() : geo.clone();
  if (!g.getAttribute('normal')) g.computeVertexNormals();
  const cnt = g.getAttribute('position').count, col = new THREE.Color(hex), arr = new Float32Array(cnt * 3);
  for (let i = 0; i < cnt; i++) { arr[i * 3] = col.r; arr[i * 3 + 1] = col.g; arr[i * 3 + 2] = col.b; }
  g.setAttribute('color', new THREE.BufferAttribute(arr, 3));
  geo.dispose();
  return g;
}

function mergePainted(THREE, parts) {
  let totalVerts = 0, off = 0;
  for (const p of parts) totalVerts += p.getAttribute('position').count;
  const pos = new Float32Array(totalVerts * 3), norm = new Float32Array(totalVerts * 3), col = new Float32Array(totalVerts * 3);
  for (const p of parts) {
    const pa = p.getAttribute('position').array;
    pos.set(pa, off); norm.set(p.getAttribute('normal').array, off); col.set(p.getAttribute('color').array, off);
    off += pa.length; p.dispose();
  }
  const out = new THREE.BufferGeometry();
  out.setAttribute('position', new THREE.BufferAttribute(pos, 3));
  out.setAttribute('normal', new THREE.BufferAttribute(norm, 3));
  out.setAttribute('color', new THREE.BufferAttribute(col, 3));
  out.computeBoundingBox(); out.computeBoundingSphere();
  return out;
}

function boxPart(THREE, w, h, d, x, y, z, hex) {
  const g = new THREE.BoxGeometry(w, h, d);
  g.translate(x, y, z);
  return paintGeo(THREE, g, hex);
}

function cylPart(THREE, rTop, rBot, h, segs, x, y, z, hex, rotY = 0) {
  const g = new THREE.CylinderGeometry(rTop, rBot, h, segs);
  if (rotY) g.rotateY(rotY);
  g.translate(x, y, z);
  return paintGeo(THREE, g, hex);
}

function makeReserveTrail(THREE) {
  // World-dressing seats polylines at seatY = avgEnd - max(0.14, maxDip + 0.08) and scales local Z by step/cos(pitch).
  // Elevated crowned gravel tread (+0.42m above seatY = +0.28m above terrainY) with stepped shoulders, deep -0.68m
  // side skirts, and 1.18x longitudinal overlap prevents grass poke-through on crests/cross-slopes and seams on curves.
  const parts = [
    boxPart(THREE, 2.46, 1.07, 1.18, 0, -0.115, 0, 0xc7b898),      // crowned compacted gravel tread (top +0.42, bot -0.65)
    boxPart(THREE, 0.34, 1.01, 1.16, -1.37, -0.145, 0, 0xb5a687),  // left gravel shoulder (top +0.36, bot -0.65)
    boxPart(THREE, 0.34, 1.01, 1.16, 1.37, -0.145, 0, 0xb5a687),   // right gravel shoulder (top +0.36, bot -0.65)
    boxPart(THREE, 0.34, 0.96, 1.14, -1.68, -0.20, 0, 0x8f8368),   // left crushed-earth verge skirt (top +0.28, bot -0.68)
    boxPart(THREE, 0.34, 0.96, 1.14, 1.68, -0.20, 0, 0x8f8368)     // right crushed-earth verge skirt (top +0.28, bot -0.68)
  ];
  return mergePainted(THREE, parts);
}

function makeReserveClearing(THREE) {
  // Civic octagonal compacted-stone lookout clearing (r=6.8m) + timber-rimmed mulch planter + 4 benches
  const parts = [
    cylPart(THREE, 6.7, 7.1, 0.70, 8, 0, -0.21, 0, 0xc5b89c, Math.PI / 8),
    cylPart(THREE, 7.15, 7.45, 0.62, 8, 0, -0.25, 0, 0x90856d, Math.PI / 8),
    cylPart(THREE, 2.15, 2.28, 0.46, 8, 0, 0.24, 0, 0x7d7465, Math.PI / 8),
    cylPart(THREE, 1.85, 1.90, 0.42, 8, 0, 0.28, 0, 0x4c3d2d, Math.PI / 8)
  ];
  // Central low ornamental foliage cluster inside planter
  for (const [r, x, y, z, hex] of [[0.82, 0, 0.78, 0, 0x3f7136], [0.58, 0.68, 0.66, 0.35, 0x4e8242], [0.54, -0.62, 0.64, -0.40, 0x35612e]]) {
    const s = new THREE.DodecahedronGeometry(r, 0); s.scale(1.15, 0.78, 1.15); s.translate(x, y, z);
    parts.push(paintGeo(THREE, s, hex));
  }
  // 4 radial park benches around outer clearing rim
  for (let i = 0; i < 4; i++) {
    const ang = (i + 0.5) * Math.PI * 0.5, br = 4.65;
    const seat = new THREE.BoxGeometry(1.9, 0.12, 0.54); seat.translate(0, 0.56, 0); seat.rotateY(ang + Math.PI * 0.5); seat.translate(Math.cos(ang) * br, 0, Math.sin(ang) * br);
    const back = new THREE.BoxGeometry(1.9, 0.40, 0.10); back.translate(0, 0.80, -0.24); back.rotateY(ang + Math.PI * 0.5); back.translate(Math.cos(ang) * br, 0, Math.sin(ang) * br);
    parts.push(paintGeo(THREE, seat, 0x7a593a), paintGeo(THREE, back, 0x6b4d32));
  }
  return mergePainted(THREE, parts);
}

function makeReserveMeadow(THREE) {
  // Subtle organic multi-lobed wildflower & dry-meadow ground-cover bed with deep terrain skirt (-0.58m)
  const parts = [
    cylPart(THREE, 3.2, 3.7, 0.72, 7, 0, -0.26, 0, 0x627d3b, 0.2),
    cylPart(THREE, 2.5, 2.95, 0.70, 7, 2.2, -0.27, 1.15, 0x8d8943, 0.7),
    cylPart(THREE, 2.4, 2.85, 0.70, 7, -2.0, -0.27, 1.40, 0x54703e, 1.2)
  ];
  for (const [r, x, y, z, hex] of [
    [0.58, 0.7, 0.22, -0.5, 0x9e9447], [0.50, -1.2, 0.20, 0.9, 0x496b33],
    [0.48, 2.1, 0.21, 1.2, 0xaa9c50], [0.46, -0.4, 0.19, -1.5, 0x5d7a3c]
  ]) {
    const s = new THREE.DodecahedronGeometry(r, 0); s.scale(1.35, 0.48, 1.25); s.translate(x, y, z);
    parts.push(paintGeo(THREE, s, hex));
  }
  return mergePainted(THREE, parts);
}

export function makeReserveGeo(THREE, lowerPrefab) {
  if (lowerPrefab.includes('reserve_trail')) return makeReserveTrail(THREE);
  if (lowerPrefab.includes('reserve_clearing')) return makeReserveClearing(THREE);
  if (lowerPrefab.includes('reserve_meadow')) return makeReserveMeadow(THREE);
  return null;
}
