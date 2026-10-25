"""Mean plan radius of the BODY at the torso band, per rig - the reference a girth scale needs.

The fit adapts one uniform scale from the collar-to-hem HEIGHT and nothing else, so a garment authored around a
male torso keeps its male CIRCUMFERENCE on any other body. Height barely differs between the two UMA rigs (1.9928
female against 1.9913 male) while girth does, which is why that scale cannot close the gap. This measures the
quantity the scale would need.

    blender -b <blend> --python AgentScripts\\probe_torso_girth.py -- --bodies UMA_Human_Male,UMA_Human_Female
"""

import sys

import bpy
from mathutils import Vector

argv = sys.argv
tail = argv[argv.index("--") + 1:] if "--" in argv else []
names, z_lo, z_hi, half = [], 1.30, 1.55, 0.20
i = 0
while i < len(tail):
    if tail[i] == "--bodies" and i + 1 < len(tail):
        names = [n.strip() for n in tail[i + 1].split(",") if n.strip()]
        i += 2
    elif tail[i] == "--z" and i + 1 < len(tail):
        z_lo, z_hi = [float(p) for p in tail[i + 1].split(",")]
        i += 2
    elif tail[i] == "--half" and i + 1 < len(tail):
        half = float(tail[i + 1])
        i += 2
    else:
        i += 1

bpy.context.view_layer.update()
for name in names:
    obj = bpy.data.objects.get(name)
    if obj is None or obj.type != "MESH":
        print("GIRTH_MISSING %s" % name, flush=True)
        continue
    matrix = obj.matrix_world
    pts = [matrix @ v.co for v in obj.data.vertices]
    # The spine axis is taken from the body's own band centroid, so a rig parked 1.8 m away in X needs no offset.
    # THE CENTRE COMES FROM THE WHOLE BAND FIRST. The female rig is parked ~1.8 m away in X, so selecting with
    # abs(p.x) < half in WORLD x finds nothing at all - measured GIRTH_EMPTY on her.
    slab = [p for p in pts if z_lo <= p.z <= z_hi]
    if not slab:
        print("GIRTH_EMPTY %s" % name, flush=True)
        continue
    centre = Vector((sum(p.x for p in slab) / len(slab), sum(p.y for p in slab) / len(slab), 1.0))
    band = [p for p in slab if abs(p.x - centre.x) < half]
    if not band:
        print("GIRTH_EMPTY %s" % name, flush=True)
        continue
    radii = [Vector((p.x - centre.x, p.y - centre.y, 0.0)).length for p in band]
    radii.sort()
    print("GIRTH %-18s verts=%-4d mean=%.4f median=%.4f max=%.4f m"
          % (name, len(radii), sum(radii) / len(radii), radii[len(radii) // 2], radii[-1]), flush=True)
print("GIRTH_DONE", flush=True)
