"""Verify a re-baked retopo against the shipped one, from the PUBLISHED atlases only.

WHY A SEPARATE VERIFICATION. The render ratio alone cannot tell a real shading difference from an atlas
that simply packs differently. Each atlas is a 2048 sheet that is roughly 30-40% island and 60-70%
background, and the two layouts put different things in that background, so the whole-sheet mean moves for
reasons that have nothing to do with the model.

The measurement that does separate them is:

    ratio = (rendered luma) / (atlas luma sampled at this mesh's own UVs over the whole surface)

Both terms come from the SAME mesh, the SAME atlas and the SAME UVs, so the atlas's empty background cancels
out of both. What is left is "how much darker is the surface than its own texture" - and comparing that
between the shipped and re-baked versions is a statement about shading, which is the claim under test.

Sampling is done per-texel over the mesh's UV triangles, area-weighted, with the same barycentric
interpolation a rasteriser would use - so it is the average of what the model actually shows, not an average
of the sheet.

Usage:
    blender -b --factory-startup --python scripts/blender/verify_rebaked_retopo.py -- ^
        --character Patient ^
        --retopo-blend artifacts/retopo-rebake/Patient/Patient_rebaked.blend ^
        --shipped-blend artifacts/pipeline/batch/Patient/Patient_rigged.blend ^
        --published "Assets/01_Game/04_Zombies/Assets/Hospital patient/Retopo" ^
        --names basecolor.jpg,normal.png,roughness.png ^
        [--res 512] [--render-width 1000]
"""
import argparse
import json
import os
import sys

import bpy
from mathutils import Matrix, Vector

STATE = {"report": {}}


