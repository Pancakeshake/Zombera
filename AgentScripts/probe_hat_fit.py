"""How well does the hat actually sit on the head?

The build log already shows something wrong: the crown centroid lands at y +0.0767 while the head centre is at
y -0.0612, so the hat appears to be ~14 cm behind the skull. This measures it properly before anything is moved:

  * the skull point cloud and its bounds (the thing the hat has to cover);
  * the hat's own bounds and the offsets between the two;
  * how far the hat is from the skull - inside it, or floating above it;
  * how much of the skull is uncovered.

Read-only. Run:
  blender --background <build.blend> --python AgentScripts/probe_hat_fit.py -- Camo_Hat_M
"""

import sys

import bpy
from mathutils import Vector

argv = sys.argv
name = (argv[argv.index("--") + 1:] or ["Camo_Hat_M"])[0]
obj = bpy.data.objects.get(name)
if obj is None:
    raise SystemExit("%s missing" % name)

dg = bpy.context.evaluated_depsgraph_get()


def world_mesh(o):
    ev = o.evaluated_get(dg)
    me = ev.to_mesh()
    mw = o.matrix_world
    pts = [mw @ v.co for v in me.vertices]
    ev.to_mesh_clear()
    return pts


rig = next((m.object for m in obj.modifiers if m.type == "ARMATURE" and m.object), None)
body = next(o for o in bpy.data.objects
            if o.type == "MESH" and o.parent is rig and o.name.startswith("UMA_Human"))
head_bone = rig.data.bones.get("Head")
head_z = (rig.matrix_world @ head_bone.head_local).z if head_bone is not None else None

hat = world_mesh(obj)
body_pts = world_mesh(body)
skull = [p for p in body_pts if head_z is not None and p.z >= head_z - 0.02]


def bounds(pts):
    return (min(p.x for p in pts), max(p.x for p in pts),
            min(p.y for p in pts), max(p.y for p in pts),
            min(p.z for p in pts), max(p.z for p in pts))


def centre(pts):
    b = bounds(pts)
    return Vector(((b[0] + b[1]) * 0.5, (b[2] + b[3]) * 0.5, (b[4] + b[5]) * 0.5))


print("=" * 92)
print("%s : %d verts" % (name, len(hat)))
print("=" * 92)
print("  head bone z %.4f, skull points %d" % (head_z if head_z else -1, len(skull)))
hb, sb = bounds(hat), bounds(skull)
print("  hat  x %.3f..%.3f  y %.3f..%.3f  z %.3f..%.3f" % hb)
print("  skull x %.3f..%.3f  y %.3f..%.3f  z %.3f..%.3f" % sb)
hc, sc = centre(hat), centre(skull)
print("  centre offset (hat - skull): dx %+.4f  dy %+.4f  dz %+.4f"
      % (hc.x - sc.x, hc.y - sc.y, hc.z - sc.z))
print("  size hat %.4f x %.4f x %.4f   skull %.4f x %.4f x %.4f"
      % (hb[1] - hb[0], hb[3] - hb[2], hb[5] - hb[4],
         sb[1] - sb[0], sb[3] - sb[2], sb[5] - sb[4]))

# nearest hat vertex for each skull point: is the skull inside the hat or poking through?
covered = 0
gaps = []
for p in skull:
    best = min((p - q).length for q in hat)
    gaps.append(best)
    if p.z > sb[4] + 0.02 and p.z < hb[5] - 0.01:
        covered += 1
gaps.sort()
print("  nearest hat vertex to shield, median %.4f  max %.4f" % (gaps[len(gaps) // 2], gaps[-1]))
print("  skull points whose z is inside the hat's z range: %d of %d" % (covered, len(skull)))

# how many skull points sit OUTSIDE the hat in y (behind or in front of the crown)
behind = sum(1 for p in skull if p.y > hb[3])
front = sum(1 for p in skull if p.y < hb[2])
print("  skull points beyond the hat's y range: %d behind (+y), %d in front (-y)" % (behind, front))
print("PROBE_DONE")
