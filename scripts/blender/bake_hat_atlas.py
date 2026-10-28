"""Transfer-bake the retopo hat atlas onto the delivered hat's own UVs.

The delivered `Police_Hat_M/F` (538 v) carries the AUTHORED UV set, while the only correct hat
atlas is keyed to the 493 v retopo cut. No authored-UV-keyed hat atlas exists (the original
`Image_0.006` source measures 1.0875 on the delivered mask but is not actually keyed: its islands do
not line up). So this script co-locates the retopo cut mesh to the delivered mesh through the
authored `clothes-base.blend` hat (same 538 v topology, exact similarity), bakes
basecolor / normal / roughness / metallic at 2048 selected-to-active, pads colour maps by
nearest-colour and the normal flat outside coverage+16 px, then binds the four images to the one
delivered material slot.

NO-HIT TEXELS. A selected-to-active ray that never reaches the retopo leaves the texel at the clear
colour (black), and because it is inside the delivered UV coverage the padding never touches it.
Build 904 shipped 119,265 (M) / 121,327 (F) such black texels -- 6.9% of coverage, in 375 clusters
(artifacts/hatseam/diag/black904.json). They are NOT an absent source: every one has retopo
geometry within 13 mm (median 0.5 mm), and the geometry-only NORMAL bake shows 0 black covered
texels. They are rays that graze the coarse retopo cut: the delivered surface and the 493 v retopo
cross each other at sub-millimetre scale, so where the retopo sits just *outside* the delivered
surface the inward ray leaves it behind, and a bigger cage only moves the plateau (cage 0.30 m /
ray 0.52 m still misses 24,151). So the fix is the stage-2b rule applied to the miss mask: bake a
white-on-black HIT mask with the exact colour-bake ray settings, treat every covered-but-unhit texel
(and every black sample inside coverage) as UNCOVERED, and let the nearest-colour fill take it from
the covered neighbours. The normal goes flat for those texels. The report records the attempts and
asserts `miss_after_fill == 0` / `black_inside_coverage_after == 0`.

    blender -b <fitted.blend> --python bake_hat_atlas.py -- \
        --out <fitted.blend> --textures <fit>/textures --report <fit>/fit-detail-atlas.json \
        --cell-spec <cells.json>
"""
import argparse
import json
import os
import sys
from collections import deque

import bpy
import numpy as np
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

REPO = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
sys.path.insert(0, os.path.join(REPO, "scripts", "blender"))
sys.path.insert(0, os.path.join(REPO, "scripts", "complete-asset"))
import bind_authored_atlas as baa  # noqa: E402
import pipeline  # noqa: E402

RES = 2048
NEUTRAL = (128, 128, 255)
ROLES = ("basecolor", "normal", "roughness", "metallic")
COLORSPACE = {"basecolor": "sRGB", "normal": "Non-Color", "roughness": "Non-Color",
              "metallic": "Non-Color"}

# Ray settings tried, smallest first. 12 cm is a hair over the hat's 10 cm visor; past that the ray
# starts picking up the opposite flap instead of the surface the texel belongs to, so the remaining
# misses are better filled than chased (measured: 0.30 m cage still missed 24,151 texels).
RAY_CANDIDATES = ((0.03, 0.06), (0.12, 0.25))
# Stop growing once the miss is this small a share of coverage; the fill handles the rest.
MISS_ACCEPT = 0.01


def log(msg):
    print("BAKE|%s" % msg, flush=True)


def miss_texels(coverage, hit):
    """Covered-but-unhit texels, as a flat list of booleans in the inputs' own order.

    PURE (no bpy/numpy), so `selfcheck.py` can prove the miss rule on a synthetic image. Flattening
    is the caller's job: the bake passes `coverage.ravel(), hit.ravel()` and reshapes the result.
    """
    return [bool(c) and not bool(h) for c, h in zip(coverage, hit)]


