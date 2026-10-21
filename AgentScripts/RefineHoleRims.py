"""Evenly populate the rim of a hand-cut hole, so the opening can actually be joined.

The user knifed the crotch open on pants_09 and asked for vertices on the skin "roughly where all the holes are".
Measured on their edit: the crotch hole has 67 boundary edges but a MEDIAN rim edge of 14.3 mm and a MAXIMUM of
107.5 mm, mixed with 1.6 mm slivers. A rim like that cannot be stitched - there is no vertex along the long span,
and the slivers give nothing to work with.

This subdivides only the rim edges of the holes inside a z band (so hems and the waistband, which are supposed to
be open, are left alone), repeatedly halving anything longer than a target length. New vertices land ON the
existing edge, so they are on the surface by construction, and bmesh interpolates the loop UVs.

Run:
  blender --background <edited.blend> --python AgentScripts/RefineHoleRims.py -- `
      <out.blend> [object] [z-min] [z-max] [target]
"""

import os
import sys

import bmesh
import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
out_path = args[0] if args else r"A:\Zombera\clothes-fit\hole-rims.blend"
name = args[1] if len(args) > 1 else "pants_09"
z_min = float(args[2]) if len(args) > 2 else 0.55
z_max = float(args[3]) if len(args) > 3 else 1.00
target = float(args[4]) if len(args) > 4 else 0.020

obj = bpy.data.objects.get(name)
if obj is None:
    raise SystemExit("%s missing" % name)

# The edited file was saved with the object still in Edit mode, and bmesh.to_mesh refuses that with
# "Mesh is in editmode". Drop back to Object mode first.
if obj.mode == "EDIT":
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    bpy.ops.object.mode_set(mode="OBJECT")
    print("  left Edit mode on %s" % name)

bm = bmesh.new()
bm.from_mesh(obj.data)
uv_layer = bm.loops.layers.uv.active
if uv_layer is None:
    raise SystemExit("no UV layer")


def holes_in_band():
    boundary = [e for e in bm.edges if len(e.link_faces) == 1]
    out = []
    for e in boundary:
        z = (e.verts[0].co.z + e.verts[1].co.z) * 0.5
        if z_min <= z <= z_max:
            out.append(e)
    return out


rim = holes_in_band()
if not rim:
    raise SystemExit("no boundary edges in the z band")
before = sorted(e.calc_length() for e in rim)
print("rim edges in band: %d, median %.4f, max %.4f"
      % (len(rim), before[len(before) // 2], before[-1]))

passes = 0
while passes < 8:
    rim = holes_in_band()
    long_edges = [e for e in rim if e.calc_length() > target]
    if not long_edges:
        break
    bmesh.ops.subdivide_edges(bm, edges=long_edges, cuts=1, use_grid_fill=False)
    bm.verts.ensure_lookup_table()
    bm.edges.ensure_lookup_table()
    bm.faces.ensure_lookup_table()
    passes += 1
    print("  pass %d: split %d edges over %.3f m" % (passes, len(long_edges), target))

rim = holes_in_band()
after = sorted(e.calc_length() for e in rim)
print("rim now: %d edges, median %.4f, max %.4f" % (len(rim), after[len(after) // 2], after[-1]))
print("mesh: %d verts, %d faces (was %d / %d)"
      % (len(bm.verts), len(bm.faces), len(obj.data.vertices), len(obj.data.polygons)))

bm.normal_update()
bm.to_mesh(obj.data)
bm.free()
obj.data.update()

if obj.data.uv_layers.active is None:
    raise SystemExit("UV layer lost")

bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(out_path))
print("SAVED %s" % out_path)
print("PROBE_DONE")
