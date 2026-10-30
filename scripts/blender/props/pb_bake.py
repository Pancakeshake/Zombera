"""Atlas material, Cycles bakes and Unity MetallicSmoothness packing."""
import math
import os
import time

import bpy
import numpy as np

from cycles_device import select_device
from pb_common import log, principled


def make_atlas(stem, size, cutout=False):
    mat = bpy.data.materials.new("%s_atlas" % stem)
    mat.use_nodes = True
    nt = mat.node_tree
    p = next(n for n in nt.nodes if n.type == 'BSDF_PRINCIPLED')
    p.inputs["Metallic"].default_value = 0.0
    p.inputs["Roughness"].default_value = 0.5
    imgs = {}
    for key in ("basecolor", "roughness", "normal"):
        img = bpy.data.images.new("%s_%s" % (stem, key), size, size,
                                  alpha=(key == "basecolor"))
        img.colorspace_settings.name = 'sRGB' if key == "basecolor" else 'Non-Color'
        node = nt.nodes.new('ShaderNodeTexImage')
        node.image = img
        node.name = key
        imgs[key] = (img, node)
    alpha = bpy.data.images.new("%s_alpha" % stem, size, size, alpha=False)
    alpha.colorspace_settings.name = 'Non-Color'
    anode = nt.nodes.new('ShaderNodeTexImage')
    anode.image = alpha
    anode.name = "alpha"
    imgs["alpha"] = (alpha, anode)
    # Opaque by default; cutout pieces paint their UV alpha below.
    white = np.ones((size, size, 4), dtype=np.float32)
    alpha.pixels.foreach_set(white.ravel())
    alpha.update()
    for key in ("basecolor",):
        img = imgs[key][0]
        px = np.ones((size, size, 4), dtype=np.float32)
        img.pixels.foreach_set(px.ravel())
        img.update()
    log("ATLAS material=%s size=%d cutout=%s" % (mat.name, size, cutout))
    return {"mat": mat, "imgs": imgs, "nodes": nt.nodes, "cutout": bool(cutout)}


def assign_atlas(low, atlas):
    mat = atlas["mat"]
    nt = mat.node_tree
    p = next(n for n in nt.nodes if n.type == 'BSDF_PRINCIPLED')
    imgs = atlas["imgs"]
    nt.links.new(imgs["basecolor"][1].outputs["Color"], p.inputs["Base Color"])
    nt.links.new(imgs["basecolor"][1].outputs["Alpha"], p.inputs["Alpha"])
    nt.links.new(imgs["roughness"][1].outputs["Color"], p.inputs["Roughness"])
    if atlas.get("cutout"):
        if hasattr(mat, "surface_render_method"):
            mat.surface_render_method = 'DITHERED'
        if hasattr(mat, "blend_method"):
            mat.blend_method = 'CLIP'
        if hasattr(mat, "alpha_threshold"):
            mat.alpha_threshold = 0.5
        if hasattr(mat, "use_transparent_shadow"):
            mat.use_transparent_shadow = True
    nm = nt.nodes.new('ShaderNodeNormalMap')
    nm.inputs["Strength"].default_value = 1.0
    nt.links.new(imgs["normal"][1].outputs["Color"], nm.inputs["Color"])
    nt.links.new(nm.outputs["Normal"], p.inputs["Normal"])
    low.data.materials.clear()
    low.data.materials.append(mat)
    for poly in low.data.polygons:
        poly.material_index = 0
    log("ATLAS assigned to %s" % low.name)


def configure(scene, device, samples, gpu_name=None, hiprt=False):
    scene.render.engine = 'CYCLES'
    select_device(scene, device, gpu_name=gpu_name, hiprt=hiprt)
    scene.cycles.samples = samples
    scene.cycles.use_denoising = False
    bk = scene.render.bake
    bk.use_selected_to_active = True
    bk.use_cage = False
    bk.cage_extrusion = 0.02
    bk.max_ray_distance = 0.06
    bk.margin = 4
    bk.use_clear = True
    bk.target = 'IMAGE_TEXTURES'
    if hasattr(bk, "normal_space"):
        bk.normal_space = 'TANGENT'
    for attr, val in (("normal_r", 'POS_X'), ("normal_g", 'POS_Y'), ("normal_b", 'POS_Z')):
        if hasattr(bk, attr):
            setattr(bk, attr, val)


def _active_output(nt):
    return next((n for n in nt.nodes if n.type == 'OUTPUT_MATERIAL' and n.is_active_output),
                next((n for n in nt.nodes if n.type == 'OUTPUT_MATERIAL'), None))