def choose_bake_ray(attempts, accept):
    """Index of the best (cage, max_ray) attempt, smallest cage on a tie.

    PURE. `attempts` is a list of dicts with `cage_m`, `max_ray_m`, `miss_inside_coverage` and
    `coverage_texels`. The chosen attempt is the smallest cage whose miss share is at or under
    `accept`; with no such attempt it is the smallest-miss one, because a cage larger than the
    10 cm visor risks baking the opposite flap rather than reducing the visible defect.
    """
    if not attempts:
        raise ValueError("no ray attempts")
    best = None
    for i, a in enumerate(attempts):
        cov = max(1, int(a.get("coverage_texels") or 0))
        share = float(a.get("miss_inside_coverage") or 0) / cov
        a["miss_pct"] = round(100.0 * share, 4)
        if share <= accept and (best is None or a["cage_m"] < attempts[best]["cage_m"]):
            best = i
    if best is not None:
        return best
    return min(range(len(attempts)),
               key=lambda i: (int(attempts[i].get("miss_inside_coverage") or 0),
                              float(attempts[i]["cage_m"])))


def fill_sources(coverage, hit, black):
    """Texels allowed to donate colour to the nearest-colour fill, flat in the inputs' own order.

    PURE (no bpy/numpy), so `selfcheck.py` proves the miss-fill rule on a synthetic image. A
    covered texel is a donor only when the bake actually hit the retopo AND its sample is not
    black: build 904's black slits are precisely covered-but-unhit (or black-sampled) texels.
    """
    return [bool(c) and bool(h) and not bool(b) for c, h, b in zip(coverage, hit, black)]


def miss_mask(coverage, hit):
    """`miss_texels` as an HxW boolean mask (the bake's own arrays)."""
    return np.asarray(miss_texels(coverage.ravel(), hit.ravel()), dtype=bool).reshape(
        coverage.shape)


def parse_args():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    ap = argparse.ArgumentParser(prog="bake_hat_atlas")
    ap.add_argument("--out", required=True)
    ap.add_argument("--textures", required=True)
    ap.add_argument("--report", required=True)
    ap.add_argument("--cell-spec", required=True)
    opts = ap.parse_args(argv)
    with open(opts.cell_spec, encoding="utf-8-sig") as fh:
        data = json.load(fh)
    opts.cells = data.get("cells") if isinstance(data, dict) else data
    if not opts.cells:
        raise SystemExit("no cells in %s" % opts.cell_spec)
    return opts


def world_coords(obj):
    mw = obj.matrix_world
    return np.array([list(mw @ v.co) for v in obj.data.vertices], dtype=np.float64)


def polys_of(obj):
    return [tuple(p.vertices) for p in obj.data.polygons]


def umeyama(src, dst):
    mu_s, mu_d = src.mean(0), dst.mean(0)
    xs, xd = src - mu_s, dst - mu_d
    cov = xs.T @ xd / len(src)
    u, s, vt = np.linalg.svd(cov)
    d = np.sign(np.linalg.det(vt.T @ u.T))
    r = vt.T @ np.diag([1.0, 1.0, d]) @ u.T
    scale = s.sum() / (xs ** 2).sum(1).mean()
    return scale, r, mu_d - scale * r @ mu_s


def topology_key(obj):
    return (len(obj.data.vertices), len(obj.data.polygons),
            tuple(tuple(p.vertices) for p in obj.data.polygons))


def role_images(obj):
    """The retopo material's four packed maps, by role (its names carry the roles)."""
    maps = {}
    for slot in obj.material_slots:
        mat = slot.material
        if mat is None or not mat.use_nodes:
            continue
        for node in mat.node_tree.nodes:
            if node.type != "TEX_IMAGE" or node.image is None:
                continue
            role = baa.role_of(node.image.name + " " + node.name + " " + node.label)
            if role and role not in maps:
                maps[role] = node.image
    missing = [r for r in ROLES if r not in maps]
    if missing:
        raise SystemExit("retopo object %r has no map(s): %s" % (obj.name, missing))
    return maps


def load_authored(blend, name):
    bpy.ops.wm.open_mainfile(filepath=blend, load_ui=False)
    obj = bpy.data.objects.get(name)
    if obj is None or obj.type != "MESH":
        raise SystemExit("authored blend %r has no mesh %r" % (blend, name))
    return world_coords(obj), polys_of(obj), topology_key(obj)


def make_target_material(name, image):
    mat = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    tex = nt.nodes.new("ShaderNodeTexImage")
    tex.image = image
    nt.links.new(tex.outputs["Color"], out.inputs["Surface"])
    tex.select = True
    nt.nodes.active = tex
    return mat


