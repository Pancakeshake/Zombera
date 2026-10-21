"""Establish which way the character faces, from the skeleton, before any export assumes an axis.

WHY THIS IS WORTH A STEP OF ITS OWN. The exported mesh has to be in UMA's mesh space, and a model rotated
180 degrees front-to-back is almost invisible to a bounding-box check - a torso is roughly elliptical, so a
reversed garment still has near-identical extents and still "roughly covers" the body. The earlier garment
exporter hit exactly this and only caught it by measuring nearest-neighbour distance to the race's body.

Nothing here needs that much machinery. Two bones answer it outright:

  * foot -> toe is the FORWARD direction, because toes point where the character looks;
  * left foot vs right foot is the LEFT-RIGHT axis.

Print them in WORLD space (the armature carries a rotation as well as its 0.01 scale, so bone-local axes are
not world axes and reading head_local directly is what makes this confusing).
"""

import bpy
from mathutils import Vector

LIGHT = r"A:\Zombera\artifacts\uma-export\garment_light.blend"

bpy.ops.wm.open_mainfile(filepath=LIGHT)
armature = bpy.data.objects["Hips"]
world = armature.matrix_world


def head(name):
    bone = armature.data.bones.get(name)
    if bone is None:
        return None
    return world @ bone.head_local


print("armature matrix_world:")
for row in world:
    print("   [%9.5f %9.5f %9.5f %9.5f]" % (row.x, row.y, row.z, row.w))
print("")

WATCH = ["LowerBack", "Spine", "Spine1", "Neck", "Head", "NoseTopAdjust",
         "LeftShoulder", "RightShoulder", "LeftArm", "RightArm",
         "LeftHand", "RightHand", "LeftUpLeg", "RightUpLeg",
         "LeftFoot", "RightFoot", "LeftToeBase", "RightToeBase"]

print("%-20s %10s %10s %10s" % ("bone (world head)", "x", "y", "z"))
positions = {}
for name in WATCH:
    point = head(name)
    if point is None:
        print("%-20s %10s" % (name, "ABSENT"))
        continue
    positions[name] = point
    print("%-20s %10.4f %10.4f %10.4f" % (name, point.x, point.y, point.z))
print("")

# ------------------------------------------------------------------ the decisive directions
for side in ("Left", "Right"):
    foot = positions.get(side + "Foot")
    toe = positions.get(side + "ToeBase")
    if foot is None or toe is None:
        continue
    direction = (toe - foot)
    flat = Vector((direction.x, direction.y, 0.0))
    if flat.length > 1e-6:
        flat.normalize()
    print("%sFoot -> %sToeBase  delta=(%+.4f, %+.4f, %+.4f)  flat dir=(%+.3f, %+.3f)  |flat|=%.4f m"
          % (side, side, direction.x, direction.y, direction.z, flat.x, flat.y, direction.length))

lhip, rhip = positions.get("LeftUpLeg"), positions.get("RightUpLeg")
if lhip and rhip:
    delta = rhip - lhip
    print("LeftUpLeg -> RightUpLeg  delta=(%+.4f, %+.4f, %+.4f)  separation=%.4f m"
          % (delta.x, delta.y, delta.z, delta.length))

lfoot, rfoot = positions.get("LeftFoot"), positions.get("RightFoot")
if lfoot and rfoot:
    delta = rfoot - lfoot
    print("LeftFoot -> RightFoot    delta=(%+.4f, %+.4f, %+.4f)  separation=%.4f m"
          % (delta.x, delta.y, delta.z, delta.length))

# Where the garments actually sit, in the same space, as a cross-check on the bone reading.
print("")
print("garment centres (world, from vertices):")
for name in ["Shirt_Shell", "Pants_Shell", "BackPack_Retopo.001", "Camo_Hat_Retopo", "Boots"]:
    obj = bpy.data.objects.get(name)
    if obj is None or obj.type != "MESH":
        continue
    points = [obj.matrix_world @ v.co for v in obj.data.vertices]
    lo = Vector((min(p.x for p in points), min(p.y for p in points), min(p.z for p in points)))
    hi = Vector((max(p.x for p in points), max(p.y for p in points), max(p.z for p in points)))
    centre = (lo + hi) * 0.5
    print("  %-20s centre=(%+.4f, %+.4f, %+.4f)  size=(%.3f, %.3f, %.3f)"
          % (name, centre.x, centre.y, centre.z, hi.x - lo.x, hi.y - lo.y, hi.z - lo.z))

print("PROBE_DONE")
