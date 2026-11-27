"""Source-material provenance and the source-material low-poly .blend.

Called from prop_bake for converted props.  The game FBX/maps are built first and
are never touched here: this module reads the exported FBX back, assigns each low
face to the nearest high-poly material, and saves a separate <stem>_source.blend.
"""
import hashlib
import json
import math
import os
import time

import bpy
import numpy as np
from mathutils import Vector

import pb_import
from pb_common import log, principled

ROLES = {
    "Base Color": "BaseColor", "Normal": "Normal", "Roughness": "Roughness",
    "Metallic": "Metallic", "Alpha": "Alpha", "Emission Color": "Emission",
    "Emission": "Emission",
}
ROLE_ORDER = ("BaseColor", "Roughness", "Normal", "Metallic", "Alpha", "Emission")


def _sha1(path):
    h = hashlib.sha1()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def _roles_for_image(mat, node):
    roles = set()
    stack = [(out, 0) for out in node.outputs]
    seen = set()
    while stack:
        sock, depth = stack.pop()
        if depth > 12:
            continue
        for link in sock.links:
            key = (link.to_node.name, link.to_socket.name)
            if key in seen:
                continue
            seen.add(key)
            to_node, to_sock = link.to_node, link.to_socket
            if to_node.type == 'BSDF_PRINCIPLED':
                roles.add(ROLES.get(to_sock.name, "Other"))
                continue
            if to_node.type in ('OUTPUT_MATERIAL', 'GROUP_OUTPUT'):
                roles.add("Other")
                continue
            for out in to_node.outputs:
                stack.append((out, depth + 1))
    return roles or {"Other"}


def _textures(mat):
    out = []
    if not mat.use_nodes or not mat.node_tree:
        return out
    for node in sorted([n for n in mat.node_tree.nodes if n.type == 'TEX_IMAGE'],
                       key=lambda n: n.name):
        img = node.image
        if img is None:
            continue
        path = bpy.path.abspath(img.filepath) if img.filepath else ""
        path = path if path and os.path.isfile(path) else None
        try:
            res = [int(img.size[0]), int(img.size[1])]
        except (AttributeError, RuntimeError):
            res = [0, 0]
        rec = {
            "role": ",".join(sorted(_roles_for_image(mat, node))),
            "source_path": path,
            "image_name": img.name,
            "file": os.path.basename(path) if path else (img.name or None),
            "sha1": _sha1(path) if path else None,
            "resolution": res,
            "colorspace": img.colorspace_settings.name,
            "embedded": bool(getattr(img, "packed_file", None)),
        }
        if path is None:
            rec["null_reason"] = ("packed/embedded image" if rec["embedded"]
                                  else "image filepath is missing or does not exist")
        out.append(rec)
    return out


def _principled_values(mat):
    p = principled(mat)
    if p is None:
        return {"supported": False, "base_color": [1, 1, 1, 1],
                "roughness": None, "metallic": None, "alpha": None,
                "base_color_linked": False, "roughness_linked": False,
                "alpha_linked": False}
    bc = p.inputs["Base Color"]
    rough = p.inputs.get("Roughness")
    metal = p.inputs.get("Metallic")
    alpha = p.inputs.get("Alpha")
    return {
        "supported": True,
        "base_color": [float(v) for v in bc.default_value],
        "base_color_linked": bool(bc.links),
        "roughness": (None if rough is None
                      else float(rough.default_value)),
        "roughness_linked": bool(rough is not None and rough.links),
        "metallic": (None if metal is None else float(metal.default_value)),
        "alpha": (None if alpha is None else float(alpha.default_value)),
        "alpha_linked": bool(alpha is not None and alpha.links),
    }


def _kind(vals):
    if not vals["supported"]:
        return "unsupported"
    if vals["alpha_linked"]:
        return "cutout"
    if vals["alpha"] is not None and vals["alpha"] < 0.3:
        return "glass"
    if vals["alpha"] is not None and vals["alpha"] < 0.999:
        return "translucent"
    return "opaque"


def _area_factor(ob):
    s = ob.matrix_world.to_scale()
    return max(1e-12, abs(s.x * s.y * s.z) ** (2.0 / 3.0))


