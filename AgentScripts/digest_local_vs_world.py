"""Separate a garment's MESH change from its OBJECT transform change, and list rig children.

For each garment: local-space (mesh) bbox, plus the object's matrix_world. A mesh that did not change
keeps the same local bbox; a transform change leaves the local bbox identical and moves the world one.

Read-only.

Run:
  blender --background <file.blend> --python AgentScripts/digest_local_vs_world.py
"""

import bpy


def local_bbox(obj):
    if not obj.data.vertices:
        return None
    xs = [v.co.x for v in obj.data.vertices]
    ys = [v.co.y for v in obj.data.vertices]
    zs = [v.co.z for v in obj.data.vertices]
    return (min(xs), max(xs), min(ys), max(ys), min(zs), max(zs))


print("LOCALVS %s" % bpy.data.filepath)
for base in ("White_Shirt", "Camo_Pants", "Camo_Hat", "Camo_boots", "Backpack"):
    for suffix in ("_M", "_F"):
        name = base + suffix
        obj = bpy.data.objects.get(name)
        if obj is None:
            continue
        e = local_bbox(obj)
        loc = obj.matrix_world.to_translation()
        scl = obj.matrix_world.to_scale()
        print("  %-16s local size=(%.5f, %.5f, %.5f) loc=(%+.5f,%+.5f,%+.5f) scale=%.6f"
              % (name, e[1] - e[0], e[3] - e[2], e[5] - e[4], loc.x, loc.y, loc.z, scl.x))

print()
for rig_name in ("Hips", "Hips_Female"):
    rig = bpy.data.objects.get(rig_name)
    if rig is None:
        continue
    kids = sorted(o.name for o in bpy.data.objects if o.parent is rig)
    print("  CHILDREN of %s (%d): %s" % (rig_name, len(kids), kids))
    for name in kids:
        o = bpy.data.objects[name]
        print("      %-20s type=%-9s parent_type=%s  objscale=%s  mods=%s"
              % (name, o.type, o.parent_type,
                 tuple(round(v, 6) for v in o.scale),
                 [(m.type, getattr(m.object, "name", "-")) for m in o.modifiers]))

print()
print("  POSE at current frame %d:" % bpy.context.scene.frame_current)
for rig_name in ("Hips", "Hips_Female"):
    rig = bpy.data.objects.get(rig_name)
    if rig is None:
        continue
    posed = [pb.name for pb in rig.pose.bones
             if pb.matrix_basis.to_translation().length > 1e-6
             or abs(pb.matrix_basis.to_quaternion().angle) > 1e-6]
    print("    %-14s posed bones=%d %s" % (rig_name, len(posed), posed[:6]))
print("LOCALVS_DONE")
