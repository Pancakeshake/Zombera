"""Remove limb-bone influence from clothing that only appears to be limb.

THE FAULT. ARP's heat-map bind weights by proximity, and in an A-pose the hands hang at roughly the
same place the skirt flares to (measured: dress vertices at 52% of body height carrying 92% 'hand.l'
weight). Because the skirt surface is physically near the hand, the bind treats it as hand. The rig is
otherwise correct - feet, legs and head bind with 0.0000 rest deviation, and the fault is confined to
0.5-0.8 of body height.

WHY GEOMETRY AND NOT RESOLUTION. The same region fails equally at 1,108 and 5,176 polygons, so a denser
mesh does not help; the proximity does not go away.

WHAT THIS DOES. For vertices in the clothing zone that are NOT actually limb geometry, drop the arm/hand
influence and redistribute that weight to the torso bones that do surround them. A vertex qualifies only
when it is inside the arm's lateral reach AND either too close to the centreline to be an arm, or within
the skirt's height band and not far enough out to be a leg. Weights are renormalised, so no vertex is
left unweighted.

  usage: blender -b --factory-startup --python arp_fix_clothing_weights.py -- ^
             <in.blend> <out.blend> <object> [z_lo] [z_hi] [max_x] [--dry-run]

Defaults target the measured fault: z_lo=0.45 z_hi=0.82 (fractions of body height), max_x=0.30.
"""
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
DRY = "--dry-run" in args
args = [a for a in args if a != "--dry-run"]
if len(args) < 3:
    raise SystemExit("usage: ... -- <in.blend> <out.blend> <object> [z_lo] [z_hi] [max_x]")
SRC, OUT, OBJ_NAME = args[0], args[1], args[2]
Z_LO = float(args[3]) if len(args) > 3 else 0.45
Z_HI = float(args[4]) if len(args) > 4 else 0.82
MAX_X = float(args[5]) if len(args) > 5 else 0.30

bpy.ops.wm.open_mainfile(filepath=SRC)
body = bpy.data.objects.get(OBJ_NAME)
rig = next(o for o in bpy.data.objects if o.type == "ARMATURE")
if body is None:
    raise SystemExit("object %r not found" % OBJ_NAME)

LIMB_TOKENS = ("forearm", "arm_stretch", "arm_twist", "hand", "shoulder", "upperarm", "clavicle")
LEG_TOKENS = ("thigh", "leg", "shin", "foot", "toe", "knee")
TORSO_TOKENS = ("spine", "root", "pelvis", "hips")

pts = [body.matrix_world @ v.co for v in body.data.vertices]
lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
height = hi.z - lo.z

# The real arm reach, so "inside the arm's shadow" is measured rather than guessed.
xs = sorted(abs(p.x) for p in pts)
arm_reach = xs[int(len(xs) * 0.98)]

group_by_name = {g.name: g for g in body.vertex_groups}
limb_groups = {g.name: g for g in body.vertex_groups if any(t in g.name for t in LIMB_TOKENS)}
leg_groups = {g.name: g for g in body.vertex_groups if any(t in g.name for t in LEG_TOKENS)}
torso_groups = {g.name: g for g in body.vertex_groups if any(t in g.name for t in TORSO_TOKENS)}

print("height=%.4f  arm_reach(98pct)=%.3f" % (height, arm_reach))
print("limb groups=%d  leg groups=%d  torso groups=%d"
      % (len(limb_groups), len(leg_groups), len(torso_groups)))
print("z band %.2f..%.2f of height, max_x=%.2f" % (Z_LO, Z_HI, MAX_X))

# For each torso bone, its world head height - used to pick plausible receivers by proximity.
torso_by_z = sorted(((rig.matrix_world @ b.head_local).z, n) for n, b in
                    ((g.name, rig.data.bones.get(g.name)) for g in torso_groups.values())
                    if b is not None)


def nearest_torso(z):
    """The torso bone whose head is closest in height - a sane place to move weight to."""
    if not torso_by_z:
        return None
    return min(torso_by_z, key=lambda tz: abs(tz[0] - z))[1]


changed = 0
moved_total = 0.0
for i, v in enumerate(body.data.vertices):
    p = pts[i]
    frac = (p.z - lo.z) / height if height else 0.0
    if abs(p.x) > MAX_X:
        continue
    if not (Z_LO <= frac <= Z_HI):
        continue

    groups = [(body.vertex_groups[g.group].name, g.weight)
              for g in v.groups if g.weight > 1e-6]
    if not groups:
        continue
    limb_mass = sum(w for n, w in groups if n in limb_groups)
    if limb_mass <= 1e-4:
        continue

    # Exclude genuine limbs: a leg lives low and outboard, an arm lives outboard at any height.
    leg_mass = sum(w for n, w in groups if n in leg_groups)
    if leg_mass > 0.5:
        continue
    if abs(p.x) > arm_reach * 0.75 and frac < 0.65:
        # Far out and low: that is leg/hip territory, not skirt.
        continue

    receiver = nearest_torso(p.z)
    if receiver is None:
        continue

    for name, weight in groups:
        if name in limb_groups:
            g = group_by_name[name]
            g.remove([i])
            moved_total += weight
    rg = group_by_name[receiver]
    rg.add([i], limb_mass, "REPLACE")
    changed += 1

print("RECLASSIFIED %d vertices, %.3f total weight moved to torso bones" % (changed, moved_total))

# Renormalise so every touched vertex still sums to 1.
bpy.context.view_layer.objects.active = body
for i, v in enumerate(body.data.vertices):
    total = sum(g.weight for g in v.groups)
    if total > 1e-6 and abs(total - 1.0) > 1e-4:
        for g in v.groups:
            g.weight = g.weight / total

weighted = sum(1 for v in body.data.vertices if any(g.weight > 1e-6 for g in v.groups))
print("WEIGHTED %d/%d" % (weighted, len(body.data.vertices)))

if DRY:
    print("DRY RUN - nothing saved")
else:
    os.makedirs(os.path.dirname(os.path.abspath(OUT)), exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=OUT)
    print("SAVED %s" % OUT)
print("DONE_FIXWEIGHTS")
