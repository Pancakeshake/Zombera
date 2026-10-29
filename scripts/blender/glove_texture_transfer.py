"""GLOVESWAP: a cell as a byte copy of its donor's fitted glove + its kit baked onto the borrowed UVs.
Colour roles use the Cycles selected-to-active EMIT bake and the stage-2b hit-mask/nearest-colour fill
that `bake_hat_atlas.py` proved. NORMAL is not a Cycles bake: measured, a tangent NORMAL bake lands at
B~0.17-0.19 at every cage because the ray reaches the source back side and Cycles bakes the geometric
normal (unlinking the source normal map changed it by 0.0008). So the normal is transferred explicitly
per texel: nearest source surface point -> source normal map -> source tangent basis -> world -> target
tangent basis. No ray, so B~1.0 on flat areas. The retired object is removed from the bake's own
blend after the bake, and `--retire-blend` drops it from the pre-body-shell `fitted.blend` too (a
delivered blend must never carry a retired cell under the live name); the clone's
mesh/position/weight SHA1s are asserted equal to the donor's.
"""
import argparse
import hashlib
import json
import os
import sys
import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree
REPO = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
sys.path.insert(0, os.path.join(REPO, "scripts", "blender"))
sys.path.insert(0, os.path.join(REPO, "scripts", "complete-asset"))
import bake_hat_atlas as bha  # noqa: E402  (the proven bake/fill rule)
import bind_authored_atlas as baa  # noqa: E402  (PNG, UV raster, image load)
ROLES = ("basecolor", "roughness", "metallic")
ALL_ROLES = ("basecolor", "normal") + ROLES
RES = {"basecolor": 2048, "normal": 1024, "roughness": 1024, "metallic": 1024}
COLORSPACE = {"basecolor": "sRGB", "normal": "Non-Color", "roughness": "Non-Color", "metallic": "Non-Color"}
RAY_CANDIDATES = ((0.006, 0.02), (0.02, 0.05), (0.04, 0.10))
MISS_ACCEPT = 0.02
# Local units are armature centimetres (object scale 0.01). 6 cm = 60 mm: the measured source->donor
# surface distance peaks at 27.6 mm, so every covered texel finds its correspondence well inside this.
NORMAL_MAX_DIST = 6.0
def log(msg):
    print("GLOVE_TRANSFER|%s" % msg, flush=True)
def parse_args():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    ap = argparse.ArgumentParser(prog="glove_texture_transfer")
    ap.add_argument("--out", required=True)
    ap.add_argument("--textures", required=True)
    ap.add_argument("--report", required=True)
    ap.add_argument("--cells", required=True)
    ap.add_argument("--retire-blend", default="",
                    help="the pre-body-shell deliverable (`fitted.blend`); the retired object is "
                         "dropped from it too, so no delivered blend carries a retired cell under "
                         "the live name")
    opts = ap.parse_args(argv)
    with open(opts.cells, encoding="utf-8-sig") as fh:
        opts.cells = json.load(fh)
    if not opts.cells:
        raise SystemExit("no cells in %s" % opts.cells)
    return opts
# --------------------------------------------------------------------------------------------- SHA1
def sha_pos(obj):
    d = hashlib.sha1()
    for v in obj.data.vertices:
        d.update(("%.9f %.9f %.9f\n" % tuple(v.co)).encode("ascii"))
    return d.hexdigest()
def sha_weights(obj):
    d = hashlib.sha1()
    for v in obj.data.vertices:
        pairs = sorted((obj.vertex_groups[g.group].name, g.weight) for g in v.groups if g.weight > 0.0)
        d.update((" ".join("%s:%.9f" % (n, w) for n, w in pairs) + "\n").encode("ascii"))
    return d.hexdigest()
