r"""TEST (single character): does a FRESH unwrap + bake-from-dense fix the dark retopo?

THE HYPOTHESIS THIS TESTS, and why it is the last one standing.

The published retopos keep the DENSE mesh's UV coordinates - decimation preserves UVs, so the retopo
samples the original texture directly with no bake at all. Measured, that is not free:

    sampled at the mesh's own UVs      ratio atlas/source  p05..p95 = 1.000   (identical pixels)
    unlit render (pure albedo)         original p50 162.5  vs  retopo p50 154.7   (-6.8%)
    UV distortion                      dense p90/p10 1.4x   vs  retopo p90/p10 3.2x

So the texture is not the problem and the material is not the problem. The DISTORTION is: collapsing
3,526 verts to 726 merges vertices across UV seams that used to be split. A dense mesh keeps its seams by
duplicating vertices along them, so no triangle ever spans two charts; after decimation those duplicates
are gone, individual triangles straddle chart boundaries, and rasterisation then averages unrelated
regions of the atlas - dark blood into light fabric - which is what "too dark" actually measured.

A fresh unwrap removes that class of triangle entirely, but it also breaks the correspondence with the
original atlas, so the colour has to be re-transferred by baking FROM the dense mesh. Both halves are
required, and doing only one is the mistake that produced the smeared flat colours earlier:

    unwrap, no bake        ->  new UVs index a texture authored for the old ones   (garbage)
    bake, no unwrap        ->  bakes onto UVs that are already broken              (smeared)

UNLIKE `qr_bake_textures.py`, which is this same operator chain, the source here is an ordinary dense
mesh that is CO-LOCATED with the target, so no cage sweep is needed and `cage_extrusion` stays small.

Usage:
    blender -b --factory-startup --python scripts/blender/test_fresh_unwrap_bake.py -- ^
        --blend C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Master\Master.blend --target Patient_Retopo --source Patient ^
        --out artifacts/patient-unwrap-test --keep Patient_RetopoRig
"""
import argparse
import json
import os
import subprocess
import sys

import bpy
from mathutils import Matrix, Vector

STATE = {"report": {}}


