"""Per-face material classification, source splitting and shipped materials."""
import bmesh
import bpy
import numpy as np

from pb_common import base_color, log, principled

GLASS = "glass"
CUTOUT = "cutout"
UNSUPPORTED = "unsupported"
OPAQUE = "opaque"


def unique_materials(meshes):
    out = []
    for ob in meshes:
        for slot in ob.material_slots:
            if slot.material is not None and slot.material not in out:
                out.append(slot.material)
    return out


def classify(meshes):
    records = {}
    for mat in unique_materials(meshes):
        p = principled(mat)
        if p is None:
            kind = UNSUPPORTED
            alpha = None
        else:
            sock = p.inputs.get("Alpha")
            alpha = None if sock is None else float(sock.default_value)
            if sock is not None and sock.links:
                kind = CUTOUT
            elif sock is not None and float(sock.default_value) < 0.3:
                kind = GLASS
            else:
                kind = OPAQUE
        rec = {
            "name": mat.name,
            "kind": kind,
            "alpha": alpha,
            "base_color": list(base_color(mat)),
            "basecolor_linked": bool(p is not None and p.inputs["Base Color"].links),
        }
        records[mat.name] = rec
        log("MATERIAL %s kind=%s alpha=%s basecolor_linked=%s" % (
            mat.name, kind, "linked" if p is not None and p.inputs["Alpha"].links else alpha,
            rec["basecolor_linked"]))
    return records


def material_kind(rec):
    return None if rec is None else rec["kind"]


def lists(records):
    glass = [r["name"] for r in records.values() if r["kind"] == GLASS]
    cutout = [r["name"] for r in records.values() if r["kind"] == CUTOUT]
    unsupported = [r["name"] for r in records.values() if r["kind"] == UNSUPPORTED]
    return glass, cutout, unsupported


def metallic_one_count(meshes):
    n = 0
    for mat in unique_materials(meshes):
        p = principled(mat)
        if p is None:
            continue
        sock = p.inputs.get("Metallic")
        if sock is not None and abs(float(sock.default_value) - 1.0) < 1e-4:
            n += 1
    return n


def _set_scalar(node, name, value):
    sock = node.inputs.get(name)
    if sock is None:
        return False
    for link in list(sock.links):
        node.id_data.links.remove(link)
    sock.default_value = value
    return True


def _alpha_image_zero(img):
    """True when the image's alpha channel is 0 everywhere (an FBX import
    artifact when wired to Principled Alpha)."""
    try:
        w, h = img.size
        if w == 0 or h == 0:
            return False
        px = np.empty(w * h * 4, dtype=np.float32)
        img.pixels.foreach_get(px)
        return float(px[3::4].max()) < 0.01
    except Exception:
        return False


def apply_corrections(meshes, records, rough_floor):
    """Metallic 0, specular 0.5, roughness floor; in memory only.

    The atlas material is a new Blender material and therefore carries the
    default Specular IOR Level 0.5, while the FBX import stores 0.0 on these
    library materials.  On a dark source that difference is the whole
    luminance gap (chair cushion: reference 10.16 vs baked 19.77 L*); matching
    the reference to the shipping specular keeps the gate comparing like with
    like.
    """
    clamped_linked = clamped_const = specular = 0
    alpha_fixed = []
    for mat in unique_materials(meshes):
        p = principled(mat)
        if p is None:
            continue
        _set_scalar(p, "Metallic", 0.0)
        spec = p.inputs.get("Specular IOR Level")
        if spec is not None and not spec.links and float(spec.default_value) < 0.5:
            spec.default_value = 0.5
            specular += 1
        kind = records.get(mat.name, {}).get("kind")
        # FBX often stores Alpha = 0 with no alpha texture on an opaque
        # material; the reference then renders the whole prop transparent
        # (the ceiling fan's blank 1,888-byte renders).  Alpha 0 + no linked
        # alpha is an import artifact: render it opaque and record it.
        alpha = p.inputs.get("Alpha")
        if alpha is not None and not alpha.links \
                and abs(float(alpha.default_value)) < 1e-6:
            alpha.default_value = 1.0
            alpha_fixed.append(mat.name)
        elif alpha is not None and alpha.links:
            src = alpha.links[0].from_node
            img = getattr(src, "image", None)
            if img is not None and _alpha_image_zero(img):
                for l in list(alpha.links):
                    mat.node_tree.links.remove(l)
                alpha.default_value = 1.0
                alpha_fixed.append("%s (linked image alpha=0)" % mat.name)
        if kind == GLASS:
            _set_scalar(p, "Roughness", 0.05)
            if hasattr(mat, "surface_render_method"):
                mat.surface_render_method = 'BLENDED'
            if hasattr(mat, "use_transparent_shadow"):
                mat.use_transparent_shadow = True
            continue
        sock = p.inputs.get("Roughness")
        if sock is None:
            continue
        if sock.links:
            src = sock.links[0].from_socket
            src_node = sock.links[0].from_node
            for link in list(sock.links):
                mat.node_tree.links.remove(link)
            mx = mat.node_tree.nodes.new("ShaderNodeMath")
            mx.operation = 'MAXIMUM'
            mx.inputs[1].default_value = rough_floor
            mx.location = (src_node.location.x + 220, src_node.location.y)
            mat.node_tree.links.new(src, mx.inputs[0])
            mat.node_tree.links.new(mx.outputs[0], sock)
            clamped_linked += 1
        else:
            if float(sock.default_value) < rough_floor:
                sock.default_value = rough_floor
                clamped_const += 1
    log("ROUGH_FLOOR %.3f linked=%d constant=%d" % (rough_floor, clamped_linked, clamped_const))
    log("SPECULAR raised_to_0.5=%d" % specular)
    if alpha_fixed:
        log("ALPHA_ZERO fixed=%d %s" % (len(alpha_fixed), alpha_fixed))
    return {"linked": clamped_linked, "constant": clamped_const,
            "specular": specular, "alpha_zero_fixed": alpha_fixed}


