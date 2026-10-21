"""Sweep Quad Remesher's target count and report the poly count each setting actually produces.

A remesh that returns 6,486 polys from a target of 1,000 is either ignoring the setting or reading a
different one, and the only way to tell is to vary it. This also prints the addon's own property names and
values, so a mis-named property is visible rather than assumed.

Usage:
    blender -b --factory-startup --python scripts/blender/probe_qr_target.py -- ^
        --input <file.blend|fbx> --object char1 --targets 500,1000,2000,5000
"""
import argparse
import os
import sys

import bpy


def log(m):
    print("[qr] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="probe_qr_target")
    p.add_argument("--input", required=True)
    p.add_argument("--object", default=None)
    p.add_argument("--targets", default="500,1000,2000,5000")
    return p.parse_args(args)


def load(path):
    for ob in list(bpy.data.objects):
        bpy.data.objects.remove(ob, do_unlink=True)
    ext = os.path.splitext(path)[1].lower()
    if ext == ".blend":
        bpy.ops.wm.open_mainfile(filepath=path)
    else:
        bpy.ops.import_scene.fbx(filepath=path)


def main():
    opts = parse_opts()

    # What properties does the addon actually expose?
    scene = bpy.context.scene
    qr = getattr(scene, "qremesher", None)
    log("scene.qremesher present: %s" % (qr is not None))
    if qr is not None:
        names = [p.identifier for p in qr.bl_rna.properties if not p.is_readonly]
        log("writable QR properties: %s" % ", ".join(names))

    targets = [int(t) for t in opts.targets.split(",") if t.strip()]

    for target in targets:
        # Reload every iteration, so each run remeshes the original and not a previous result.
        load(opts.input)
        obj = bpy.data.objects.get(opts.object) if opts.object else None
        if obj is None:
            obj = next((o for o in bpy.data.objects if o.type == "MESH"), None)
        if obj is None:
            log("no mesh"); return

        src_polys = len(obj.data.polygons)
        scn = bpy.context.scene
        q = scn.qremesher
        q.target_count = target
        q.adaptive_size = 50.0
        q.adapt_quad_count = False       # the pipeline's --exact
        q.use_materials = True
        q.use_normals = True
        q.autodetect_hard_edges = True
        q.symmetry_x = True
        q.symmetry_y = False
        q.symmetry_z = False
        q.hide_input = False

        for o in bpy.context.view_layer.objects:
            o.select_set(False)
        obj.select_set(True)
        bpy.context.view_layer.objects.active = obj

        log("target=%-6d  source polys=%-6d  running..." % (target, src_polys))
        try:
            result = bpy.ops.qremesher.remesh()
        except Exception as exc:  # noqa: BLE001
            log("  remesh raised %s: %s" % (type(exc).__name__, exc))
            continue

        # The operator is modal; the engine writes to a temp file and the addon re-imports on completion.
        # Import whatever it produced, so the count below is the engine's real output.
        produced = None
        temp = os.path.join(os.environ.get("TEMP", "/tmp"), "Exoside", "QuadRemesher", "Blender", "retopo.fbx")
        if os.path.exists(temp):
            before = set(o.name for o in bpy.data.objects)
            bpy.ops.import_scene.fbx(filepath=temp)
            new = [o for o in bpy.data.objects if o.name not in before and o.type == "MESH"]
            if new:
                produced = new[0]
        if produced is None:
            log("  result=%s  produced=<not found at %s>" % (result, temp))
        else:
            log("  result=%s  produced '%s' polys=%d verts=%d"
                % (result, produced.name, len(produced.data.polygons), len(produced.data.vertices)))
    log("DONE_QR")


main()
