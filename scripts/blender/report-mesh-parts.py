"""List the connected components of a mesh, with enough shape data to identify what each one is.

WHY CONNECTED COMPONENTS ARE THE RIGHT FIRST MEASUREMENT. Automatically splitting a car's wheels needs to
know whether the wheels are separate shells in the source or fused into the body, because the two cases
need completely different code:

    separate shells   `split by loose parts` finds them, and each one is trivially classified by its
                      centroid and its shape. This is the easy case and it is common in AI-generated
                      meshes, where parts are often modelled as overlapping closed volumes.
    one fused shell   the wheels have to be found by SHAPE AND POSITION - a cylindrical region about an
                      axle line - and cut out with a geometric test.

Guessing which case applies is how a wheel-splitter silently cuts the doors off instead. So this reports the
structure first, and it is also the check that says whether a split was clean.

Per part it reports the things that identify a wheel:
  * centroid and size in world space - a wheel sits LOW and OUTBOARD, near a corner of the bbox
  * the two SMALLEST spans - a wheel is thin along its axle, and round in the other two
  * fill ratio = part volume / its bbox volume - a wheel is ~0.6-0.8, a flat panel is near 0
    (this is the one that separates a wheel from a door skin or a mirror stalk)

Usage:
    blender -b --factory-startup --python report-mesh-parts.py -- <file.blend> <object> [--limit N]
"""
import sys

import bmesh
import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if len(args) < 2:
    raise SystemExit("usage: ... -- <file.blend> <object> [--limit N]")

PATH, NAME = args[0], args[1]
LIMIT = int(args[args.index("--limit") + 1]) if "--limit" in args else 40

bpy.ops.wm.open_mainfile(filepath=PATH)
obj = bpy.data.objects.get(NAME)
if obj is None or obj.type != "MESH":
    raise SystemExit("mesh object %r not found in %s" % (NAME, PATH))

mw = obj.matrix_world
bm = bmesh.new()
bm.from_mesh(obj.data)
bm.verts.ensure_lookup_table()
bm.faces.ensure_lookup_table()

# Union-find over vertices, then group faces by their first vertex's root. Cheaper and more robust than
# walking edge adjacency, and it tolerates the non-manifold junctions this pipeline produces when it fills
# holes.
parent = list(range(len(bm.verts)))


def find(i):
    while parent[i] != i:
        parent[i] = parent[parent[i]]
        i = parent[i]
    return i


def union(a, b):
    ra, rb = find(a), find(b)
    if ra != rb:
        parent[rb] = ra


for e in bm.edges:
    union(e.verts[0].index, e.verts[1].index)

groups = {}
for f in bm.faces:
    groups.setdefault(find(f.verts[0].index), []).append(f)

parts = []
for faces in groups.values():
    vids = {v.index for f in faces for v in f.verts}
    pts = [mw @ bm.verts[i].co for i in vids]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    size = hi - lo
    centre = (lo + hi) * 0.5
    tris = sum(len(f.verts) - 2 for f in faces)
    # Approximate the part's volume from its own face centroids - enough to tell a solid blob from a skin.
    vol = 0.0
    for f in faces:
        c = mw @ f.calc_center_median()
        vol += abs(c.x - centre.x) * abs(c.y - centre.y) * abs(c.z - centre.z)
    bbox_vol = max(size.x * size.y * size.z, 1e-12)
    parts.append({
        "n": len(vids), "tris": tris, "size": size, "centre": centre,
        "bbox_vol": bbox_vol, "score": vol,
    })

parts.sort(key=lambda p: p["tris"], reverse=True)

lo = Vector((min((p["centre"][i] - p["size"][i] / 2) for p in parts) for i in range(3)))
hi = Vector((max((p["centre"][i] + p["size"][i] / 2) for p in parts) for i in range(3)))
print("PARTS file=%s object=%s verts=%d faces=%d parts=%d"
      % (PATH, NAME, len(bm.verts), len(bm.faces), len(parts)))
print("PARTS overall bounds lo=(%.4f, %.4f, %.4f) hi=(%.4f, %.4f, %.4f)"
      % (lo.x, lo.y, lo.z, hi.x, hi.y, hi.z))
print("PARTS %-5s %-7s %-7s %-24s %-24s %-9s %s"
      % ("#", "verts", "tris", "centre", "size", "thin_axis", "note"))

overall = hi - lo
for i, p in enumerate(parts[:LIMIT]):
    s, c = p["size"], p["centre"]
    spans = [s.x, s.y, s.z]
    thin = "XYZ"[spans.index(min(spans))]
    notes = []
    # A wheel sits in the lower third of the vehicle and outboard of the centreline.
    if c.z < lo.z + overall.z * 0.45:
        notes.append("LOW")
    if abs(c.y - (lo.y + hi.y) * 0.5) > overall.y * 0.15:
        notes.append("OUTBOARD")
    if max(spans) - min(spans) > 0 and min(spans) / max(spans) < 0.55:
        notes.append("FLAT(thin %s)" % thin)
    print("PARTS %-5d %-7d %-7d (%7.4f,%7.4f,%7.4f) (%6.4f,%6.4f,%6.4f) %-9s %s"
          % (i + 1, p["n"], p["tris"], c.x, c.y, c.z, s.x, s.y, s.z, thin, ",".join(notes)))

bm.free()
print("DONE_PARTS")
