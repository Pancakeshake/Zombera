"""Which bones are the SLEEVES weighted to?

The worn render puts the sleeves pointing up while the arms hang down, but the raw mesh has them pointing
down. So the mesh is right and the binding is wrong. This reports the dominant vertex groups per region, so
the sleeve weighting can be compared against what a t-shirt should use (LeftArmAdjust / RightArmAdjust and
the shoulders) rather than guessed at.
"""

import bpy

WORK = r"A:\Zombera\artifacts\uma-export\uma_work.blend"
MESH_NAME = "Shirt_Fix"

bpy.ops.wm.open_mainfile(filepath=WORK)
shirt = bpy.data.objects[MESH_NAME]

groups = {g.index: g.name for g in shirt.vertex_groups}
print("vertex groups on the mesh: %d" % len(groups))

# REGIONS MUST BE TESTED IN WORLD SPACE. vert.co is mesh-local, and on disk this object still carries the
# armature-inherited transform (scale 0.01), so testing vert.co directly put 2446 of 2564 vertices in the
# "right sleeve" and 3 in the torso -- nonsense for a t-shirt, and a bug in the first version of this script.
world = shirt.matrix_world
print("object matrix scale: %s" % (tuple(round(v, 4) for v in world.to_scale()),))

regions = {
    "left sleeve  (x < -0.22)": lambda c: c.x < -0.22,
    "right sleeve (x >  0.22)": lambda c: c.x > 0.22,
    "torso centre (|x| < 0.12)": lambda c: abs(c.x) < 0.12,
    "collar/top   (z > 1.68)": lambda c: c.z > 1.68,
    "hem/bottom   (z < 1.05)": lambda c: c.z < 1.05,
}

for label, test in regions.items():
    totals = {}
    count = 0
    for vert in shirt.data.vertices:
        if not test(world @ vert.co):
            continue
        count += 1
        for g in vert.groups:
            if g.weight <= 0.0:
                continue
            totals[groups.get(g.group, "?")] = totals.get(groups.get(g.group, "?"), 0.0) + g.weight

    if count == 0:
        print("\n%s: no vertices" % label)
        continue

    top = sorted(totals.items(), key=lambda kv: -kv[1])[:6]
    print("\n%s: %d verts" % (label, count))
    for name, weight in top:
        print("    %-28s total weight %8.3f   (%5.1f%% of verts)" % (name, weight, 100.0 * weight / count))

# The full group list, so a wrong-looking distribution can be checked against what the rig actually offers.
print("\nall vertex groups:")
for index in sorted(groups):
    print("    %s" % groups[index])

print("DONE")