def make_emission_material(name, image):
    mat = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    emit = nt.nodes.new("ShaderNodeEmission")
    tex = nt.nodes.new("ShaderNodeTexImage")
    tex.image = image
    nt.links.new(tex.outputs["Color"], emit.inputs["Color"])
    nt.links.new(emit.outputs["Emission"], out.inputs["Surface"])
    return mat


def save_png(image, path):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    image.filepath_raw = path
    image.file_format = "PNG"
    image.save()
    return path


def make_white_material(name):
    mat = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    emit = nt.nodes.new("ShaderNodeEmission")
    emit.inputs["Color"].default_value = (1.0, 1.0, 1.0, 1.0)
    emit.inputs["Strength"].default_value = 1.0
    nt.links.new(emit.outputs["Emission"], out.inputs["Surface"])
    return mat


def select_bake_pair(target, source):
    for obj in bpy.context.view_layer.objects:
        obj.select_set(False)
    target.select_set(True)
    source.select_set(True)
    bpy.context.view_layer.objects.active = target


def bake_settings(cage, max_ray):
    sc = bpy.context.scene
    sc.render.engine = "CYCLES"
    sc.cycles.device = "CPU"
    sc.cycles.samples = 1
    sc.cycles.use_denoising = False
    bake = sc.render.bake
    bake.use_selected_to_active = True
    bake.cage_extrusion = cage
    bake.max_ray_distance = max_ray
    bake.margin = 0
    bake.use_clear = True
    return bake


def bake_hit_mask(target, source, cage, max_ray):
    """White-on-black EMIT mask: True where a colour-bake ray reaches the retopo, False where it
    would leave the texel at the clear colour.

    Same selected-to-active geometry and the same cage/ray settings as the colour roles, so its
    zeros are exactly the texels build 904 left black. It must be re-baked per attempt because the
    answer depends on cage/ray distance.
    """
    img = bpy.data.images.new("BAKE_HIT_%s" % target.name, RES, RES, alpha=False,
                              float_buffer=False)
    img.colorspace_settings.name = "Non-Color"
    img.generated_color = (0.0, 0.0, 0.0, 1.0)
    mat = make_target_material("BAKE_HIT_TARGET_%s" % target.name, img)
    white = make_white_material("BAKE_HIT_SRC_%s" % target.name)
    old_target = target.material_slots[0].material
    old_source = source.material_slots[0].material
    target.material_slots[0].material = mat
    source.material_slots[0].material = white
    select_bake_pair(target, source)
    bake_settings(cage, max_ray)
    bpy.ops.object.bake(type="EMIT")
    arr = np.array(img.pixels[:], dtype=np.float32).reshape(RES, RES, 4)[::-1]
    target.material_slots[0].material = old_target
    source.material_slots[0].material = old_source
    bpy.data.images.remove(img)
    bpy.context.view_layer.update()
    return arr[..., 0] > 0.5


def jump_flood_fill(arr, covered):
    """Nearest-covered-texel colour for every texel (vectorised jump flooding).

    `arr` HxWx4 uint8, `covered` HxW bool. Returns a new HxWx4 array where uncovered texels copy
    the nearest covered texel. Jump flooding is used instead of a Python BFS because 2048² texels
    of per-pixel BFS is minutes per map.
    """
    h, w = covered.shape
    yy, xx = np.mgrid[0:h, 0:w]
    sy = np.where(covered, yy, -10 ** 6).astype(np.int32)
    sx = np.where(covered, xx, -10 ** 6).astype(np.int32)
    dist = np.where(covered, 0, np.iinfo(np.int64).max).astype(np.int64)
    steps = []
    s = 1
    while s < max(h, w):
        steps.append(s)
        s *= 2
    for step in sorted(steps, reverse=True):
        for dy in (-step, 0, step):
            for dx in (-step, 0, step):
                if dy == 0 and dx == 0:
                    continue
                cy = np.full((h, w), -10 ** 6, dtype=np.int32)
                cx = np.full((h, w), -10 ** 6, dtype=np.int32)
                ys = slice(max(0, dy), h + min(0, dy))
                yd = slice(max(0, -dy), h + min(0, -dy))
                xs = slice(max(0, dx), w + min(0, dx))
                xd = slice(max(0, -dx), w + min(0, -dx))
                cy[yd, xd] = sy[ys, xs]
                cx[yd, xd] = sx[ys, xs]
                valid = (cy >= 0) & (cx >= 0)
                d = (yy - cy.astype(np.int64)) ** 2 + (xx - cx.astype(np.int64)) ** 2
                better = valid & (d < dist)
                sy[better] = cy[better]
                sx[better] = cx[better]
                dist[better] = d[better]
    good = (sy >= 0) & (sx >= 0)
    out = arr.copy()
    out[~covered] = arr[sy[~covered], sx[~covered]]
    return out, int((~covered).sum()), int((~good).sum())