def sha_mesh(obj):
    """Positions + weights + polygon winding: the prototype's identity contract."""
    d = hashlib.sha1()
    for v in obj.data.vertices:
        d.update(("%.9f %.9f %.9f" % tuple(v.co)).encode("ascii"))
        for g in v.groups:
            if g.weight > 0.0:
                d.update(("|%s:%.9f" % (obj.vertex_groups[g.group].name, g.weight)).encode("ascii"))
        d.update(b"\n")
    for p in obj.data.polygons:
        d.update(("P %s\n" % " ".join(str(i) for i in p.vertices)).encode("ascii"))
    return d.hexdigest()
# ------------------------------------------------------------------------------------------- geometry
def tri_arrays(obj, uv_name="UVMap"):
    """Triangles with per-corner position, UV and smooth vertex normal, in object-local space."""
    me = obj.data
    layer = me.uv_layers.get(uv_name) or me.uv_layers.active
    if layer is None:
        raise SystemExit("%r has no UV layer" % obj.name)
    pos = np.array([[v.co.x, v.co.y, v.co.z] for v in me.vertices], dtype=np.float64)
    vn = np.array([[v.normal.x, v.normal.y, v.normal.z] for v in me.vertices], dtype=np.float64)
    polys, uvs = [], []
    for poly in me.polygons:
        idx = list(poly.vertices)
        loops = list(poly.loop_indices)
        for k in range(1, len(idx) - 1):
            polys.append((idx[0], idx[k], idx[k + 1]))
            uvs.append([[layer.data[loops[0]].uv[0], layer.data[loops[0]].uv[1]],
                        [layer.data[loops[k]].uv[0], layer.data[loops[k]].uv[1]],
                        [layer.data[loops[k + 1]].uv[0], layer.data[loops[k + 1]].uv[1]]])
    tri = np.asarray(polys, dtype=np.int64)
    uv = np.asarray(uvs, dtype=np.float64)
    p = pos[tri]
    n = vn[tri]
    e1, e2 = p[:, 1] - p[:, 0], p[:, 2] - p[:, 0]
    duv1, duv2 = uv[:, 1] - uv[:, 0], uv[:, 2] - uv[:, 0]
    det = duv1[:, 0] * duv2[:, 1] - duv2[:, 0] * duv1[:, 1]
    safe = np.where(np.abs(det) < 1e-12, 1e-12, det)
    t_raw = (e1 * duv2[:, 1:2] - e2 * duv1[:, 1:2]) / safe[:, None]
    bt_raw = (e2 * duv1[:, 0:1] - e1 * duv2[:, 0:1]) / safe[:, None]
    face_n = np.cross(e1, e2)
    face_n /= np.linalg.norm(face_n, axis=1)[:, None]
    handed = np.sign(np.einsum("ij,ij->i", np.cross(face_n, t_raw), bt_raw))
    handed[handed == 0] = 1.0
    return {"pos": pos, "tri": tri, "uv": uv, "vn": vn, "face_n": face_n,
            "tangent": t_raw, "handed": handed, "layer": layer.name}
def ortho_basis(n, t_raw, handed):
    """Per-row orthonormal (N, T, B) with B's side taken from the UV winding."""
    n = n / np.maximum(np.linalg.norm(n, axis=1), 1e-12)[:, None]
    t = t_raw - n * np.einsum("ij,ij->i", t_raw, n)[:, None]
    t /= np.maximum(np.linalg.norm(t, axis=1), 1e-12)[:, None]
    b = np.cross(n, t) * handed[:, None]
    return n, t, b
