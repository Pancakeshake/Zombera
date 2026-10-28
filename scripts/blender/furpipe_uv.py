"""FURPIPE FurUV: T5_UV's Data Transfer of the authored Fur UVs onto Brown's UVMap surface.

The FurUV layer is vestigial for rendering (slot 0 samples UVMap), but the delivered cell carries
it, so the method reproduces it exactly: shrinkwrap the authored Fur cell onto the polished jacket,
exclude its fur bands, then copy loop UVs through Blender's DATA_TRANSFER / POLYINTERP_NEAREST.
"""
import bmesh
import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree
from mathutils.kdtree import KDTree

from furpipe_common import components, deselect_all, ev_mesh, log


def fur_uv_transfer(garment, body, fur_cell, race, report):
    garment_name = garment.name
    with bpy.data.libraries.load(fur_cell, link=False) as (src, dst):
        dst.objects = [garment_name]
    fur = [o for o in dst.objects if o is not None][0]
    bpy.context.scene.collection.objects.link(fur)
    fur.name = "FURPIPE_UV_SRC"
    fur.data.name = "FURPIPE_UV_SRC_MESH"
    for m in list(fur.modifiers):
        fur.modifiers.remove(m)
    bpy.context.view_layer.update()
    fur_world = garment.matrix_world.copy()
    fur.parent = None
    fur.matrix_world = fur_world
    bpy.context.view_layer.update()
    if fur.animation_data:
        fur.animation_data_clear()
    fur_me = fur.data
    fur_mw = fur.matrix_world.copy()
    UVF = np.array([list(d.uv) for d in fur_me.uv_layers[0].data], dtype=np.float64)
    face_uv = [[tuple(UVF[li]) for li in p.loop_indices] for p in fur_me.polygons]

    base_img = None
    for m in fur_me.materials:
        if m and m.use_nodes:
            for n in m.node_tree.nodes:
                if n.type == "TEX_IMAGE" and n.image and "basecolor" in n.image.name.lower():
                    base_img = n.image
    if base_img is None:
        raise SystemExit("FURPIPE: authored Fur basecolor not found for FurUV")

    bg_pts, bg_tris, _ = ev_mesh(body)
    bbvh = BVHTree.FromPolygons([tuple(p) for p in bg_pts], bg_tris)
    fp, ft, _ = ev_mesh(fur)
    fnorm = [(fur_mw.to_3x3().inverted().transposed() @ v.normal).normalized() for v in fur_me.vertices]
    flabel = []
    for ids in ft:
        c = sum((fp[j] for j in ids), Vector()) / len(ids)
        n = Vector((0, 0, 0))
        for j in ids:
            n += fnorm[j]
        n.normalize()
        loc, nor, idx, dist = bbvh.find_nearest(c, 2.0)
        v = c - loc
        if v.length < 1e-6:
            v = n
        flabel.append(1 if n.dot(v.normalized()) > 0 else 0)

    shr = fur.copy()
    shr.data = fur.data.copy()
    shr.name = "FURPIPE_UV_SHRUNK"
    shr.data.name = "FURPIPE_UV_SHRUNK_MESH"
    bpy.context.scene.collection.objects.link(shr)
    for m in list(shr.modifiers):
        shr.modifiers.remove(m)
    mod = shr.modifiers.new("Shrink", "SHRINKWRAP")
    mod.target = garment
    mod.wrap_method = "NEAREST_SURFACEPOINT"
    mod.offset = 0.0
    deselect_all()
    bpy.context.view_layer.objects.active = shr
    shr.select_set(True)
    bpy.ops.object.modifier_apply(modifier=mod.name)
    sp, st, _ = ev_mesh(shr)

    iw, ih = base_img.size
    px = np.array(base_img.pixels[:], dtype=np.float32).reshape(ih, iw, 4)[:, :, :3]
    fur_lum, fur_sat = [], []
    for p in fur_me.polygons:
        u = UVF[list(p.loop_indices)].mean(axis=0)
        c = px[min(int(u[1] * (ih - 1)), ih - 1), min(int(u[0] * (iw - 1)), iw - 1)]
        lum = float(c @ np.array([0.2126, 0.7152, 0.0722]))
        fur_lum.append(lum)
        fur_sat.append(float(c.max() - c.min()))
    is_fur = (np.array(fur_lum) > 0.42) & (np.array(fur_sat) < 0.35)
    body_src = [fi for fi in range(len(st)) if not is_fur[fi]]

    edge_faces = {}
    from collections import defaultdict
    edge_faces = defaultdict(list)
    for p in fur_me.polygons:
        ls = list(p.loop_indices)
        for k in range(len(ls)):
            a = fur_me.loops[ls[k]].vertex_index
            b = fur_me.loops[ls[(k + 1) % len(ls)]].vertex_index
            edge_faces[(min(a, b), max(a, b))].append((p.index, ls[k], ls[(k + 1) % len(ls)]))
    parent = list(range(len(fur_me.polygons)))

    def findp(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a

    def uveq(la, lb, tol=1e-6):
        return abs(UVF[la][0] - UVF[lb][0]) < tol and abs(UVF[la][1] - UVF[lb][1]) < tol

    for fl in edge_faces.values():
        if len(fl) != 2:
            continue
        (fa, la0, la1), (fb, lb0, lb1) = fl
        va = fur_me.loops[la0].vertex_index
        ok = (uveq(la0, lb0) and uveq(la1, lb1)) if fur_me.loops[lb0].vertex_index == va else \
            (uveq(la0, lb1) and uveq(la1, lb0))
        if ok:
            ra, rb = findp(fa), findp(fb)
            if ra != rb:
                parent[ra] = rb
    face_island = [findp(i) for i in range(len(fur_me.polygons))]
    island_ids = sorted(set(face_island))
    island_remap = {v: i for i, v in enumerate(island_ids)}

    kill = [i for i in range(len(st)) if is_fur[i] or not flabel[i]]
    bm = bmesh.new()
    bm.from_mesh(shr.data)
    bm.faces.ensure_lookup_table()
    bmesh.ops.delete(bm, geom=[bm.faces[i] for i in kill], context="FACES")
    loose = [v for v in bm.verts if not v.link_faces]
    bmesh.ops.delete(bm, geom=loose, context="VERTS")
    bm.to_mesh(shr.data)
    bm.free()
    shr.data.update()
    shr.data.uv_layers[0].name = "FurUV"

    tmp = garment.copy()
    tmp.data = garment.data.copy()
    tmp.name = "FURPIPE_UV_DT_TMP"
    bpy.context.scene.collection.objects.link(tmp)
    tmp.data.uv_layers.new(name="FurUV").active = True
    dt = tmp.modifiers.new("UV_TRANSFER", "DATA_TRANSFER")
    dt.object = shr
    dt.use_loop_data = True
    dt.data_types_loops = {"UV"}
    dt.loop_mapping = "POLYINTERP_NEAREST"
    dt.layers_uv_select_src = "FurUV"
    dt.layers_uv_select_dst = "FurUV"
    dt.mix_mode = "REPLACE"
    dt.mix_factor = 1.0
    deselect_all()
    tmp.select_set(True)
    bpy.context.view_layer.objects.active = tmp
    bpy.ops.object.modifier_apply(modifier=dt.name)
    tmp_uv = tmp.data.uv_layers.get("FurUV")
    if tmp_uv is None:
        raise SystemExit("FURPIPE: FurUV lost after Data Transfer")
    dt_uvs = [(d.uv[0], d.uv[1]) for d in tmp_uv.data]
    if len(dt_uvs) != len(garment.data.loops):
        raise SystemExit("FURPIPE: FurUV loop count mismatch")
    bpy.data.objects.remove(tmp, do_unlink=True)
    uvl = garment.data.uv_layers.get("FurUV")
    if uvl is None:
        uvl = garment.data.uv_layers.new(name="FurUV")
    uvl.active = True
    for i, (u, v) in enumerate(dt_uvs):
        uvl.data[i].uv = (u, v)
    report["fur_uv"] = {"loops": len(dt_uvs), "fur_faces_removed": len(kill),
                        "body_source_faces": len(body_src), "uv_layers": [l.name for l in garment.data.uv_layers]}
    bpy.data.objects.remove(fur, do_unlink=True)
    bpy.data.objects.remove(shr, do_unlink=True)
    bpy.context.view_layer.update()
    log(race, "FurUV transferred", len(dt_uvs), "loops")
    return garment
