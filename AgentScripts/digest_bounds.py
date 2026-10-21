"""World-space bounds of every garment and both rigs, for comparing two files.

If resizing one garment really resized the others, their WORLD bounds will differ between the files.
If they are identical, the geometry did not change and the coupling is elsewhere (a shared parent, a
shared object transform, or a multi-object edit that was never data sharing).

Read-only.

Run:
  blender --background <file.blend> --python AgentScripts/digest_bounds.py
"""

import bpy


def world_bbox(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    pts = [mw @ v.co for v in me.vertices]
    ev.to_mesh_clear()
    if not pts:
        return None
    xs = [p.x for p in pts]
    ys = [p.y for p in pts]
    zs = [p.z for p in pts]
    return (min(xs), max(xs), min(ys), max(ys), min(zs), max(zs))


print("BOUNDS %s" % bpy.data.filepath)
for base in ("White_Shirt", "Camo_Pants", "Camo_Hat", "Camo_boots", "Backpack"):
    for suffix in ("", "_M", "_F"):
        name = base + suffix
        obj = bpy.data.objects.get(name)
        if obj is None:
            continue
        e = world_bbox(obj)
        if e is None:
            print("  %-16s EMPTY" % name)
            continue
        size = (e[1] - e[0], e[3] - e[2], e[5] - e[4])
        print("  %-16s size=(%.4f, %.4f, %.4f)  x %+.3f..%+.3f  z %+.3f..%+.3f"
              % (name, size[0], size[1], size[2], e[0], e[1], e[4], e[5]))

for rig_name in ("Hips", "Hips_Female"):
    rig = bpy.data.objects.get(rig_name)
    if rig is None:
        continue
    print("  %-16s object.scale=%s  world scale=%s  children=%d"
          % (rig_name, tuple(round(v, 6) for v in rig.scale),
             tuple(round(v, 6) for v in rig.matrix_world.to_scale()),
             len([o for o in bpy.data.objects if o.parent is rig])))
print("BOUNDS_DONE")