def raster_bary(tri_uv, res):
    """Per-texel (triangle index, barycentric a/b/c) for a UV triangle soup, top-down rows."""
    tri_id = np.full((res, res), -1, dtype=np.int64)
    bary = np.zeros((res, res, 3), dtype=np.float32)
    xs = np.arange(res, dtype=np.float64) + 0.5
    ys = np.arange(res, dtype=np.float64) + 0.5
    uvp = tri_uv * res
    for i in range(len(uvp)):
        a, b, c = uvp[i]
        x0 = max(0, int(np.floor(min(a[0], b[0], c[0]))))
        x1 = min(res - 1, int(np.ceil(max(a[0], b[0], c[0]))))
        y0 = max(0, int(np.floor(min(a[1], b[1], c[1]))))
        y1 = min(res - 1, int(np.ceil(max(a[1], b[1], c[1]))))
        if x1 < x0 or y1 < y0:
            continue
        X = xs[x0:x1 + 1][None, :]
        Y = ys[y0:y1 + 1][:, None]
        den = (b[1] - c[1]) * (a[0] - c[0]) + (c[0] - b[0]) * (a[1] - c[1])
        if abs(den) < 1e-12:
            continue
        wa = ((b[1] - c[1]) * (X - c[0]) + (c[0] - b[0]) * (Y - c[1])) / den
        wb = ((c[1] - a[1]) * (X - c[0]) + (a[0] - c[0]) * (Y - c[1])) / den
        wc = 1.0 - wa - wb
        inside = (wa >= -1e-9) & (wb >= -1e-9) & (wc >= -1e-9)
        if not inside.any():
            continue
        yy, xx = np.nonzero(inside)
        tri_id[y0 + yy, x0 + xx] = i
        bary[y0 + yy, x0 + xx, 0] = wa[yy, xx]
        bary[y0 + yy, x0 + xx, 1] = wb[yy, xx]
        bary[y0 + yy, x0 + xx, 2] = wc[yy, xx]
    return tri_id, bary
def cover_mask(obj, res):
    tris, _ = baa.uv_triangles(obj, res)
    return baa.raster(tris, res)
def sample_bilinear(img, uv):
    """Sample an HxWxC float image at UV (0..1, Blender's v-up) with clamping."""
    h, w = img.shape[:2]
    x = np.clip(uv[:, 0], 0.0, 1.0) * (w - 1)
    y = np.clip(1.0 - uv[:, 1], 0.0, 1.0) * (h - 1)
    x0 = np.floor(x).astype(np.int64)
    y0 = np.floor(y).astype(np.int64)
    x1 = np.minimum(x0 + 1, w - 1)
    y1 = np.minimum(y0 + 1, h - 1)
    fx, fy = x - x0, y - y0
    top = img[y0, x0] * (1 - fx)[:, None] + img[y0, x1] * fx[:, None]
    bot = img[y1, x0] * (1 - fx)[:, None] + img[y1, x1] * fx[:, None]
    return top * (1 - fy)[:, None] + bot * fy[:, None]