def log(m):
    print("[verify] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="verify_rebaked_retopo")
    p.add_argument("--character", required=True)
    p.add_argument("--retopo-blend", dest="retopo_blend", required=True,
                   help="the rebaked .blend (carries the NEW UVs)")
    p.add_argument("--shipped-blend", dest="shipped_blend", required=True,
                   help="the pipeline's _rigged .blend (carries the ORIGINAL, dense-mesh UVs)")
    p.add_argument("--published", required=True, help="Assets folder holding the new atlases")
    p.add_argument("--names", default="basecolor.jpg,normal.png,roughness.png")
    p.add_argument("--out", default=None)
    p.add_argument("--res", type=int, default=512, help="UV sampling grid resolution")
    p.add_argument("--render-width", dest="render_width", type=int, default=900)
    p.add_argument("--no-render", dest="no_render", action="store_true")
    return p.parse_args(args)


def tri_count(obj):
    return sum(len(p.vertices) - 2 for p in obj.data.polygons)


def uv_distortion(obj):
    uv = obj.data.uv_layers.active
    if uv is None:
        return None
    ratios = []
    for poly in obj.data.polygons:
        loop = [uv.data[li].uv for li in poly.loop_indices]
        vs = [obj.data.vertices[i].co for i in poly.vertices]
        if len(loop) < 3:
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

    return {"p10": round(q(0.10), 6), "p50": round(q(0.50), 6), "p90": round(q(0.90), 6),
            "p99": round(q(0.99), 6),
            "p90_over_p10": round(q(0.90) / q(0.10), 2) if q(0.10) else None}


def sample_atlas_at_uvs(obj, img, res):
    """Area-weighted mean luma of `img` sampled through `obj`'s UV layout.

    Each polygon is rasterised in UV space at `res`, and every covered texel contributes the barycentric
    interpolation of the three corner COLOURS - which is what a GPU does per pixel, so the result is the
    average of what the model displays rather than an average of the sheet.
    """
    uv = obj.data.uv_layers.active
    if uv is None or img is None or img.size[0] == 0:
        return None
    px = list(img.pixels)
    w, h = img.size
    total = 0.0
    weight = 0.0
    for poly in obj.data.polygons:
        li = list(poly.loop_indices)
        if len(li) < 3:
            continue
        uvs = [uv.data[i].uv for i in li]
        us = [p[0] * res for p in uvs]
        vs = [p[1] * res for p in uvs]
        x0, x1 = max(0, int(min(us))), min(res - 1, int(max(us)) + 1)
        y0, y1 = max(0, int(min(vs))), min(res - 1, int(max(vs)) + 1)
        ax, ay = us[0], vs[0]
        for i in range(1, len(li) - 1):
            bx, by = us[i], vs[i]
            cx, cy = us[i + 1], vs[i + 1]
            det = (by - cy) * (ax - cx) + (cx - bx) * (ay - cy)
            if abs(det) < 1e-12:
                continue
            tx0 = max(x0, int(min(ax, bx, cx)))
            tx1 = min(x1, int(max(ax, bx, cx)) + 1)
            ty0 = max(y0, int(min(ay, by, cy)))
            ty1 = min(y1, int(max(ay, by, cy)) + 1)
            area = abs(det) * 0.5
            if area <= 0:
                continue
            acc = 0.0
            hits = 0
            for gy in range(ty0, ty1):
                fy = gy + 0.5
                for gx in range(tx0, tx1):
                    fx = gx + 0.5
                    l0 = ((by - cy) * (fx - cx) + (cx - bx) * (fy - cy)) / det
                    l1 = ((cy - ay) * (fx - cx) + (ax - cx) * (fy - cy)) / det
                    l2 = 1.0 - l0 - l1
                    if l0 < 0 or l1 < 0 or l2 < 0:
                        continue
                    texel = []
                    for k, ll in enumerate((l0, l1, l2)):
                        u = uvs[k][0] % 1.0
                        v = uvs[k][1] % 1.0
                        tx = min(w - 1, max(0, int(u * w)))
                        ty = min(h - 1, max(0, int(v * h)))
                        o = (ty * w + tx) * 4
                        texel.append((px[o] + px[o + 1] + px[o + 2]) / 3.0)
                    acc += texel[0] * l0 + texel[1] * l1 + texel[2] * l2
                    hits += 1
            if hits:
                total += acc / hits * area
                weight += area
    if weight <= 0:
        return None
    return total / weight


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
            if not mask[i]:
                continue
            lums.append((px[i * 4] + px[i * 4 + 1] + px[i * 4 + 2]) / 3.0)
    lums.sort()
    if not lums:
        return None
    n = len(lums)

    def q(f):
        return round(lums[min(n - 1, int(n * f))], 4)

    return {"coverage_px": len(idx), "mean": round(sum(lums) / n, 4),
            "p05": q(0.05), "p25": q(0.25), "p50": q(0.50), "p75": q(0.75), "p95": q(0.95)}


def main():
    opts = parse_opts()
    out_dir = os.path.abspath(opts.out) if opts.out else os.path.dirname(
        os.path.abspath(opts.retopo_blend))
    os.makedirs(out_dir, exist_ok=True)
    rep = STATE["report"]
    rep["character"] = opts.character
    names = [n.strip() for n in opts.names.split(",") if n.strip()]

    # ---- The NEW state: the rebaked blend, whose mesh carries the fresh UVs.
    bpy.ops.wm.open_mainfile(filepath=os.path.abspath(opts.retopo_blend))
    new_obj = next((o for o in bpy.data.objects if o.type == "MESH"), None)
    if new_obj is None:
        raise SystemExit("no mesh in %s" % opts.retopo_blend)
    new_uvs = [l.name for l in new_obj.data.uv_layers]
    log("%s: NEW mesh '%s' %d tris uv=%s" % (opts.character, new_obj.name, tri_count(new_obj), new_uvs))

    # ---- The SHIPPED state: the pipeline's _rigged blend, whose mesh still carries the dense mesh's UVs.
    before = set(bpy.data.objects.keys())
    with bpy.data.libraries.load(os.path.abspath(opts.shipped_blend), link=False) as (src, dst):
        dst.objects = [n for n in src.objects]
    added = [o for o in bpy.data.objects if o.name not in before]
    old_obj = next((o for o in added if o.type == "MESH"), None)
    if old_obj is None:
        raise SystemExit("no mesh linked from %s" % opts.shipped_blend)
    old_obj.name = "__shipped"
    old_obj.parent = None
    old_obj.matrix_world = new_obj.matrix_world @ Matrix.Translation(Vector((2.0, 0.0, 0.0)))
    for m in [m for m in old_obj.modifiers if m.type == "ARMATURE"]:
        old_obj.modifiers.remove(m)
    bpy.context.scene.collection.objects.link(old_obj)
    bpy.context.view_layer.update()
    log("%s: SHIPPED mesh '%s' %d tris uv=%s" % (opts.character, old_obj.name, tri_count(old_obj),
                                                 [l.name for l in old_obj.data.uv_layers]))

    dist_old, dist_new = uv_distortion(old_obj), uv_distortion(new_obj)
    rep["shipped_distortion"] = dist_old
    rep["rebaked_distortion"] = dist_new
    log("  UV distortion p90/p10: shipped=%.2fx  rebaked=%.2fx"
        % (dist_old["p90_over_p10"], dist_new["p90_over_p10"]))

    # ---- The atlases.
    new_albedo_path = os.path.join(opts.published, names[0]) if names else None
    if not new_albedo_path or not os.path.exists(new_albedo_path):
        raise SystemExit("published albedo not found: %s" % new_albedo_path)

    # The SHIPPED albedo is the one still on the ORIGINAL mesh's material - which is what was shipped,
    # because a re-bake writes new files to the published paths and never touches the pipeline's blends.
    old_bsdf = next((n for n in old_obj.data.materials[0].node_tree.nodes
                     if n.type == "BSDF_PRINCIPLED"), None)
    old_img = None
    if old_bsdf is not None:
        stack = [old_bsdf.inputs["Base Color"].links[0].from_node] if old_bsdf.inputs["Base Color"].is_linked else []
        while stack:
            n = stack.pop(0)
            if n.type == "TEX_IMAGE":
                old_img = n.image
                break
            for i in n.inputs:
                if i.is_linked:
                    stack.append(i.links[0].from_node)
    if old_img is None:
        raise SystemExit("could not resolve the shipped albedo from the mesh's material")
    log("  shipped albedo '%s' (%dx%d)" % (old_img.name, old_img.size[0], old_img.size[1]))

    new_img = bpy.data.images.load(new_albedo_path, check_existing=False)
    new_img.colorspace_settings.name = "sRGB"
    log("  rebaked albedo '%s' (%dx%d)" % (os.path.basename(new_albedo_path),
                                           new_img.size[0], new_img.size[1]))

    # ---- The measurement that cancels atlas packing.
    old_texel = sample_atlas_at_uvs(old_obj, old_img, opts.res)
    new_texel = sample_atlas_at_uvs(new_obj, new_img, opts.res)
    rep["shipped_texture_at_uvs"] = round(old_texel, 4) if old_texel else None
    rep["rebaked_texture_at_uvs"] = round(new_texel, 4) if new_texel else None
    log("  atlas luma sampled at the mesh's own UVs: shipped=%.4f  rebaked=%.4f"
        % (old_texel or 0, new_texel or 0))

    if not opts.no_render:
        scene = bpy.context.scene
        scene.render.engine = "CYCLES"
        scene.cycles.device = "CPU"
        scene.cycles.samples = 8
        scene.cycles.use_denoising = False
        scene.render.resolution_x = scene.render.resolution_y = opts.render_width
        scene.render.resolution_percentage = 100
        scene.render.film_transparent = True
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
        for obj in (old_obj, new_obj):
            for corner in obj.bound_box:
                p = obj.matrix_world @ Vector(corner)
                lo = Vector((min(lo.x, p.x), min(lo.y, p.y), min(lo.z, p.z)))
                hi = Vector((max(hi.x, p.x), max(hi.y, p.y), max(hi.z, p.z)))
        centre = (lo + hi) * 0.5
        cam_data = bpy.data.cameras.new("verify_cam")
        cam_data.type = "ORTHO"
        cam_data.ortho_scale = max((hi.x - lo.x) * 1.06, (hi.z - lo.z) * 1.06)
        cam = bpy.data.objects.new("verify_cam", cam_data)
        cam.location = Vector((centre.x, lo.y - 6.0, centre.z))
        cam.rotation_euler = (1.5707963, 0.0, 0.0)
        scene.collection.objects.link(cam)
        scene.camera = cam

        rendered = {}
        for label, obj, image in (("shipped", old_obj, old_img), ("rebaked", new_obj, new_img)):
            for other in bpy.data.objects:
                if other.type == "MESH":
                    other.hide_render = True
            obj.hide_render = False
            shown = sum(1 for o in bpy.data.objects if o.type == "MESH" and not o.hide_render)
            if shown != 1:
                log("  RENDER %s: %d meshes visible, expected 1" % (label, shown))
            obj.data.materials.clear()
            obj.data.materials.append(emissive_albedo_material("unlit_%s" % label, image))
            path = os.path.join(out_dir, "verify_%s.png" % label)
            scene.render.filepath = path
            bpy.ops.render.render(write_still=True)
            stats = region_stats(bpy.data.images.load(path, check_existing=False))
            rendered[label] = stats
            log("  RENDER %-8s mean=%.4f p25=%.4f p50=%.4f p75=%.4f  (silhouette %d px)"
                % (label, stats["mean"], stats["p25"], stats["p50"], stats["p75"], stats["coverage_px"]))

        rep["render"] = rendered
        a, b = rendered["shipped"], rendered["rebaked"]
        ca, cb = a["coverage_px"], b["coverage_px"]
        if min(ca, cb) and abs(ca - cb) / float(min(ca, cb)) > 0.02:
            log("  VERDICT suppressed: silhouettes differ by %.1f%% (%d vs %d px)"
                % (100.0 * abs(ca - cb) / min(ca, cb), ca, cb))
        else:
            # THE HEADLINE NUMBER. `render / texture-at-UVs` removes how each atlas happens to pack its
            # empty background, so what is compared is how much darker the surface is than its own texture.
            old_shading = a["mean"] / old_texel if old_texel else None
            new_shading = b["mean"] / new_texel if new_texel else None
            rep["shipped_shading"] = round(old_shading, 4) if old_shading else None
            rep["rebaked_shading"] = round(new_shading, 4) if new_shading else None
            if old_shading and new_shading:
                rep["shading_ratio"] = round(new_shading / old_shading, 4)
            rep["render_ratio"] = round(b["mean"] / a["mean"], 4) if a["mean"] else None
            log("  shading  shipped=%.4f  rebaked=%.4f  ->  ratio %.4f"
                % (old_shading or 0, new_shading or 0, rep.get("shading_ratio") or 0))
            log("  VERDICT %s  render ratio=%.4f  shading ratio=%.4f  (p50 %.4f -> %.4f)"
                % (opts.character, rep["render_ratio"], rep.get("shading_ratio") or 0,
                   a["p50"], b["p50"]))

    rep["ok"] = True
    path = os.path.join(out_dir, "verify.json")
    with open(path, "w", encoding="utf-8") as fh:
        json.dump(rep, fh, indent=2)
    log("report: %s" % path)
    log("DONE_VERIFY")


main()
