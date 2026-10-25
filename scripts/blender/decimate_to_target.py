"""Decimate a mesh to a target FACE count, deterministically.

Quad Remesher refuses this mesh - measured, a target of 300 returned 5,698 polys and a target of 1,000
returned 6,448, so its budget is not being applied at all (the same settings reduce the Nurse from 7,190
to 1,108). Decimation is the fallback that does obey a number.

The order matters and is the reason this runs on the SOURCE rather than the remesh: decimating collapses
triangles and takes UVs with it. Doing it before the unwrap+bake means the damage never reaches a texture
- the atlas is then built for the decimated mesh, so it maps cleanly by construction.

Usage:
    blender -b --factory-startup --python scripts/blender/decimate_to_target.py -- ^
        --blend <in.blend> --output <out.blend> --faces 1000 [--object char1]
"""
import argparse
import sys

import bpy


def log(m):
    print("[dec] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="decimate_to_target")
    p.add_argument("--blend", required=True)
    p.add_argument("--output", required=True)
    p.add_argument("--faces", type=int, required=True, help="target TRIANGLE count")
    p.add_argument("--object", default=None)
    p.add_argument("--tolerance", type=float, default=0.05)
    return p.parse_args(args)


def tri_count(obj):
    return sum(len(p.vertices) - 2 for p in obj.data.polygons)


def main():
    opts = parse_opts()
    bpy.ops.wm.open_mainfile(filepath=opts.blend)

    obj = bpy.data.objects.get(opts.object) if opts.object else None
    if obj is None:
        obj = next((o for o in bpy.data.objects if o.type == "MESH"), None)
    if obj is None:
        raise SystemExit("no mesh")

    before_tris = tri_count(obj)
    before_polys = len(obj.data.polygons)
    log("'%s' before: polys=%d tris=%d" % (obj.name, before_polys, before_tris))

    if before_tris <= opts.faces:
        log("already at or below target; nothing to do")
        # The collapse below is the only step that triangulates, so skipping it used to leave a caller's
        # n-gons (a hole filler writes one per boundary loop) in place, and the FBX exporter cannot compute
        # tangent space for those. Triangulating is lossless - it adds no vertex - and puts the mesh in the
        # same state the collapse path produces.
        bpy.context.view_layer.objects.active = obj
        tri = obj.modifiers.new("Triangulate", "TRIANGULATE")
        bpy.ops.object.modifier_apply(modifier=tri.name)
        log("triangulated for export: polys=%d tris=%d"
            % (len(obj.data.polygons), tri_count(obj)))
    else:
        # The Decimate modifier's ratio is a fraction of the TRIANGLE count, so the ratio is derived from
        # triangles rather than faces - using the face count here overshoots by roughly 2x on a quad mesh.
        best = None
        for attempt in range(6):
            ratio = opts.faces / float(before_tris)
            if best is not None:
                ratio = best
            for m in list(obj.modifiers):
                obj.modifiers.remove(m)
            mod = obj.modifiers.new("Decimate", "DECIMATE")
            mod.decimate_type = "COLLAPSE"
            mod.ratio = max(0.0001, min(1.0, ratio))
            bpy.context.view_layer.objects.active = obj
            bpy.ops.object.modifier_apply(modifier=mod.name)

            after = tri_count(obj)
            log("  attempt %d: ratio=%.5f -> polys=%d tris=%d (target %d)"
                % (attempt + 1, ratio, len(obj.data.polygons), after, opts.faces))
            if abs(after - opts.faces) <= max(1, opts.faces * opts.tolerance):
                break
            # Collapse stops early once every edge is at its cost limit, so nudge the ratio down.
            best = max(0.0001, ratio * (opts.faces / float(after)) * 0.98)

    log("after : polys=%d tris=%d  (was polys=%d tris=%d)"
        % (len(obj.data.polygons), tri_count(obj), before_polys, before_tris))
    log("uv layers now: %s" % ([l.name for l in obj.data.uv_layers] or "NONE"))

    # The budget is a ceiling, not just a number to print: --faces is the caller's whole statement of it and
    # run_zombie_batch.ps1 fails the stage on a non-zero exit. Landing under the budget is within budget;
    # exceeding it by more than the same tolerance the retry loop converges on is not. Nothing is saved on a
    # miss, because the caller skips a stage whose output file exists - a written blend would be cached as
    # this over-budget mesh.
    achieved = tri_count(obj)
    limit = opts.faces * (1.0 + opts.tolerance)
    if achieved > limit:
        raise SystemExit("decimation missed the budget: %d tris against a %d target (%.0f%% tolerance "
                         "allows %d)" % (achieved, opts.faces, opts.tolerance * 100.0, int(limit)))

    bpy.ops.wm.save_as_mainfile(filepath=opts.output)
    log("saved %s" % opts.output)
    log("DONE_DEC")


main()
