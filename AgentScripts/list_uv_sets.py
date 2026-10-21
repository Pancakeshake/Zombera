"""List every UV layer on each body file, to see whether a UV set was dropped anywhere along the way.

The classification probe only ever measured the ACTIVE UV layer. If the original UMA body carries more
than one set (body + face, say) and only one survived into the export, that is a loss worth knowing
about before the exports are used for texturing.

Run:
  blender --background --factory-startup --python AgentScripts/list_uv_sets.py -- --files a.fbx b.fbx
"""

import argparse
import os
import sys

import bpy


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    parser = argparse.ArgumentParser()
    parser.add_argument("--files", nargs="+", required=True)
    return parser.parse_args(args)


def load(path):
    bpy.ops.wm.read_homefile(use_empty=True)
    if path.lower().endswith(".fbx"):
        bpy.ops.import_scene.fbx(filepath=path)
    elif path.lower().endswith(".glb") or path.lower().endswith(".gltf"):
        bpy.ops.import_scene.gltf(filepath=path)
    elif path.lower().endswith(".obj"):
        bpy.ops.wm.obj_import(filepath=path)
    else:
        raise SystemExit("unsupported: %s" % path)


def main():
    opts = parse_opts()
    for path in opts.files:
        if not os.path.exists(path):
            print("[uvsets] MISSING %s" % path)
            continue
        load(path)
        meshes = [o for o in bpy.data.objects if o.type == "MESH"]
        if not meshes:
            print("[uvsets] %-46s NO MESH" % os.path.basename(path))
            continue
        for body in meshes:
            layers = [layer.name for layer in body.data.uv_layers]
            active = body.data.uv_layers.active.name if body.data.uv_layers.active else None
            print("[uvsets] %-46s obj=%-18s verts=%-6d uv_layers=%d %s  active=%s"
                  % (os.path.basename(path), body.name[:18], len(body.data.vertices),
                     len(layers), layers, active))


main()
