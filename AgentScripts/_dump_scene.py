import bpy, json
rows = []
for o in bpy.data.objects:
    interesting = ("UMA" in o.name or o.name in ("Hips","Position","Global")
                   or any(m.type=="ARMATURE" for m in o.modifiers))
    if not interesting:
        continue
    armmod = None
    for m in o.modifiers:
        if m.type == "ARMATURE":
            armmod = {"mod": m.name, "object": m.object.name if m.object else None,
                      "vertex_group": m.vertex_group,
                      "use_vertex_groups": m.use_vertex_groups,
                      "use_bone_envelopes": m.use_bone_envelopes,
                      "show_viewport": m.show_viewport}
    rows.append({
        "name": o.name, "type": o.type,
        "parent": o.parent.name if o.parent else None,
        "parent_type": o.parent_type,
        "verts": len(o.data.vertices) if o.type == "MESH" else None,
        "vgroups": len(o.vertex_groups) if o.type == "MESH" else None,
        "scale": [round(c,6) for c in o.matrix_world.to_scale()],
        "mats": [s.material.name if s.material else None for s in o.material_slots] if o.type=="MESH" else None,
        "bones": len(o.data.bones) if o.type=="ARMATURE" else None,
        "armmod": armmod,
    })
open(r"A:\Zombera\artifacts\uma-quad-body\scene-dump.json","w").write(json.dumps(rows, indent=1))
print("WROTE", len(rows))