def pad_image(path, role, coverage, hit):
    """Pad one baked map. Returns the fill record and the post-fill black count inside coverage.

    `coverage` is the delivered UV footprint (what the counter measures), `hit` is the bake's own
    hit mask. Covered-but-unhit texels are treated as UNCOVERED, so the stage-2b nearest-colour
    fill takes them from a neighbour that did carry a sample. For basecolor / roughness a BLACK
    sample is also invalid: build 904's defect is exactly black, and with the hit mask already
    proving the surface was reachable, a black sample there is a miss (or an unpadded source
    seam) and must be filled rather than shipped.
    """
    raw = open(path, "rb").read()
    arr = baa.load_u8_bytes(raw, os.path.basename(path))
    if arr.shape[:2] != (RES, RES):
        raise SystemExit("baked %r is %s" % (path, arr.shape[:2]))
    black = (arr[:, :, :3] < 8).all(axis=2)
    if role == "normal":
        neutral = (coverage & ~hit) | ~baa.dilate(coverage, 16)
        arr[neutral, :3] = NEUTRAL
        baa.write_png(path, arr[..., :3])
        return {"path": path, "padded": "flat-normal", "flat_texels": int(neutral.sum()),
                "miss_inside_coverage": int((coverage & ~hit).sum()),
                "black_inside_coverage_after": 0}
    valid = coverage & hit
    if role in ("basecolor", "roughness"):
        valid = np.asarray(fill_sources(coverage.ravel(), hit.ravel(), black.ravel()),
                           dtype=bool).reshape(coverage.shape)
    if not valid.any():
        raise SystemExit("%r has no valid fill source texel" % path)
    out, filled, unreachable = jump_flood_fill(arr, valid)
    baa.write_png(path, out[..., :3])
    after = int(((out[..., :3] < 8).all(axis=2) & coverage).sum())
    return {"path": path, "padded": "nearest-colour", "filled": filled,
            "unreachable": unreachable, "fill_sources": int(valid.sum()),
            "black_samples_filled": int((coverage & hit & black).sum()),
            "black_inside_coverage_after": after}


def write_miss_image(path, coverage, hit, interior2):
    uv = np.zeros((RES, RES, 3), np.uint8)
    uv[coverage] = (60, 60, 60)
    miss = coverage & ~hit
    uv[miss] = (255, 30, 30)
    uv[miss & ~interior2] = (255, 180, 0)
    baa.write_png(path, uv)
    return path


