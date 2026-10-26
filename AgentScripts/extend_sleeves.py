"""Grow a garment's SLEEVES down the arm, as source geometry, with UVs copied from the cuff.

WHY THIS IS AUTHORING AND NOT PLACEMENT. The police shirt's sleeve ends at the deltoid - there is no sleeve edge to
re-place, no boundary loop to extend and no length parameter that reaches it (measured: the whole garment is a
closed shell, and every hem/length knob on the fit moves the body, not the arms). A short sleeve that has to reach
the upper arm needs geometry, so it is generated here, once, on the extracted source; the fit then places and
conforms it like any other sleeve.

HOW. For each side, the sleeve's distal end is the cluster of vertices at the extremes of that arm's own axis. That
band is lifted into an ordered ring, then swept further along the axis in `rings` steps, each ring scaled toward
the arm's own taper and its colour taken from the cuff's UV - so the new cloth reads as a continuation of the
sleeve rather than as a blank tube. The end is capped so the surface stays closed, which is what the remesher and
the bake both want (an open end bakes black and remeshes into a ragged hole).

    blender -b <source.blend> --python AgentScripts/extend_sleeves.py -- \
        --object Police_Shirt --output <out.blend> --reach 0.30 --rings 6

`--reach` is metres of NEW sleeve along each arm, measured in the source's own frame; report prints what it
actually added so the fit's result can be checked against it.
"""
import math
import sys

import bmesh
import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []


def opt(name, default):
    return args[args.index(name) + 1] if name in args else default


BLEND = opt("--blend", "")
NAME = opt("--object", "")
OUT = opt("--output", "")
REACH = float(opt("--reach", "0.0"))
RINGS = int(opt("--rings", "6"))
BAND = float(opt("--band", "0.05"))

if not NAME or not OUT:
    raise SystemExit("--object and --output are required")
if BLEND:
    bpy.ops.wm.open_mainfile(filepath=BLEND)

ob = bpy.data.objects.get(NAME)
if ob is None or ob.type != "MESH":
    raise SystemExit("object %r is not a mesh in %s" % (NAME, BLEND or bpy.data.filepath))

if REACH <= 0.0:
    print("SLEEVE|%s|skipped (reach 0)" % NAME)
    print("SLEEVE_END")
    raise SystemExit(0)

mesh = ob.data
uv_layer = mesh.uv_layers.active
bm = bmesh.new()
bm.from_mesh(mesh)
bm.verts.ensure_lookup_table()
uv_lay = bm.loops.layers.uv.active

# The arms run along X in this asset's authored frame; the sleeve end on each side is the band of vertices at that
# side's extreme. The torso never reaches that far, so a plain per-axis extreme is enough and does not need the rig.
co = [v.co.copy() for v in bm.verts]
xs = [p.x for p in co]
centre_x = (min(xs) + max(xs)) / 2.0
added = {}
for side, sign in (("left", -1.0), ("right", 1.0)):
    extreme = max((p.x * sign for p in co))
    # THE DISTANCE FROM THE GARMENT'S CENTRE, with no per-side sign trickery: the first version multiplied the
    # comparison by the side's sign, so the LEFT side was always "short" and skipped while the right worked -
    # measured, "left SKIP: no arm along this axis (extreme 0.481 vs centre -0.001)".
    if abs(extreme - centre_x) < 0.15:
        print("SLEEVE|%s|%s|SKIP: no arm along this axis (extreme %.3f vs centre %.3f)"
              % (NAME, side, extreme, centre_x))
        continue
    # ADAPTIVE BAND: the two sleeves of an imported garment do not carry the same number of vertices, and a fixed
    # band skipped the left one outright - "left SKIP: only 4 vertices at the sleeve end" against 6 on the right.
    # Widen until the ring is usable rather than dropping a sleeve.
    band = BAND
    band_idx = [i for i, p in enumerate(co) if p.x * sign >= extreme - band]
    for _ in range(5):
        if len(band_idx) >= 6:
            break
        band *= 1.6
        band_idx = [i for i, p in enumerate(co) if p.x * sign >= extreme - band]
    if len(band_idx) < 4:
        print("SLEEVE|%s|%s|SKIP: only %d vertices at the sleeve end" % (NAME, side, len(band_idx)))
        continue
    # order the band into a ring about the arm axis, so bridged faces do not cross the tube
    centroid = sum((co[i] for i in band_idx), Vector()) / len(band_idx)
    axis = Vector((sign, 0.0, 0.0))
    up = Vector((0.0, 0.0, 1.0))
    right = axis.cross(up).normalized()
    up2 = right.cross(axis).normalized()
    ordered = sorted(band_idx, key=lambda i: math.atan2((co[i] - centroid).dot(up2),
                                                        (co[i] - centroid).dot(right)))
    radius = sum(((co[i] - centroid) - axis * ((co[i] - centroid).dot(axis))).length for i in ordered) / len(ordered)
    print("SLEEVE|%s|%s|ring=%d|radius=%.4f|reach=%.3f|rings=%d"
          % (NAME, side, len(ordered), radius, REACH, RINGS))

    # UVs at the cuff, in the same order, so each new ring inherits the sleeve's own colour
    bm.verts.ensure_lookup_table()      # adding vertices invalidates the index table; the FIRST ring is read
    uvs = []
    for i in ordered:
        v = bm.verts[i]
        loop = next((l for l in v.link_loops if l.face is not None), None)
        uvs.append(loop[uv_lay].uv.copy() if loop is not None else Vector((0.0, 0.0)))

    previous = [bm.verts[i] for i in ordered]
    steps = max(1, RINGS)
    for k in range(1, steps + 1):
        t = k / float(steps)
        shrink = 1.0 - 0.18 * t          # a sleeve narrows toward its cuff; 18 % over the added length
        offset = axis * (REACH * t)
        ring = []
        for j, i in enumerate(ordered):
            radial = (co[i] - centroid) - axis * ((co[i] - centroid).dot(axis))
            pos = centroid + axis * ((co[i] - centroid).dot(axis)) + radial * shrink + offset
            ring.append(bm.verts.new(pos))
        bm.verts.ensure_lookup_table()
        for j in range(len(ring)):
            a, b = previous[j], previous[(j + 1) % len(ring)]
            c, d = ring[(j + 1) % len(ring)], ring[j]
            try:
                face = bm.faces.new((a, b, c, d))
            except ValueError:
                continue
            for loop, uv in zip(face.loops, (uvs[j], uvs[(j + 1) % len(ring)],
                                             uvs[(j + 1) % len(ring)], uvs[j])):
                loop[uv_lay].uv = uv
        previous = ring
    try:
        cap = bm.faces.new(previous)
        for loop, uv in zip(cap.loops, uvs):
            loop[uv_lay].uv = uv
    except ValueError:
        pass
    added[side] = len(ordered)

bm.to_mesh(mesh)
bm.free()
mesh.update()
print("SLEEVE|%s|done|added=%s|verts=%d|faces=%d" % (NAME, added, len(mesh.vertices), len(mesh.polygons)))

for other in list(bpy.data.objects):
    if other is not ob:
        bpy.data.objects.remove(other, do_unlink=True)
bpy.context.preferences.filepaths.save_version = 0
bpy.ops.wm.save_as_mainfile(filepath=OUT)
print("SLEEVE|saved=%s" % OUT)
print("SLEEVE_END")