def route_emission(materials, override=None):
    """Route the material's colour (or a constant) to Emission for an EMIT bake.

    `override` is used by the coverage bake: a constant white gives white on
    every texel the bake ray reaches, so genuine black source texels can be
    told apart from no-hit texels.
    """
    saved = []
    linked = default = 0
    for mat in materials:
        p = principled(mat)
        if p is None or not mat.node_tree:
            continue
        nt = mat.node_tree
        out = _active_output(nt)
        if out is None:
            continue
        surf = out.inputs.get("Surface")
        if surf is None:
            continue
        old = surf.links[0].from_socket if surf.links else None
        em = nt.nodes.new('ShaderNodeEmission')
        em.name = "__prop_bake_emit__"
        if override is not None:
            em.inputs["Color"].default_value = (override[0], override[1],
                                                override[2], 1.0)
            default += 1
        else:
            bc = p.inputs["Base Color"]
            em_sock = p.inputs.get("Emission Color") or p.inputs.get("Emission")
            em_linked = bool(em_sock is not None and em_sock.links)
            em_value = 0.0
            if em_sock is not None and not em_sock.links:
                try:
                    em_value = max(float(v) for v in em_sock.default_value[:3])
                except TypeError:
                    em_value = 0.0
            if em_linked:
                nt.links.new(em_sock.links[0].from_socket, em.inputs["Color"])
                linked += 1
            elif em_value > 0.001:
                em.inputs["Color"].default_value = em_sock.default_value
                default += 1
            elif bc.links:
                nt.links.new(bc.links[0].from_socket, em.inputs["Color"])
                linked += 1
            else:
                em.inputs["Color"].default_value = bc.default_value
                default += 1
        nt.links.new(em.outputs["Emission"], surf)
        saved.append((nt, surf, old, em))
    log("EMIT routed materials=%d linked=%d default=%d" % (len(saved), linked, default))
    return {"saved": saved, "linked": linked, "default": default}


def route_alpha(materials):
    """Route the material's Alpha source to Emission for an EMIT alpha bake."""
    saved = []
    for mat in materials:
        p = principled(mat)
        if p is None or not mat.node_tree:
            continue
        a = p.inputs.get("Alpha")
        if a is None or not a.links:
            continue
        nt = mat.node_tree
        out = _active_output(nt)
        if out is None:
            continue
        surf = out.inputs.get("Surface")
        if surf is None:
            continue
        old = surf.links[0].from_socket if surf.links else None
        em = nt.nodes.new('ShaderNodeEmission')
        em.name = "__prop_bake_alpha__"
        nt.links.new(a.links[0].from_socket, em.inputs["Color"])
        nt.links.new(em.outputs["Emission"], surf)
        saved.append((nt, surf, old, em))
    log("ALPHA routed materials=%d" % len(saved))
    return {"saved": saved, "linked": len(saved), "default": 0}


def _apply_alpha_to_basecolor(atlas, size):
    import numpy as np
    a = np.empty(size * size * 4, dtype=np.float32)
    atlas["imgs"]["alpha"][0].pixels.foreach_get(a)
    a = a.reshape(size, size, 4)
    b = np.empty(size * size * 4, dtype=np.float32)
    atlas["imgs"]["basecolor"][0].pixels.foreach_get(b)
    b = b.reshape(size, size, 4)
    b[:, :, 3] = a[:, :, 0]
    atlas["imgs"]["basecolor"][0].pixels.foreach_set(b.ravel())
    atlas["imgs"]["basecolor"][0].update()


def _bake_cutout_alpha(scene, atlas, pieces, cutout_names, size, seconds):
    if not cutout_names:
        return False
    cut = [p for p in pieces
           if any(sl.material is not None and sl.material.name in cutout_names
                  for ob in p["sources"] for sl in ob.material_slots)]
    if not cut:
        return False
    alpha = atlas["imgs"]["alpha"][0]
    px = np.ones((size, size, 4), dtype=np.float32)
    alpha.pixels.foreach_set(px.ravel())
    alpha.update()
    t = 0.0
    for p in cut:
        amats = []
        for ob in p["sources"]:
            for slot in ob.material_slots:
                if (slot.material is not None
                        and slot.material.name in cutout_names
                        and slot.material not in amats):
                    amats.append(slot.material)
        info = route_alpha(amats)
        try:
            t += _bake_one(scene, atlas, p["low"], p["sources"], "alpha",
                           'EMIT', clear=False, ray=p["ray_m"],
                           cage=p.get("cage_m"), cage_object=p.get("cage_obj"))
        finally:
            restore_surfaces(info)
    seconds["alpha"] = round(t, 3)
    _apply_alpha_to_basecolor(atlas, size)
    return True


