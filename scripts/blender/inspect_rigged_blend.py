"""Inventory a .blend that carries a rigged character, to judge retopo + re-UV feasibility.

The two questions that decide it are (a) does the armature sit at REST, and (b) which mesh holds the
authored skin weights - because a retopo replaces the mesh, and the weights must come from somewhere.
Both are measured here rather than assumed.

Usage:
    blender -b --factory-startup --python scripts/blender/inspect_rigged_blend.py -- ^
        --blend <file.blend> [--report <json>]
"""
import argparse
import json
import sys

import bpy
from mathutils import Matrix


def log(m):
    print("[inv] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="inspect_rigged_blend")
    p.add_argument("--blend", required=True)
    p.add_argument("--report", default=None)
    return p.parse_args(args)


def mesh_summary(ob):
    me = ob.data
    tris = sum(len(p.vertices) - 2 for p in me.polygons)
    quads = sum(1 for p in me.polygons if len(p.vertices) == 4)
    vgroups = [g.name for g in ob.vertex_groups]
    weighted = 0
    for v in me.vertices:
        if any(g.weight > 0.0 for g in v.groups):
            weighted += 1
    return {
        "name": ob.name,
        "verts": len(me.vertices),
        "polys": len(me.polygons),
        "tris": tris,
        "quads": quads,
        "uv_layers": [l.name for l in me.uv_layers],
        "vgroups": len(vgroups),
        "weighted_verts": weighted,
        "modifiers": [(m.type, m.name) for m in ob.modifiers],
        "parent": ob.parent.name if ob.parent else None,
        "shape_keys": len(me.shape_keys.key_blocks) if me.shape_keys else 0,
        "materials": [m.name for m in me.materials if m],
    }


def main():
    opts = parse_opts()
    bpy.ops.wm.open_mainfile(filepath=opts.blend)

    rep = {"blend": opts.blend, "meshes": [], "armatures": []}

    log("=== objects ===")
    for ob in bpy.data.objects:
        log("  %-28s type=%-9s parent=%s" % (ob.name, ob.type, ob.parent.name if ob.parent else "-"))

    log("")
    log("=== meshes ===")
    for ob in bpy.data.objects:
        if ob.type != "MESH":
            continue
        s = mesh_summary(ob)
        rep["meshes"].append(s)
        log("  %s" % s["name"])
        log("      verts=%d polys=%d tris=%d quads=%d" % (s["verts"], s["polys"], s["tris"], s["quads"]))
        log("      uv_layers=%s  vgroups=%d  weighted_verts=%d/%d"
            % (s["uv_layers"] or "NONE", s["vgroups"], s["weighted_verts"], s["verts"]))
        log("      modifiers=%s  parent=%s  shape_keys=%d"
            % (s["modifiers"] or "none", s["parent"], s["shape_keys"]))
        log("      materials=%s" % (s["materials"] or "none"))

    log("")
    log("=== armatures ===")
    for ob in bpy.data.objects:
        if ob.type != "ARMATURE":
            continue
        arm = ob.data
        bones = [b.name for b in arm.bones]
        info = {
            "name": ob.name,
            "bones": len(bones),
            "bone_names": bones,
            "pose_at_rest": None,
            "scale": tuple(round(v, 6) for v in ob.scale),
            "actions": len(bpy.data.actions),
        }
        rep["armatures"].append(info)
        log("  %s  bones=%d  object_scale=%s  actions_in_file=%d"
            % (ob.name, len(bones), info["scale"], len(bpy.data.actions)))

        # Is any pose bone off its rest transform? A rigged-then-posed armature must be cleared before a
        # bind, or the armature modifier displaces the whole mesh (this project has been bitten by it).
        worst = 0.0
        worst_bone = None
        for pb in ob.pose.bones:
            delta = pb.matrix_basis - Matrix.Identity(4)
            mag = max(abs(delta[i][j]) for i in range(4) for j in range(4))
            if mag > worst:
                worst = mag
                worst_bone = pb.name
        info["pose_at_rest"] = worst < 1e-5
        info["worst_pose_delta"] = round(worst, 6)
        info["worst_pose_bone"] = worst_bone
        log("      pose at rest: %s   worst |matrix_basis - I| = %.6f  (%s)"
            % (info["pose_at_rest"], worst, worst_bone))

        # Bone names hint at which convention the rig follows, which predicts Unity Humanoid mapping.
        humanoid_markers = ["hips", "spine", "chest", "head", "shoulder", "arm", "forearm",
                            "hand", "upleg", "leg", "foot", "toe", "neck"]
        lower = [b.lower() for b in bones]
        hits = sorted({m for m in humanoid_markers if any(m in b for b in lower)})
        info["humanoid_markers"] = hits
        log("      Unity-Humanoid-style bone names present: %s" % (hits or "none"))
        left = sum(1 for b in lower if ".l" in b or b.endswith("_l") or b.startswith("left"))
        right = sum(1 for b in lower if ".r" in b or b.endswith("_r") or b.startswith("right"))
        info["left_bones"], info["right_bones"] = left, right
        log("      sided bones: left=%d right=%d %s"
            % (left, right, "(balanced)" if left and abs(left - right) <= 1 else "(UNBALANCED - check)"))

        log("      first 12 bones: %s" % ", ".join(bones[:12]))

        # Which meshes are skinned to this armature?
        users = []
        for ob2 in bpy.data.objects:
            if ob2.type != "MESH":
                continue
            for m in ob2.modifiers:
                if m.type == "ARMATURE" and m.object == ob:
                    users.append(ob2.name)
        info["skinned_meshes"] = users
        log("      meshes bound to it: %s" % (users or "NONE"))

    log("")
    log("=== materials / images ===")
    for mat in bpy.data.materials:
        if not mat.use_nodes:
            continue
        imgs = [n.image.name for n in mat.node_tree.nodes
                if n.type == "TEX_IMAGE" and n.image is not None]
        log("  %-28s images=%s" % (mat.name, imgs or "none"))

    if opts.report:
        with open(opts.report, "w", encoding="utf-8") as fh:
            json.dump(rep, fh, indent=2)
        log("report: %s" % opts.report)
    log("DONE_INV")


main()
