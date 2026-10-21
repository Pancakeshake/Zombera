"""Report only what identifies a .blend: its collections, armatures and their bone counts.

Scanning for "a rigged file" across many candidates needs a check that is fast and decisive. Opening the
file is unavoidable, but nothing here touches meshes or pixels - it reads the scene structure and exits.

Usage:
    blender -b --factory-startup --python scripts/blender/identify_blend.py -- --blend <file>
"""
import argparse
import sys

import bpy


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="identify_blend")
    p.add_argument("--blend", required=True)
    return p.parse_args(args)


def main():
    opts = parse_opts()
    try:
        bpy.ops.wm.open_mainfile(filepath=opts.blend)
    except Exception as exc:  # noqa: BLE001
        print("IDENT|%s|OPEN_FAILED|%s" % (opts.blend, exc), flush=True)
        return

    collections = [c.name for c in bpy.data.collections]
    arms = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]

    bone_info = ";".join("%s:%d" % (a.name, len(a.data.bones)) for a in arms) or "-"
    mesh_info = ";".join("%s:%d" % (m.name, len(m.data.vertices)) for m in meshes[:8]) or "-"

    print("IDENT|%s|collections=%s|armatures=%d|bones=%s|meshes=%d|verts=%s"
          % (opts.blend, ",".join(collections) or "-", len(arms), bone_info, len(meshes), mesh_info),
          flush=True)


main()