def _coverage_bake(scene, atlas, low, sources, size, ray=None, cage=None,
                   cage_object=None, clear=True):
    """Bake a white-emission coverage pass: white = ray hit, black = no hit."""
    import numpy as np
    img = bpy.data.images.get("__prop_bake_coverage__")
    if img is None or img.size[0] != size:
        if img is not None:
            bpy.data.images.remove(img)
        img = bpy.data.images.new("__prop_bake_coverage__", size, size, alpha=False)
        img.colorspace_settings.name = 'Non-Color'
    cmat = atlas["mat"]
    node = cmat.node_tree.nodes.new('ShaderNodeTexImage')
    node.image = img
    node.name = "__prop_bake_coverage__"
    atlas["imgs"]["coverage"] = (img, node)
    mats = []
    for ob in sources:
        for slot in ob.material_slots:
            if slot.material is not None and slot.material not in mats:
                mats.append(slot.material)
    info = route_emission(mats, override=(1.0, 1.0, 1.0))
    try:
        _bake_one(scene, atlas, low, sources, "coverage", 'EMIT', clear=clear,
                  ray=ray, cage=cage, cage_object=cage_object)
    finally:
        restore_surfaces(info)
        atlas["imgs"].pop("coverage", None)
        cmat.node_tree.nodes.remove(node)
    px = np.empty(size * size * 4, dtype=np.float32)
    img.pixels.foreach_get(px)
    hit = (px.reshape(-1, 4)[:, 0] > 0.5).reshape(size, size)
    return hit


def _save_mask(mask, path, size):
    import numpy as np
    img = bpy.data.images.new("__prop_bake_nohit__", size, size, alpha=False)
    img.colorspace_settings.name = 'Non-Color'
    px = np.zeros((size, size, 4), dtype=np.float32)
    px[:, :, 0] = np.where(mask, 1.0, 0.0)
    px[:, :, 1] = np.where(mask, 1.0, 0.0)
    px[:, :, 2] = np.where(mask, 1.0, 0.0)
    px[:, :, 3] = 1.0
    img.pixels.foreach_set(px.ravel())
    img.update()
    _save(img, path)
    bpy.data.images.remove(img)


def restore_surfaces(info):
    for nt, surf, old, em in info["saved"]:
        for link in list(surf.links):
            nt.links.remove(link)
        if old is not None:
            nt.links.new(old, surf)
        nt.nodes.remove(em)


def _select_targets(sources, low):
    bpy.ops.object.select_all(action='DESELECT')
    for ob in sources:
        ob.hide_set(False)
        ob.hide_viewport = False
        ob.hide_render = False
        ob.select_set(True)
    low.hide_set(False)
    low.hide_viewport = False
    low.hide_render = False
    low.select_set(True)
    bpy.context.view_layer.objects.active = low


def _bake_one(scene, atlas, low, sources, key, btype, clear=None, ray=None,
              cage=None, cage_object=None):
    img, node = atlas["imgs"][key]
    for n in atlas["nodes"]:
        n.select = False
    node.select = True
    atlas["nodes"].active = node
    if clear is not None:
        scene.render.bake.use_clear = bool(clear)
    if ray is not None:
        scene.render.bake.max_ray_distance = float(ray)
    if cage_object is not None:
        scene.render.bake.use_cage = True
        scene.render.bake.cage_object = cage_object
    elif cage is not None:
        scene.render.bake.use_cage = True
        scene.render.bake.cage_extrusion = float(cage)
    else:
        scene.render.bake.use_cage = False
    _select_targets(sources, low)
    t0 = time.time()
    bpy.ops.object.bake(type=btype)
    seconds = time.time() - t0
    log("BAKE %s %.1fs" % (key, seconds))
    return seconds


