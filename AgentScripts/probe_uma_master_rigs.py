"""Dump the UMA master blend's armatures so a retarget can be planned against measured facts.

WHY. The retarget target is the UMA master blend (`Master_with_UMA_animated.blend`), which holds
several armatures. Before writing any retarget math we need, for each rig: the root bone, the full
bone list with parents, the rest matrices in ARMATURE space (not world - the object may be rotated),
and which meshes are actually bound to it. Assuming `Hips` is the root because the object is named
`Hips` is exactly the kind of assumption that produces a rig that animates nothing.

Read-only. Writes JSON next to the report path given on the command line.

Usage:
    blender -b <master.blend> --python probe_uma_master_rigs.py -- <out.json>
"""
import json
import sys

import bpy
from mathutils import Matrix


def args():
    argv = sys.argv
    return argv[argv.index("--") + 1:] if "--" in argv else []


def mat(m):
    return [round(float(v), 6) for row in m for v in row]


def main():
    out_path = args()[0] if args() else "uma-rig-probe.json"
    report = {"file": bpy.data.filepath, "armatures": [], "meshes": [], "actions": []}

    mesh_by_arm = {}
    for ob in bpy.data.objects:
        if ob.type != "MESH":
            continue
        for md in ob.modifiers:
            if md.type == "ARMATURE" and md.object is not None:
                mesh_by_arm.setdefault(md.object.name, []).append(
                    {"name": ob.name, "verts": len(ob.data.vertices),
                     "groups": len(ob.vertex_groups)}
                )

    for ob in bpy.data.objects:
        if ob.type != "ARMATURE":
            continue
        bones = list(ob.data.bones)
        roots = [b.name for b in bones if b.parent is None]
        entry = {
            "object": ob.name,
            "object_scale": [round(float(v), 6) for v in ob.scale],
            "object_matrix_world": mat(ob.matrix_world),
            "bone_count": len(bones),
            "roots": roots,
            "action": (ob.animation_data.action.name
                       if ob.animation_data and ob.animation_data.action else None),
            "bound_meshes": mesh_by_arm.get(ob.name, []),
            "bones": [
                {
                    "name": b.name,
                    "parent": b.parent.name if b.parent else None,
                    "head": [round(float(v), 6) for v in b.head_local],
                    "tail": [round(float(v), 6) for v in b.tail_local],
                    "matrix_local": mat(b.matrix_local),
                    "roll": round(float(b.matrix_local.to_3x3().to_euler().y), 6),
                }
                for b in bones
            ],
        }
        report["armatures"].append(entry)

    for act in bpy.data.actions:
        curves = getattr(act, "fcurves", None)
        report["actions"].append({
            "name": act.name,
            "range": [float(v) for v in act.frame_range],
            "fcurves": len(curves) if curves is not None else -1,
        })

    # Bound meshes, reported separately so a rig with no mesh is obvious.
    for ob in bpy.data.objects:
        if ob.type == "MESH" and ob.parent is not None and ob.parent.type == "ARMATURE":
            report["meshes"].append({"name": ob.name, "parent": ob.parent.name,
                                     "verts": len(ob.data.vertices)})

    with open(out_path, "w", encoding="utf-8") as fh:
        json.dump(report, fh, indent=1)

    for arm in report["armatures"]:
        print("[probe] rig %-14r bones=%-4d roots=%s meshes=%s action=%r"
              % (arm["object"], arm["bone_count"], arm["roots"],
                 [m["name"] for m in arm["bound_meshes"]], arm["action"]), flush=True)
    print("[probe] wrote %s" % out_path, flush=True)
    print("[probe] DONE_PROBE", flush=True)


main()
