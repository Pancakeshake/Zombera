"""Re-bake Police_Shirt's normal map onto the current fit UVs, rejecting the bake's backwards rays.

MEASURED CAUSE (artifacts/chest-step5/report-live.txt). The cleaned source Police_Shirt_decision is
~30 % double-walled. Where its OUTER wall is open, a ray cast inward from the 19 mm bake cage passes
the opening and lands on the INNER wall, whose normals point into the body. Cycles encodes that hit as
a tangent-space normal with negative Z. Measured on the shipped map: 19.7 % of island texels tilt
>90 deg; on a pipeline-settings re-bake, 15.6 %. Ray-casting the 225 worst target faces shows 241 of
431 rays hit a source face with normal dot target normal ~ -1 at 4-10 mm, i.e. the inner wall.
Other candidates were measured and rejected: the source normal map is near-flat (median 0.72 deg), its
colour space is already Non-Color, both meshes' face winding is consistent and outward, and clearing
custom split normals / deleting or flipping the hit faces did not fix it (it made it worse). The
backwards values are therefore invalid data, not shading detail, and the fix is to reject any baked
texel whose decoded normal points into the surface, replacing it with the target's own tangent normal
(flat, 0,0,1), before padding.

STEP-6 MEASURED (artifacts/chest-step6/REPORT.md). Step 5 removed every backwards texel (19.7 % -> 0 %,
median tilt 24.8 -> 7.98 deg) yet only 0.3-0.55 % of render pixels moved by >0.04, while unplugging the
Normal Map removes the large jagged dark patches. The remaining 30-90 deg population (21.6 %) therefore
carries the SOURCE's broad surface shape, which the fit no longer matches; the fitted garment's map must
keep only fine relief. So this script now (a) marks z<0 texels AND texels tilted past --reject-tilt as
INVALID before any blur, and (b) re-expresses each texel relative to its UV island's low-frequency normal
(island-aware normalised-convolution Gaussian, --detail-radius), rotates that low normal to +Z, and fills
invalid texels flat. Padding is unchanged from step 5.

This script writes ONE normal image and a copy of the fit blend with only that image replaced. It does
not touch UVs or geometry, so the other three maps still line up.

Usage:
  blender -b <cut.blend> --python rebake_normal.py -- \
    --blend <cut.blend> --source Police_Shirt_decision --target Police_Shirt \
    --fit-blend <step4-src.blend> --out-png <png> --out-blend <blend> \
    [--cage-pct 0.02] [--margin 16] [--resolution 2048] \
    [--reject-tilt 90] [--detail-radius 0]
"""
import argparse
import importlib.util
import os
import sys

import bpy
import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import normal_detail as nd

PAD_PATH = os.path.join(os.path.dirname(os.path.abspath(__file__)), "pad_baked_textures.py")


def log(msg):
    print("[rebake] %s" % msg, flush=True)


def load_pad_module():
    """Load pad_baked_textures' functions without running its CLI.

    That file calls main() at module scope (line 592) and has no __main__ guard, so a plain import
    parses OUR argv and exits. Executing only the source before that final call reuses its exact
    flood-fill implementation without editing the pipeline file.
    """
    with open(PAD_PATH, encoding="utf-8") as fh:
        source = fh.read()
    body = source.rsplit("\nmain()", 1)[0]
    ns = {"__name__": "pad_baked_textures"}
    exec(compile(body, PAD_PATH, "exec"), ns)
    import types
    return types.SimpleNamespace(coverage_grid=ns["coverage_grid"],
                                 make_filled_mask=ns["make_filled_mask"],
                                 required_reach=ns["required_reach"],
                                 dilate_image=ns["dilate_image"])