def normal_transfer(target, source, src_normal, res):
    """Explicit tangent-space normal transfer: nearest source point per covered target texel."""
    tgt = tri_arrays(target)
    src = tri_arrays(source)
    tri_id, bary = raster_bary(tgt["uv"], res)
    cov = tri_id >= 0
    rows = tri_id[cov]
    w = bary[cov].astype(np.float64)
    t_pos = np.einsum("nk,nkc->nc", w, tgt["pos"][tgt["tri"]][rows])
    t_n = np.einsum("nk,nkc->nc", w, tgt["vn"][tgt["tri"]][rows])
    t_n, t_t, t_b = ortho_basis(t_n, tgt["tangent"][rows], tgt["handed"][rows])
    bvh = BVHTree.FromPolygons([Vector(v) for v in src["pos"]],
                               [tuple(int(i) for i in tri) for tri in src["tri"]],
                               all_triangles=True)
    s_polys = src["tri"]
    src_uv, dist, hit_tri = [], [], []
    for p in t_pos:
        loc, _nrm, hidx, d = bvh.find_nearest(Vector(p))
        if loc is None:
            hidx, d = 0, 1e9
            loc = Vector(src["pos"][s_polys[0][0]])
        src_uv.append(loc)
        hit_tri.append(int(hidx))
        dist.append(d)
    dist = np.asarray(dist, dtype=np.float64)
    hit = dist <= NORMAL_MAX_DIST
    # barycentrics of the nearest point inside its source triangle
    locs = np.array([[q.x, q.y, q.z] for q in src_uv], dtype=np.float64)
    idx = np.asarray(hit_tri, dtype=np.int64)
    tri_p = src["pos"][s_polys[idx]]
    v0 = tri_p[:, 1] - tri_p[:, 0]
    v1 = tri_p[:, 2] - tri_p[:, 0]
    v2 = locs - tri_p[:, 0]
    d00 = np.einsum("ij,ij->i", v0, v0)
    d01 = np.einsum("ij,ij->i", v0, v1)
    d11 = np.einsum("ij,ij->i", v1, v1)
    d20 = np.einsum("ij,ij->i", v2, v0)
    d21 = np.einsum("ij,ij->i", v2, v1)
    den = np.maximum(d00 * d11 - d01 * d01, 1e-18)
    bw = np.stack([(d11 * d20 - d01 * d21) / den, (d00 * d21 - d01 * d20) / den], axis=1)
    sw = np.clip(np.concatenate([1.0 - bw.sum(1, keepdims=True), bw], axis=1), 0.0, 1.0)
    s_uv = np.einsum("nk,nkc->nc", sw, src["uv"][idx])
    s_geo_n = np.einsum("nk,nkc->nc", sw, src["vn"][s_polys[idx]])
    s_n, s_t, s_b = ortho_basis(s_geo_n, src["tangent"][idx], src["handed"][idx])
    n_s = sample_bilinear(src_normal, s_uv) * 2.0 - 1.0
    n_world = s_t * n_s[:, 0:1] + s_b * n_s[:, 1:2] + s_n * n_s[:, 2:3]
    lw = np.linalg.norm(n_world, axis=1)
    n_world /= np.maximum(lw, 1e-12)[:, None]
    n_t = np.stack([np.einsum("ij,ij->i", n_world, t_t),
                    np.einsum("ij,ij->i", n_world, t_b),
                    np.einsum("ij,ij->i", n_world, t_n)], axis=1)
    n_t /= np.maximum(np.linalg.norm(n_t, axis=1), 1e-12)[:, None]
    out = np.zeros((res, res, 3), dtype=np.float32)
    out[..., 0][cov] = np.clip(n_t[:, 0] * 0.5 + 0.5, 0.0, 1.0)
    out[..., 1][cov] = np.clip(n_t[:, 1] * 0.5 + 0.5, 0.0, 1.0)
    out[..., 2][cov] = np.clip(n_t[:, 2] * 0.5 + 0.5, 0.0, 1.0)
    hit_grid = np.zeros(cov.shape, dtype=bool)
    hit_grid[cov] = hit
    return out, cov, hit_grid, dist
# -------------------------------------------------------------------------------------------- baking
def bake_emit(target, source, cage, ray, res, role=None, image=None, mask=False):
    """One selected-to-active EMIT bake at `res`: a colour role, or (mask=True) the white-on-black hit mask."""
    label = "HIT" if mask else role
    img = bpy.data.images.new("GLOVE_BAKE_%s_%s" % (target.name, label), res, res,
                              alpha=False, float_buffer=False)
    img.colorspace_settings.name = "Non-Color" if mask else COLORSPACE[role]
    img.generated_color = (0.0, 0.0, 0.0, 1.0)
    mat = bha.make_target_material("GLOVE_TARGET_%s_%s" % (target.name, label), img)
    old_t = target.material_slots[0].material
    old_s = source.material_slots[0].material
    target.material_slots[0].material = mat
    source.material_slots[0].material = (
        bha.make_white_material("GLOVE_HIT_SRC_%s" % target.name) if mask
        else bha.make_emission_material("GLOVE_SRC_%s_%s" % (target.name, role), image))
    bha.select_bake_pair(target, source)
    bha.bake_settings(cage, ray)
    bpy.ops.object.bake(type="EMIT")
    arr = np.array(img.pixels[:], dtype=np.float32).reshape(res, res, 4)[::-1]
    target.material_slots[0].material = old_t
    source.material_slots[0].material = old_s
    bpy.data.images.remove(img)
    bpy.context.view_layer.update()
    return (arr[..., 0] > 0.5) if mask else arr[..., :3]
