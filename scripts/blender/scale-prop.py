"""Scale a prop to a real-world size, as a deliberate, recorded step.

WHY THIS IS NEEDED AT ALL. The Sedan in `Master_with_UMA.blend` is **0.9546 m long**. A Nissan Almera is
~4.2 m. The asset is not mis-modelled - Meshy AI normalises every export into a unit cube, so it arrives at
~23% of true size and stays that way unless something explicitly fixes it. Nothing in the retopo pipeline
touches scale: stage 1 preserves the source transform, the bake is UV-space, and `rig_with_padded.py`
exports at `global_scale=1.0`. So a retopo of a toy-sized car is a toy-sized car with better topology.

Measured, before any change:

    source Sedan     X=0.9546  Y=0.3882  Z=0.2915   (length 0.95 m)
    retopo Sedan     X=0.9508  Y=0.3663  Z=0.2846

WHY IT SCALES ABOUT THE WORLD ORIGIN, NOT THE OBJECT ORIGIN. The two agree for these assets (identity
transforms) but not in general, and the general case has an obvious right answer: "make this thing 4.2 m
long" should leave it where it sits in the scene. Working in world space does that regardless of what the
object's own matrix holds, and it needs no operator - `bpy.ops.object.transform_apply` is context-sensitive
and behaves differently under `--background`.

THE UVs AND THE BAKES ARE UNAFFECTED. Uniform scale changes vertex positions only; UV coordinates, the
island layout and every baked texel stay exactly as they were, so this step must NOT be followed by a
re-bake. It is a pure geometry transform and is safe to re-run.

A `<object>_source` copy, if the file still carries one, is scaled with it. That copy is the pre-remesh
high-poly kept only as a bake input, but leaving it at a different size than the mesh beside it would make
the file self-contradictory for anything that measures it later.

Usage:
    blender -b --factory-startup --python scale-prop.py -- ^
        --blend <in.blend> --object Sedan --target-length 4.2 --out <out.blend> ^
        [--axis longest|X|Y|Z] [--fbx <out.fbx>] [--no-apply]
"""
import argparse
import json
import os
import sys

import bpy
from mathutils import Matrix, Vector

STATE = {"report": {}}


