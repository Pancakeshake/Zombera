"""Scan candidate .blend files: list mesh + armature objects, and flag unrigged meshes.

Read-only (opens each file, prints, never saves).
Usage: blender -b --python arp_scan_blends.py -- <file1.blend> <file2.blend> ...
"""
import os
import sys

import bpy


def describe(path):
    print("=" * 70)
    print("FILE", path)
    if not os.path.exists(path):
        print("  MISSING")
        return
    try:
        bpy.ops.wm.open_mainfile(filepath=path)
    except Exception as exc:  # noqa: BLE001
        print("  OPEN_FAIL", type(exc).__name__, exc)
        return

    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    arms = [o for o in bpy.data.objects if o.type == "ARMATURE"]

    print(f"  OBJECTS total={len(bpy.data.objects)} mesh={len(meshes)} armature={len(arms)}")
    for a in arms:
        bones = len(a.data.bones) if a.data else 0
        rig_id = a.data.get("rig_id") if a.data else None
        print(f"  ARMATURE name={a.name!r} bones={bones} arp_rig_id={rig_id!r}")

    for m in meshes:
        verts = len(m.data.vertices) if m.data else 0
        mods = [mod.type for mod in m.modifiers]
        vgroups = len(m.vertex_groups)
        parent = m.parent.name if m.parent else None
        print(
            f"  MESH name={m.name!r} verts={verts} vgroups={vgroups} "
            f"parent={parent!r} modifiers={mods}"
        )


def main():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    if not args:
        print("NO_ARGS")
        return
    for p in args:
        describe(p)
    print("SCAN_DONE")


main()