def parse_args():
    argv = sys.argv
    raw = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="rebake_normal")
    p.add_argument("--blend", required=True)
    p.add_argument("--source", required=True)
    p.add_argument("--target", required=True)
    p.add_argument("--fit-blend", dest="fit_blend", required=True)
    p.add_argument("--out-png", dest="out_png", required=True)
    p.add_argument("--out-blend", dest="out_blend", required=True)
    p.add_argument("--cage-pct", dest="cage_pct", type=float, default=0.02)
    p.add_argument("--margin", type=int, default=16)
    p.add_argument("--resolution", type=int, default=2048)
    p.add_argument("--reject-tilt", dest="reject_tilt", type=float, default=90.0)
    p.add_argument("--detail-radius", dest="detail_radius", type=int, default=0,
                   help="kernel half-width (texels) of the island low-pass; sigma = radius/3; 0 = off")
    p.add_argument("--skip-install", dest="skip_install", action="store_true",
                   help="bake the PNG only (sweep); do not open/save the fit blend")
    p.add_argument("--install-only", dest="install_only", action="store_true",
                   help="skip the bake; only install --out-png into --fit-blend and save --out-blend")
    return p.parse_args(raw)


def find_pair(target_name, source_name):
    t = bpy.data.objects.get(target_name)
    s = bpy.data.objects.get(source_name)
    if t is None or s is None:
        raise SystemExit("missing target %r or source %r" % (target_name, source_name))
    if t.data.uv_layers.active is None:
        raise SystemExit("%r has no active UV layer" % t.name)
    return t, s


def bake_normal(t, s, res, margin, cage):
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 4
    scene.cycles.use_denoising = False
    scene.render.bake.margin = margin
    scene.render.bake.use_clear = True
    img = bpy.data.images.new("Police_Shirt_normal_rebake", width=res, height=res, alpha=False)
    img.colorspace_settings.name = "Non-Color"
    mat = bpy.data.materials.new("rebake_normal_mat")
    mat.use_nodes = True
    node = mat.node_tree.nodes.new("ShaderNodeTexImage")
    node.image = img
    mat.node_tree.nodes.active = node
    t.data.materials.clear()
    t.data.materials.append(mat)
    bpy.ops.object.select_all(action="DESELECT")
    t.select_set(True)
    s.select_set(True)
    bpy.context.view_layer.objects.active = t
    bpy.ops.object.bake(type="NORMAL", use_selected_to_active=True,
                        cage_extrusion=cage, use_clear=True, margin=margin)
    return img


def tilt_from_pixels(px):
    n = px[:, :, :3] * 2.0 - 1.0
    length = np.linalg.norm(n, axis=2)
    length[length == 0] = 1e-12
    return np.degrees(np.arccos(np.clip(n[:, :, 2] / length, -1.0, 1.0)))


def report(label, tilt, mask):
    v = tilt[mask]
    if v.size == 0:
        log("%s: no island texels" % label)
        return
    log("%s island gt30=%.4f gt60=%.4f gt90=%.4f median=%.3f mean=%.3f"
        % (label, float((v > 30).mean()), float((v > 60).mean()), float((v > 90).mean()),
           float(np.median(v)), float(v.mean())))


def invalidate(px, mask, reject_tilt):
    """z<0 and any tilt past the limit are bake artefacts (inner wall / grazing miss), not detail."""
    n = nd.decode(px)
    tilt = nd.tilt_deg(n)
    bad = mask & ((tilt > reject_tilt) | (n[:, :, 2] < 0.0))
    px[bad, 0:3] = (0.5, 0.5, 1.0)
    return bad, tilt


def apply_detail(px, mask, labels, radius):
    """Rotate each texel so its island's low-frequency normal is +Z; invalid texels become flat."""
    n = nd.decode(px)
    valid = mask & (n[:, :, 2] >= 0.0)
    low = nd.low_frequency(n, valid, labels, radius)
    detail = nd.reorient_to_detail(n, low, valid)
    px[:, :, :3] = (detail + 1.0) * 0.5
    return float(nd.rms_detail(n, low, valid))


def pad_image(img, target, pad, res, covered):
    filled = pad.make_filled_mask(img, covered)
    reach = pad.required_reach(filled, res, res)
    if reach is None:
        raise SystemExit("padding cannot reach every empty texel")
    added = pad.dilate_image(img, reach, 1.0, covered)
    log("padded reach=%d texels added=%d" % (reach, added))


