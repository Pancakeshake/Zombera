"""Inventory the glove-ish objects in several blends, one Blender run.

    blender --background --python AgentScripts/glove_recon.py -- <out.json> <blend> [<blend> ...]

Prints a compact table and writes the full record (matrices included) as JSON.
"""
import bpy
import json
import sys

argv = sys.argv[sys.argv.index("--") + 1:]
out_path, blends = argv[0], argv[1:]


def record(obj):
    rec = {
        "name": obj.name,
        "type": obj.type,
        "parent": obj.parent.name if obj.parent else None,
        "parent_type": obj.parent_type,
        "matrix_world": [list(row) for row in obj.matrix_world],
        "matrix_basis_scale": [round(v, 6) for v in obj.matrix_world.to_scale()],
        "modifiers": [
            [m.type, (m.object.name if getattr(m, "object", None) else None)] for m in obj.modifiers
        ],
        "hide_viewport": obj.hide_viewport,
        "hide_render": obj.hide_render,
    }
    if obj.type == "MESH":
        rec["verts"] = len(obj.data.vertices)
        rec["polys"] = len(obj.data.polygons)
        rec["groups"] = len(obj.vertex_groups)
        rec["uv_layers"] = [l.name for l in obj.data.uv_layers]
    elif obj.type == "ARMATURE":
        rec["bones"] = len(obj.data.bones)
        rec["pose_basis_identity"] = all(
            pb.matrix_basis == pb.matrix_basis.Identity(4) for pb in obj.pose.bones
        )
    return rec


report = {}
for path in blends:
    bpy.ops.wm.open_mainfile(filepath=path)
    items = [record(o) for o in bpy.data.objects if o.type in {"MESH", "ARMATURE"}]
    report[path] = items
    print("\n=== %s ===" % path)
    for rec in items:
        size = rec.get("verts")
        detail = "%5s verts %5s polys %3s grp" % (rec.get("verts", "-"), rec.get("polys", "-"), rec.get("groups", "-"))
        if rec["type"] == "ARMATURE":
            detail = "%5s bones  pose-rest=%s" % (rec.get("bones", "-"), rec.get("pose_basis_identity"))
        print("  %-34s %-9s %s scale=%.4f parent=%s mods=%s" % (
            rec["name"], rec["type"], detail, max(rec["matrix_basis_scale"]),
            rec["parent"], [(m[0], m[1]) for m in rec["modifiers"]]))

with open(out_path, "w") as fh:
    json.dump(report, fh, indent=1)
print("\nwrote", out_path)
