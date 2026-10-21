"""Re-unwrap a retopo mesh and re-bake its channels from the dense source, then pad the atlas.

WHY THIS EXISTS. The published retopos carry the DENSE mesh's UV coordinates, because decimation preserves
UVs - so they sample the original texture directly and nothing was ever baked. That is free, but it is not
neutral, and the cost is measurable on every character:

    Patient, 1,500 tris, UV area vs 3D area, p90/p10
        dense mesh (7,097 tris)            1.38x
        retopo with the dense mesh's UVs   3.17x   <- what shipped
        retopo after a fresh unwrap        1.43x

Collapsing 3,526 verts to 726 destroys the duplicate vertices that split UV seams, so triangles end up
straddling chart boundaries and rasterisation averages unrelated atlas regions. Rendered unlit against the
original, that reads as the retopo being several percent dark - which is what "we wrecked the colours" was.

A fresh unwrap removes that class of triangle, but it also breaks the correspondence with the original
atlas, so the colour has to be re-transferred by baking FROM the dense mesh. BOTH HALVES ARE REQUIRED:

    unwrap, no bake   ->  the new UVs index a texture authored for the old ones   (garbage)
    bake, no unwrap   ->  bakes onto UVs that are already broken                  (smeared)

FOUR THINGS THIS SCRIPT HAS TO GET RIGHT, each of which silently produced a wrong answer first:

  1. The bake pass for albedo is EMIT, not DIFFUSE/COLOR. `DIFFUSE|COLOR` is `base x (1 - metallic)`, and
     these dense materials carry `Metallic = 1.0` as a constant - measured, the albedo came back
     `lum mean=0.0000` over 60,788 samples while reporting success. EMIT reads the emission input alone.
  2. The source mesh is linked from its OWN file (`_static` / `_rest`), because the `_rigged` file holds
     only the retopo. Linking renames on collision, so the import is renamed and the target is resolved by
     identity rather than by name.
  3. The dense source's rest pose is NOT the master blend's copy of it. `Master.blend` has a dense `Patient`
     whose surface sits a median 0.58 m from the retopo's; the co-located rest-pose mesh lives in the batch
     pipeline's `_static` output. A bake against the wrong one is misaligned and says nothing.
  4. The padding must be stage 2b's own `pad_baked_textures.py`. Importing it bare executes its module-level
     `main()`, which ran argparse against this script's argv and died; the source is read and its trailing
     `main()` call cut before it is compiled instead.

Usage:
    blender -b --factory-startup --python reunwrap_rebake.py -- ^
        --character Patient ^
        --retopo-blend artifacts/pipeline/batch/Patient/Patient_rigged.blend ^
        --source-blend artifacts/pipeline/batch/Patient/Patient_static.blend ^
        --out artifacts/retopo-rebake/Patient ^
        --publish "Assets/01_Game/04_Zombies/Assets/Hospital patient/Retopo" ^
        --names basecolor.jpg,normal.png,roughness.png ^
        [--source-object char1] [--target-object char1] [--res 2048] [--no-render]
"""
import argparse
import json
import os
import sys

import bpy
from mathutils import Matrix, Vector

STATE = {"report": {}}