def mesh_signature(ob):
    return (len(ob.data.vertices), len(ob.data.polygons),
            tuple((uv.name, len(uv.data)) for uv in ob.data.uv_layers))


def install_image(fit_blend, png_path, out_blend, target_name):
    bpy.ops.wm.open_mainfile(filepath=fit_blend)
    t = bpy.data.objects[target_name]
    before = mesh_signature(t)
    normal_nodes = [n for m in t.data.materials if m and m.use_nodes
                    for n in m.node_tree.nodes if n.type == "NORMAL_MAP"]
    if len(normal_nodes) != 1:
        raise SystemExit("expected one Normal Map node on %r, found %d" % (target_name, len(normal_nodes)))
    nm = normal_nodes[0]
    if not nm.inputs["Color"].is_linked:
        raise SystemExit("Normal Map Color is not linked to an image")
    tex = nm.inputs["Color"].links[0].from_node
    old_name = tex.image.name if tex.image else None
    new_img = bpy.data.images.load(png_path, check_existing=False)
    new_img.colorspace_settings.name = "Non-Color"
    new_img.pack()
    tex.image = new_img
    after = mesh_signature(t)
    log("fit blend object=%s old_normal_image=%r new=%r" % (t.name, old_name, new_img.name))
    log("mesh signature before=%s after=%s identical=%s" % (before, after, before == after))
    if before != after:
        raise SystemExit("mesh signature changed; refusing to save")
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    bpy.ops.wm.save_as_mainfile(filepath=out_blend)
    log("saved %s" % out_blend)


def main():
    args = parse_args()
    if args.install_only:
        install_image(args.fit_blend, args.out_png, args.out_blend, args.target)
        return
    bpy.ops.wm.open_mainfile(filepath=args.blend)
    t, s = find_pair(args.target, args.source)
    # The cut/fit object carries an object-level origin shift onto the body; the source sits at the
    # world origin. Bake in the mesh-local space where the two surfaces actually coincide.
    t.matrix_world.identity()
    bpy.context.view_layer.update()
    cage = max(t.dimensions) * args.cage_pct
    log("target dims=%s cage=%.6f" % (tuple(round(v, 4) for v in t.dimensions), cage))
    log("source v=%d f=%d target v=%d f=%d"
        % (len(s.data.vertices), len(s.data.polygons),
           len(t.data.vertices), len(t.data.polygons)))
    img = bake_normal(t, s, args.resolution, args.margin, cage)
    pad = load_pad_module()
    labels = nd.island_grid(t, args.resolution, args.resolution)
    mask = labels >= 0
    covered = bytearray(mask.astype(np.uint8).tobytes())
    px = np.array(img.pixels[:], dtype=np.float32).reshape(args.resolution, args.resolution, 4)
    report("bake-before", tilt_from_pixels(px), mask)
    bad, _ = invalidate(px, mask, args.reject_tilt)
    log("invalid_texels=%d of %d island texels (reject_tilt=%.1f)"
        % (int(bad.sum()), int(mask.sum()), args.reject_tilt))
    report("after-invalid", tilt_from_pixels(px), mask)
    if args.detail_radius > 0:
        rms = apply_detail(px, mask, labels, args.detail_radius)
        report("detail-radius-%d" % args.detail_radius, tilt_from_pixels(px), mask)
        log("detail_rms=%.5f" % rms)
    px[:, :, 3][mask] = 1.0
    img.pixels = px.ravel()
    img.update()
    pad_image(img, t, pad, args.resolution, covered)
    os.makedirs(os.path.dirname(args.out_png), exist_ok=True)
    img.filepath_raw = args.out_png
    img.file_format = "PNG"
    img.save()
    log("saved %s" % args.out_png)
    if not args.skip_install:
        install_image(args.fit_blend, args.out_png, args.out_blend, args.target)


if __name__ == "__main__":
    main()