def pad_role(path, role, res, coverage, hit):
    """Stage-2b fill at `res` (bake_hat_atlas.pad_image hardcodes 2048)."""
    arr = baa.load_u8_bytes(open(path, "rb").read(), os.path.basename(path))
    if arr.shape[:2] != (res, res):
        raise SystemExit("baked %r is %s, want %s" % (path, arr.shape[:2], (res, res)))
    black = (arr[:, :, :3] < 8).all(axis=2)
    valid = coverage & hit
    if role in ("basecolor", "roughness"):
        valid = np.asarray(bha.fill_sources(coverage.ravel(), hit.ravel(), black.ravel()),
                           dtype=bool).reshape(coverage.shape)
    if not valid.any():
        raise SystemExit("%r has no valid fill source texel" % path)
    out, filled, unreachable = bha.jump_flood_fill(arr, valid)
    baa.write_png(path, out[..., :3])
    after = int(((out[..., :3] < 8).all(axis=2) & coverage).sum())
    return {"padded": "nearest-colour", "filled": filled, "unreachable": unreachable,
            "fill_sources": int(valid.sum()), "miss_inside_coverage": int((coverage & ~hit).sum()),
            "black_samples_filled": int((coverage & hit & black).sum()),
            "black_inside_coverage_after": after}
def write_normal(path, arr, coverage, hit):
    uint = np.zeros(arr.shape, np.uint8)
    uint[..., 0] = np.clip(np.rint(arr[..., 0] * 255.0), 0, 255)
    uint[..., 1] = np.clip(np.rint(arr[..., 1] * 255.0), 0, 255)
    uint[..., 2] = np.clip(np.rint(arr[..., 2] * 255.0), 0, 255)
    if (~hit & coverage).any():
        # A no-hit texel has no correspondence: take a neighbouring hit, never a flat normal.
        out, filled, unreachable = bha.jump_flood_fill(uint, coverage & hit)
        uint = out
    else:
        filled, unreachable = 0, 0
    baa.write_png(path, uint)
    return {"padded": "nearest-normal" if filled else "none", "filled": int(filled),
            "unreachable": int(unreachable), "fill_sources": int((coverage & hit).sum()),
            "miss_inside_coverage": int((coverage & ~hit).sum()),
            "black_inside_coverage_after": int(((uint < 8).all(axis=2) & coverage).sum())}
def make_material(obj, images):
    mat = bpy.data.materials.new("%s_glove_transfer" % obj.name)
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    out.name = "OUT"
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.name = "BSDF"
    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
    nodes = {}
    for role in ALL_ROLES:
        tex = nt.nodes.new("ShaderNodeTexImage")
        tex.name = "TEX_%s" % role
        tex.label = role
        tex.image = images[role]
        nodes[role] = tex
    nt.links.new(nodes["basecolor"].outputs["Color"], bsdf.inputs["Base Color"])
    nt.links.new(nodes["roughness"].outputs["Color"], bsdf.inputs["Roughness"])
    nt.links.new(nodes["metallic"].outputs["Color"], bsdf.inputs["Metallic"])
    # GLOVESWAP3: the explicit normal transfer is NOT wired. Measured: 4.9 % of nearest-source texels
    # are back-facing (the retired Swat glove is a lined shell; median hit 1.35 mm) so the source
    # tangent basis is not a valid target tangent space - the baked "normal" rendered as mirror
    # shards. Prototype A (normal unlinked) is the proven matte look; the atlas stays as evidence.
    return mat
# ---------------------------------------------------------------------------------------------- main
def clone_donor(donor, name):
    obj = donor.copy()
    obj.data = donor.data.copy()
    for coll in donor.users_collection:
        coll.objects.link(obj)
    obj.name = name
    obj.data.name = name
    obj.hide_viewport = False
    obj.hide_set(False)
    return obj
