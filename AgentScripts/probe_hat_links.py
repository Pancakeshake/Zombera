"""What is the HAT connected to?  Parenting, mesh sharing, modifiers, and what hangs off every garment.

Built to answer one report: "if I move the hat, all the clothes move."

The only ways that can happen are:
  * the other garments are PARENTED to the hat (or to something the hat is parented to)
  * the garments share one MESH datablock with the hat
  * the hat is not the object selected - the gizmo belongs to a shared parent (the rig)
  * a modifier on the other garments reads the hat as an input

Read-only.

Run:
  blender --background <master.blend> --python AgentScripts/probe_hat_links.py
"""

import bpy

HAT = None
for cand in ("Camo_Hat_F", "Camo_Hat_M", "Camo_Hat"):
    if bpy.data.objects.get(cand):
        HAT = cand
        break

print("HATPROBE %s" % bpy.data.filepath)
print()

print("--- every mesh object: parent chain, mesh datablock, modifier inputs ---")
for obj in sorted([o for o in bpy.data.objects if o.type == "MESH"], key=lambda o: o.name):
    chain = []
    node = obj
    guard = 0
    while node.parent is not None and guard < 12:
        chain.append(node.parent.name)
        node = node.parent
        guard += 1
    mods = []
    for m in obj.modifiers:
        targets = []
        for attr in ("object", "offset_object", "target", "mirror_object"):
            t = getattr(m, attr, None)
            if t is not None:
                targets.append("%s=%s" % (attr, t.name))
        mods.append("%s(%s)" % (m.type, ",".join(targets) if targets else "-"))
    print("  %-22s mesh=%-20s users=%-2d parent=%-14s chain=%s"
          % (obj.name, obj.data.name, obj.data.users,
             obj.parent.name if obj.parent else "-", ">".join(chain) if chain else "-"))
    if mods:
        print("        modifiers: %s" % mods)

print()
print("--- children of each garment (anything that would follow it) ---")
for obj in sorted([o for o in bpy.data.objects if o.type == "MESH"], key=lambda o: o.name):
    kids = [o.name for o in bpy.data.objects if o.parent is obj]
    if kids:
        print("  %-22s CHILDREN: %s" % (obj.name, kids))

print()
print("--- the hat, specifically ---")
if HAT:
    hat = bpy.data.objects[HAT]
    print("  name        : %s" % hat.name)
    print("  mesh        : %s (users=%d)" % (hat.data.name, hat.data.users))
    print("  parent      : %s" % (hat.parent.name if hat.parent else "NONE"))
    print("  parent_type : %s" % hat.parent_type)
    print("  parent_bone : %r" % hat.parent_bone)
    print("  children    : %s" % [o.name for o in bpy.data.objects if o.parent is hat])
    print("  vertex grps : %d" % len(hat.vertex_groups))
    print("  modifiers   : %s" % [(m.type, getattr(m.object, 'name', '-')) for m in hat.modifiers])
    print("  constraints : %s" % [(c.type, getattr(c, 'target', None)) for c in hat.constraints])
    print("  matrix_parent_inverse scale = %s"
          % (tuple(round(v, 5) for v in hat.matrix_parent_inverse.to_scale()),))
    print("  object.scale = %s" % (tuple(round(v, 5) for v in hat.scale),))

print()
print("--- who shares a mesh datablock with anyone ---")
from collections import defaultdict
by_mesh = defaultdict(list)
for obj in [o for o in bpy.data.objects if o.type == "MESH"]:
    by_mesh[obj.data.name].append(obj.name)
shared = {k: v for k, v in by_mesh.items() if len(v) > 1}
print("  %s" % (shared if shared else "none - every mesh is used by exactly one object"))

print()
print("--- objects whose children are more than the body/garments (unexpected grouping) ---")
for obj in sorted(bpy.data.objects, key=lambda o: o.name):
    kids = [o.name for o in bpy.data.objects if o.parent is obj]
    if obj.type in ("EMPTY", "ARMATURE") and kids:
        print("  %-24s %-9s children=%s" % (obj.name, obj.type, kids))

print()
print("HATPROBE_DONE")
