"""Read-only inventory of the UMA mesh inside Master_with_UMA.blend.

Reports, for every mesh object: vertex/poly counts, UV layers, materials, parent, modifiers,
object scale, and world-space bounds. That is what decides whether a mesh-only FBX export will
land at the right size and place.

Run:
  blender --background <file.blend> --python AgentScripts/inspect_master_uma_body.py
(no -- args needed; the file is opened by --background)
"""

import json
import os

import bpy
from mathutils import Vector

OUT = r"A:\Zombera\artifacts\master-body-export\inspect.json"

report = {"file": bpy.data.filepath, "meshes": [], "armatures": [], "collections": []}


def world_bounds(obj):
    pts = [obj.matrix_world @ Vector(c) for c in obj.bound_box]
    return [
        [round(min(p[i] for p in pts), 4) for i in range(3)],
        [round(max(p[i] for p in pts), 4) for i in range(3)],
    ]


for coll in sorted(bpy.data.collections, key=lambda c: c.name):
    report["collections"].append({
        "name": coll.name,
        "objects": sorted(o.name for o in coll.objects),
    })

for obj in sorted(bpy.data.objects, key=lambda o: o.name):
    if obj.type == "MESH":
        me = obj.data
        act = me.uv_layers.active
        uv_range = None
        if act is not None and len(act.data):
            us = [d.uv[0] for d in act.data]
            vs = [d.uv[1] for d in act.data]
            uv_range = {"u": [round(min(us), 4), round(max(us), 4)],
                        "v": [round(min(vs), 4), round(max(vs), 4)]}
        report["meshes"].append({
            "name": obj.name,
            "verts": len(me.vertices),
            "polys": len(me.polygons),
            "uv_layers": [u.name for u in me.uv_layers],
            "uv_range": uv_range,
            "materials": [m.name if m else None for m in me.materials],
            "vgroups": len(obj.vertex_groups),
            "parent": obj.parent.name if obj.parent else None,
            "parent_type": obj.parent_type,
            "modifiers": [(m.type, getattr(m.object, "name", None)) for m in obj.modifiers],
            "obj_scale": [round(v, 5) for v in obj.scale],
            "obj_loc": [round(v, 5) for v in obj.location],
            "matrix_world_scale": [round(v, 5) for v in obj.matrix_world.to_scale()],
            "world_bounds": world_bounds(obj),
            "collections": sorted(c.name for c in obj.users_collection),
        })
    elif obj.type == "ARMATURE":
        report["armatures"].append({
            "name": obj.name,
            "bones": len(obj.data.bones),
            "obj_scale": [round(v, 5) for v in obj.scale],
            "matrix_world_scale": [round(v, 5) for v in obj.matrix_world.to_scale()],
            "children": sorted(c.name for c in obj.children),
        })

os.makedirs(os.path.dirname(OUT), exist_ok=True)
with open(OUT, "w", encoding="utf-8") as fh:
    json.dump(report, fh, indent=2)

print("=" * 90)
print("INSPECT %s" % report["file"])
print("=" * 90)
print("collections: %s" % ", ".join(c["name"] for c in report["collections"]))
print()
print("%-34s %7s %7s %3s %5s %-8s %-22s %s" %
      ("MESH", "verts", "polys", "uv", "vgroups", "scale", "parent", "world bounds"))
for m in sorted(report["meshes"], key=lambda x: -x["verts"])[:40]:
    b = m["world_bounds"]
    print("%-34s %7d %7d %3d %5d %-8s %-22s z=%.3f..%.3f  x=%.3f..%.3f  y=%.3f..%.3f" % (
        m["name"][:34], m["verts"], m["polys"], len(m["uv_layers"]), m["vgroups"],
        "%.3f" % m["matrix_world_scale"][0], (m["parent"] or "-")[:22],
        b[0][2], b[1][2], b[0][0], b[1][0], b[0][1], b[1][1]))
print()
for a in report["armatures"]:
    print("ARMATURE %-24s bones=%3d scale=%.4f children=%s"
          % (a["name"], a["bones"], a["matrix_world_scale"][0], a["children"]))
print()
print("report: %s" % OUT)