def drop_object(obj):
    mesh = obj.data
    bpy.data.objects.remove(obj, do_unlink=True)
    if mesh is not None and mesh.users == 0:
        bpy.data.meshes.remove(mesh)
def snapshot_visibility():
    """The saved deliverable view, so un-hiding for the bake can be undone before saving."""
    lcs = []
    def walk(lc):
        lcs.append((lc, lc.exclude, lc.hide_viewport, lc.collection.hide_viewport))
        for child in lc.children:
            walk(child)
    walk(bpy.context.view_layer.layer_collection)
    return lcs, [(ob, ob.hide_viewport, ob.hide_select) for ob in bpy.data.objects], \
        {ob.name: ob.hide_get() for ob in bpy.context.view_layer.objects}
def restore_visibility(snap):
    lcs, objs, hidden = snap
    for lc, exclude, hide_viewport, collection_hidden in lcs:
        lc.exclude, lc.hide_viewport = exclude, hide_viewport
        lc.collection.hide_viewport = collection_hidden
    for ob, hide_viewport, hide_select in objs:
        try:
            live = bpy.data.objects.get(ob.name)
        except ReferenceError:  # the retired object was removed after the snapshot
            continue
        if live is not None:
            live.hide_viewport, live.hide_select = hide_viewport, hide_select
    for name, value in hidden.items():
        ob = bpy.data.objects.get(name)
        if ob is not None:
            try:
                ob.hide_set(value)
            except Exception:  # noqa: BLE001 - an excluded collection cannot set hide_set
                pass
def all_visible():
    """Un-exclude every collection: a selected-to-active bake needs both objects in the view layer."""
    def unexclude(lc):
        lc.exclude = lc.hide_viewport = lc.collection.hide_viewport = False
        for child in lc.children:
            unexclude(child)
    unexclude(bpy.context.view_layer.layer_collection)
    for ob in bpy.data.objects:
        ob.hide_viewport = ob.hide_select = False
        try:
            ob.hide_set(False)
        except Exception:  # noqa: BLE001
            pass
    bpy.context.view_layer.update()
