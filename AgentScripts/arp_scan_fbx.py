"""Scan FBX files: report armature/rig state and mesh size, to find unrigged meshes.

Read-only. Never saves.
Usage: blender -b --python arp_scan_fbx.py -- <file.fbx> ...
"""
import os
import sys

import bpy


def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def describe(path):
    print("=" * 70)
    print("FILE", path)
    if not os.path.exists(path):
        print("  MISSING")
        return
    reset()
    try:
        bpy.ops.import_scene.fbx(filepath=path)
    except Exception as exc:  # noqa: BLE001
        print("  IMPORT_FAIL", type(exc).__name__, exc)
        return

    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    arms = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    print(f"  mesh={len(meshes)} armature={len(arms)}")
    for a in arms:
        print(f"  ARMATURE name={a.name!r} bones={len(a.data.bones)}")

    for m in meshes:
        verts = len(m.data.vertices)
        # A mesh with an armature modifier is already skinned.
        arm_mods = [mod for mod in m.modifiers if mod.type == "ARMATURE"]
        skinned = bool(arm_mods) or len(m.vertex_groups) > 0
        loc = tuple(round(c, 3) for c in m.matrix_world.translation)
        print(
            f"  MESH name={m.name!r} verts={verts} vgroups={len(m.vertex_groups)} "
            f"skinned={skinned} loc={loc}"
        )

    # Rough pose check: is it a T-pose / A-pose? Compare hand bone spread to shoulder width.
    if arms:
        arm = arms[0]
        names = {b.name.lower(): b for b in arm.pose.bones}
        cands = [n for n in ("hand_l", "lefthand", "hand.l", "mixamorig:lefthand")]
        found = [names[c] for c in cands if c in names]
        print(f"  HAND_BONES_FOUND {[b.name for b in found]}")


def main():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    for p in args:
        describe(p)
    print("SCAN_DONE")


main()