def used_images(meshes):
    """Texture nodes that actually feed the Principled shader (not orphans)."""
    used = []
    for ob in meshes:
        for slot in ob.material_slots:
            mat = slot.material
            if mat is None or not mat.use_nodes or mat.node_tree is None:
                continue
            for node in mat.node_tree.nodes:
                if node.type != 'TEX_IMAGE' or node.image is None:
                    continue
                roles = _roles_for_image(mat, node)
                if roles and roles != {"Other"}:
                    used.append((mat.name, node.image, roles))
    return used


def low_face_assignment(low, index):
    """Exact source-material index per polygon from the pre-atlas low slots.

    The low inherits its source objects' materials through copy/join/decimate,
    so this is the true material region.  The nearest-source vote is only a
    fallback (and is what smears thin borders).
    """
    slots = [s.material.name if s.material is not None else ""
             for s in low.material_slots]
    out = []
    for p in low.data.polygons:
        name = slots[p.material_index] if 0 <= p.material_index < len(slots) else ""
        out.append(int(index.get(name, -1)))
    return out


def missing_used(meshes):
    used = used_images(meshes)
    missing, missing_base = [], []
    for _m, img, roles in used:
        if pb_import._image_ok(img):
            continue
        missing.append(img.name)
        if "BaseColor" in roles:
            missing_base.append(img.name)
    missing = sorted(set(missing))
    missing_base = sorted(set(missing_base))
    return {"used": len(used), "missing": len(missing), "names": missing,
            "missing_base": len(missing_base), "base_names": missing_base}


def capture(high):
    """Read source materials BEFORE pb_materials.apply_corrections()."""
    t0 = time.time()
    mats = []
    for ob in high:
        for slot in ob.material_slots:
            m = slot.material
            if m is not None and m not in mats:
                mats.append(m)
    mats.sort(key=lambda m: m.name)
    index = {m.name: i for i, m in enumerate(mats)}
    materials = []
    for i, m in enumerate(mats):
        vals = _principled_values(m)
        materials.append({
            "index": i,
            "original_name": m.name,
            "initial": vals,
            "kind": _kind(vals),
            "glass": _kind(vals) == "glass",
            "translucent": _kind(vals) == "translucent",
            "cutout": _kind(vals) == "cutout",
            "textures": _textures(m),
            "high_area_m2": 0.0,
            "low_area_m2": 0.0,
            "low_share": 0.0,
        })
    for ob in high:
        fac = _area_factor(ob)
        slots = [s.material.name if s.material else "" for s in ob.material_slots]
        for p in ob.data.polygons:
            name = slots[p.material_index] if p.material_index < len(slots) else ""
            if name in index:
                materials[index[name]]["high_area_m2"] += float(p.area) * fac
    for rec in materials:
        rec["high_area_m2"] = round(rec["high_area_m2"], 6)
    log("PROVENANCE capture materials=%d %.1fs" % (len(materials), time.time() - t0))
    return {"materials": materials, "index": index, "captured": time.time() - t0}


def capture_fixed(prov, high, records):
    """Add the post-fix values (metallic 0, roughness floor, glass roughness)."""
    by_name = {m["original_name"]: m for m in prov["materials"]}
    for ob in high:
        for slot in ob.material_slots:
            m = slot.material
            if m is None or m.name not in by_name:
                continue
            rec = by_name[m.name]
            rec["fixed"] = _principled_values(m)
            kind = records.get(m.name, {}).get("kind")
            if kind:
                rec["kind"] = kind
                rec["glass"] = kind == "glass"
                rec["translucent"] = kind == "translucent"
                rec["cutout"] = kind == "cutout"


