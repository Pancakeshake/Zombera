"""Open a .blend and report only its collection names, object names, and whether anything is rigged.

The question this answers: does a given file contain a specific character, or a collection layout that
identifies it? Cheap enough to run across many candidates, decisive enough to rule a file in or out.

Usage:
    blender -b --factory-startup --python scripts/blender/identify_blend_contents.py -- --blend <file>
"""
import argparse
import sys

import bpy


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="identify_blend_contents")
    p.add_argument("--blend", required=True)
    return p.parse_args(args)


def main():
    opts = parse_opts()
    try:
        bpy.ops.wm.open_mainfile(filepath=opts.blend)
    except Exception as exc:  # noqa: BLE001
        print("CONTENT|%s|OPEN_FAILED|%s" % (opts.blend, exc), flush=True)
        return

    cols = ",".join(c.name for c in bpy.data.collections) or "-"
    arms = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    arm_info = ";".join("%s(%d bones)" % (a.name, len(a.data.bones)) for a in arms) or "-"
    mesh_names = ",".join(m.name for m in meshes[:12]) or "-"
    swat = any("swat" in m.name.lower() for m in meshes) or any("swat" in a.name.lower() for a in arms)

    print("CONTENT|%s|collections=%s|armatures=%d|%s|meshes=%d|%s|HAS_SWAT=%s"
          % (opts.blend, cols, len(arms), arm_info, len(meshes), mesh_names, swat), flush=True)


main()