def process(cell, opts):
    name, tag = cell["object"], cell["tag"]
    donor = bpy.data.objects.get(cell["donor"])
    old = bpy.data.objects.get(cell["source"])
    if donor is None or old is None:
        raise SystemExit("missing donor/source for %s: %r / %r" % (name, cell["donor"], cell["source"]))
    if old is donor:
        raise SystemExit("%s: donor and retired object are the same" % name)
    donor_sha = sha_mesh(donor)
    donor_pos, donor_w = sha_pos(donor), sha_weights(donor)
    donor_groups = [vg.name for vg in donor.vertex_groups]
    donor_mw = [round(v, 9) for row in donor.matrix_world for v in row]
    maps = {}
    for slot in old.material_slots:
        mat = slot.material
        if mat is None or not mat.use_nodes:
            continue
        for node in mat.node_tree.nodes:
            if node.type == "TEX_IMAGE" and node.image is not None:
                role = baa.role_of(node.image.name + " " + node.name + " " + node.label)
                if role and role not in maps:
                    maps[role] = node.image
    missing = [r for r in ALL_ROLES if r not in maps]
    if missing:
        raise SystemExit("%s retired object has no map(s): %s" % (name, missing))
    src_normal = baa.load_u8_bytes(baa.read_bytes(maps["normal"]),
                                   maps["normal"].name).astype(np.float64) / 255.0
    clone = clone_donor(donor, name + "__new")
    bpy.context.view_layer.update()
    log("%s clone of %s: %d verts, %d groups" % (name, donor.name,
                                                 len(clone.data.vertices), len(clone.vertex_groups)))
    cov = {r: cover_mask(clone, RES[r]) for r in ALL_ROLES}
    attempts, hits = [], {}
    for cage, ray in RAY_CANDIDATES:
        h = bake_emit(clone, old, cage, ray, RES["basecolor"], mask=True)
        miss = bha.miss_mask(cov["basecolor"], h)
        attempts.append({"cage_m": round(cage, 6), "max_ray_m": round(ray, 6),
                         "coverage_texels": int(cov["basecolor"].sum()),
                         "miss_inside_coverage": int(miss.sum())})
        hits[RES["basecolor"]] = h
        pick = bha.choose_bake_ray(attempts, MISS_ACCEPT)
        chosen = attempts[pick]
        if chosen["miss_pct"] <= 100.0 * MISS_ACCEPT:
            break
    cage, ray = chosen["cage_m"], chosen["max_ray_m"]
    log("%s bake ray cage=%.4f m max_ray=%.4f m miss_inside=%d (%.4f %%)"
        % (name, cage, ray, chosen["miss_inside_coverage"], chosen["miss_pct"]))
    os.makedirs(opts.textures, exist_ok=True)
    records = {}
    for role in ROLES:
        res = RES[role]
        hit = (hits[res] if res in hits
               else bake_emit(clone, old, cage, ray, res, mask=True))
        arr = bake_emit(clone, old, cage, ray, res, role, maps[role])
        dest = os.path.join(opts.textures, "%s_%s_%d.png" % (name, role, res))
        tmp = dest + ".raw.png"
        uint = np.zeros(arr.shape, np.uint8)
        for c in range(3):
            uint[..., c] = np.clip(np.rint(arr[..., c] * 255.0), 0, 255)
        baa.write_png(tmp, uint)
        rec = pad_role(tmp, role, res, cov[role], hit)
        os.replace(tmp, dest)
        rec.update({"out": dest, "out_sha1": baa.sha1(open(dest, "rb").read()),
                    "out_bytes": os.path.getsize(dest), "size": [res, res],
                    "source_image": maps[role].name, "res": res,
                    "covered_texels": int(cov[role].sum())})
        if role in ("basecolor", "roughness") and rec["black_inside_coverage_after"]:
            raise SystemExit("%s %s: %d black texels inside coverage"
                             % (name, role, rec["black_inside_coverage_after"]))
        records[role] = rec
        log("%s %s %d: coverage=%d miss=%d filled=%d black_after=%d"
            % (name, role, res, rec["covered_texels"], rec["miss_inside_coverage"],
               rec.get("filled", 0), rec["black_inside_coverage_after"]))
    nres = RES["normal"]
    nmap, ncov, nhit, ndist = normal_transfer(clone, old, src_normal, nres)
    ndest = os.path.join(opts.textures, "%s_normal_%d.png" % (name, nres))
    nrec = write_normal(ndest, nmap, ncov, nhit)
    inside = nmap[ncov & nhit]
    nrec.update({"out": ndest, "out_sha1": baa.sha1(open(ndest, "rb").read()),
                 "out_bytes": os.path.getsize(ndest), "size": [nres, nres], "res": nres,
                 "source_image": maps["normal"].name,
                 "covered_texels": int(ncov.sum()),
                 "transfer": "nearest-surface + source tangent basis -> target tangent basis",
                 "blue_mean": round(float(inside[:, 2].mean()), 6),
                 "blue_p05": round(float(np.percentile(inside[:, 2], 5)), 6),
                 "blue_median": round(float(np.median(inside[:, 2])), 6),
                 "frac_blue_ge_0_9": round(float((inside[:, 2] >= 0.9).mean()), 6),
                 "distance_mm": {"median": round(float(np.median(ndist)) * 10.0, 4),
                                 "p95": round(float(np.percentile(ndist, 95)) * 10.0, 4),
                                 "max": round(float(ndist.max()) * 10.0, 4)}})
    records["normal"] = nrec
    images = {r: baa.load_image(records[r]["out"], "%s_%s_%d" % (name, r, RES[r]),
                                COLORSPACE[r]) for r in ALL_ROLES}
    mat = make_material(clone, images)
    clone.material_slots[0].material = mat
    drop_object(old)
    clone.name = name
    clone.data.name = name
    bpy.context.view_layer.update()
    row = {"object": name, "tag": tag, "donor": cell["donor"], "retired": cell["source"],
           "donor_mesh_sha1": donor_sha, "donor_pos_sha1": donor_pos,
           "donor_weight_sha1": donor_w, "donor_groups": len(donor_groups),
           "donor_parent": donor.parent.name if donor.parent else None,
           "donor_matrix_world": donor_mw,
           "mesh_sha1": sha_mesh(clone), "pos_sha1": sha_pos(clone),
           "weight_sha1": sha_weights(clone), "vertices": len(clone.data.vertices),
           "polys": len(clone.data.polygons), "groups": len(clone.vertex_groups),
           "parent": clone.parent.name if clone.parent else None,
           "matrix_world": [round(v, 9) for row2 in clone.matrix_world for v in row2],
           "material": mat.name, "uv_layers": [uv.name for uv in clone.data.uv_layers],
           "identities": {"mesh": sha_mesh(clone) == donor_sha,
                          "positions": sha_pos(clone) == donor_pos,
                          "weights": sha_weights(clone) == donor_w},
           "bake_ray": {"candidates": attempts, "chosen": chosen, "cage_m": cage, "max_ray_m": ray},
           "roles": records}
    if not all(row["identities"].values()):
        raise SystemExit("%s is not byte-identical to its donor" % name)
    log("%s DONE mesh=%s pos=%s weights=%s normal_B=%.4f" %
        (name, row["mesh_sha1"][:12], row["pos_sha1"][:12], row["weight_sha1"][:12],
         nrec["blue_mean"]))
    return row