def _extract_embedded(prov, high, out_dir):
    """Write each embedded source image once to <out>\\SourceTextures and record it."""
    tex_dir = os.path.join(out_dir, "SourceTextures")
    os.makedirs(tex_dir, exist_ok=True)
    by_mat = {r["original_name"]: r for r in prov["materials"]}
    saved = {}
    for ob in high:
        for slot in ob.material_slots:
            mat = slot.material
            if mat is None or mat.name not in by_mat or not mat.use_nodes:
                continue
            rec = by_mat[mat.name]
            for node in mat.node_tree.nodes:
                if node.type != 'TEX_IMAGE' or node.image is None:
                    continue
                img = node.image
                if img.name in saved:
                    continue
                src_path = bpy.path.abspath(img.filepath) if img.filepath else ""
                if src_path and os.path.isfile(src_path):
                    saved[img.name] = {"path": src_path, "embedded": False}
                    continue
                if not img.has_data or img.size[0] == 0:
                    log("PROVENANCE missing_image %s skipped" % img.name)
                    continue
                arr = np.empty(len(img.pixels), dtype=np.float32)
                img.pixels.foreach_get(arr)
                digest = hashlib.sha1(arr.tobytes()).hexdigest()
                target = os.path.join(tex_dir, "T_Src_%s.png" % digest[:12])
                if not os.path.isfile(target):
                    try:
                        img.filepath_raw = target
                        img.file_format = 'PNG'
                        img.save()
                    except RuntimeError as exc:
                        log("PROVENANCE missing_image %s: %s" % (img.name, exc))
                        continue
                saved[img.name] = {"path": target, "embedded": True, "sha1": digest}
                log("PROVENANCE extracted %s -> %s" % (img.name, os.path.basename(target)))
            # attach extracted paths to this material's texture records
            for tex in rec.get("textures", []):
                hit = saved.get(tex.get("image_name"))
                if hit:
                    if hit["embedded"]:
                        tex["extracted_path"] = hit["path"]
                        tex["sha1"] = hashlib.sha1(open(hit["path"], "rb").read()).hexdigest()
                        tex["reason"] = "embedded"
                    else:
                        tex["source_path"] = hit["path"]
    return saved


def _purge_unused(keep_objs):
    keep_mats = {slot.material for ob in keep_objs for slot in ob.material_slots
                 if slot.material is not None}
    for mat in list(bpy.data.materials):
        if mat not in keep_mats:
            bpy.data.materials.remove(mat, do_unlink=True)
    keep_images = set()
    for mat in keep_mats:
        if mat.use_nodes:
            for node in mat.node_tree.nodes:
                if node.type == 'TEX_IMAGE' and node.image is not None:
                    keep_images.add(node.image)
    for img in list(bpy.data.images):
        if img not in keep_images:
            bpy.data.images.remove(img, do_unlink=True)
    keep_meshes = {ob.data for ob in keep_objs}
    for me in list(bpy.data.meshes):
        if me not in keep_meshes:
            bpy.data.meshes.remove(me, do_unlink=True)


def _source_material(rec):
    m = bpy.data.materials.new("SRC_%d_%s" % (rec["index"] + 1, rec["original_name"]))
    m.use_nodes = True
    nt = m.node_tree
    p = next(n for n in nt.nodes if n.type == 'BSDF_PRINCIPLED')
    fixed = rec.get("fixed") or rec["initial"]
    base = fixed.get("base_color") or rec["initial"]["base_color"]
    p.inputs["Base Color"].default_value = tuple(base)
    if fixed.get("roughness") is not None:
        p.inputs["Roughness"].default_value = float(fixed["roughness"])
    if fixed.get("alpha") is not None:
        p.inputs["Alpha"].default_value = float(fixed["alpha"])
    p.inputs["Metallic"].default_value = float(fixed.get("metallic") or 0.0)
    if rec["kind"] == "glass":
        p.inputs["Roughness"].default_value = 0.05
        if hasattr(m, "surface_render_method"):
            m.surface_render_method = 'BLENDED'
        if hasattr(m, "blend_method"):
            m.blend_method = 'BLEND'
        if hasattr(m, "use_transparent_shadow"):
            m.use_transparent_shadow = True
    role_nodes = {}
    for tex in rec.get("textures", []):
        path = tex.get("extracted_path") or tex.get("source_path")
        if not path or not os.path.isfile(path):
            continue
        try:
            img = bpy.data.images.load(path, check_existing=False)
        except RuntimeError:
            continue
        img.name = "SRC_Tex_%s" % os.path.basename(path)
        img.filepath = "//SourceTextures/%s" % os.path.basename(path)
        img.colorspace_settings.name = tex.get("colorspace", 'sRGB')
        node = nt.nodes.new('ShaderNodeTexImage')
        node.image = img
        node.name = os.path.basename(path)
        node.location = (-400, -200 * len(role_nodes))
        for role in tex.get("role", "").split(","):
            if role and role not in role_nodes:
                role_nodes[role] = node
    if "BaseColor" in role_nodes:
        nt.links.new(role_nodes["BaseColor"].outputs["Color"], p.inputs["Base Color"])
    if "Roughness" in role_nodes:
        nt.links.new(role_nodes["Roughness"].outputs["Color"], p.inputs["Roughness"])
    if "Metallic" in role_nodes:
        nt.links.new(role_nodes["Metallic"].outputs["Color"], p.inputs["Metallic"])
    if "Alpha" in role_nodes:
        nt.links.new(role_nodes["Alpha"].outputs["Color"], p.inputs["Alpha"])
    if "Normal" in role_nodes:
        nm = nt.nodes.new('ShaderNodeNormalMap')
        nt.links.new(role_nodes["Normal"].outputs["Color"], nm.inputs["Color"])
        nt.links.new(nm.outputs["Normal"], p.inputs["Normal"])
    return m


