"""Print world-space bounds per mesh + armature, to decide whether two .blends can be merged as-is.

Read-only. Run with an explicit --background <file>:

    blender.exe --background <file.blend> --python compare_bounds.py -- --label <name>

World bounds matter when merging two files: `uma_work.blend`'s UMA rig sits at object scale 0.01 with the
armature origin at x=104, while Master.blend's characters are at scale 1.0 spread around the origin. Two
files can both be "a 1.8 m character" and still land 100x apart in one scene, so measure rather than assume.
"""

import bpy
import sys

argv = sys.argv
label = "unknown"
if "--" in argv:
    rest = argv[argv.index("--") + 1:]
    if rest:
        label = rest[0]


def mesh_world_bounds(obj):
    """World-space AABB from the object's evaluated-free mesh data (no depsgraph, no modifiers applied)."""
    mw = obj.matrix_world
    xs, ys, zs = [], [], []
    for v in obj.data.vertices:
        co = mw @ v.co
        xs.append(co.x)
        ys.append(co.y)
        zs.append(co.z)
    if not xs:
        return None
    return (min(xs), max(xs), min(ys), max(ys), min(zs), max(zs))


print("=" * 78)
print("BOUNDS '%s'  %s" % (label, bpy.data.filepath))
print("=" * 78)

print()
print("--- ARMATURE object transforms ---")
for a in sorted([o for o in bpy.data.objects if o.type == "ARMATURE"], key=lambda o: o.name):
    loc = a.matrix_world.to_translation()
    scl = a.matrix_world.to_scale()
    # Armature-space head positions, scaled to world, give the rig's actual footprint.
    heads = [a.matrix_world @ b.head_local for b in a.data.bones]
    if heads:
        zmin = min(h.z for h in heads)
        zmax = max(h.z for h in heads)
    else:
        zmin = zmax = 0.0
    print("  %-32s origin=(%8.3f,%8.3f,%8.3f) scale=%.3f  boneZ=%.3f..%.3f  span=%.3f" % (
        a.name, loc.x, loc.y, loc.z, scl.x, zmin, zmax, zmax - zmin))

print()
print("--- MESH world bounds (sorted by height) ---")
rows = []
for m in bpy.data.objects:
    if m.type != "MESH":
        continue
    b = mesh_world_bounds(m)
    if b is None:
        continue
    rows.append((b[5] - b[4], m.name, b, len(m.data.vertices), len(m.vertex_groups),
                 any(mod.type == "ARMATURE" for mod in m.modifiers)))

for height, name, b, verts, vg, skinned in sorted(rows, key=lambda r: -r[0]):
    print("  %-30s height=%8.4f  X %8.3f..%8.3f  Y %8.3f..%8.3f  Z %8.3f..%8.3f  verts=%d vg=%d skin=%s" % (
        name, height, b[0], b[1], b[2], b[3], b[4], b[5], verts, vg, skinned))

print()
print("BOUNDS DONE")