def log(m):
    print("[scale] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="scale-prop")
    p.add_argument("--blend", required=True)
    p.add_argument("--object", required=True)
    p.add_argument("--target-length", dest="target_length", type=float, required=True)
    p.add_argument("--out", required=True)
    p.add_argument("--axis", default="longest", help="longest (default), or X, Y or Z")
    p.add_argument("--fbx", default=None, help="also export the scaled mesh here")
    p.add_argument("--report", default=None)
    return p.parse_args(args)


def world_spans(obj):
    pts = [obj.matrix_world @ Vector(c) for c in obj.bound_box]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    return lo, hi


def uv_fingerprint(obj):
    """The UV coordinates themselves, not the layer names: a NAME survives any change to what it holds.

    Same idea as `MergeFemaleUmaBody.male_fingerprint`: capture a count and a coordinate checksum before
    the change, then compare the whole dict afterwards. The docstring below licenses skipping the re-bake
    on this claim, so the run now refuses rather than prints a list of names.
    """
    layers = []
    for uv in obj.data.uv_layers:
        loops = uv.data
        layers.append({"name": uv.name, "loops": len(loops),
                       "checksum": sum(loops[i].uv.x + loops[i].uv.y for i in range(len(loops)))})
    return layers


def run(opts):
    rep = STATE["report"]
    bpy.ops.wm.open_mainfile(filepath=opts.blend)

    target = bpy.data.objects.get(opts.object)
    if target is None or target.type != "MESH":
        raise SystemExit("mesh object %r not found in %s" % (opts.object, opts.blend))

    lo, hi = world_spans(target)
    spans = [hi[i] - lo[i] for i in range(3)]
    log("loaded %r verts=%d polys=%d" % (target.name, len(target.data.vertices),
                                         len(target.data.polygons)))
    log("spans before  X=%.4f  Y=%.4f  Z=%.4f" % tuple(spans))

    axis = opts.axis.strip().upper()
    if axis == "LONGEST":
        idx = spans.index(max(spans))
    elif axis in ("X", "Y", "Z"):
        idx = "XYZ".index(axis)
    else:
        raise SystemExit("--axis must be longest, X, Y or Z (got %r)" % opts.axis)

    current = spans[idx]
    if current <= 1e-6:
        raise SystemExit("object has no extent along %s" % "XYZ"[idx])
    factor = opts.target_length / current

    rep["axis"] = "XYZ"[idx]
    rep["spans_before"] = [round(s, 4) for s in spans]
    rep["measured"] = round(current, 4)
    rep["target_length"] = opts.target_length
    rep["factor"] = round(factor, 6)
    log("axis=%s  measured=%.4f  target=%.4f  factor=%.6f" % ("XYZ"[idx], current,
                                                              opts.target_length, factor))

    # Every mesh that belongs to this asset: the target, plus its `_source` bake input if present.
    names = [opts.object]
    src_name = "%s_source" % opts.object
    if bpy.data.objects.get(src_name) is not None:
        names.append(src_name)
        log("scaling the bake input %r with it, so the file stays self-consistent" % src_name)

    # BEFORE-STATE, captured here because the assertion below is what licenses skipping the re-bake.
    uv_before = {name: uv_fingerprint(bpy.data.objects[name]) for name in names}

    S = Matrix.Scale(factor, 4)
    for name in names:
        obj = bpy.data.objects[name]
        mw = obj.matrix_world.copy()
        inv = mw.inverted()
        if obj.matrix_world != Matrix.Identity(4):
            log("note: %r has a non-identity transform; scaling in WORLD space about the origin"
                % name)
        for v in obj.data.vertices:
            v.co = inv @ (S @ (mw @ v.co))
        obj.data.update()

    bpy.context.view_layer.update()

    lo2, hi2 = world_spans(target)
    spans2 = [hi2[i] - lo2[i] for i in range(3)]
    rep["spans_after"] = [round(s, 4) for s in spans2]
    rep["z_range_after"] = [round(lo2.z, 4), round(hi2.z, 4)]
    log("spans after   X=%.4f  Y=%.4f  Z=%.4f" % tuple(spans2))
    log("z range after %.4f .. %.4f  (origin unchanged - the pivot is NOT moved to the ground)"
        % (lo2.z, hi2.z))

    # UVs must be untouched by a geometry-only scale. Assert it rather than assume it - and a layer NAME
    # cannot be asserted: it survives any change to the coordinates it holds. Compare the coordinates.
    rep["uv_layers"] = [uv.name for uv in target.data.uv_layers]
    uv_after = {name: uv_fingerprint(bpy.data.objects[name]) for name in names}
    uv_changed = [name for name in names if uv_before[name] != uv_after[name]]
    rep["uv_before"] = uv_before
    rep["uv_after"] = uv_after
    rep["uv_unchanged"] = not uv_changed
    for name in names:
        for was, now in zip(uv_before[name], uv_after[name]):
            log("uv %r layer %r loops=%d checksum %.6f -> %.6f"
                % (name, was["name"], now["loops"], was["checksum"], now["checksum"]))
    if uv_changed:
        raise SystemExit("a geometry-only scale changed the UV coordinates of %s - the re-bake this "
                         "stage's docstring says is unnecessary WOULD be needed"
                         % ", ".join(sorted(uv_changed)))
    log("uvs unchanged: %d layer(s) on %d mesh(es), coordinates identical before and after"
        % (sum(len(v) for v in uv_after.values()), len(names)))

    os.makedirs(os.path.dirname(os.path.abspath(opts.out)), exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=opts.out)
    log("SAVED %s (%.1f MB)" % (opts.out, os.path.getsize(opts.out) / 1024 / 1024))

    if opts.fbx:
        for o in bpy.context.view_layer.objects:
            o.select_set(False)
        target.select_set(True)
        bpy.context.view_layer.objects.active = target
        os.makedirs(os.path.dirname(os.path.abspath(opts.fbx)), exist_ok=True)
        # Identical flags to rig_with_padded.py. `axis_up="Y"` with untouched Z-up geometry is the
        # combination that lands upright in Unity; a baked pre-rotation on top of that is what shipped an
        # upside-down character (finding 6).
        bpy.ops.export_scene.fbx(
            filepath=opts.fbx, use_selection=True, object_types={"MESH"},
            apply_unit_scale=True, apply_scale_options="FBX_SCALE_NONE", global_scale=1.0,
            axis_forward="-Z", axis_up="Y",
            use_mesh_modifiers=True, mesh_smooth_type="FACE", use_tspace=True,
            add_leaf_bones=False, bake_anim=False, path_mode="AUTO", embed_textures=False)
        log("WROTE %s (%.2f MB)" % (opts.fbx, os.path.getsize(opts.fbx) / 1024 / 1024))
        rep["fbx"] = opts.fbx

    rep["ok"] = True
    log("DONE_SCALE")


def main():
    opts = parse_opts()
    run(opts)
    path = opts.report or (os.path.splitext(opts.out)[0] + ".scale.json")
    with open(path, "w", encoding="utf-8") as fh:
        json.dump(STATE["report"], fh, indent=2)
    print("[scale] report: %s" % path)


main()