def _box_uv(ob, layer):
    mw = ob.matrix_world
    data = layer.data
    for p in ob.data.polygons:
        n = p.normal
        ax = max(range(3), key=lambda i: abs(n[i]))
        for li in p.loop_indices:
            co = mw @ ob.data.vertices[ob.data.loops[li].vertex_index].co
            if ax == 0:
                uv = (co.y, co.z)
            elif ax == 1:
                uv = (co.x, co.z)
            else:
                uv = (co.x, co.y)
            data[li].uv = uv


def _build_high_bvh(high, index):
    verts, polys, pmat = [], [], []
    for ob in high:
        mw = ob.matrix_world
        wv = [mw @ v.co for v in ob.data.vertices]
        slots = [s.material.name if s.material else "" for s in ob.material_slots]
        me = ob.data
        me.calc_loop_triangles()
        for lt in me.loop_triangles:
            base = len(verts)
            verts.extend(wv[i] for i in lt.vertices)
            polys.append((base, base + 1, base + 2))
            name = slots[lt.material_index] if lt.material_index < len(slots) else ""
            pmat.append(index.get(name, 0))
    log("PROVENANCE BVH verts=%d tris=%d" % (len(verts), len(polys)))
    return BVHTree.FromPolygons(verts, polys, all_triangles=True), pmat