def log(m):
    print("[rebake] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="reunwrap_rebake")
    p.add_argument("--character", required=True)
    p.add_argument("--retopo-blend", dest="retopo_blend", required=True)
    p.add_argument("--source-blend", dest="source_blend", required=True)
    p.add_argument("--out", required=True)
    p.add_argument("--publish", default=None,
                   help="Assets/ folder to write the re-baked atlases into, in place")
    p.add_argument("--names", default="basecolor.jpg,normal.png,roughness.png",
                   help="comma-separated published filenames to overwrite, positionally matching "
                        "albedo, normal, roughness")
    p.add_argument("--source-object", dest="source_object", default="char1")
    p.add_argument("--target-object", dest="target_object", default="char1")
    p.add_argument("--res", type=int, default=2048)
    p.add_argument("--margin", type=int, default=16)
    p.add_argument("--island-margin", dest="island_margin", type=float, default=0.004)
    p.add_argument("--no-render", dest="no_render", action="store_true")
    p.add_argument("--only-channels", dest="only_channels", default=None,
                   help="comma-separated subset of basecolor,normal,roughness to bake; the others are left "
                        "alone rather than re-baked and re-published")
    return p.parse_args(args)


def tri_count(obj):
    return sum(len(p.vertices) - 2 for p in obj.data.polygons)


def world_bounds(obj):
    pts = [obj.matrix_world @ Vector(c) for c in obj.bound_box]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    return lo, hi


def measure_image(img, label):
    px = list(img.pixels)
    n = len(px) // 4
    stride = max(1, n // 60000)
    lum = sorted((px[i * 4] + px[i * 4 + 1] + px[i * 4 + 2]) / 3.0 for i in range(0, n, stride))
    if not lum:
        return {"mean": 0.0}
    out = {"mean": round(sum(lum) / len(lum), 4),
           "p05": round(lum[int(len(lum) * 0.05)], 4),
           "p50": round(lum[int(len(lum) * 0.50)], 4),
           "p95": round(lum[int(len(lum) * 0.95)], 4)}
    log("  %-24s lum mean=%.4f p05=%.4f p50=%.4f p95=%.4f" % (label, out["mean"], out["p05"],
                                                             out["p50"], out["p95"]))
    return out


def find_upstream_image(socket, depth=6):
    """Walk back from a Principled input to an image texture, breadth-first over every linked input."""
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


def principled_of(obj):
    """The first Principled BSDF among this object's OWN material slots."""
    for mat in obj.data.materials:
        if mat is None or not mat.use_nodes:
            continue
        node = next((n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None)
        if node is not None:
            return mat, node
    return None, None


def uv_distortion(obj):
    uv = obj.data.uv_layers.active
    if uv is None:
        return None
    ratios = []
    for poly in obj.data.polygons:
        loop = [uv.data[li].uv for li in poly.loop_indices]
        vs = [obj.data.vertices[i].co for i in poly.vertices]
        if len(loop) < 3 or len(vs) < 3:
            continue
        ua = aa = 0.0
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

    return {"p10": q(0.10), "p50": q(0.50), "p90": q(0.90), "p99": q(0.99),
            "p90_over_p10": q(0.90) / q(0.10) if q(0.10) else None,
            "p99_over_p50": q(0.99) / q(0.50) if q(0.50) else None}


def uv_coverage(obj, res=256):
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
            for gx in range(x0, x1 + 1):
                if point_in_poly((gx + 0.5) / res, (gy + 0.5) / res, loop):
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


def load_pad_module():
    """Import stage 2b's padding functions WITHOUT running its module-level main().

    Measured the hard way: `import pad_baked_textures` executes the bare `main()` at the bottom of that
    file, which calls argparse against whatever argv this script happens to have and kills the run. Reading
    the source and cutting the trailing call is what makes the import side-effect free - and the padding
    arithmetic stays stage 2b's, so the two cannot drift apart.
    """
    import types
    path = os.path.join(os.path.dirname(os.path.abspath(__file__)), "pad_baked_textures.py")
    with open(path, "r", encoding="utf-8") as fh:
        source = fh.read()
    cut = source.rstrip().rfind("\nmain()")
    if cut < 0:
        raise SystemExit("pad_baked_textures.py no longer ends with a bare main() call - the import guard "
                         "in reunwrap_rebake.py needs revisiting")
    module = types.ModuleType("pad_baked_textures")
    module.__file__ = path
    exec(compile(source[:cut], path, "exec"), module.__dict__)
    return module


def emissive_albedo_material(name, image):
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


def region_stats(img, inset=6):
    """Luma percentiles inside the figure's own bounding box, taken from the ALPHA channel.

    Alpha and not "not black": measured, a threshold that excludes 8-bit quantisation still counted 92.2%
    of a black frame as figure, because faint non-zero pixels cover the whole image.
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
        base = y * w
        for x in range(x0, x1 + 1):
            i = base + x
            if mask[i]:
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


def render_comparison(target, control, opts, rep, out_dir):
    """Unlit A/B render of the retopo before and after, both rendered alone.

    The "new" side reads the PUBLISHED basecolour file, not whatever image happens to be wired into the
    material. MEASURED why: on a `--only-channels normal` re-run the material's Base Color is the carried
    source map (`Image_0.jpg`), so the comparison reported 0.9636 - a 3.6% "regression" that was entirely an
    artefact of comparing the rebaked normal against the ORIGINAL albedo. The claim being tested is "the
    published atlas reproduces the shipped appearance", so the published file is what must be measured.
    """
    published_albedo = None
    if opts.publish:
        names = [n.strip() for n in opts.names.split(",") if n.strip()]
        if names:
            candidate = os.path.join(opts.publish, names[0])
            if os.path.exists(candidate):
                published_albedo = candidate
                log("  comparison will measure the PUBLISHED albedo '%s'" % candidate)
    if published_albedo is None:
        log("  comparison will measure whatever albedo is wired into the material (nothing published yet)")

    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 8
    scene.cycles.use_denoising = False
    scene.render.resolution_x = 1000
    scene.render.resolution_y = 1000
    scene.render.resolution_percentage = 100
    scene.render.film_transparent = True
    # Standard, or the rendered values stop being proportional to albedo - Filmic/AgX map the same albedo
    # to different output depending on what surrounds it, which makes a mean comparison meaningless.
    scene.view_settings.view_transform = "Standard"
    scene.view_settings.look = "None"
    scene.view_settings.exposure = 0.0
    scene.view_settings.gamma = 1.0
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"
    scene.render.image_settings.color_depth = "8"
    scene.world = bpy.data.worlds.new("black")
    scene.world.use_nodes = True
    bg = scene.world.node_tree.nodes.get("Background")
    if bg is not None:
        bg.inputs[0].default_value = (0.0, 0.0, 0.0, 1.0)
        bg.inputs[1].default_value = 0.0

    bpy.context.view_layer.update()
    lo = Vector((1e9, 1e9, 1e9))
    hi = Vector((-1e9, -1e9, -1e9))
    for obj in (control, target):
        for corner in obj.bound_box:
            p = obj.matrix_world @ Vector(corner)
            lo = Vector((min(lo.x, p.x), min(lo.y, p.y), min(lo.z, p.z)))
            hi = Vector((max(hi.x, p.x), max(hi.y, p.y), max(hi.z, p.z)))
    centre = (lo + hi) * 0.5
    cam_data = bpy.data.cameras.new("cmp_cam")
    cam_data.type = "ORTHO"
    cam_data.ortho_scale = max((hi.x - lo.x) * 1.06, (hi.z - lo.z) * 1.06)
    cam = bpy.data.objects.new("cmp_cam", cam_data)
    cam.location = Vector((centre.x, lo.y - 6.0, centre.z))
    cam.rotation_euler = (1.5707963, 0.0, 0.0)
    scene.collection.objects.link(cam)
    scene.camera = cam
    log("  camera: ortho_scale=%.4f frame X[%.3f..%.3f] Z[%.3f..%.3f]"
        % (cam_data.ortho_scale, lo.x, hi.x, lo.z, hi.z))

    variant = {}
    for label, obj in (("old", control), ("new", target)):
        # ONLY the object under test may be in the render. The dense source sits about a metre away, so
        # without this each "single-object" render silently frames two figures and the result is nonsense -
        # measured, one attempt reported mean 0.2882 with a quarter of its silhouette at exactly 0.0000.
        for other in bpy.data.objects:
            if other.type == "MESH":
                other.hide_render = True
        obj.hide_render = False
        shown = sum(1 for o in bpy.data.objects if o.type == "MESH" and not o.hide_render)
        if shown != 1:
            log("  RENDER %s: %d meshes visible, expected 1 - result would be confounded" % (label, shown))

        image = None
        mat, bsdf = principled_of(obj)
        if label == "new" and published_albedo:
            image = bpy.data.images.load(published_albedo, check_existing=False)
            image.colorspace_settings.name = "sRGB"
        elif bsdf is not None:
            image = find_upstream_image(bsdf.inputs.get("Base Color"))
        if image is None:
            log("  RENDER %s: no base colour image on '%s' - skipping" % (label, obj.name))
            continue
        measure_image(image, "%s texture" % label)
        obj.data.materials.clear()
        obj.data.materials.append(emissive_albedo_material("unlit_%s" % label, image))

        path = os.path.join(out_dir, "unlit_%s.png" % label)
        scene.render.filepath = path
        bpy.ops.render.render(write_still=True)
        stats = region_stats(bpy.data.images.load(path, check_existing=False))
        if stats is None:
            log("  RENDER %s: every pixel measured black" % label)
            continue
        variant[label] = stats
        log("  RENDER %-3s mean=%.4f p05=%.4f p25=%.4f p50=%.4f p75=%.4f p95=%.4f  "
            "(silhouette %d px, %.2f%%, bbox %s)"
            % (label, stats["mean"], stats["p05"], stats["p25"], stats["p50"], stats["p75"],
               stats["p95"], stats["coverage_px"], stats["coverage_pct"], stats["bbox"]))

    if "old" in variant and "new" in variant:
        ca, cb = variant["old"]["coverage_px"], variant["new"]["coverage_px"]
        # The two are the same geometry, so their silhouettes must match. A difference means the renders
        # are not showing the same thing, and the ratio below would be measuring the difference.
        if min(ca, cb) and abs(ca - cb) / float(min(ca, cb)) > 0.02:
            log("  VERDICT suppressed: silhouettes differ by %.1f%% (%d vs %d px)"
                % (100.0 * abs(ca - cb) / min(ca, cb), ca, cb))
        else:
            for key in ("mean", "p50", "p25", "p75"):
                a, b = variant["old"][key], variant["new"][key]
                rep["ratio_%s" % key] = round(b / a, 4) if a else None
            log("  VERDICT %s new/old  mean=%.4f  p50=%.4f  p25=%.4f  p75=%.4f"
                % (opts.character, rep["ratio_mean"], rep["ratio_p50"], rep["ratio_p25"],
                   rep["ratio_p75"]))
    rep["render"] = variant


def main():
    opts = parse_opts()
    out_dir = os.path.abspath(opts.out)
    os.makedirs(out_dir, exist_ok=True)
    rep = STATE["report"]
    rep["character"] = opts.character

    bpy.ops.wm.open_mainfile(filepath=os.path.abspath(opts.retopo_blend))

    target = bpy.data.objects.get(opts.target_object)
    if target is None:
        target = next((o for o in bpy.data.objects if o.type == "MESH"), None)
    if target is None:
        raise SystemExit("no mesh in %s" % opts.retopo_blend)

    # Link the dense source from its own file. `bpy.data.libraries.load` renames on collision, so the
    # import is renamed immediately and the target is resolved by IDENTITY afterwards - resolving by name
    # returns the target itself and the bake would be attempted against the mesh it is meant to fill.
    before = set(bpy.data.objects.keys())
    with bpy.data.libraries.load(os.path.abspath(opts.source_blend), link=False) as (src, dst):
        dst.objects = [opts.source_object if n == opts.source_object else None for n in src.objects]
    added = [o for o in bpy.data.objects if o.name not in before]
    if not added:
        raise SystemExit("could not link %r from %s" % (opts.source_object, opts.source_blend))
    source = added[0]
    source.name = "__bake_source"
    if source == target or source.data == target.data:
        raise SystemExit("the linked source resolved to the target mesh - refusing to bake a mesh onto "
                         "itself")
    bpy.context.scene.collection.objects.link(source)
    log("%s: target '%s' %d tris, source '%s' %d tris (linked from %s)"
        % (opts.character, target.name, tri_count(target), source.name, tri_count(source),
           os.path.basename(opts.source_blend)))

    # Keep only the two meshes plus the target's rig. Eleven characters' worth of geometry in the render set
    # is how earlier probes produced pictures of the wrong object.
    keep = {target, source}
    parent = target.parent
    if parent is not None and parent.type == "ARMATURE":
        keep.add(parent)
    for obj in list(bpy.data.objects):
        if obj not in keep:
            bpy.data.objects.remove(obj, do_unlink=True)

    # A modifier would deform the bake target while the source stays in its rest pose. The rig's own rest
    # pose is what the source matches, so the modifier is removed rather than applied.
    for m in [m for m in target.modifiers if m.type == "ARMATURE"]:
        mod_name = m.name  # read before removal: the StructRNA is freed by it
        target.modifiers.remove(m)
        log("  removed armature modifier '%s' (bake must run in rest pose)" % mod_name)

    tlo, thi = world_bounds(target)
    slo, shi = world_bounds(source)
    delta = ((tlo + thi) * 0.5) - ((slo + shi) * 0.5)
    size_t = thi - tlo
    log("  target Z[%.4f..%.4f]  source Z[%.4f..%.4f]  centre delta %.5f"
        % (tlo.z, thi.z, slo.z, shi.z, delta.length))
    rep["centre_delta"] = round(delta.length, 5)
    if delta.length > max(size_t.length, 1e-6) * 0.02:
        raise SystemExit("%s: target and source are not co-located (delta %.5f) - the bake would be "
                         "misaligned" % (opts.character, delta.length))

    rep["before"] = uv_distortion(target)
    rep["coverage_before"] = round(uv_coverage(target), 4)
    log("  before: distortion p90/p10=%.2fx p99/p50=%.2fx  coverage %.1f%%"
        % (rep["before"]["p90_over_p10"], rep["before"]["p99_over_p50"],
           100 * rep["coverage_before"]))

    # The control: the retopo EXACTLY as it ships, cloned before the unwrap overwrites the UV layer. Same
    # vertices, same triangles, same transform - so any measured difference is the UVs and the texture.
    control = target.copy()
    control.data = target.data.copy()
    control.name = "%s_OLD" % target.name
    control.parent = None
    control.matrix_world = target.matrix_world @ Matrix.Translation(Vector((2.0, 0.0, 0.0)))
    bpy.context.scene.collection.objects.link(control)
    bpy.context.view_layer.update()

    # ---- What the retopo already carries, and what the dense source can supply.
    _, tgt_bsdf = principled_of(target)
    _, src_bsdf = principled_of(source)
    if src_bsdf is None:
        raise SystemExit("the dense source has no Principled material to bake from")

    carried = {}
    for label, socket in (("basecolor", "Base Color"), ("roughness", "Roughness"), ("normal", "Normal")):
        img = find_upstream_image(tgt_bsdf.inputs.get(socket)) if tgt_bsdf is not None else None
        if img is not None:
            carried[label] = img
    src_images = {}
    for label, socket in (("basecolor", "Base Color"), ("roughness", "Roughness"), ("normal", "Normal")):
        src_images[label] = find_upstream_image(src_bsdf.inputs.get(socket))
    log("  source channels: %s" % ", ".join("%s=%s" % (k, v.name if v else "<none>")
                                            for k, v in sorted(src_images.items())))
    log("  target channels: %s" % ", ".join("%s=%s" % (k, v.name) for k, v in sorted(carried.items())))

    # ---- THE UNWRAP. Half the fix.
    bpy.ops.object.select_all(action="DESELECT")
    target.select_set(True)
    bpy.context.view_layer.objects.active = target
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.smart_project(angle_limit=1.15, island_margin=opts.island_margin)
    bpy.ops.object.mode_set(mode="OBJECT")
    rep["after"] = uv_distortion(target)
    rep["coverage_after"] = round(uv_coverage(target), 4)
    log("  after : distortion p90/p10=%.2fx p99/p50=%.2fx  coverage %.1f%%  (uv layer '%s')"
        % (rep["after"]["p90_over_p10"], rep["after"]["p99_over_p50"],
           100 * rep["coverage_after"], target.data.uv_layers.active.name))
    if rep["after"]["p90_over_p10"] >= rep["before"]["p90_over_p10"]:
        raise SystemExit("%s: the fresh unwrap did NOT reduce distortion (%.2fx -> %.2fx); the fix under "
                         "test has not applied" % (opts.character, rep["before"]["p90_over_p10"],
                                                   rep["after"]["p90_over_p10"]))

    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 4
    scene.cycles.use_denoising = False
    scene.render.bake.margin = opts.margin
    scene.render.bake.use_clear = True
    scene.render.bake.use_selected_to_active = True
    source.hide_render = False

    # The SOURCE gets a purpose-built material, and each colour channel is routed through an Emission
    # shader into a bake of type EMIT. Three things decide that shape:
    #
    #   * `DIFFUSE|COLOR` is `base x (1 - metallic)`, and these dense materials carry `Metallic = 1.0` as a
    #     constant - measured, the albedo came back `lum mean=0.0000` over 60,788 samples and reported
    #     success. EMIT reads one input and nothing else.
    #   * The TARGET's own slot needs to hold only the destination image, which is all a bake asks of it.
    #   * `NORMAL` is the exception and stays type `NORMAL`: that pass re-projects the dense surface's
    #     shading normal into the TARGET's tangent space, reading the source material's Normal input for
    #     the detail. Pointing it at the AUTHORED normal map is what makes it a transfer rather than a
    #     bland surface-normal map that would silently replace a good one.
    scratch = bpy.data.materials.new("__bake_source")
    scratch.use_nodes = True
    snt = scratch.node_tree
    for n in list(snt.nodes):
        snt.nodes.remove(n)
    s_out = snt.nodes.new("ShaderNodeOutputMaterial")
    s_bsdf = snt.nodes.new("ShaderNodeBsdfPrincipled")
    s_lit = snt.nodes.new("ShaderNodeTexImage")
    s_emit = snt.nodes.new("ShaderNodeEmission")
    s_bsdf.inputs["Metallic"].default_value = 0.0
    if "Emission Strength" in s_bsdf.inputs:
        s_bsdf.inputs["Emission Strength"].default_value = 0.0
    snt.links.new(s_lit.outputs["Color"], s_bsdf.inputs["Base Color"])
    snt.links.new(s_bsdf.outputs["BSDF"], s_out.inputs["Surface"])
    # The EMIT route reads s_emit's own Color input, and s_lit is shared between the two routes - so the
    # link lives here, once. Setting `s_emit.inputs["Color"].default_value` instead (the first version of
    # this) left the emission socket unlinked and emitted black, which measured `mean=0.0000` and reported
    # the bake as a success.
    snt.links.new(s_lit.outputs["Color"], s_emit.inputs["Color"])

    src_normal = src_images.get("normal")
    # WHERE THE NORMAL DETAIL COMES FROM, and this is the part that is easy to get wrong.
    #
    # The `NORMAL` bake pass re-projects the source surface's SHADING normal into the target's tangent
    # space. If the source's Normal input is unlinked, that shading normal carries no detail at all and the
    # bake writes a bland surface-normal map - which does not fail, does not warn, and quietly REPLACES a
    # good authored map with a worse one. Measured across these ten characters: the dense FBX materials
    # carry a `NORMAL_MAP` node with nothing plugged into its Color socket, so `src_images['normal']` is
    # None for eight of them while the retopo's own `normal.png` is a real 2048 map.
    #
    # So the detail source is the dense mesh's own normal map when it has one, and the retopo's carried map
    # otherwise - the TARGET's original UVs appear nowhere in the bake, so feeding its map back in costs
    # nothing and is strictly better than discarding the detail.
    detail_normal = src_normal if src_normal is not None else carried.get("normal")
    if detail_normal is not None:
        ntex = snt.nodes.new("ShaderNodeTexImage")
        ntex.image = detail_normal
        # `colorspace_settings` belongs to the IMAGE, not to the texture NODE. Reaching for it on the node
        # is an AttributeError, and it cost three characters a run: the attribute is on `ntex.image`.
        ntex.image.colorspace_settings.name = "Non-Color"
        nmap = snt.nodes.new("ShaderNodeNormalMap")
        snt.links.new(ntex.outputs["Color"], nmap.inputs["Color"])
        snt.links.new(nmap.outputs["Normal"], s_bsdf.inputs["Normal"])
        origin = "the dense mesh's own" if src_normal is not None else "the retopo's carried"
        log("  normal detail for the NORMAL pass comes from %s map '%s'" % (origin, detail_normal.name))
    else:
        log("  WARNING: neither the dense source nor the retopo has a normal map; the NORMAL pass would "
            "write a flat surface-normal map")

    source.data.materials.clear()
    source.data.materials.append(scratch)

    def route_surface_to(node):
        """Point the source's Material Output at exactly one shader."""
        for link in list(snt.links):
            if link.to_node == s_out:
                snt.links.remove(link)
        socket = "Emission" if node.type == "EMISSION" else "BSDF"
        snt.links.new(node.outputs[socket], s_out.inputs["Surface"])

    CHANNELS = (("basecolor", "sRGB"), ("normal", "Non-Color"), ("roughness", "Non-Color"))
    only = set(n.strip() for n in opts.only_channels.split(",")) if opts.only_channels else None
    if only:
        # A re-bake of one channel must NOT re-randomise the others. The bake is noise-free at 4 samples for
        # an EMIT pass, but re-running all three would still rewrite three published files and churn their
        # `.meta` for no reason - and on a channel whose source is a noisy map it genuinely does change.
        log("  only re-baking: %s" % sorted(only))
    baked = {}
    for label, colorspace in CHANNELS:
        if only and label not in only:
            log("  SKIP %-10s (not in --only-channels)" % label)
            continue
        src_img = src_images.get(label)
        origin = "dense"
        if src_img is None:
            src_img = carried.get(label)
            origin = "carried"
        if src_img is None and label != "normal":
            log("  SKIP %s: neither the dense source nor the retopo has one" % label)
            continue

        if label == "normal":
            bake_type = "NORMAL"
            s_lit.image = src_images.get("basecolor") or carried.get("basecolor")
            route_surface_to(s_bsdf)
            detail = "from '%s'" % (detail_normal.name if detail_normal else "<no detail source>")
        else:
            bake_type = "EMIT"
            s_lit.image = src_img
            route_surface_to(s_emit)
            detail = "'%s'" % src_img.name

        img = bpy.data.images.new("bake_%s" % label, width=opts.res, height=opts.res, alpha=False)
        img.colorspace_settings.name = colorspace
        img.generated_color = (0.0, 0.0, 0.0, 1.0)
        bake_mat = bpy.data.materials.new("bake_%s_mat" % label)
        bake_mat.use_nodes = True
        bnt = bake_mat.node_tree
        bnode = bnt.nodes.new("ShaderNodeTexImage")
        bnode.image = img
        bnt.nodes.active = bnode
        target.data.materials.clear()
        target.data.materials.append(bake_mat)

        bpy.ops.object.select_all(action="DESELECT")
        target.select_set(True)
        source.select_set(True)
        bpy.context.view_layer.objects.active = target
        log("  BAKING %-10s via %-6s from %s %s ..." % (label, bake_type, origin, detail))
        try:
            bpy.ops.object.bake(type=bake_type, use_selected_to_active=True,
                                cage_extrusion=max(size_t) * 0.02, use_clear=True,
                                margin=opts.margin)
        except Exception as exc:  # noqa: BLE001
            log("  BAKE_FAILED %s: %s: %s" % (label, type(exc).__name__, exc))
            continue

        path = os.path.join(out_dir, "%s_%s_%d.png" % (opts.character, label, opts.res))
        img.filepath_raw = path
        img.file_format = "PNG"
        if img.packed_file:
            img.unpack(method="REMOVE")
        img.save()
        img.filepath = path
        img.reload()
        baked[label] = path
        key = "%s_%s" % (label, origin)
        rep[key] = measure_image(img, "%s (%s)" % (label, origin))
        # FLUSH the image before the next channel. Each 2048x2048 RGBA float buffer is ~67 MB and Blender
        # keeps every one alive in `bpy.data.images`; three channels plus the padding copies is what killed
        # this run on two characters - the log simply stops mid-bake with no Python traceback at all, which
        # reads like a hang rather than the out-of-memory it is. The file on disk is the artefact, so the
        # datablock is released here and re-loaded only where it is genuinely needed.
        bpy.data.images.remove(img)
        if label == "basecolor" and rep[key]["mean"] <= 0.0005:
            raise SystemExit("%s: the albedo bake came back BLACK (mean=%.5f) - a bake that writes nothing "
                             "must not be allowed to continue" % (opts.character, rep[key]["mean"]))

    # The albedo is the one channel that cannot be skipped on a full run: without it the target has no
    # colour at all. A selective re-bake states its scope explicitly, so it is exempt.
    if "basecolor" not in baked and not only:
        raise SystemExit("%s: the albedo bake did not run" % opts.character)
    if not baked:
        raise SystemExit("%s: no channel was baked" % opts.character)

    # ---- PAD every baked channel. A fresh unwrap covers LESS of the atlas than the dense layout did
    # (measured on the Patient: 44.5% -> 38.8%), so the unpadded background is larger, and filtering pulls
    # that black into the islands - the failure that shipped a 2.3x dark Nurse.
    #
    # One channel is loaded at a time and released straight afterwards. `dilate_image` converts the whole
    # 2048x2048 RGBA buffer to a Python float list, so holding three of those at once is several hundred MB
    # of Python objects on top of the image datablocks - which is the same out-of-memory that stopped the
    # bake loop, one stage later.
    pad = load_pad_module()
    padded = {}
    for label in ("basecolor", "normal", "roughness"):
        if label not in baked:
            continue
        img = bpy.data.images.load(baked[label], check_existing=False)
        mask = pad.make_filled_mask(img)
        need = pad.required_reach(mask, img.size[0], img.size[1])
        islands = 100.0 * sum(mask) / float(img.size[0] * img.size[1])
        if need is None:
            log("  %-10s islands %.1f%% - padding cannot reach part of it; left unpadded" % (label, islands))
            bpy.data.images.remove(img)
            # The unpadded bake is still the artefact to publish, so it stands in for the padded one.
            padded[label] = baked[label]
            continue
        effective = max(need, 512)
        added = pad.dilate_image(img, effective)
        path = os.path.join(out_dir, "%s_%s_%d_padded.png" % (opts.character, label, opts.res))
        img.filepath_raw = path
        img.file_format = "PNG"
        if img.packed_file:
            img.unpack(method="REMOVE")
        img.save()
        stats = measure_image(img, "%s padded" % label)
        padded[label] = path
        rep["pad_%s" % label] = {"islands_pct": round(islands, 2), "reach_needed": need,
                                 "reach_used": effective, "texels_added": added, "after": stats}
        log("  %-10s islands %.1f%%  reach %d  +%d texels" % (label, islands, effective, added))
        bpy.data.images.remove(img)

    # ---- Rebuild the material so the .blend shows the result, and report the wiring.
    new_mat = bpy.data.materials.new("%s_retopo_rebaked" % opts.character)
    new_mat.use_nodes = True
    nt = new_mat.node_tree
    bsdf = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
    bsdf.inputs["Metallic"].default_value = 0.0
    wiring = []
    for label, _cs in CHANNELS:
        if label in padded:
            image = bpy.data.images.load(padded[label], check_existing=False)
            image.colorspace_settings.name = "sRGB" if label == "basecolor" else "Non-Color"
            origin = "baked"
        elif label in carried:
            image, origin = carried[label], "carried"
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
    log("REBUILT_MATERIAL '%s': %s" % (new_mat.name, ", ".join(wiring)))
    rep["wiring"] = wiring
    rep["published"] = {}

    # ---- Publish in place. Overwriting the SAME filenames is what keeps every Unity reference alive: the
    # `.meta` (and its GUID) is matched by filepath, so materials keep pointing at these textures. New
    # filenames would orphan them.
    if opts.publish:
        # Only the channels this run actually re-baked are re-published. A selective re-bake states its
        # scope explicitly, and rewriting the other channels would churn their `.meta` for no reason and
        # could re-encode an atlas this run never measured.
        #
        # `--names` also bounds WHICH channels are published, not just their filenames: the Stripper ships
        # only two (its dense source has no roughness map, so there is nothing to bake one from), and a
        # third name there would be a request to publish a channel it does not have.
        names = [n.strip() for n in opts.names.split(",") if n.strip()]
        roles = ["basecolor", "normal", "roughness"]
        pub_dir = opts.publish if os.path.isabs(opts.publish) else os.path.abspath(opts.publish)
        os.makedirs(pub_dir, exist_ok=True)
        for role, fname in zip(roles, names):
            if role not in baked:
                log("  PUBLISH %-10s -> skipped (not re-baked in this run)" % fname)
                continue
            src = padded.get(role) or baked.get(role)
            if src is None:
                log("  PUBLISH %-10s -> SKIPPED (nothing padded or baked for this channel)" % fname)
                continue
            dst = os.path.join(pub_dir, fname)
            old_size = os.path.getsize(dst) if os.path.exists(dst) else 0
            # Loaded fresh from the padded FILE. An earlier version reused a live datablock by name, but
            # the bake and pad loops now release theirs to keep peak memory down, so the file is the only
            # reliable source - and `bpy.data.images.load(src)` on a path already loaded once produced a
            # datablock named `..._padded.png.001` with NO pixel data, which fails on `save()` with
            # "does not have any image data". Loading into a name that is not already taken avoids that.
            image = bpy.data.images.load(src, check_existing=False)
            if image.size[0] == 0:
                log("  PUBLISH %-10s -> SKIPPED ('%s' loaded with no pixels)" % (fname, src))
                continue
            # PNG or JPEG by extension: Unity names these `basecolor.jpg` for most characters and
            # `basecolor.png` for others, and a PNG written into a `.jpg` name fails to import.
            image.filepath_raw = dst
            image.file_format = "JPEG" if dst.lower().endswith((".jpg", ".jpeg")) else "PNG"
            image.save()
            new_size = os.path.getsize(dst) if os.path.exists(dst) else 0
            if new_size == 0:
                raise SystemExit("%s: publishing %s produced a zero-byte file" % (opts.character, dst))
            rep["published"][fname] = {"path": dst, "bytes": new_size}
            log("  PUBLISH %-10s -> %s  (%d -> %d bytes)" % (role, dst, old_size, new_size))
            bpy.data.images.remove(image)

    if not opts.no_render:
        render_comparison(target, control, opts, rep, out_dir)

    # The dense source is not part of the deliverable.
    for obj in list(bpy.data.objects):
        if obj == source:
            bpy.data.objects.remove(obj, do_unlink=True)

    out_blend = os.path.join(out_dir, "%s_rebaked.blend" % opts.character)
    bpy.ops.wm.save_as_mainfile(filepath=out_blend)
    rep["out_blend"] = out_blend
    rep["ok"] = True
    log("SAVED %s" % out_blend)
    log("DONE_REBAKE")

    path = os.path.join(out_dir, "rebake.json")
    with open(path, "w", encoding="utf-8") as fh:
        json.dump(rep, fh, indent=2)
    log("report: %s" % path)


main()