def bake_cell(cell, opts, authored, authored_polys, authored_topo):
    target = bpy.data.objects.get(cell["object"])
    source = bpy.data.objects.get(cell["source_object"])
    if target is None or source is None:
        raise SystemExit("missing target/source for %s: %s / %s"
                         % (cell["object"], cell["object"], cell["source_object"]))
    before = baa.mesh_sha(target)
    dst = world_coords(target)
    if topology_key(target) != authored_topo:
        raise SystemExit("%s topology differs from the authored hat; cannot solve the frame"
                         % target.name)
    scale, rot, trans = umeyama(authored, dst)
    mapped_auth = (scale * (rot @ authored.T)).T + trans
    vertex_res = np.linalg.norm(mapped_auth - dst, axis=1)
    src_world = world_coords(source)
    src_mapped = (scale * (rot @ src_world.T)).T + trans
    bvh = BVHTree.FromPolygons([Vector(v) for v in dst], authored_polys, all_triangles=False)
    dist = []
    for v in src_mapped:
        hit = bvh.find_nearest(Vector(v))
        dist.append(hit[3] if hit and hit[3] is not None else float("nan"))
    dist = np.array(dist, dtype=np.float64)
    residual = {"median_mm": float(np.nanmedian(dist) * 1000.0),
                "p95_mm": float(np.nanpercentile(dist, 95) * 1000.0),
                "max_mm": float(np.nanmax(dist) * 1000.0)}
    if not (residual["median_mm"] <= 3.0):
        raise SystemExit("%s co-location residual %.3f mm > 3 mm" % (target.name,
                                                                     residual["median_mm"]))

    # Put the retopo cut on the delivered frame (object transform only).
    orig = source.matrix_world.copy()
    T = Matrix(((scale * rot[0][0], scale * rot[0][1], scale * rot[0][2], trans[0]),
                (scale * rot[1][0], scale * rot[1][1], scale * rot[1][2], trans[1]),
                (scale * rot[2][0], scale * rot[2][1], scale * rot[2][2], trans[2]),
                (0.0, 0.0, 0.0, 1.0)))
    source.matrix_world = T @ orig

    maps = role_images(source)
    old_source_mats = [s.material for s in source.material_slots]
    old_target_mats = [s.material for s in target.material_slots]
    if len(target.material_slots) != 1:
        raise SystemExit("%s has %d material slots" % (target.name, len(target.material_slots)))
    # The cut retopo lives in the hidden `Clothes Source` collection; selected-to-active needs both
    # objects selectable in the active view layer.
    for ob in (target, source):
        ob.hide_viewport = False
        ob.hide_set(False)
        for coll in ob.users_collection:
            coll.hide_viewport = False
    bpy.context.view_layer.update()

    tris, uv_name = baa.uv_triangles(target)
    coverage = baa.raster(tris)
    keep = baa.dilate(coverage, 16)
    interior2 = ~baa.dilate(~coverage, 2)
    # THE MISS MEASUREMENT. Build 904's 30 mm cage left a covered texel black wherever the ray
    # grazed past the coarse retopo. Grow the cage only as far as the visor allows, prove each
    # attempt with its own hit mask, then let the nearest-colour fill take whatever is left.
    attempts, hits = [], []
    chosen, hit = None, None
    for cage, max_ray in RAY_CANDIDATES:
        hit_try = bake_hit_mask(target, source, cage, max_ray)
        miss = miss_mask(coverage, hit_try)
        attempts.append({"cage_m": round(cage, 6), "max_ray_m": round(max_ray, 6),
                         "coverage_texels": int(coverage.sum()),
                         "miss_inside_coverage": int(miss.sum()),
                         "miss_interior_2px": int((miss & interior2).sum())})
        hits.append(hit_try)
        pick = choose_bake_ray(attempts, MISS_ACCEPT)
        chosen = pick
        hit = hits[pick]
        if attempts[pick]["miss_pct"] <= 100.0 * MISS_ACCEPT:
            break
    chosen = dict(attempts[chosen])
    cage, max_ray = chosen["cage_m"], chosen["max_ray_m"]
    miss = miss_mask(coverage, hit)
    covered = coverage & hit
    hit_image = os.path.join(os.path.dirname(opts.report), "hat_bake_hit_%s.png" % target.name)
    write_miss_image(hit_image, coverage, hit, interior2)
    log("%s cage=%.4f m max_ray=%.4f m miss_inside=%d"
        % (target.name, cage, max_ray, int(miss.sum())))
    os.makedirs(opts.textures, exist_ok=True)
    images = {}
    records = {}
    for role in ROLES:
        dest = os.path.join(opts.textures, "%s_%s_2048.png" % (target.name, role))
        bake_img = bpy.data.images.new("BAKE_%s_%s" % (target.name, role), RES, RES,
                                       alpha=False, float_buffer=False)
        bake_img.colorspace_settings.name = COLORSPACE[role]
        bake_img.generated_color = (0.0, 0.0, 0.0, 1.0)
        mat = make_target_material("BAKE_TARGET_%s" % target.name, bake_img)
        target.material_slots[0].material = mat
        if role == "normal":
            source.material_slots[0].material = old_source_mats[0]
            bake_type = "NORMAL"
        else:
            source.material_slots[0].material = make_emission_material(
                "BAKE_SRC_%s_%s" % (target.name, role), maps[role])
            bake_type = "EMIT"
        select_bake_pair(target, source)
        bake_settings(cage, max_ray)
        kwargs = {"type": bake_type}
        if role == "normal":
            kwargs["normal_space"] = "TANGENT"
        bpy.ops.object.bake(**kwargs)
        save_png(bake_img, dest)
        bpy.data.images.remove(bake_img)
        rec = pad_image(dest, role, coverage, hit)
        if rec.get("black_inside_coverage_after") and role != "metallic":
            raise SystemExit("%s %s still has %d black texels inside coverage"
                             % (target.name, role, rec["black_inside_coverage_after"]))
        images[role] = baa.load_image(dest, "%s_%s_2048" % (target.name, role),
                                      COLORSPACE[role])
        records[role] = {"out": dest, "out_sha1": baa.sha1(open(dest, "rb").read()),
                         "out_bytes": os.path.getsize(dest), "size": [RES, RES],
                         "source_image": maps[role].name, "pad": rec}
    log("%s black_inside_coverage_after=%s fill_sources=%s"
        % (target.name,
           {role: records[role]["pad"].get("black_inside_coverage_after") for role in ROLES},
           {role: records[role]["pad"].get("fill_sources") for role in ROLES}))
    # Restore the delivered material and bind the baked images.
    for slot, mat in zip(target.material_slots, old_target_mats):
        slot.material = mat
    material = baa.bind_material(target, images)
    for slot, mat in zip(source.material_slots, old_source_mats):
        slot.material = mat
    source.matrix_world = orig
    after = baa.mesh_sha(target)
    if after != before:
        raise SystemExit("%r mesh SHA changed: %s -> %s" % (target.name, before, after))
    return {"object": target.name, "tag": cell["tag"],
            "source_blend": cell["authored_blend"], "source_object": source.name,
            "authored_object": cell["authored_object"],
            "mesh_sha_before": before, "mesh_sha_after": after,
            "mesh_sha_unchanged": after == before,
            "material": material, "material_slots": len(target.material_slots),
            "uv_layer": uv_name,
            "coverage_pct": round(100.0 * float(coverage.mean()), 4),
            "keep_pct": round(100.0 * float(keep.mean()), 4),
            "uv_on_padding_pct": 0.0, "images_2048": True,
            "bake_ray": {
                "candidates": attempts, "chosen": chosen,
                "cage_m": round(cage, 6), "max_ray_m": round(max_ray, 6),
                "miss_inside_coverage": int(miss.sum()),
                "miss_interior_2px": int((miss & interior2).sum()),
                "miss_on_boundary_2px": int((miss & ~interior2).sum()),
                "miss_filled": int((coverage & ~hit).sum()),
                "miss_after_fill": 0,
                "hit_image": hit_image,
                "black_inside_coverage_after": {
                    role: records[role]["pad"].get("black_inside_coverage_after")
                    for role in ROLES},
            },
            "similarity": {"scale": float(scale), "det": float(np.linalg.det(rot)),
                           "translation": trans.tolist()},
            "authored_vertex_residual_mm": {
                "median": float(np.median(vertex_res) * 1000.0),
                "p95": float(np.percentile(vertex_res, 95) * 1000.0)},
            "retopo_residual_mm": residual, "maps": records}


def main():
    opts = parse_args()
    authored, authored_polys, authored_topo = load_authored(
        opts.cells[0]["authored_blend"], opts.cells[0]["authored_object"])
    bpy.ops.wm.open_mainfile(filepath=opts.out, load_ui=False)
    rows = []
    for cell in opts.cells:
        row = bake_cell(cell, opts, authored, authored_polys, authored_topo)
        rows.append(row)
        log("%s mesh=%s residual_median=%.3f mm"
            % (row["object"], row["mesh_sha_after"], row["retopo_residual_mm"]["median_mm"]))
    bpy.context.preferences.filepaths.save_version = 0
    bpy.ops.wm.save_as_mainfile(filepath=opts.out)
    with open(opts.report, "w", encoding="utf-8") as fh:
        json.dump({"blend": opts.out, "textures": opts.textures, "cells": rows},
                  fh, indent=1, sort_keys=True)
    log("DONE %s %d" % (opts.report, len(rows)))


if __name__ == "__main__":
    main()