def fill_black(img, mask=None, iterations=128, threshold=0.02):
    """Replace no-hit texels from their nearest non-no-hit neighbours.

    `mask` is the true no-hit mask from the coverage bake.  Without it the old
    colour-threshold fallback is used - which is exactly the bug that painted
    the monitor screen, the pet dispenser opening and the black toaster with
    neighbouring texels.
    """
    import numpy as np
    w, h = img.size
    px = np.empty(w * h * 4, dtype=np.float32)
    img.pixels.foreach_get(px)
    a = px.reshape(h, w, 4)
    if mask is None:
        black = (a[:, :, :3] < threshold).all(axis=2)
    else:
        black = np.array(mask, dtype=bool, copy=True)
    if not black.any():
        return 0
    start = int(black.sum())
    filled = ~black
    for _ in range(iterations):
        if not black.any():
            break
        acc = np.zeros_like(a[:, :, :3])
        cnt = np.zeros((h, w), dtype=np.float32)
        for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            src = np.roll(filled, (dy, dx), axis=(0, 1))
            col = np.roll(a[:, :, :3], (dy, dx), axis=(0, 1))
            acc += col * src[:, :, None]
            cnt += src
        can = black & (cnt > 0)
        a[:, :, :3][can] = acc[can] / cnt[can, None]
        black[can] = False
        filled |= can
    left = int(black.sum())
    remaining = black.copy()
    if left:
        mean = a[:, :, :3][~black].mean(axis=0) if (~black).any() else np.array([.5, .5, .5])
        a[:, :, :3][black] = mean
    img.pixels.foreach_set(a.ravel())
    img.update()
    log("FILL_BLACK start=%d remaining=%d" % (start, left))
    return start, left, remaining


BUMP_STRENGTH = 0.3
BUMP_DISTANCE_M = 0.002


