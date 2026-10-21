"""Compare each Clothes Source garment in the master against its remeshed working file.

The question this answers: is the master's copy of the garment the SAME local geometry as the
padded working file, differing only by an object transform? If so, the working file's matrix_world
(which was captured from the master at extraction time, so it is the authored placement) is the
exact transform needed to put the garment back on the body - no orientation guessing required.

Read-only. Never saves.

Run:
  blender --background --factory-startup --python AgentScripts/probe_clothes_placement.py
"""

import os

import bpy
from mathutils import Vector

MASTER = (r"C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets"
          r"\Master\Master_with_UMA.blend")
WORK = r"A:\Zombera\pants-remesh\work"

# garment -> padded working file (Backpack's deliverable is the 1000 budget, the rest are 500)
FILES = {
    "Backpack": "Backpack_1000_padded.blend",
    "Camo_boots": "Camo_boots_500_padded.blend",
    "Camo_Hat": "Camo_Hat_500_padded.blend",
    "Camo_Pants": "Camo_Pants_500_padded.blend",
    "White_Shirt": "White_Shirt_500_padded.blend",
}


def fmt(v):
    return "(%+.4f, %+.4f, %+.4f)" % (v.x, v.y, v.z)


def local_bbox(obj):
    me = obj.data
    if not me.vertices:
        return None
    xs = [v.co.x for v in me.vertices]
    ys = [v.co.y for v in me.vertices]
    zs = [v.co.z for v in me.vertices]
    return (Vector((min(xs), min(ys), min(zs))), Vector((max(xs), max(ys), max(zs))))


def world_bbox(obj):
    mw = obj.matrix_world
    pts = [mw @ v.co for v in obj.data.vertices]
    xs = [p.x for p in pts]
    ys = [p.y for p in pts]
    zs = [p.z for p in pts]
    return (Vector((min(xs), min(ys), min(zs))), Vector((max(xs), max(ys), max(zs))))


def snapshot(obj):
    lb = local_bbox(obj)
    wb = world_bbox(obj)
    # a handful of vertex coordinates, so identical-local-geometry can be checked directly
    n = len(obj.data.vertices)
    probe_idx = [0, 1, n // 3, (2 * n) // 3, n - 1]
    probes = [tuple(obj.data.vertices[i].co) for i in probe_idx if i < n]
    return {
        "verts": n,
        "polys": len(obj.data.polygons),
        "matrix_world": [tuple(row) for row in obj.matrix_world],
        "local_bbox": lb,
        "world_bbox": wb,
        "probes": probes,
        "uv": len(obj.data.uv_layers),
        "materials": [s.material.name for s in obj.material_slots if s.material],
    }


def show(tag, s):
    print("  %-10s verts=%-6d polys=%-6d uv=%d mats=%s"
          % (tag, s["verts"], s["polys"], s["uv"], ",".join(s["materials"])))
    lb, wb = s["local_bbox"], s["world_bbox"]
    print("             local  %s .. %s" % (fmt(lb[0]), fmt(lb[1])))
    print("             world  %s .. %s   size=(%.4f, %.4f, %.4f)"
          % (fmt(wb[0]), fmt(wb[1]),
             wb[1].x - wb[0].x, wb[1].y - wb[0].y, wb[1].z - wb[0].z))


# ---------------------------------------------------------------- working files

work = {}
print("=" * 100)
print("WORKING FILES (padded deliverables)")
print("=" * 100)
for garment, fname in FILES.items():
    path = os.path.join(WORK, fname)
    if not os.path.exists(path):
        print("  %s: MISSING %s" % (garment, path))
        continue
    bpy.ops.wm.open_mainfile(filepath=path)
    obj = bpy.data.objects.get(garment)
    if obj is None:
        cands = [o.name for o in bpy.data.objects if o.type == "MESH"]
        print("  %s: object not found in %s; meshes=%s" % (garment, fname, cands))
        continue
    s = snapshot(obj)
    work[garment] = s
    print()
    print("  %s   [%s]" % (garment, fname))
    print("             matrix_world loc=%s" % fmt(obj.matrix_world.to_translation()))
    print("             matrix_world scale=%s" % fmt(obj.matrix_world.to_scale()))
    show("work", s)

# ---------------------------------------------------------------- master

print()
print("=" * 100)
print("MASTER - Clothes Source")
print("=" * 100)
bpy.ops.wm.open_mainfile(filepath=MASTER)

master = {}
for garment in FILES:
    obj = bpy.data.objects.get(garment)
    if obj is None:
        print("  %s: MISSING in master" % garment)
        continue
    s = snapshot(obj)
    master[garment] = s
    print()
    print("  %s   collection=%s  parent=%s"
          % (garment, [c.name for c in obj.users_collection],
             obj.parent.name if obj.parent else "-"))
    print("             matrix_world loc=%s" % fmt(obj.matrix_world.to_translation()))
    print("             matrix_world scale=%s" % fmt(obj.matrix_world.to_scale()))
    show("master", s)

# ---------------------------------------------------------------- comparison

print()
print("=" * 100)
print("COMPARISON  local geometry identical?  ->  correction transform")
print("=" * 100)
for garment in FILES:
    if garment not in work or garment not in master:
        print("  %s: incomplete" % garment)
        continue
    w, m = work[garment], master[garment]
    same_verts = w["verts"] == m["verts"]
    same_polys = w["polys"] == m["polys"]
    max_probe_delta = max(
        (Vector(a) - Vector(b)).length for a, b in zip(w["probes"], m["probes"]))
    lb_delta = max(
        (w["local_bbox"][0] - m["local_bbox"][0]).length,
        (w["local_bbox"][1] - m["local_bbox"][1]).length)
    print()
    print("  %s" % garment)
    print("    verts  work=%d master=%d  same=%s" % (w["verts"], m["verts"], same_verts))
    print("    polys  work=%d master=%d  same=%s" % (w["polys"], m["polys"], same_polys))
    print("    probes max delta   = %.6f m" % max_probe_delta)
    print("    local bbox max d   = %.6f m" % lb_delta)
    print("    IDENTICAL LOCAL GEOMETRY: %s"
          % (same_verts and same_polys and max_probe_delta < 1e-5))
    print("    work world bbox  : %s .. %s" % (fmt(w["world_bbox"][0]), fmt(w["world_bbox"][1])))
    print("    master world bbox: %s .. %s" % (fmt(m["world_bbox"][0]), fmt(m["world_bbox"][1])))

print()
print("=" * 100)
print("BODIES")
print("=" * 100)
for name in ("UMA_Human_Male", "UMA_Human_Female"):
    o = bpy.data.objects.get(name)
    if o is None:
        print("  %s MISSING" % name)
        continue
    wb = world_bbox(o)
    print("  %-16s world %s .. %s  height=%.4f  matrix loc=%s scale=%s"
          % (name, fmt(wb[0]), fmt(wb[1]), wb[1].z - wb[0].z,
             fmt(o.matrix_world.to_translation()), fmt(o.matrix_world.to_scale())))

print()
print("PROBE_DONE")