def log(m):
    print("[uwb] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="test_fresh_unwrap_bake")
    p.add_argument("--blend", required=True, help="file holding the retopo target")
    p.add_argument("--target", required=True, help="the retopo mesh (gets the new UVs)")
    p.add_argument("--source-blend", dest="source_blend", default=None,
                   help="file holding the dense source (default: the same file as --blend)")
    p.add_argument("--source", required=True, help="the dense mesh to bake FROM")
    p.add_argument("--out", required=True, help="output directory")
    p.add_argument("--keep", default=None, help="comma-separated extra object names to keep")
    p.add_argument("--res", type=int, default=2048)
    p.add_argument("--margin", type=int, default=16)
    p.add_argument("--island-margin", dest="island_margin", type=float, default=0.004)
    return p.parse_args(args)


def tri_count(obj):
    return sum(len(p.vertices) - 2 for p in obj.data.polygons)


def world_bounds(obj):
    pts = [obj.matrix_world @ Vector(c) for c in obj.bound_box]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    return lo, hi


def uv_distortion(obj, label):
    """p90/p10 and p99/p50 of the ratio between a face's UV area and its 3D area.

    This is the number the whole test turns on: a warp-free layout is flat (1.0x), and the measured dense
    mesh sits at 1.4x while the decimated one sits at 3.2x. A fresh unwrap should land near the dense
    figure, and if it does not, the unwrap has not fixed the thing that was measured to be wrong.
    """
    uv = obj.data.uv_layers.active
    if uv is None:
        return None
    ratios = []
    for poly in obj.data.polygons:
        loop = [uv.data[li].uv for li in poly.loop_indices]
        vs = [obj.data.vertices[i].co for i in poly.vertices]
        if len(loop) < 3 or len(vs) < 3:
            continue
        ua = 0.0
        aa = 0.0
        for i in range(1, len(loop) - 1):
            ua += abs((loop[i][0] - loop[0][0]) * (loop[i + 1][1] - loop[0][1])
                      - (loop[i + 1][0] - loop[0][0]) * (loop[i][1] - loop[0][1])) * 0.5
            aa += ((vs[i] - vs[0]).cross(vs[i + 1] - vs[0])).length * 0.5
        if aa <= 1e-12 or ua <= 1e-12:
            continue
        ratios.append(ua / aa)
    if not ratios:
        return None
    ratios.sort()
    n = len(ratios)

    def q(f):
        return ratios[min(n - 1, int(n * f))]

    med = q(0.5)
    out = {"faces": n, "p10": q(0.10), "p50": med, "p90": q(0.90), "p99": q(0.99)}
    out["p90_over_p10"] = out["p90"] / out["p10"] if out["p10"] else None
    out["p99_over_p50"] = out["p99"] / med if med else None
    log("  %-8s UV distortion: p10=%.5f p50=%.5f p90=%.5f p99=%.5f  ->  p90/p10=%.2fx  p99/p50=%.2fx"
        % (label, out["p10"], med, out["p90"], out["p99"],
           out["p90_over_p10"] or 0, out["p99_over_p50"] or 0))
    return out


def uv_coverage(obj, res=256):
    """Fraction of the atlas the islands occupy, with the same trapezoid rule pad_baked_textures uses."""
    uv = obj.data.uv_layers.active
    if uv is None:
        return 0.0
    grid = bytearray(res * res)
    for poly in obj.data.polygons:
        loop = [uv.data[li].uv for li in poly.loop_indices]
        xs = [p[0] * res for p in loop]
        ys = [p[1] * res for p in loop]
        x0, x1 = max(0, int(min(xs))), min(res - 1, int(max(xs)) + 1)
        y0, y1 = max(0, int(min(ys))), min(res - 1, int(max(ys)) + 1)
        for gy in range(y0, y1 + 1):
            py = gy + 0.5
            for gx in range(x0, x1 + 1):
                px = gx + 0.5
                if point_in_poly(px / res, py / res, loop):
                    grid[gy * res + gx] = 1
    return sum(grid) / float(res * res)


def point_in_poly(x, y, poly):
    inside = False
    n = len(poly)
    for i in range(n):
        x0, y0 = poly[i]
        x1, y1 = poly[(i + 1) % n]
        if (y0 > y) != (y1 > y):
            xin = (x1 - x0) * (y - y0) / ((y1 - y0) or 1e-12) + x0
            if x < xin:
                inside = not inside
    return inside


def upstream_image(socket, depth=6):
    """Walk back from a Principled input to an image texture, if one feeds it.

    Depth-first over EVERY linked input rather than the first one: measured on this project's Patient
    material, a NORMAL_MAP node's first linked input is not its Color, so taking `inputs[0]` walked into a
    dead end and reported "<no image>" for a normal map that is plainly there in the node graph.
    """
    if socket is None or not socket.is_linked:
        return None
    seen = set()
    stack = [(socket.links[0].from_node, depth)]
    while stack:
        node, d = stack.pop(0)
        if node is None or d <= 0 or node.name in seen:
            continue
        seen.add(node.name)
        if node.type == "TEX_IMAGE":
            return node.image
        for inp in node.inputs:
            if inp.is_linked:
                stack.append((inp.links[0].from_node, d - 1))
    return None


def describe(obj, label):
    log("  %-8s '%s' verts=%d tris=%d uv=%s" % (label, obj.name, len(obj.data.vertices),
                                                tri_count(obj), [l.name for l in obj.data.uv_layers] or "NONE"))


def main():
    opts = parse_opts()
    os.makedirs(opts.out, exist_ok=True)
    rep = STATE["report"]
    bpy.ops.wm.open_mainfile(filepath=opts.blend)

    target = bpy.data.objects.get(opts.target)
    if target is None:
        raise SystemExit("no object %r" % opts.target)

    # The dense source usually lives in a DIFFERENT file from the retopo, because the pipeline splits the
    # pair across `_static` and `_rigged` outputs. It is linked in rather than merged, so the target's own
    # UVs, materials and rig are untouched by the import.
    if opts.source_blend and os.path.abspath(opts.source_blend) != os.path.abspath(opts.blend):
        before = set(bpy.data.objects.keys())
        with bpy.data.libraries.load(os.path.abspath(opts.source_blend), link=False) as (src, dst):
            dst.objects = [opts.source if n == opts.source else None for n in src.objects]
        added = [o for o in bpy.data.objects if o.name not in before]
        if not added:
            raise SystemExit("could not link %r from %s" % (opts.source, opts.source_blend))
        linked = added[0]
        # A link-time name collision (the dense and the retopo are both `char1`) silently renames the
        # import to `char1.001`, so the lookup below would resolve back to the TARGET and the bake would
        # be attempted against itself. The source is renamed to something that cannot collide instead.
        linked.name = "__bake_source"
        log("linked source from %s -> %r (renamed from the colliding import)" % (
            os.path.basename(opts.source_blend), linked.name))
        bpy.context.scene.collection.objects.link(linked)

    source = bpy.data.objects.get(opts.source if not opts.source_blend else "__bake_source")
    if source is None:
        raise SystemExit("no object %r" % opts.source)
    if source.name == target.name:
        raise SystemExit("--source and --target resolve to the same object (%r); a mesh cannot bake onto "
                         "itself" % source.name)

    keep = {target.name, source.name}
    if opts.keep:
        keep.update(n.strip() for n in opts.keep.split(",") if n.strip())

    # Strip the scene down to the two meshes under test. The blend carries eleven characters; rendering or
    # baking with any of them still in the render set is how earlier probes produced pictures of the wrong
    # object, so the removal is by allowlist rather than by hiding.
    removed = 0
    for obj in list(bpy.data.objects):
        if obj.name in keep:
            continue
        bpy.data.objects.remove(obj, do_unlink=True)
        removed += 1
    log("kept %s; removed %d other object(s)" % (sorted(keep), removed))

    # The retopo is bound to its rig, and a modifier would deform the bake target while the dense source
    # stays in rest pose. Removed rather than applied: the rig's own rest pose is what the source matches.
    for m in [m for m in target.modifiers if m.type == "ARMATURE"]:
        # Read the name BEFORE removing: the StructRNA is freed by the removal, so logging afterwards
        # raises "ReferenceError: StructRNA of type ArmatureModifier has been removed".
        mod_name = m.name
        target.modifiers.remove(m)
        log("  removed armature modifier '%s' from %r (bake must run in rest pose)" % (mod_name, target.name))

    describe(target, "target")
    describe(source, "source")

    # ---- Keep a copy of the retopo EXACTLY as it ships: the dense mesh's UVs and the original texture.
    #
    # This is the control, and it has to be cloned before the unwrap because the unwrap overwrites the UV
    # layer in place. Cloning geometry rather than rebuilding it from the pipeline means the two variants
    # differ in UVs and material ONLY - same vertices, same triangles, same world transform - so any
    # measured brightness difference is attributable to the change under test and nothing else. Earlier
    # comparisons in this project were confounded by probe objects left in the render set, which is why
    # the copy is parked far away and given no parent.
    control = target.copy()
    control.data = target.data.copy()
    control.name = "%s_OLD" % target.name
    control.data.name = "%s_OLD" % target.data.name
    control.parent = None
    control.matrix_world = target.matrix_world.copy()
    bpy.context.scene.collection.objects.link(control)
    # Set the matrix rather than `location.x += 2.0`, then force the depsgraph. MEASURED: assigning
    # `location` left `control.matrix_world` at the target's transform until something else triggered an
    # update, so the two variants rendered on top of each other and the camera framed the wrong midpoint -
    # which silently made one of the two images a picture of the other one.
    control.matrix_world = target.matrix_world @ Matrix.Translation(Vector((2.0, 0.0, 0.0)))
    bpy.context.view_layer.update()
    log("control '%s' cloned (dense UVs + original texture) with %d tris, parked 2 m along +X"
        % (control.name, tri_count(control)))

    rep["target_before"] = {"verts": len(target.data.vertices), "tris": tri_count(target)}
    rep["source"] = {"verts": len(source.data.vertices), "tris": tri_count(source)}

    # ---- Are they where the bake needs them? An offset bake produces a plausible but wrong texture and
    # reports nothing, so this is asserted rather than assumed.
    tlo, thi = world_bounds(target)
    slo, shi = world_bounds(source)
    delta = ((tlo + thi) * 0.5) - ((slo + shi) * 0.5)
    size_t = thi - tlo
    size_s = shi - slo
    log("TARGET bounds size=%s   SOURCE bounds size=%s" % (tuple(round(v, 4) for v in size_t),
                                                           tuple(round(v, 4) for v in size_s)))
    log("CENTRE_DELTA %s  (must be ~0 for the bake to line up)" % (tuple(round(v, 4) for v in delta),))
    rep["centre_delta"] = [round(v, 5) for v in delta]
    if delta.length > max(size_t.length, 1e-6) * 0.02:
        raise SystemExit("target and source are not co-located (delta %.5f) - bake would be misaligned"
                         % delta.length)

    rep["distortion_before"] = uv_distortion(target, "before")
    rep["coverage_before"] = round(uv_coverage(target), 4)
    log("  before   atlas coverage %.1f%%" % (100 * rep["coverage_before"]))

    # ---- Find the source material's channels BEFORE the unwrap, so a failure here costs nothing.
    src_mat = next((m for m in source.data.materials if m and m.use_nodes), None)
    if src_mat is None:
        raise SystemExit("source has no node material to bake from")
    src_principled = next((n for n in src_mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None)
    if src_principled is None:
        raise SystemExit("source material %r has no Principled BSDF" % src_mat.name)
    log("SOURCE_MATERIAL %r" % src_mat.name)

    src_images = {}
    for label, socket in (("basecolor", "Base Color"), ("roughness", "Roughness"),
                          ("normal", "Normal"), ("emission", "Emission Color")):
        img = upstream_image(src_principled.inputs.get(socket))
        src_images[label] = img
        log("  source %-10s <- %s" % (label, ("'%s' %dx%d" % (img.name, img.size[0], img.size[1]))
                                      if img else "<no image>"))

    # A metal surface has no diffuse component, and the DIFFUSE/COLOR pass is `base x (1 - metallic)`.
    # MEASURED: this Patient's authored material carries `Metallic = 1.0` as a constant, so the albedo bake
    # came back lum mean=0.0000 over 60,788 samples while reporting success - a black texture, no error.
    # Forcing metallic to 0 for the duration of the bake is what makes the pass read the colour at all.
    metal_socket = src_principled.inputs.get("Metallic")
    metal_was = None
    if metal_socket is not None and not metal_socket.is_linked:
        metal_was = metal_socket.default_value
        if metal_was > 0.001:
            metal_socket.default_value = 0.0
            log("  source Metallic forced %.3f -> 0.000 for the albedo bake (a metal surface has no "
                "diffuse term, so DIFFUSE/COLOR would bake pure black)" % metal_was)

    # ---- THE UNWRAP. This is half the hypothesis.
    bpy.ops.object.select_all(action="DESELECT")
    target.select_set(True)
    bpy.context.view_layer.objects.active = target
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.smart_project(angle_limit=1.15, island_margin=opts.island_margin)
    bpy.ops.object.mode_set(mode="OBJECT")
    log("SMART_PROJECT done (angle_limit=1.15 rad, island_margin=%.4f); uv layer=%r"
        % (opts.island_margin, target.data.uv_layers.active.name))

    rep["distortion_after"] = uv_distortion(target, "after")
    rep["coverage_after"] = round(uv_coverage(target), 4)
    log("  after    atlas coverage %.1f%%" % (100 * rep["coverage_after"]))

    # ---- THE BAKE. This is the other half: the new UVs index a texture authored for the old layout, so
    # the colour has to be re-rendered across.
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 4
    scene.cycles.use_denoising = False
    scene.render.bake.margin = opts.margin
    scene.render.bake.use_clear = True
    scene.render.bake.use_selected_to_active = True
    source.hide_render = False

    CHANNELS = [
        # There is no BASE_COLOR bake type. DIFFUSE with only the COLOR pass is the albedo; including
        # direct/indirect lighting would bake the scene's lighting into the texture instead of its colour.
        ("basecolor", "DIFFUSE", "sRGB", {"COLOR"}),
        ("roughness", "ROUGHNESS", "Non-Color", set()),
        ("normal", "NORMAL", "Non-Color", set()),
    ]

    # The target's OWN material is the source of any channel the dense mesh cannot supply. Read before the
    # first bake overwrites the slots, because `target.data.materials.clear()` is not reversible.
    carried = {}
    for mat in target.data.materials:
        if mat is None or not mat.use_nodes:
            continue
        tbsdf = next((n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None)
        if tbsdf is None:
            continue
        for label, socket in (("basecolor", "Base Color"), ("roughness", "Roughness"), ("normal", "Normal")):
            if label in carried:
                continue
            img = upstream_image(tbsdf.inputs.get(socket))
            if img is not None:
                carried[label] = img
    log("target carries its own: %s"
        % (", ".join("%s='%s'" % (k, v.name) for k, v in sorted(carried.items())) or "<nothing>"))

    baked = {}
    for label, bake_type, colorspace, pass_filter in CHANNELS:
        # The dense source has no roughness map (it is a constant) and its Normal input is fed by a
        # NORMAL_MAP node with NOTHING plugged into its Color socket - measured, so a bake of either would
        # produce a flat map that silently replaces a good one. Those channels are carried over instead.
        if src_images.get(label) is None:
            if label in carried:
                log("SKIP bake %s: the dense source has no %s image; carrying the target's '%s' forward"
                    % (label, label, carried[label].name))
            else:
                log("SKIP bake %s: the dense source has no %s image and the target has none to carry"
                    % (label, label))
            continue

        img = bpy.data.images.new("bake_%s" % label, width=opts.res, height=opts.res, alpha=False)
        img.colorspace_settings.name = colorspace
        img.generated_color = (0.0, 0.0, 0.0, 1.0)

        # Every material used during the bake needs an active image node, and the target's slot is what
        # receives the result - so a dedicated slot is swapped in per channel.
        bake_mat = bpy.data.materials.new("bake_%s_mat" % label)
        bake_mat.use_nodes = True
        nt = bake_mat.node_tree
        tex_node = nt.nodes.new("ShaderNodeTexImage")
        tex_node.image = img
        nt.nodes.active = tex_node

        target.data.materials.clear()
        target.data.materials.append(bake_mat)

        bpy.ops.object.select_all(action="DESELECT")
        target.select_set(True)
        source.select_set(True)
        bpy.context.view_layer.objects.active = target

        log("BAKING %s (%s) at %dx%d ..." % (label, bake_type, opts.res, opts.res))
        try:
            bpy.ops.object.bake(type=bake_type, use_selected_to_active=True,
                                cage_extrusion=max(size_t) * 0.02,
                                use_clear=True, margin=opts.margin,
                                pass_filter=pass_filter)
        except Exception as exc:  # noqa: BLE001
            log("BAKE_FAILED %s: %s: %s" % (label, type(exc).__name__, exc))
            continue

        out_path = os.path.join(os.path.abspath(opts.out), "%s_%s_%d.png" % (opts.target, label, opts.res))
        img.filepath_raw = out_path
        img.file_format = "PNG"
        if img.packed_file:
            img.unpack(method="REMOVE")
        img.save()
        img.filepath = out_path
        img.reload()
        baked[label] = out_path
        log("BAKED %s -> %s" % (label, out_path))

        # Measure the albedo immediately, because "the bake ran" has never been the same claim as "the
        # bake is the right brightness" in this pipeline - that gap is what shipped a 2.3x dark Nurse.
        # The all-zero case is the one that proves the point: the first run of this script reported
        # `lum mean=0.0000` over 60,788 samples and called the bake a success.
        if label == "basecolor":
            rep["bake_albedo"] = measure_image(img, "baked basecolor")
            if src_images.get("basecolor") is not None:
                rep["source_albedo"] = measure_image(src_images["basecolor"], "source basecolor")
                if rep["source_albedo"]["mean"] > 0:
                    ratio = rep["bake_albedo"]["mean"] / rep["source_albedo"]["mean"]
                    rep["albedo_ratio"] = round(ratio, 4)
                    log("  albedo ratio baked/source = %.4f" % ratio)
            if rep["bake_albedo"]["mean"] <= 0.0005:
                raise SystemExit("the albedo bake came back BLACK (lum mean=%.5f) - a bake that writes "
                                 "nothing must not be allowed to continue"
                                 % rep["bake_albedo"]["mean"])

    if metal_was is not None and metal_was > 0.001:
        src_principled.inputs["Metallic"].default_value = metal_was
        log("  source Metallic restored to %.3f" % metal_was)

    if "basecolor" not in baked:
        raise SystemExit("the albedo bake did not run - nothing to test")

    # ---- Rebuild the material around the bake, and report the wiring so "textured" is a measurement.
    new_mat = bpy.data.materials.new("%s_freshbake" % opts.target)
    new_mat.use_nodes = True
    nt = new_mat.node_tree
    bsdf = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
    bsdf.inputs["Metallic"].default_value = 0.0
    # A channel is used if it was baked, and otherwise carried over from the retopo's authored material -
    # which is how the normal map survives: the dense mesh has none wired, and a flat normal bake would be
    # worse than the authored map this character already ships.
    wiring = []
    for label, _bt, colorspace, _pf in CHANNELS:
        if label in baked:
            image = bpy.data.images.load(baked[label], check_existing=False)
            image.colorspace_settings.name = colorspace
            origin = "baked"
        elif label in carried:
            image = carried[label]
            origin = "carried"
        else:
            continue
        tex = nt.nodes.new("ShaderNodeTexImage")
        tex.image = image
        tex.location = (-700, 300 - 300 * len(wiring))
        if label == "normal":
            nm = nt.nodes.new("ShaderNodeNormalMap")
            nt.links.new(tex.outputs["Color"], nm.inputs["Color"])
            nt.links.new(nm.outputs["Normal"], bsdf.inputs["Normal"])
        else:
            nt.links.new(tex.outputs["Color"],
                         bsdf.inputs["Base Color" if label == "basecolor" else "Roughness"])
        wiring.append("%s=%s('%s')" % (label, origin, image.name))
    target.data.materials.clear()
    target.data.materials.append(new_mat)
    log("REBUILT_MATERIAL %r : %s" % (new_mat.name, ", ".join(wiring)))
    rep["channels"] = sorted(baked)
    rep["wiring"] = wiring

    for img in bpy.data.images:
        if img.name.startswith("bake_") or img.filepath in list(baked.values()):
            try:
                if not img.packed_file:
                    img.pack()
            except Exception as exc:  # noqa: BLE001
                log("  pack failed for %r: %s" % (img.name, exc))

    # The dense source is no longer needed in the render, but it stays in the file so the comparison can
    # be looked at side by side.
    source.hide_render = True
    control.hide_render = False

    # ---- Pad the baked atlas, because the fresh unwrap traded one problem for another and this is the
    # trade. Distortion went 3.17x -> 1.43x, but atlas coverage went 44.5% -> 38.8%, so ~61% of the new
    # atlas is background and the bake leaves it black. Unpadded, that black is what filtering and mip
    # averaging pull into the islands - the exact failure that shipped a 2.3x dark Nurse.
    #
    # Done by importing STAGE 2B'S OWN functions, never by re-implementing them here, so the padding
    # applied in this test is the arithmetic that actually ships.
    #
    # Two things make that import safe, and both were learned by getting it wrong. The module ends with a
    # bare `main()` call, so stubbing argv alone still ran argparse and then tried to open "/dev/null" as a
    # .blend. The file is therefore read as SOURCE, with its trailing `main()` call cut off before the code
    # object is executed - which leaves the functions available and runs nothing.
    albedo_img = None
    for node in nt.nodes:
        if node.type == "TEX_IMAGE" and node.image is not None and "basecolor" in node.image.name.lower():
            albedo_img = node.image
            break
    if albedo_img is not None:
        try:
            import types
            pad_path = os.path.join(os.path.dirname(os.path.abspath(__file__)), "pad_baked_textures.py")
            with open(pad_path, "r", encoding="utf-8") as fh:
                source = fh.read()
            cut = source.rstrip().rfind("\nmain()")
            if cut < 0:
                raise SystemExit("pad_baked_textures.py no longer ends with a bare main() call - the "
                                 "import guard here needs revisiting")
            pad = types.ModuleType("pad_baked_textures")
            pad.__file__ = pad_path
            exec(compile(source[:cut], pad_path, "exec"), pad.__dict__)

            mask = pad.make_filled_mask(albedo_img)
            need = pad.required_reach(mask, albedo_img.size[0], albedo_img.size[1])
            islands = 100.0 * sum(mask) / float(albedo_img.size[0] * albedo_img.size[1])
            log("  baked atlas islands %.1f%%; padding reach needed %s texels" % (islands, need))
            if need is None:
                log("  padding cannot reach part of the baked atlas - leaving it unpadded")
            else:
                added = pad.dilate_image(albedo_img, max(need, 512))
                log("  padded %d texels (reach %d)" % (added, max(need, 512)))
                albedo_img.filepath_raw = os.path.join(os.path.abspath(opts.out),
                                                       "char1_basecolor_padded.png")
                albedo_img.file_format = "PNG"
                if albedo_img.packed_file:
                    albedo_img.unpack(method="REMOVE")
                albedo_img.save()
                albedo_img.reload()
                rep["islands_pct"] = round(islands, 2)
                rep["padded_texels"] = added
                rep["reach_used"] = max(need, 512)
                measure_image(albedo_img, "padded basecolor")
        except Exception as exc:  # noqa: BLE001
            import traceback
            log("  padding skipped: %s: %s" % (type(exc).__name__, exc))
            log("  %s" % traceback.format_exc().strip().splitlines()[-1])

    render_comparison(target, control, opts, rep)

    out_blend = os.path.join(os.path.abspath(opts.out), "%s_freshbake.blend" % opts.target)
    bpy.ops.wm.save_as_mainfile(filepath=out_blend)
    log("SAVED %s" % out_blend)
    rep["out_blend"] = out_blend
    rep["ok"] = True
    log("DONE_UWB")

    path = os.path.join(os.path.abspath(opts.out), "unwrap_bake.json")
    with open(path, "w", encoding="utf-8") as fh:
        json.dump(rep, fh, indent=2)
    log("report: %s" % path)


def emissive_albedo_material(name, image):
    """A material that renders an image as pure, unlit colour.

    Unlit rather than lit on purpose. A lit render folds in shading, the light's angle and the shader's
    roughness, so it cannot separate "the texture is darker" from "the surface is oriented differently".
    Emission removes every one of those terms, which is the only way the number that comes out can be read
    as the texture's own brightness.
    """
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    nt = mat.node_tree
    for n in list(nt.nodes):
        nt.nodes.remove(n)
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    emit = nt.nodes.new("ShaderNodeEmission")
    tex = nt.nodes.new("ShaderNodeTexImage")
    tex.image = image
    nt.links.new(tex.outputs["Color"], emit.inputs["Color"])
    nt.links.new(emit.outputs["Emission"], out.inputs["Surface"])
    return mat


def render_comparison(target, control, opts, rep):
    """Render the retopo before and after, unlit, and measure both.

    Both are EXACT copies of the same geometry with the same world transform, so the render difference is
    the UV layout and the texture - nothing else. A black world and a Standard view transform keep the
    rendered pixel values proportional to albedo, which is what makes the means comparable at all: under
    Filmic/AgX the same albedo maps to different output depending on the surrounding brightness.
    """
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 8
    scene.cycles.use_denoising = False
    scene.render.resolution_x = 1000
    scene.render.resolution_y = 1000
    scene.render.resolution_percentage = 100
    scene.render.film_transparent = True
    scene.view_settings.view_transform = "Standard"
    scene.view_settings.look = "None"
    scene.view_settings.exposure = 0.0
    scene.view_settings.gamma = 1.0
    scene.render.image_settings.file_format = "PNG"
    # RGBA with a transparent film: the silhouette then comes from the alpha channel, which is exact.
    #
    # MEASURED why "not black" cannot be used for this: with a black world the first attempt counted 92.2%
    # of the frame as figure and every quartile as 0.0000, because the faint non-zero pixels that cover an
    # otherwise black frame all cleared a threshold chosen to exclude 8-bit quantisation. Alpha has no such
    # ambiguity - a pixel either hit geometry or it did not.
    scene.render.image_settings.color_mode = "RGBA"
    scene.render.image_settings.color_depth = "8"
    scene.world = bpy.data.worlds.new("black")
    scene.world.use_nodes = True
    bg = scene.world.node_tree.nodes.get("Background")
    if bg is not None:
        bg.inputs[0].default_value = (0.0, 0.0, 0.0, 1.0)
        bg.inputs[1].default_value = 0.0

    # A side-on orthographic camera, framed on BOTH figures from their real world bounds. Orthographic so
    # the two are not at different distances from the lens - a perspective camera would make whichever sat
    # further away darker, which is precisely the kind of confound this measurement exists to avoid.
    #
    # The frame is computed once, from both objects, and never recomputed per render: an earlier version
    # derived it from `matrix_world.translation` while the moves had not been evaluated yet, so each image
    # was framed with a different camera and the two were not comparable at all.
    bpy.context.view_layer.update()
    lo = Vector((1e9, 1e9, 1e9))
    hi = Vector((-1e9, -1e9, -1e9))
    for obj in (control, target):
        for corner in obj.bound_box:
            p = obj.matrix_world @ Vector(corner)
            lo = Vector((min(lo.x, p.x), min(lo.y, p.y), min(lo.z, p.z)))
            hi = Vector((max(hi.x, p.x), max(hi.y, p.y), max(hi.z, p.z)))
    log("  frame: X[%.3f..%.3f] Z[%.3f..%.3f]  (two figures, 2 m apart)"
        % (lo.x, hi.x, lo.z, hi.z))
    centre = (lo + hi) * 0.5
    span_x = (hi.x - lo.x) * 1.06
    cam_data = bpy.data.cameras.new("cmp_cam")
    cam_data.type = "ORTHO"
    cam_data.ortho_scale = max(span_x, (hi.z - lo.z) * 1.06)
    cam = bpy.data.objects.new("cmp_cam", cam_data)
    cam.location = Vector((centre.x, lo.y - 6.0, centre.z))
    cam.rotation_euler = (1.5707963, 0.0, 0.0)
    scene.collection.objects.link(cam)
    scene.camera = cam
    log("  camera: ortho_scale=%.4f at %s" % (cam_data.ortho_scale,
                                              tuple(round(v, 3) for v in cam.location)))

    variant = {}
    for label, obj in (("old", control), ("new", target)):
        # ONLY the object under test may be in the render. MEASURED, and this is what made every earlier
        # number in this comparison worthless: the dense source mesh sits at the origin, one metre from each
        # variant, so each "single-object" render actually framed TWO figures. The old render measured mean
        # 0.2882 with a quarter of its silhouette at exactly 0.0000 because half of what it had captured was
        # the untextured dark side of another object. Everything is hidden and exactly one is shown.
        for other in bpy.data.objects:
            if other.type == "MESH":
                other.hide_render = True
        obj.hide_render = False
        log("  RENDER %s: %d mesh object(s) in the render set"
            % (label, sum(1 for o in bpy.data.objects if o.type == "MESH" and not o.hide_render)))

        images = []
        for mat in obj.data.materials:
            if mat is None or not mat.use_nodes:
                continue
            bsdf = next((n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None)
            if bsdf is None:
                continue
            img = upstream_image(bsdf.inputs.get("Base Color"))
            if img is not None:
                images.append(img)
        if not images:
            log("  RENDER %s: no base colour image on %r - skipping" % (label, obj.name))
            continue
        log("  RENDER %s uses '%s'" % (label, images[0].name))
        measure_image(images[0], "%s texture" % label)
        obj.data.materials.clear()
        obj.data.materials.append(emissive_albedo_material("unlit_%s" % label, images[0]))

        path = os.path.join(os.path.abspath(opts.out), "unlit_%s.png" % label)
        scene.render.filepath = path
        bpy.ops.render.render(write_still=True)

        img = bpy.data.images.load(path, check_existing=False)
        stats = region_stats(img, inset=20)
        if stats is None:
            log("  RENDER %s: every pixel measured black" % label)
            continue
        variant[label] = stats
        log("  RENDER %-3s mean=%.4f p05=%.4f p25=%.4f p50=%.4f p75=%.4f p95=%.4f  "
            "(silhouette %d px, %.1f%%, bbox %s)"
            % (label, stats["mean"], stats["p05"], stats["p25"], stats["p50"], stats["p75"],
               stats["p95"], stats["coverage_px"], stats["coverage_pct"], stats["bbox"]))

    if "old" in variant and "new" in variant:
        # The two silhouettes must be the SAME SHAPE for the ratio to mean anything. They are the same
        # geometry, so a coverage difference means the two renders are not showing the same thing - which
        # is exactly how the first three attempts at this measurement went wrong.
        ca, cb = variant["old"]["coverage_px"], variant["new"]["coverage_px"]
        if min(ca, cb) and abs(ca - cb) / float(min(ca, cb)) > 0.02:
            log("  VERDICT suppressed: silhouettes differ by %.1f%% (%d vs %d px) - the two renders are "
                "not showing the same geometry" % (100.0 * abs(ca - cb) / min(ca, cb), ca, cb))
        else:
            for key in ("mean", "p50", "p25", "p75"):
                a, b = variant["old"][key], variant["new"][key]
                rep["ratio_%s" % key] = round(b / a, 4) if a else None
            log("  VERDICT  new/old  mean=%.4f  p50=%.4f  p25=%.4f  p75=%.4f"
                % (rep["ratio_mean"], rep["ratio_p50"], rep["ratio_p25"], rep["ratio_p75"]))
            log("  (the shipped retopo measured 0.9321 against the original in the earlier lit comparison; "
                "1.0000 here would mean the fresh unwrap+bake closes the gap)")
    rep["render"] = variant


def region_stats(img, inset=6):
    """Luma statistics over the figure's own bounding box, taken from the ALPHA channel.

    Cropping to the silhouette is what makes the two numbers comparable. A whole-image mean is dominated by
    how much empty frame each render happens to contain, and a raw histogram is dominated by the background
    around the figure - the first run of this comparison reported a 1.0586 ratio whose inputs were both
    roughly half background, and the second counted 92% of the frame as figure.
    """
    w, h = img.size
    px = list(img.pixels)
    mask = bytearray(w * h)
    for i in range(w * h):
        if px[i * 4 + 3] > 0.5:
            mask[i] = 1
    idx = [i for i in range(w * h) if mask[i]]
    if not idx:
        return None
    xs = [i % w for i in idx]
    ys = [i // w for i in idx]
    x0, x1 = max(0, min(xs) + inset), min(w - 1, max(xs) - inset)
    y0, y1 = max(0, min(ys) + inset), min(h - 1, max(ys) - inset)
    lums = []
    for y in range(y0, y1 + 1):
        for x in range(x0, x1 + 1):
            i = y * w + x
            if not mask[i]:
                continue
            lums.append((px[i * 4] + px[i * 4 + 1] + px[i * 4 + 2]) / 3.0)
    lums.sort()
    if not lums:
        return None
    n = len(lums)

    def q(f):
        return round(lums[min(n - 1, int(n * f))], 4)

    return {"bbox": [x0, y0, x1, y1], "coverage_px": len(idx),
            "coverage_pct": round(100.0 * len(idx) / float(w * h), 2),
            "mean": round(sum(lums) / n, 4),
            "p05": q(0.05), "p25": q(0.25), "p50": q(0.50), "p75": q(0.75), "p95": q(0.95)}


def measure_image(img, label):
    """Mean and percentiles of an image's luma. Used to compare a bake against its source."""
    px = list(img.pixels)
    n = len(px) // 4
    stride = max(1, n // 60000)
    lum = sorted((px[i * 4] + px[i * 4 + 1] + px[i * 4 + 2]) / 3.0 for i in range(0, n, stride))
    if not lum:
        return {"mean": 0.0}
    out = {"mean": round(sum(lum) / len(lum), 4),
           "p05": round(lum[int(len(lum) * 0.05)], 4),
           "p50": round(lum[int(len(lum) * 0.50)], 4),
           "p95": round(lum[int(len(lum) * 0.95)], 4),
           "sampled": len(lum)}
    log("  %-18s lum mean=%.4f p05=%.4f p50=%.4f p95=%.4f  (%d samples)"
        % (label, out["mean"], out["p05"], out["p50"], out["p95"], out["sampled"]))
    return out


main()