def _copy_faces(ob, records, want_glass, collection, suffix):
    slots = [s.material for s in ob.material_slots]
    glass_idx = {i for i, m in enumerate(slots)
                 if m is not None and records.get(m.name, {}).get("kind") == GLASS}
    keep_glass = want_glass
    tmp = ob.copy()
    tmp.data = ob.data.copy()
    tmp.name = suffix + "_" + ob.name
    collection.objects.link(tmp)
    bm = bmesh.new()
    bm.from_mesh(tmp.data)
    bm.faces.ensure_lookup_table()
    kill = []
    for f in bm.faces:
        is_glass = f.material_index in glass_idx
        if is_glass != keep_glass:
            kill.append(f)
    if kill:
        bmesh.ops.delete(bm, geom=kill, context='FACES')
        loose = [v for v in bm.verts if not v.link_faces]
        if loose:
            bmesh.ops.delete(bm, geom=loose, context='VERTS')
    bm.to_mesh(tmp.data)
    bm.free()
    if len(tmp.data.polygons) == 0:
        data = tmp.data
        bpy.data.objects.remove(tmp, do_unlink=True)
        bpy.data.meshes.remove(data)
        return None
    return tmp


def split_sources(meshes, records):
    """One bake source per object, plus glass-only copies for glass faces."""
    collection = bpy.context.scene.collection
    bake_sources, low_sources, glass_objects = [], [], []
    mixed_objects = 0
    for ob in meshes:
        slots = [s.material for s in ob.material_slots]
        glass_idx = {i for i, m in enumerate(slots)
                     if m is not None and records.get(m.name, {}).get("kind") == GLASS}
        if not glass_idx:
            bake_sources.append(ob)
            low_sources.append(ob)
            continue
        mixed_objects += 1
        glass = _copy_faces(ob, records, True, collection, "glass")
        opaque = _copy_faces(ob, records, False, collection, "opaque")
        if glass is not None:
            glass_objects.append(glass)
        if opaque is not None:
            bake_sources.append(opaque)
            low_sources.append(opaque)
        log("SPLIT %s glass_faces_obj=%s opaque_faces_obj=%s" % (
            ob.name, glass is not None, opaque is not None))
    log("SPLIT objects=%d mixed=%d bake_sources=%d glass_objects=%d" % (
        len(meshes), mixed_objects, len(bake_sources), len(glass_objects)))
    return {
        "bake_sources": bake_sources,
        "low_sources": low_sources,
        "glass_objects": glass_objects,
        "mixed_objects": mixed_objects,
    }


def make_glass_material(stem, records):
    glass = [r for r in records.values() if r["kind"] == GLASS]
    if not glass:
        return None, None
    first = sorted(glass, key=lambda r: r["name"])[0]
    mat = bpy.data.materials.new("%s_glass" % stem)
    mat.use_nodes = True
    nt = mat.node_tree
    p = next(n for n in nt.nodes if n.type == 'BSDF_PRINCIPLED')
    p.inputs["Base Color"].default_value = tuple(first["base_color"])
    p.inputs["Alpha"].default_value = float(first["alpha"] if first["alpha"] is not None else 1.0)
    p.inputs["Metallic"].default_value = 0.0
    p.inputs["Roughness"].default_value = 0.05
    if hasattr(mat, "surface_render_method"):
        mat.surface_render_method = 'BLENDED'
    if hasattr(mat, "blend_method"):
        mat.blend_method = 'BLEND'
    if hasattr(mat, "use_transparent_shadow"):
        mat.use_transparent_shadow = True
    log("GLASS material=%s source=%s base=%s alpha=%.3f (merged %d glass materials)" % (
        mat.name, first["name"], tuple(round(v, 4) for v in first["base_color"]),
        p.inputs["Alpha"].default_value, len(glass)))
    return mat, {
        "source": first["name"],
        "base_color": first["base_color"],
        "alpha": p.inputs["Alpha"].default_value,
        "merged": len(glass),
        "source_materials": [r["name"] for r in glass],
    }


def assign_material(objs, mat):
    for ob in objs:
        ob.data.materials.clear()
        ob.data.materials.append(mat)
        for p in ob.data.polygons:
            p.material_index = 0
