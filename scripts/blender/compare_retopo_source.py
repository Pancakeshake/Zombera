"""Compare a retopo result against its source, in world space, to catch a scale or pose mismatch.

Stage 1 remeshes whatever geometry it is handed. If it is handed a POSED armature rather than the rest
mesh, the remesh targets the posed silhouette - and the poly budget, which is fitted to a surface area,
then produces a very different count than the same settings give on a rest mesh. This measures world
bounds and counts on both sides so that is visible rather than inferred from a poly count.

Usage:
    blender -b --factory-startup --python scripts/blender/compare_retopo_source.py -- ^
        --source <file.blend|fbx> --output <retopo.blend> [--source-object char1]
"""
import argparse
import os
import sys

import bpy
from mathutils import Vector


def log(m):
    print("[cmp] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="compare_retopo_source")
    p.add_argument("--source", required=True)
    p.add_argument("--output", required=True)
    p.add_argument("--source-object", default=None)
    return p.parse_args(args)


def load(path):
    for ob in list(bpy.data.objects):
        bpy.data.objects.remove(ob, do_unlink=True)
    ext = os.path.splitext(path)[1].lower()
    if ext == ".blend":
        bpy.ops.wm.open_mainfile(filepath=path)
    else:
        bpy.ops.import_scene.fbx(filepath=path)


def describe(label, want=None):
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    arms = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    if want:
        meshes = [m for m in meshes if m.name == want] or meshes
    if not meshes:
        log("%s: no mesh" % label)
        return
    for m in meshes:
        pts = [m.matrix_world @ Vector(c) for c in m.bound_box]
        lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
        hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
        log("%s: '%s' verts=%d polys=%d uv=%s" %
            (label, m.name, len(m.data.vertices), len(m.data.polygons),
             [l.name for l in m.data.uv_layers] or "NONE"))
        log("      world bounds X[%.4f..%.4f] Y[%.4f..%.4f] Z[%.4f..%.4f]  extents=(%.4f, %.4f, %.4f)"
            % (lo.x, hi.x, lo.y, hi.y, lo.z, hi.z,
               hi.x - lo.x, hi.y - lo.y, hi.z - lo.z))
        log("      obj scale=%s  modifiers=%s"
            % (tuple(round(v, 5) for v in m.scale), [(x.type, x.name) for x in m.modifiers] or "none"))
    log("      armatures in scene: %s"
        % ([(a.name, len(a.data.bones), tuple(round(v, 4) for v in a.scale)) for a in arms] or "none"))


def main():
    opts = parse_opts()
    load(opts.source)
    log("=== SOURCE (%s) ===" % os.path.basename(opts.source))
    describe("source", opts.source_object)

    load(opts.output)
    log("")
    log("=== RETOPO (%s) ===" % os.path.basename(opts.output))
    describe("retopo")

    log("DONE_CMP")


main()