def _assign_faces_fast(obs, high, index):
    """Batched nearest-source-material vote using a voxel surface grid.

    The old per-face BVH loop was ~147 s for 34k faces.  This builds one voxel
    grid of source-material ids with numpy and answers all 5 samples per face in
    a handful of vectorised shell lookups.
    """
    t0 = time.time()
    pts = [ob.matrix_world @ Vector(c) for ob in high for c in ob.bound_box]
    lo = np.array([min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)])
    hi = np.array([max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)])
    diag = float(np.linalg.norm(hi - lo))
    cell = max(0.01, diag / 300.0)
    dims = np.maximum(1, np.ceil((hi - lo) / cell).astype(int) + 1)
    grid = np.full(tuple(dims), -1, dtype=np.int16)
    nmat = max(1, len(index))
    for ob in high:
        me = ob.data
        wv = np.empty(len(me.vertices) * 3, dtype=np.float32)
        me.vertices.foreach_get("co", wv)
        wv = wv.reshape(-1, 3)
        mw = np.array(ob.matrix_world, dtype=np.float32)
        wv = wv @ mw[:3, :3].T + mw[:3, 3]
        me.calc_loop_triangles()
        tri = np.empty(len(me.loop_triangles) * 3, dtype=np.int32)
        me.loop_triangles.foreach_get("vertices", tri)
        tri = tri.reshape(-1, 3)
        cent = wv[tri].mean(axis=1)
        mi = np.empty(len(me.loop_triangles), dtype=np.int32)
        me.loop_triangles.foreach_get("material_index", mi)
        slots = [s.material.name if s.material else "" for s in ob.material_slots]
        # High FBX objects often carry one slot named "Material"; fall back to
        # the object name, which is the real source-material name.
        fallback = index.get(ob.name.split(".")[0], 0)
        gmap = np.array([fallback if n == "Material" else index.get(n, fallback)
                         for n in slots], dtype=np.int16)
        gidx = gmap[np.clip(mi, 0, max(0, len(gmap) - 1))] if len(gmap) else np.zeros_like(mi)
        ix = np.clip(((cent[:, 0] - lo[0]) / cell).astype(np.int32), 0, dims[0] - 1)
        iy = np.clip(((cent[:, 1] - lo[1]) / cell).astype(np.int32), 0, dims[1] - 1)
        iz = np.clip(((cent[:, 2] - lo[2]) / cell).astype(np.int32), 0, dims[2] - 1)
        grid[ix, iy, iz] = gidx
    log("PROVENANCE VOXEL dims=%s cell=%.4f %.1fs" % (
        tuple(int(v) for v in dims), cell, time.time() - t0))

    R = 4
    offsets = [(dx, dy, dz) for dx in range(-R, R + 1) for dy in range(-R, R + 1)
               for dz in range(-R, R + 1)]
    offsets.sort(key=lambda o: o[0] * o[0] + o[1] * o[1] + o[2] * o[2])
    out = {}
    for ob in obs:
        me = ob.data
        mw = ob.matrix_world
        f = len(me.polygons)
        samples = np.empty((f * 5, 3), dtype=np.float64)
        k = 0
        for p in me.polygons:
            vs = [mw @ me.vertices[i].co for i in p.vertices]
            center = sum(vs, Vector((0, 0, 0))) / len(vs)
            samples[k] = center
            k += 1
            for j in range(4):
                v = vs[j % len(vs)]
                q = center + (v - center) * 0.5
                samples[k] = q
                k += 1
        coords = np.clip(((samples - lo) / cell).astype(np.int32),
                         0, dims - 1)
        res = np.full(len(samples), -1, dtype=np.int16)
        for off in offsets:
            if (res >= 0).all():
                break
            idx = coords + np.array(off, dtype=np.int32)
            inside = np.all((idx >= 0) & (idx < dims), axis=1)
            if not inside.any():
                continue
            vals = np.full(len(idx), -1, dtype=np.int16)
            vals[inside] = grid[idx[inside, 0], idx[inside, 1], idx[inside, 2]]
            hit = (res < 0) & (vals >= 0)
            res[hit] = vals[hit]
        res[res < 0] = 0
        rows = res.reshape(f, 5)
        onehot = (rows[:, :, None] == np.arange(nmat)[None, None, :]).sum(axis=1)
        best = onehot.argmax(axis=1)
        agree = onehot.max(axis=1).astype(np.float64) / 5.0
        out[ob.name] = (best.astype(np.int64).tolist(), agree.tolist())
    log("PROVENANCE ASSIGN faces=%d %.1fs" % (
        sum(len(o.data.polygons) for o in obs), time.time() - t0))
    return out


def _assign_faces(obs, bvh, pmat):
    out = {}
    for ob in obs:
        mw = ob.matrix_world
        idx = []
        agree = []
        for p in ob.data.polygons:
            vs = [mw @ ob.data.vertices[i].co for i in p.vertices]
            center = sum(vs, Vector((0, 0, 0))) / len(vs)
            samples = [center]
            for k in range(4):
                v = vs[k % len(vs)]
                samples.append(center + (v - center) * 0.5)
            hits = []
            for s in samples:
                hit = bvh.find_nearest(s)
                hits.append(pmat[hit[2]] if hit[0] is not None and hit[2] is not None
                            else -1)
            counts = {}
            for h in hits:
                counts[h] = counts.get(h, 0) + 1
            best, n = max(counts.items(), key=lambda kv: kv[1])
            idx.append(best if best >= 0 else 0)
            agree.append(float(n) / len(hits))
        out[ob.name] = (idx, agree)
    return out