def retire_from_blend(path, cells):
    """Drop the retired cell objects from the OTHER deliverable (`fitted.blend`).

    The bake runs on the body-shell copy, so `drop_object(old)` only cleans that file. The fit
    step's own `fitted.blend` keeps the retired `Swat_Gloves_M/F` objects under the LIVE name, and
    a record/reader that resolves the wrong blend then fingerprints the retired mesh. Opening the
    file here and dropping the objects makes the invariant hold for both delivered blends.
    Returns (dropped, absent) names; absent is idempotent (a re-run finds nothing to drop).
    """
    names = [cell["source"] for cell in cells]
    dropped, absent = [], []
    if not path or not os.path.isfile(path):
        return dropped, absent
    if os.path.abspath(path) == os.path.abspath(bpy.data.filepath):
        return dropped, absent
    bpy.ops.wm.open_mainfile(filepath=path, load_ui=False)
    for name in names:
        obj = bpy.data.objects.get(name)
        if obj is None:
            absent.append(name)
            continue
        drop_object(obj)
        dropped.append(name)
    if dropped:
        bpy.context.preferences.filepaths.save_version = 0
        bpy.ops.wm.save_as_mainfile(filepath=path)
    return dropped, absent
def main():
    opts = parse_args()
    bpy.ops.wm.open_mainfile(filepath=opts.out, load_ui=False)
    snap = snapshot_visibility()
    all_visible()
    rows = [process(cell, opts) for cell in opts.cells]
    restore_visibility(snap)
    bpy.context.preferences.filepaths.save_version = 0
    bpy.ops.wm.save_as_mainfile(filepath=opts.out)
    retired_dropped, retired_absent = retire_from_blend(opts.retire_blend, opts.cells)
    if opts.retire_blend:
        print("GLOVE_TRANSFER_RETIRED|%s|dropped=%d|absent=%d"
              % (opts.retire_blend, len(retired_dropped), len(retired_absent)), flush=True)
    with open(opts.report, "w", encoding="utf-8") as fh:
        json.dump({"blend": opts.out, "textures": opts.textures, "cells": rows,
                   "retired_blend": opts.retire_blend or "",
                   "retired_dropped": retired_dropped, "retired_absent": retired_absent},
                  fh, indent=1, sort_keys=True)
    print("GLOVE_TRANSFER_SAVED|%s|%d" % (opts.out, len(rows)), flush=True)
if __name__ == "__main__":
    main()
