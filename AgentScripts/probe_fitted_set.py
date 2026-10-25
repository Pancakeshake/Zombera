"""Inventory a fitted blend: which garments each race carries, and does the set match the registry.

Used to certify a saved deliverable - "the completed SWAT set" is a claim about CONTENT, so it has to be
read off the file rather than remembered. Prints one line per garment object under each
`Weighted_Optimised_Clothes_*` collection, with vertex/polygon counts, the material it uses, and the vertex
groups it is skinned to. Also reports any object in `Clothes Source` (the untouched source meshes) and the
armatures, so a set that is missing a race or a slot is visible instead of assumed.

    blender -b <fitted.blend> --python AgentScripts/probe_fitted_set.py
"""
import bpy

print("SET|file=%s" % bpy.data.filepath)

colls = sorted(c.name for c in bpy.data.collections)
print("SET|collections=%s" % ",".join(colls))

for arm in bpy.data.objects:
    if arm.type == "ARMATURE":
        print("SET|rig|%s|bones=%d|scale=%.4f" % (arm.name, len(arm.data.bones), arm.scale.x))

for coll in sorted(bpy.data.collections, key=lambda c: c.name):
    if not coll.name.startswith("Weighted_Optimised_Clothes"):
        continue
    print("SET|group|%s" % coll.name)
    # THE GARMENTS ARE NOT DIRECT CHILDREN: `Weighted_Optimised_Clothes_Male` holds a nested `Swat_M`
    # collection and the meshes live inside THAT, so `coll.objects` reads empty and a set would look missing.
    nested = [coll] + list(coll.children_recursive)
    seen = set()
    for sub in nested:
        for ob in sorted(sub.objects, key=lambda o: o.name):
            if ob.name in seen:
                continue
            seen.add(ob.name)
            if ob.type != "MESH":
                print("SET|  %s|type=%s|in=%s" % (ob.name, ob.type, sub.name))
                continue
            mods = ",".join("%s->%s" % (m.type, getattr(m, "object", None).name if getattr(m, "object", None) else "-")
                            for m in ob.modifiers)
            mats = ",".join(s.material.name if s.material else "-" for s in ob.material_slots)
            print("SET|  %s|in=%s|verts=%d|polys=%d|groups=%d|mats=%s|mods=%s"
                  % (ob.name, sub.name, len(ob.data.vertices), len(ob.data.polygons),
                     len(ob.vertex_groups), mats, mods))

for coll in sorted(bpy.data.collections, key=lambda c: c.name):
    if coll.name not in ("Clothes Source",):
        continue
    print("SET|source|%s" % coll.name)
    for ob in sorted(coll.objects, key=lambda o: o.name):
        if ob.type == "MESH":
            print("SET|  %s|verts=%d|polys=%d" % (ob.name, len(ob.data.vertices), len(ob.data.polygons)))

print("SET_END")
