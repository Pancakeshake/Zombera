"""Dump the exact rig/weight state of Hoodie_rigged.blend so the export shape can be decided from data.

    blender --background --factory-startup --python AgentScripts\hoodie_rig_probe.py

Writes A:\\Zombera\\hoodie-roundtrip\\hoodie-rig-probe.json and prints a readable summary.
"""

import json
import os
import sys
import traceback

import bpy
from mathutils import Vector

BLEND = r"A:\Zombera\hoodie-roundtrip\Hoodie_rigged.blend"
OUT = r"A:\Zombera\hoodie-roundtrip\hoodie-rig-probe.json"

REQUIRED = ["Hips", "LowerBack", "Spine", "Spine1", "Neck", "Head",
            "LeftShoulder", "LeftArm", "RightShoulder", "RightArm",
            "LeftUpLeg", "RightUpLeg"]


def hierarchy(obj, depth=0):
    return "%s%s [%s]" % ("  " * depth, obj.name, obj.type)


def main():
    bpy.ops.wm.open_mainfile(filepath=BLEND)

    report = {"objects": []}
    for obj in bpy.data.objects:
        report["objects"].append("%s|%s|parent=%s" % (obj.name, obj.type,
                                                     obj.parent.name if obj.parent else "-"))

    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    armatures = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    empties = [o for o in bpy.data.objects if o.type == "EMPTY"]

    report["counts"] = {"mesh": len(meshes), "armature": len(armatures), "empty": len(empties)}

    # ---- armatures
    report["armatures"] = []
    for arm in armatures:
        mw = arm.matrix_world
        entry = {
            "name": arm.name,
            "matrix_world": [list(r) for r in mw],
            "scale": list(mw.to_scale()),
            "rotation_euler": list(mw.to_euler()),
            "translation": list(mw.translation),
            "is_hidden": arm.hide_viewport or arm.hide_get(),
            "bone_count": len(arm.data.bones),
            "deform_bones": sum(1 for b in arm.data.bones if b.use_deform),
            "bones": [],
        }
        for b in arm.data.bones:
            head_w = mw @ b.head_local
            tail_w = mw @ b.tail_local
            entry["bones"].append({
                "name": b.name,
                "parent": b.parent.name if b.parent else None,
                "use_deform": b.use_deform,
                "head_world": [round(v, 5) for v in head_w],
                "tail_world": [round(v, 5) for v in tail_w],
            })
        report["armatures"].append(entry)

    # ---- mesh
    report["meshes"] = []
    for mesh in meshes:
        groups = mesh.vertex_groups
        used = {}
        total_links = 0
        max_inf = 0
        per_vert = []
        for v in mesh.data.vertices:
            n = 0
            for g in v.groups:
                if g.weight > 1e-6:
                    name = groups[g.group].name
                    used[name] = used.get(name, 0) + 1
                    total_links += 1
                    n += 1
            per_vert.append(n)
            max_inf = max(max_inf, n)

        pts = [mesh.matrix_world @ v.co for v in mesh.data.vertices]
        lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
        hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))

        mods = [(m.name, m.type, getattr(m, "object", None).name if getattr(m, "object", None) else None)
                for m in mesh.modifiers]

        report["meshes"].append({
            "name": mesh.name,
            "verts": len(mesh.data.vertices),
            "polys": len(mesh.data.polygons),
            "uv_layers": [u.name for u in mesh.data.uv_layers],
            "scale": list(mesh.matrix_world.to_scale()),
            "parent": mesh.parent.name if mesh.parent else None,
            "parent_type": mesh.parent_type,
            "modifiers": mods,
            "vertex_group_count": len(groups),
            "groups_with_weight": len(used),
            "weight_links_total": total_links,
            "weighted_verts": sum(1 for n in per_vert if n > 0),
            "max_influences": max_inf,
            "group_usage": dict(sorted(used.items(), key=lambda kv: -kv[1])),
            "world_bounds_min": [round(v, 5) for v in lo],
            "world_bounds_max": [round(v, 5) for v in hi],
        })

    # ---- required bone coverage across everything
    all_bone_names = set()
    for entry in report["armatures"]:
        for b in entry["bones"]:
            all_bone_names.add(b["name"])
    armature_object_names = {a.name for a in armatures}
    empty_names = {e.name for e in empties}
    report["required"] = {
        "present_as_bone": [n for n in REQUIRED if n in all_bone_names],
        "missing_as_bone": [n for n in REQUIRED if n not in all_bone_names],
        "present_as_armature_object": [n for n in REQUIRED if n in armature_object_names],
        "present_as_empty": [n for n in REQUIRED if n in empty_names],
        "has_Root_bone": "Root" in all_bone_names,
        "all_bone_names": sorted(all_bone_names),
    }

    with open(OUT, "w", encoding="utf-8") as fh:
        json.dump(report, fh, indent=2)

    # ---- readable summary
    print("\n===== SUMMARY =====")
    print("counts: %s" % report["counts"])
    for entry in report["armatures"]:
        print("\nARMATURE %s  scale=%s  translation=%s  hidden=%s"
              % (entry["name"], [round(s, 4) for s in entry["scale"]],
                 [round(t, 4) for t in entry["translation"]], entry["is_hidden"]))
        print("  bones=%d deform=%d" % (entry["bone_count"], entry["deform_bones"]))
        roots = [b for b in entry["bones"] if b["parent"] is None]
        print("  roots: %s" % ", ".join("%s@(%s)" % (b["name"], n) for b, n in
                                        ((r, ",".join("%.3f" % v for v in r["head_world"])) for r in roots)))
        for b in entry["bones"]:
            if b["name"] in REQUIRED:
                print("   * %-14s parent=%-14s head=(%s)" % (
                    b["name"], b["parent"], ",".join("%.3f" % v for v in b["head_world"])))

    for m in report["meshes"]:
        print("\nMESH %s verts=%d polys=%d uv=%s scale=%s parent=%s"
              % (m["name"], m["verts"], m["polys"], m["uv_layers"], m["scale"], m["parent"]))
        print("  modifiers: %s" % (m["modifiers"],))
        print("  groups=%d withWeight=%d weightedVerts=%d links=%d maxInf=%d"
              % (m["vertex_group_count"], m["groups_with_weight"], m["weighted_verts"],
                 m["weight_links_total"], m["max_influences"]))
        print("  bounds min=%s max=%s" % (m["world_bounds_min"], m["world_bounds_max"]))

    req = report["required"]
    print("\nREQUIRED as bone : %d/%d  %s" % (len(req["present_as_bone"]), len(REQUIRED),
                                              req["present_as_bone"]))
    print("REQUIRED missing : %s" % req["missing_as_bone"])
    print("REQUIRED as ARMATURE OBJECT: %s" % req["present_as_armature_object"])
    print("REQUIRED as EMPTY: %s" % req["present_as_empty"])
    print("has 'Root' bone  : %s" % req["has_Root_bone"])
    print("total unique bone names: %d" % len(req["all_bone_names"]))
    print("\nwrote %s" % OUT)


try:
    main()
except Exception:
    traceback.print_exc()
    sys.exit(1)