def _image_sample(img, max_px=4_200_000):
    """Channel stats for a greyscale test: mean, unique RGB8, max channel gap."""
    w, h = int(img.size[0]), int(img.size[1])
    if w <= 0 or h <= 0:
        return None
    total = w * h
    if total <= max_px:
        px = np.empty(total * 4, dtype=np.float32)
        img.pixels.foreach_get(px)
        rgb = px.reshape(-1, 4)[:, :3]
    else:
        # Keep 4k maps out of memory: a band of rows has the same channel
        # structure as the whole image for a bump/normal map.
        band = min(total, 65536)
        raw = np.asarray(img.pixels[0:band * 4], dtype=np.float32)
        rgb = raw.reshape(-1, 4)[:, :3]
    if rgb.size == 0:
        return None
    step = max(1, rgb.shape[0] // 200_000)
    sub = rgb[::step]
    gap = float(max(np.abs(rgb[:, 0] - rgb[:, 1]).max(),
                    np.abs(rgb[:, 1] - rgb[:, 2]).max(),
                    np.abs(rgb[:, 0] - rgb[:, 2]).max()))
    return {"size": [w, h],
            "mean_rgb": [round(float(v), 6) for v in rgb.mean(axis=0)],
            "max_channel_gap": round(gap, 6),
            "unique_rgb8": int(len(np.unique(
                (sub * 255).astype(np.uint8).reshape(-1, 3), axis=0)))}


def rewire_bump_normals(objs):
    """Replace a Normal Map fed by a bump/height image with a Bump node.

    The FBX importer wires the bump channel into a Normal Map node.  A
    greyscale bump decoded as a tangent normal has its Z taken from the grey
    value (mean 0.25 -> normal pointing into the surface), which shades the
    reference near-black.  Height -> Bump -> Normal keeps the relief without
    that flip.  Applied to the reference and to the bake sources.
    """
    out = []
    seen = set()
    for ob in objs:
        for slot in ob.material_slots:
            mat = slot.material
            if mat is None or not mat.use_nodes or mat.name in seen:
                continue
            seen.add(mat.name)
            p = principled(mat)
            if p is None:
                continue
            sock = p.inputs.get("Normal")
            if sock is None or not sock.links:
                continue
            nm = sock.links[0].from_node
            if nm.type != 'NORMAL_MAP':
                continue
            col = nm.inputs.get("Color")
            if col is None or not col.links:
                continue
            src = col.links[0].from_node
            img = getattr(src, "image", None)
            if img is None:
                continue
            loaded = False
            if not img.has_data:
                try:
                    img.reload()
                    loaded = True
                except Exception:
                    pass
            stats = _image_sample(img) if img.has_data else None
            name = ("%s %s" % (img.name, os.path.basename(img.filepath or ""))).lower()
            named = any(k in name for k in ("bump", "height", "hgt"))
            grey = bool(stats and stats["max_channel_gap"] <= 1.5 / 255.0)
            if not (named or grey):
                continue
            nt = mat.node_tree
            bump = nt.nodes.new('ShaderNodeBump')
            bump.location = (nm.location.x, nm.location.y)
            bump.inputs["Strength"].default_value = BUMP_STRENGTH
            bump.inputs["Distance"].default_value = BUMP_DISTANCE_M
            nt.links.new(src.outputs["Color"], bump.inputs["Height"])
            nt.links.new(bump.outputs["Normal"], sock)
            nt.nodes.remove(nm)
            out.append({"material": mat.name, "image": img.name,
                        "file": os.path.basename(img.filepath or ""),
                        "name_says_bump": named, "greyscale": grey,
                        "loaded_on_rewire": loaded,
                        "stats": stats,
                        "strength": BUMP_STRENGTH,
                        "distance_m": BUMP_DISTANCE_M,
                        "node": "Bump"})
            log("NORMAL rewire material=%s image=%s grey=%s named=%s" % (
                mat.name, img.name, grey, named))
    if out:
        log("NORMAL rewired=%d" % len(out))
    return out


def load_used_images(objs):
    """Load every TEX_IMAGE on the reference meshes and return visible stats.

    The reference render is a separate consumer from the bake; force-loading
    here (generic, all props) makes missing-at-import packed images visible and
    reports the normal/bump pixel stats.
    """
    seen = {}
    for ob in objs:
        for slot in ob.material_slots:
            mat = slot.material
            if mat is None or not mat.use_nodes:
                continue
            for node in mat.node_tree.nodes:
                if node.type != 'TEX_IMAGE' or node.image is None:
                    continue
                img = node.image
                key = img.name
                if key in seen:
                    continue
                loaded = False
                if not img.has_data:
                    try:
                        img.reload()
                        loaded = True
                    except Exception:
                        pass
                w, h = img.size
                rec = {"name": img.name, "size": [int(w), int(h)],
                       "has_data": bool(img.has_data), "loaded": loaded,
                       "file": os.path.basename(img.filepath or "")}
                low = img.name.lower()
                if img.has_data and ("bump" in low or "normal" in low or "map #3" in low):
                    import numpy as np
                    px = np.empty(w * h * 4, dtype=np.float32)
                    img.pixels.foreach_get(px)
                    a = px.reshape(h, w, 4)
                    rec["mean_rgb"] = [round(float(a[:, :, i].mean()), 6) for i in range(3)]
                    rec["unique_rgb8"] = int(len(np.unique(
                        (a[:, :, :3] * 255).astype(np.uint8).reshape(-1, 3), axis=0)))
                seen[key] = rec
    log("REFERENCE IMAGES loaded=%d stats=%s" % (
        sum(1 for r in seen.values() if r["loaded"]),
        [r for r in seen.values() if "mean_rgb" in r]))
    return list(seen.values())


def unlink_normals(objs):
    """Temporarily remove Principled Normal links so the gate ID passes cannot
    touch a modified/loaded normal image (Blender 5.1 crashed there).  The
    beauty renders used for the heat map are made BEFORE this call."""
    saved = []
    seen = set()
    for ob in objs:
        for slot in ob.material_slots:
            mat = slot.material
            if mat is None or not mat.use_nodes or mat.name in seen:
                continue
            seen.add(mat.name)
            p = principled(mat)
            if p is None:
                continue
            sock = p.inputs.get("Normal")
            if sock is None or not sock.links:
                continue
            link = sock.links[0]
            saved.append((mat.node_tree, sock, link.from_socket))
            mat.node_tree.links.remove(link)
    log("NORMAL unlinked materials=%d" % len(saved))
    return saved


def restore_normals(saved):
    for nt, sock, src in saved:
        nt.links.new(src, sock)


def _save(img, path):
    img.filepath_raw = path
    img.file_format = 'PNG'
    img.save()
    log("MAP %s bytes=%d" % (os.path.basename(path), os.path.getsize(path)))


def _pixels(img):
    w, h = img.size
    arr = np.empty(w * h * 4, dtype=np.float32)
    img.pixels.foreach_get(arr)
    return arr.reshape(-1, 4)


def clamp_roughness(img, floor):
    arr = _pixels(img)
    before = float(arr[:, :3].min())
    arr[:, :3] = np.maximum(arr[:, :3], floor)
    img.pixels.foreach_set(arr.ravel())
    img.update()
    after = float(arr[:, :3].min())
    log("ROUGH_CLAMP before_min=%.4f after_min=%.4f" % (before, after))
    return {"before_min": round(before, 6), "after_min": round(after, 6)}


def write_smoothness(stem, roughness_img, out_dir):
    t0 = time.time()
    rough = _pixels(roughness_img)
    h, w = roughness_img.size[1], roughness_img.size[0]
    img = bpy.data.images.new("%s_MetallicSmoothness" % stem, w, h, alpha=True)
    img.colorspace_settings.name = 'Non-Color'
    if hasattr(img, "alpha_mode"):
        img.alpha_mode = 'STRAIGHT'
    arr = np.empty((w * h, 4), dtype=np.float32)
    arr[:, 0:3] = 0.0
    arr[:, 3] = 1.0 - rough[:, 1]
    img.pixels.foreach_set(arr.ravel())
    img.update()
    path = os.path.join(out_dir, "%s_MetallicSmoothness.png" % stem)
    _save(img, path)
    return time.time() - t0, path


def _raster_triangle(counts, uv, li, size):
    a0, b0, c0 = uv[li[0]], uv[li[1]], uv[li[2]]
    x0, x1, x2 = a0[0] * size - 0.5, b0[0] * size - 0.5, c0[0] * size - 0.5
    y0, y1, y2 = a0[1] * size - 0.5, b0[1] * size - 0.5, c0[1] * size - 0.5
    minx = max(0, int(math.floor(min(x0, x1, x2))))
    maxx = min(size - 1, int(math.ceil(max(x0, x1, x2))))
    miny = max(0, int(math.floor(min(y0, y1, y2))))
    maxy = min(size - 1, int(math.ceil(max(y0, y1, y2))))
    if maxx < minx or maxy < miny:
        return
    det = (y1 - y2) * (x0 - x2) + (x2 - x1) * (y0 - y2)
    if abs(det) < 1e-12:
        return
    xs = np.arange(minx, maxx + 1) + 0.5
    ys = np.arange(miny, maxy + 1) + 0.5
    gx, gy = np.meshgrid(xs, ys)
    w0 = ((y1 - y2) * (gx - x2) + (x2 - x1) * (gy - y2)) / det
    w1 = ((y2 - y0) * (gx - x2) + (x0 - x2) * (gy - y2)) / det
    w2 = 1.0 - w0 - w1
    eps = 1e-9
    inside = (((w0 >= -eps) & (w1 >= -eps) & (w2 >= -eps))
              | ((w0 <= eps) & (w1 <= eps) & (w2 <= eps)))
    counts[miny:maxy + 1, minx:maxx + 1] += inside.astype(np.uint16)


def black_by_kind(low, img, size, mask=None):
    """Per-kind no-hit census inside each kind's own UV islands."""
    if img is None:
        return {}
    from pb_proxy import KIND_NAMES
    w, h = img.size
    pix = np.empty(w * h * 4, dtype=np.float32)
    img.pixels.foreach_get(pix)
    arr = pix.reshape(h, w, 4)
    if mask is None:
        black = (arr[:, :, 0] < 3.0 / 255.0) & (arr[:, :, 1] < 3.0 / 255.0) \
            & (arr[:, :, 2] < 3.0 / 255.0)
    else:
        black = np.array(mask, dtype=bool, copy=True)
    ids = np.zeros(len(low.data.polygons), dtype=np.int32)
    attr = low.data.attributes.get("pb_kind")
    if attr is not None:
        attr.data.foreach_get("value", ids)
    uv = np.zeros(len(low.data.loops) * 2, dtype=np.float64)
    low.data.uv_layers.active.data.foreach_get("uv", uv)
    uv = uv.reshape(-1, 2)
    counts = {}
    for p in low.data.polygons:
        k = int(ids[p.index])
        c = counts.setdefault(k, np.zeros((h, w), dtype=np.uint16))
        li = list(p.loop_indices)
        for t in range(1, len(li) - 1):
            _raster_triangle(c, uv, [li[0], li[t], li[t + 1]], size)
    out = {}
    for k, c in counts.items():
        mask = c > 0
        ins = int(mask.sum())
        bl = int((black & mask).sum())
        out[KIND_NAMES.get(k, "id%d" % k)] = {
            "inside_px": ins, "black_px": bl,
            "pct": round(100.0 * bl / max(1, ins), 4)}
    return out


def _load_normal_images(sources):
    for ob in sources:
        for slot in ob.material_slots:
            mat = slot.material
            if mat is None or not mat.use_nodes:
                continue
            for node in mat.node_tree.nodes:
                if node.type != 'TEX_IMAGE' or node.image is None:
                    continue
                img = node.image
                if img.has_data:
                    continue
                try:
                    img.reload()
                except Exception:
                    pass


def bake_all(scene, sources, low, atlas, stem, out_dir, rough_floor, cutout_names=None):
    mats = []
    for ob in sources:
        for slot in ob.material_slots:
            if slot.material is not None and slot.material not in mats:
                mats.append(slot.material)
    _load_normal_images(sources)
    emit = route_emission(mats)
    seconds = {}
    try:
        seconds["basecolor"] = _bake_one(scene, atlas, low, sources, "basecolor", 'EMIT')
    finally:
        restore_surfaces(emit)
    size = atlas["imgs"]["basecolor"][0].size[0]
    cov_t0 = time.time()
    cov_hit = _coverage_bake(scene, atlas, low, sources, size)
    seconds["coverage"] = round(time.time() - cov_t0, 3)
    nohit = ~cov_hit
    _save_mask(nohit, os.path.join(out_dir, "nohit-mask.png"), size)
    _d = black_by_kind(low, atlas["imgs"]["basecolor"][0], size, mask=nohit)
    _inside = sum(int(v.get("inside_px", 0)) for v in _d.values())
    _black = sum(int(v.get("black_px", 0)) for v in _d.values())
    no_hit = {"black_px": _black, "inside_px": _inside,
              "share": round(_black / max(1, _inside), 6),
              "coverage_hit_px": int(cov_hit.sum()),
              "coverage_miss_px": int(nohit.sum()),
              "coverage_seconds": seconds["coverage"]}
    _fill_start, _fill_left, _fill_rem = fill_black(
        atlas["imgs"]["basecolor"][0], mask=nohit)
    no_hit["fill_start_px"] = int(_fill_start)
    no_hit["fill_remaining_px"] = int(_fill_left)
    _save_mask(_fill_rem, os.path.join(out_dir, "fill-remaining.png"), size)
    _inside_rem = int((_fill_rem & np.asarray(
        __import__("pb_lowpoly").uv_mask_bool(low, size), dtype=bool)).sum())
    no_hit["fill_remaining_inside_px"] = _inside_rem
    _save(atlas["imgs"]["basecolor"][0],
          os.path.join(out_dir, "%s_basecolor.png" % stem))

    seconds["roughness"] = _bake_one(scene, atlas, low, sources, "roughness", 'ROUGHNESS')
    clamp = clamp_roughness(atlas["imgs"]["roughness"][0], rough_floor)
    _save(atlas["imgs"]["roughness"][0],
          os.path.join(out_dir, "%s_roughness.png" % stem))

    seconds["normal"] = _bake_one(scene, atlas, low, sources, "normal", 'NORMAL')
    _save(atlas["imgs"]["normal"][0], os.path.join(out_dir, "%s_normal.png" % stem))

    smooth_seconds, smooth_path = write_smoothness(
        stem, atlas["imgs"]["roughness"][0], out_dir)
    seconds["metallic_smoothness"] = smooth_seconds
    return {
        "seconds": seconds,
        "emit": {"materials": len(emit["saved"]), "linked": emit["linked"],
                 "default": emit["default"]},
        "rough_clamp": clamp,
        "smoothness_path": smooth_path,
        "no_hit": no_hit,
        "cutout_handled": False,
        "cutout_materials": list(cutout_names or []),
    }


def bake_all_grouped(scene, pieces, atlas, stem, out_dir, rough_floor, cutout_names=None):
    """Bake per proxy group: each low piece only ever sees its own source objects.

    `pieces` items: {"group", "low", "sources", "ray_m", "clusters"}.
    """
    mats = []
    all_sources = []
    for piece in pieces:
        for ob in piece["sources"]:
            if ob not in all_sources:
                all_sources.append(ob)
            for slot in ob.material_slots:
                if slot.material is not None and slot.material not in mats:
                    mats.append(slot.material)
    _load_normal_images(all_sources)
    emit = route_emission(mats)
    seconds = {"basecolor": 0.0, "roughness": 0.0, "normal": 0.0}
    group_log = []
    try:
        first = True
        for piece in pieces:
            t = _bake_one(scene, atlas, piece["low"], piece["sources"],
                          "basecolor", 'EMIT', clear=first, ray=piece["ray_m"],
                          cage=piece["cage_m"], cage_object=piece.get("cage_obj"))
            seconds["basecolor"] += t
            group_log.append({"group": piece["group"], "pass": "basecolor",
                              "seconds": round(t, 3), "ray_mm": round(piece["ray_m"] * 1000, 3),
                              "cage_mm": round((piece.get("cage_m") or 0.0) * 1000, 3),
                              "tris": piece["tris"]})
            first = False
    finally:
        restore_surfaces(emit)
    size = atlas["imgs"]["basecolor"][0].size[0]
    cov_t0 = time.time()
    emit_w = route_emission(mats, override=(1.0, 1.0, 1.0))
    cov_hit = None
    try:
        first = True
        for piece in pieces:
            cov_hit = _coverage_bake(
                scene, atlas, piece["low"], piece["sources"], size,
                ray=piece["ray_m"], cage=piece["cage_m"],
                cage_object=piece.get("cage_obj"), clear=first)
            first = False
    finally:
        restore_surfaces(emit_w)
    if cov_hit is None:
        import numpy as np
        cov_hit = np.zeros((size, size), dtype=bool)
    seconds["coverage"] = round(time.time() - cov_t0, 3)
    nohit = ~cov_hit
    _save_mask(nohit, os.path.join(out_dir, "nohit-mask.png"), size)
    _bb = {}
    for piece in pieces:
        _d = black_by_kind(piece["low"], atlas["imgs"]["basecolor"][0],
                           size, mask=nohit)
        for k, v in _d.items():
            a = _bb.setdefault(k, {"inside_px": 0, "black_px": 0})
            a["inside_px"] += int(v.get("inside_px", 0))
            a["black_px"] += int(v.get("black_px", 0))
    _inside = sum(int(v["inside_px"]) for v in _bb.values())
    _black = sum(int(v["black_px"]) for v in _bb.values())
    no_hit = {"black_px": _black, "inside_px": _inside,
              "share": round(_black / max(1, _inside), 6),
              "coverage_hit_px": int(cov_hit.sum()),
              "coverage_miss_px": int(nohit.sum()),
              "coverage_seconds": seconds["coverage"]}
    _fill_start, _fill_left, _fill_rem = fill_black(
        atlas["imgs"]["basecolor"][0], mask=nohit)
    no_hit["fill_start_px"] = int(_fill_start)
    no_hit["fill_remaining_px"] = int(_fill_left)
    _save_mask(_fill_rem, os.path.join(out_dir, "fill-remaining.png"), size)
    _inside_rem = 0
    try:
        import pb_lowpoly as _plp
        for _p in pieces:
            _inside_rem += int((_fill_rem & _plp.uv_mask_bool(_p["low"], size)).sum())
    except Exception:
        _inside_rem = int(_fill_left)
    no_hit["fill_remaining_inside_px"] = _inside_rem
    cutout_handled = _bake_cutout_alpha(scene, atlas, pieces, cutout_names, size, seconds)
    _save(atlas["imgs"]["basecolor"][0],
          os.path.join(out_dir, "%s_basecolor.png" % stem))

    for key, btype in (("roughness", 'ROUGHNESS'), ("normal", 'NORMAL')):
        first = True
        for piece in pieces:
            t = _bake_one(scene, atlas, piece["low"], piece["sources"],
                          key, btype, clear=first, ray=piece["ray_m"],
                          cage=piece["cage_m"], cage_object=piece.get("cage_obj"))
            seconds[key] += t
            group_log.append({"group": piece["group"], "pass": key,
                              "seconds": round(t, 3),
                              "ray_mm": round(piece["ray_m"] * 1000, 3),
                              "cage_mm": round((piece.get("cage_m") or 0.0) * 1000, 3),
                              "tris": piece["tris"]})
            first = False
    clamp = clamp_roughness(atlas["imgs"]["roughness"][0], rough_floor)
    _save(atlas["imgs"]["roughness"][0],
          os.path.join(out_dir, "%s_roughness.png" % stem))
    _save(atlas["imgs"]["normal"][0],
          os.path.join(out_dir, "%s_normal.png" % stem))

    smooth_seconds, smooth_path = write_smoothness(
        stem, atlas["imgs"]["roughness"][0], out_dir)
    seconds["metallic_smoothness"] = smooth_seconds
    log("BAKE GROUPED groups=%d total=%.1fs" % (
        len(pieces), sum(seconds[k] for k in ("basecolor", "roughness", "normal"))))
    return {
        "seconds": seconds,
        "emit": {"materials": len(emit["saved"]), "linked": emit["linked"],
                 "default": emit["default"]},
        "rough_clamp": clamp,
        "smoothness_path": smooth_path,
        "groups": group_log,
        "group_count": len(pieces),
        "no_hit": no_hit,
        "cutout_handled": bool(cutout_handled),
        "cutout_materials": list(cutout_names or []),
    }