def write_source_blend(prov, high_fbx, fbx_path, out_dir, stem, strategy,
                      maps, tris, scale=1.0, ground_mnz=None):
    """Called after the game FBX export.  Current scene holds the exported FBX.

    The fresh high import must be put into the SAME world frame as the exported
    low (catalogue scale, bottom at z=0).  Without this the nearest-material
    vote samples a low that is 1/scale too small and every face falls back to
    material 0 - the assignment then looks plausible (100 % on _01) while being
    meaningless for every prop whose FBX is not already in metres.
    """
    t0 = time.time()
    # The round-trip scene holds the shipped low AND its glass proxy.  The source
    # blend is the low's provenance only; including the glass object gave it the
    # glass's second UV/material set and crashed Blender after the export.
    exported = [ob for ob in bpy.data.objects
                if ob.type == 'MESH' and 'glass' not in ob.name.lower()]
    if not exported:
        raise RuntimeError("source blend: exported FBX imported no meshes")
    before = set(ob.name for ob in bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=high_fbx)
    high = [ob for ob in bpy.data.objects if ob.type == 'MESH' and ob.name not in before]
    if not high:
        raise RuntimeError("source blend: high-poly import found no meshes")
    if abs(float(scale) - 1.0) > 1e-9:
        pb_import.apply_scale(high, float(scale))
    if ground_mnz is None:
        pts = [ob.matrix_world @ Vector(c) for ob in high for c in ob.bound_box]
        mnz = min(p.z for p in pts)
    else:
        # Same world shift the bake used for the reference render and the
        # visible gate, so all three assignments/renders share one frame.
        mnz = float(ground_mnz)
    for ob in high:
        mw = ob.matrix_world.copy()
        mw.translation.z -= mnz
        ob.matrix_world = mw
    bpy.context.view_layer.update()
    log("PROVENANCE align scale=%.6f ground_shift=%.6f" % (float(scale), mnz))
    _extract_embedded(prov, high, out_dir)
    assign = _assign_faces_fast(exported, high, prov["index"])

    # low area per source material, from the assigned faces
    low_area = [0.0] * len(prov["materials"])
    for ob in exported:
        idx, _agree = assign[ob.name]
        for p, si in zip(ob.data.polygons, idx):
            if 0 <= si < len(low_area):
                low_area[si] += float(p.area)
    total_low = sum(low_area)
    for rec in prov["materials"]:
        rec["low_area_m2"] = round(low_area[rec["index"]], 6)
        rec["low_share"] = round(low_area[rec["index"]] / max(1e-12, total_low), 6)

    mats = [_source_material(rec) for rec in prov["materials"]]
    for ob in exported:
        idx, agree = assign[ob.name]
        me = ob.data
        me.materials.clear()
        for m in mats:
            me.materials.append(m)
        for p, si in zip(me.polygons, idx):
            p.material_index = max(0, min(len(mats) - 1, int(si)))
        attr = me.attributes.get("src_mat_agree")
        if attr is None:
            attr = me.attributes.new("src_mat_agree", 'FLOAT', 'FACE')
        attr.data.foreach_set("value", agree)
        if len(me.uv_layers) == 0:
            me.uv_layers.new(name="UVMap")
        me.uv_layers[0].name = "UVMap"
        me.uv_layers[0].active_render = True
        tile = me.uv_layers.get("UVTile") or me.uv_layers.new(name="UVTile")
        _box_uv(ob, tile)
        ob["game_fbx"] = os.path.abspath(fbx_path)
        ob["basecolor_map"] = maps.get("basecolor")
        ob["roughness_map"] = maps.get("roughness")
        ob["normal_map"] = maps.get("normal")
        ob["metallic_smoothness_map"] = maps.get("metallic_smoothness")
        ob["strategy"] = strategy
        ob["tris"] = int(tris)
    for ob in high:
        data = ob.data
        bpy.data.objects.remove(ob, do_unlink=True)
        if data.users == 0:
            bpy.data.meshes.remove(data)
    # Drop the high-poly materials/images/meshes; only SRC_* and the two shipped
    # objects (plus their SourceTextures images) may remain in the saved blend.
    _purge_unused(exported)
    blend = os.path.join(out_dir, "%s_source.blend" % stem)
    bpy.ops.wm.save_as_mainfile(filepath=blend, check_existing=False)
    log("PROVENANCE source_blend %s bytes=%d slots=%d %.1fs" % (
        blend, os.path.getsize(blend), len(mats), time.time() - t0))
    prov["source_blend"] = blend
    prov["source_blend_bytes"] = os.path.getsize(blend)
    prov["source_material_count"] = len(mats)
    prov["seconds"] = round(time.time() - t0, 2)
    return prov
