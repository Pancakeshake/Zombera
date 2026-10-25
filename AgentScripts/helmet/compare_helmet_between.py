"""Compare one helmet object between two blends: vertex positions, UV layout, shading flags.

    blender -b <a.blend> --python AgentScripts/helmet/compare_helmet_between.py -- \
        <b.blend> [object-name]

Written to answer a question two renders disagreed on: `case-tex-build62.blend` and `case-tex-shipped.blend`
report the SAME uv area (0.5190), the SAME material and the SAME image sizes, yet one renders mottled and
the other does not. Identical totals are not identical data - so compare the arrays.
"""

import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
b_path = args[0]
name = args[1] if len(args) > 1 else "Swat Helmet_M"

a = bpy.data.objects.get(name)
if a is None:
    raise SystemExit("%r not in the current file" % name)
am = a.data
a_uv = [uv.name for uv in am.uv_layers]
a_smooth = [p.use_smooth for p in am.polygons]
a_custom = am.has_custom_normals if hasattr(am, "has_custom_normals") else None
a_co = [v.co.copy() for v in am.vertices]

before = set(bpy.data.objects.keys())
with bpy.data.libraries.load(b_path, link=False) as (src, dst):
    if name not in src.objects:
        raise SystemExit("%r not in %s" % (name, b_path))
    dst.objects = [name]
b = dst.objects[0]
bm = b.data
b_uv = [uv.name for uv in bm.uv_layers]

print("A  uv layers %s  verts %d  polys %d  custom_normals=%s"
      % (a_uv, len(am.vertices), len(am.polygons), a_custom))
print("B  uv layers %s  verts %d  polys %d  custom_normals=%s"
      % (b_uv, len(bm.vertices), len(bm.polygons),
        bm.has_custom_normals if hasattr(bm, "has_custom_normals") else None))

if len(am.vertices) == len(bm.vertices):
    d = max((x.co - y.co).length for x, y in zip(am.vertices, bm.vertices))
    print("VERTEX max |A-B| = %.6f m" % d)
else:
    print("VERTEX count differs")

ua, ub = am.uv_layers.active, bm.uv_layers.active
if ua is not None and ub is not None and len(ua.data) == len(ub.data):
    du = max((ua.data[i].uv - ub.data[i].uv).length for i in range(len(ua.data)))
    print("UV max |A-B| = %.6f" % du)
else:
    print("UV layers not comparable")

sa = sum(1 for p in am.polygons if p.use_smooth)
sb = sum(1 for p in bm.polygons if p.use_smooth)
print("FLAT/SMOOTH A smooth=%d/%d  B smooth=%d/%d" % (sa, len(am.polygons), sb, len(bm.polygons)))
print("DONE_BETWEEN")
