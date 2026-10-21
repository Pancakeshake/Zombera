"""Weight audit for every garment in the master: are the skin weights still valid after edits?

A vertex-count change (decimate, remesh, split, subdivide) is the one class of edit that destroys
skin weights, because weights are per-vertex indices. This reports, per garment:
  * vertices, and how many carry at least one non-zero weight
  * how many vertex groups name a bone that does not exist on the object's rig
  * max influences per vertex (UMA needs <= 4)
  * whether the armature modifier still points at the right rig

Read-only.

Run:
  blender --background <master.blend> --python AgentScripts/audit_garment_weights.py
"""

import bpy

print("AUDIT %s" % bpy.data.filepath)
print()

names = []
for coll in bpy.data.collections:
    if "Clothes" in coll.name or "Source" in coll.name:
        names.extend(o.name for o in coll.objects if o.type == "MESH")
names = sorted(set(names))

for name in names:
    obj = bpy.data.objects[name]
    rig = None
    for m in obj.modifiers:
        if m.type == "ARMATURE" and m.object:
            rig = m.object
            break
    bones = {b.name for b in rig.data.bones} if rig else set()
    groups = obj.vertex_groups
    unresolved = [g.name for g in groups if rig and g.name not in bones]
    total = len(obj.data.vertices)
    weighted = 0
    unweighted_idx = []
    worst_influences = 0
    for v in obj.data.vertices:
        live = [g for g in v.groups if g.weight > 0.0]
        if live:
            weighted += 1
            worst_influences = max(worst_influences, len(live))
        else:
            if len(unweighted_idx) < 6:
                unweighted_idx.append(v.index)
    print("  %-20s verts=%-5d weighted=%-5d (%.1f%%) groups=%-3d unresolved=%-2d maxinfl=%d rig=%s"
          % (name, total, weighted, 100.0 * weighted / max(1, total), len(groups),
             len(unresolved), worst_influences, rig.name if rig else "NONE"))
    if weighted < total:
        print("      UNWEIGHTED vertices exist, first few indices: %s" % unweighted_idx)
    if unresolved:
        print("      orphan groups (no such bone): %s" % unresolved[:8])
print()
print("AUDIT_DONE")
