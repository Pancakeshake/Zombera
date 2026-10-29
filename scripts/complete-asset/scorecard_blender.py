"""Blender-side measurement for scorecard.py.  NOT importable without bpy.

Every metric is measured in WORLD space on the EVALUATED mesh in the REST pose
(`armature.data.pose_position = 'REST'`), so a posed viewer measures the same shape as a build.

The metric definitions are copied from the read-only tools that established them:
  * inside-out / mean body-normal dot, curvature roughness, self-intersections,
    triangle strain vs the pre-fit source, new-crease %, anisotropy
        -> artifacts/crumple/tools/measure.py  (+ make_scores.py for the weights)
  * sleeve length, cuff-to-wrist, hem level, shoulder coverage, arm-station coverage
        -> artifacts/fit-stages/tools/measure_extra.py and
           artifacts/jacketdrape4/tools/render_compare3.py
  * weight sums
        -> scripts/blender/ProbeGarmentWeights.py
No module under artifacts/ is imported; the geometry data those tools catalogued is reused as data
(see load_sources()).

Written 2026-10-26.  Read-only: no file is saved.
"""
import json
import math
import os

import bpy
import numpy as np
from mathutils import Matrix, Quaternion, Vector
from mathutils.bvhtree import BVHTree
from mathutils.kdtree import KDTree

ROOT = r"A:\Zombera"
TOOLS = os.path.join(ROOT, "artifacts", "crumple", "tools")
RECORDS = os.path.join(ROOT, "scripts", "complete-asset", "garment_records.json")
CREASE_NEW = 60.0
CREASE_OLD = 30.0
COMPRESS = 0.70

# UMA's base-recipe slots, dumped from Unity in slot space.  The frame from slot space to this blend is
# solved per race by the exporter's own solve (ExportShirtShellToBody.solve_frame); see
# build_slot_frames() below.  Only the three slots Unity actually hides for a wardrobe slot are used.
SLOT_JSON = {"M": os.path.join(ROOT, "master-shirt-export", "uma-body.json"),
             "F": os.path.join(ROOT, "master-shirt-export", "uma-body-female.json")}
SLOT_BY_HIDE = {"Hands": ("MaleHands", "FemaleHands"),
                "Feet": ("MaleFeet", "FemaleFeet"),
                "Legs": ("MaleLegs", "FemaleLegs")}
HIDE_STANDOFF_M = 0.015       # "within 15 mm outside, or inside the garment" (brief)
SEAM_BAND_M = 0.020           # hidden-slot vertices this close to a visible slot form the seam band
SEAM_SEARCH_M = 0.12          # garment-opening search radius from a seam vertex


# ------------------------------------------------------------------------------------------------
# scene / mesh helpers
# ------------------------------------------------------------------------------------------------
def rest_pose():
    for ob in bpy.data.objects:
        if ob.type == "ARMATURE":
            try:
                ob.data.pose_position = "REST"
            except Exception:
                pass
    bpy.context.view_layer.update()


def force_visible():
    def walk(lc):
        lc.hide_viewport = False
        lc.exclude = False
        try:
            lc.collection.hide_viewport = False
        except Exception:
            pass
        for ch in lc.children:
            walk(ch)

    walk(bpy.context.view_layer.layer_collection)
    for ob in bpy.data.objects:
        ob.hide_viewport = False
        try:
            ob.hide_set(False)
        except Exception:
            pass
    bpy.context.view_layer.update()


def evaluated_mesh(ob):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = ob.evaluated_get(dg)
    me = ev.to_mesh()
    mw = ob.matrix_world
    verts = np.empty((len(me.vertices), 3), np.float64)
    for i, v in enumerate(me.vertices):
        w = mw @ v.co
        verts[i] = (w.x, w.y, w.z)
    polys = [tuple(p.vertices) for p in me.polygons]
    edges = [tuple(e.vertices) for e in me.edges]
    ev.to_mesh_clear()
    return verts, polys, edges


def bvh_of(verts, polys):
    return BVHTree.FromPolygons([Vector(v) for v in verts], polys, all_triangles=False)


def face_frames(verts, polys):
    """Face normals + centres; None for degenerate faces."""
    normals, centres = [], []
    for p in polys:
        if len(p) < 3:
            normals.append(None)
            centres.append(None)
            continue
        c = verts[list(p)]
        centre = c.mean(axis=0)
        n = np.cross(c[1] - c[0], c[2] - c[0])
        ln = np.linalg.norm(n)
        normals.append(n / ln if ln > 1e-14 else None)
        centres.append(centre)
    return normals, centres


def face_against_body(verts, polys, body_bvh):
    """inside %, mean normal dot, signed clearance per face, stand-off p95."""
    normals, centres = face_frames(verts, polys)
    inward = checked = 0
    dots = []
    signed = []
    dists = []
    for i, centre in enumerate(centres):
        n = normals[i]
        if centre is None or n is None:
            continue
        hit = body_bvh.find_nearest(Vector(centre), 1.0)
        if hit[0] is None or hit[1] is None:
            continue
        checked += 1
        dot = float(np.dot(n, hit[1]))
        dots.append(dot)
        if dot < 0.0:
            inward += 1
        s = float((centre - np.array(hit[0])).dot(np.array(hit[1])))
        signed.append(s)
        dists.append((centre - np.array(hit[0])).dot(centre - np.array(hit[0])) ** 0.5)
    inside = 100.0 * sum(1 for s in signed if s < -0.0005) / max(1, checked)
    max_depth = 1000.0 * max([-s for s in signed] + [0.0])
    depth_p95 = 1000.0 * pct([max(0.0, -s) for s in signed], 0.95)
    covered = [s for s, d in zip(signed, dists) if d <= 0.06]
    standoff = 1000.0 * pct([s for s in covered if s > 0.0], 0.95)
    return {
        "inside_pct": inside,
        "max_depth_mm": max_depth,
        "depth_p95_mm": depth_p95,
        "standoff_p95_mm": standoff,
        "inward_pct": 100.0 * inward / max(1, checked),
        "mean_dot": float(np.mean(dots)) if dots else None,
        "faces": checked,
    }


def rim_faces(edges, polys):
    """Faces within one ring of an open boundary (hems, cuffs, neck): excluded from body-through."""
    ef = edge_faces(edges, polys)
    bverts = set()
    for e, fs in ef.items():
        if len(fs) == 1:
            bverts.update(e)
    rim = set()
    for fi, p in enumerate(polys):
        if any(int(v) in bverts for v in p):
            rim.add(fi)
    band = set(rim)
    for e, fs in ef.items():
        if any(f in rim for f in fs):
            band.update(fs)
    return band


def body_vertex_normals(body_v, body_polys):
    n = np.zeros((len(body_v), 3), dtype=np.float64)
    for p in body_polys:
        if len(p) < 3:
            continue
        c = body_v[list(p)]
        fn = np.cross(c[1] - c[0], c[2] - c[0])
        for vi in p:
            n[vi] += fn
    ln = np.linalg.norm(n, axis=1)
    ln[ln < 1e-14] = 1.0
    return n / ln[:, None]


def boundary_verts(edges, polys):
    """Vertices on an open boundary loop (cuff, collar, hem, ankle opening)."""
    ef = edge_faces(edges, polys)
    out = set()
    for e, fs in ef.items():
        if len(fs) == 1:
            out.update(int(x) for x in e)
    return out


def convex_hull_bvh(verts):
    """Convex hull of the garment, as a BVH; the 'supposed to cover' volume for shoes/gloves."""
    import bmesh
    bm = bmesh.new()
    for co in verts:
        bm.verts.new(Vector(co))
    bm.verts.ensure_lookup_table()
    try:
        bmesh.ops.convex_hull(bm, input=list(bm.verts))
    except Exception:
        bm.free()
        return None
    me = bpy.data.meshes.new("SC_Hull")
    bm.to_mesh(me)
    bm.free()
    hv = np.array([v.co[:] for v in me.vertices], dtype=np.float64)
    hp = [tuple(p.vertices) for p in me.polygons]
    bpy.data.meshes.remove(me)
    if not hp:
        return None
    # bmesh does not guarantee a consistent winding; orient every hull face outward so the
    # nearest-face normal sign is a reliable inside/outside test.
    centre = hv.mean(axis=0)
    fixed = []
    for p in hp:
        if len(p) < 3:
            continue
        a, b, c = hv[p[0]], hv[p[1]], hv[p[2]]
        n = np.cross(b - a, c - a)
        fc = hv[list(p)].mean(axis=0)
        fixed.append(p if float(np.dot(n, fc - centre)) >= 0.0 else tuple(reversed(p)))
    if not fixed:
        return None
    return bvh_of(hv, fixed)


def component_volumes(verts, polys, edges):
    """Per connected piece (a pair of gloves is two pieces): hull + opening plane.

    The opening plane is the best-fit plane of that piece's open boundary loop, oriented into the
    piece.  A body vertex is only in the cover volume when it is on the garment side of that plane
    (by `plane_margin`), so a leg above a boot opening / a forearm beyond a cuff is not counted.
    """
    comps = connected_components(len(verts), edges)
    comp_of = np.full(len(verts), -1, dtype=np.int64)
    for ci, comp in enumerate(comps):
        comp_of[comp] = ci
    vols = []
    for comp in comps:
        vol = {"hull": None, "plane_n": None, "plane_c": None}
        if len(comp) >= 4:
            cset = set(int(v) for v in comp)
            sub_v = verts[comp]
            local = {int(g): i for i, g in enumerate(comp)}
            sub_polys = [tuple(local[int(v)] for v in p) for p in polys
                         if int(p[0]) in cset]
            sub_edges = [(local[int(e[0])], local[int(e[1])]) for e in edges
                         if int(e[0]) in cset and int(e[1]) in cset]
            try:
                vol["hull"] = convex_hull_bvh(sub_v)
            except Exception:
                vol["hull"] = None
            bv = boundary_verts(sub_edges, sub_polys)
            if len(bv) >= 3:
                pts = sub_v[sorted(bv)]
                c = pts.mean(axis=0)
                w, v = np.linalg.eigh(np.cov((pts - c).T))
                n = v[:, 0]
                if float((sub_v.mean(axis=0) - c).dot(n)) < 0.0:
                    n = -n
                vol["plane_n"] = n
                vol["plane_c"] = c
        vols.append(vol)
    return comps, comp_of, vols


def kept_penetration_mesh(verts, polys, edges, min_verts=50):
    """Drop tiny disconnected decoration pieces (laces, eyelets, pull tabs, 5-21 verts each).

    They are part of the rendered object but not part of the surface that is supposed to cover the
    limb, and a 19-vertex strap near the boot top would otherwise define a 'cover volume' around the
    bare calf.  The main shells of every shoe/glove in this set are 200-500 verts.
    """
    comps = connected_components(len(verts), edges)
    big = [ci for ci, comp in enumerate(comps) if len(comp) >= min_verts]
    if not big:
        big = list(range(len(comps)))
    vset = set()
    for ci in big:
        vset.update(int(v) for v in comps[ci])
    faces = [p for p in polys if all(int(v) in vset for v in p)]
    if not faces:
        return verts, list(polys), [tuple(e) for e in edges]
    used = sorted(vset)
    remap = {g: i for i, g in enumerate(used)}
    fv = verts[used]
    fp = [tuple(remap[int(v)] for v in p) for p in faces]
    fe = set()
    for p in fp:
        for k in range(len(p)):
            a, b = int(p[k]), int(p[(k + 1) % len(p)])
            fe.add((a, b) if a < b else (b, a))
    return fv, fp, sorted(fe)


def prepare_penetration(garment_verts, garment_polys, garment_edges, min_component_verts=50):
    """The garment side of `body_penetration` (hulls, rim, boundary), reused across variants."""
    gverts, gpolys, gedges = kept_penetration_mesh(garment_verts, garment_polys, garment_edges,
                                                   min_component_verts)
    gbvh = bvh_of(gverts, gpolys)
    comps, comp_of, vols = component_volumes(gverts, gpolys, gedges)
    rim = rim_faces(gedges, gpolys)
    bverts = boundary_verts(gedges, gpolys)
    bpts = gverts[sorted(bverts)] if bverts else np.zeros((0, 3), dtype=np.float64)
    face_comp = np.array([comp_of[int(p[0])] if len(p) else -1 for p in gpolys],
                         dtype=np.int64)
    return {"gbvh": gbvh, "vols": vols, "rim": rim, "bpts": bpts,
            "face_comp": face_comp, "min_component_verts": min_component_verts}


def body_penetration(garment_verts, garment_polys, garment_edges, body_verts, body_normals,
                     boundary_margin=0.005, min_component_verts=50, skip=None,
                     prepared=None):
    """Real skin-through: body vertices inside the garment's cover volume and outside its cloth.

    Cover volume = the convex hull of each connected garment shell (decoration pieces under 50 verts,
    which are not a covering surface, are dropped first).  The hull is the swept shape around the
    foot / hand; it ends at the cuff / collar, so skin beyond an opening is outside it, and faces in
    one ring of the opening are ignored too.  A body vertex inside the volume is THROUGH only when
    its nearest cloth face is an OUTER wall (its normal agrees with the outward body normal) and the
    skin lies in front of that face (`(skin - cloth) . n_outer > 1 mm`).  Inner-wall and lateral
    faces mean the skin is still inside the garment; that is what makes a double-walled shoe and a
    padded glove read as covered.  Depth is the signed distance in front of that outer face, i.e.
    how far the skin protrudes beyond the garment.

    `dots` are (world position, outward normal) for every through vertex - the renderer draws them.
    """
    prep = prepared or prepare_penetration(garment_verts, garment_polys, garment_edges,
                                            min_component_verts)
    gbvh, vols = prep["gbvh"], prep["vols"]
    rim, bpts, face_comp = prep["rim"], prep["bpts"], prep["face_comp"]
    covered = 0
    depths = []
    dots = []
    for i, p in enumerate(body_verts):
        if skip is not None and bool(skip[i]):
            continue                          # removed by the triangle mask: not visible
        pv = Vector(p)
        n = Vector(body_normals[i])
        loc, nor, idx, d = gbvh.find_nearest(pv, 0.15)
        if loc is None or nor is None or d > 0.12 or idx in rim:
            continue                          # at / beyond the open boundary ring
        if len(bpts) and float(np.linalg.norm(bpts - p, axis=1).min()) < boundary_margin:
            continue                          # right on the cuff / collar lip
        ci = int(face_comp[idx]) if 0 <= idx < len(face_comp) else -1
        if ci < 0 or ci >= len(vols):
            continue
        vol = vols[ci]
        if vol["hull"] is None:
            continue
        hl = vol["hull"].find_nearest(pv, 2.0)
        if hl[0] is None or hl[1] is None:
            continue
        if float((pv - hl[0]).dot(hl[1])) >= -0.0005:
            continue                          # outside this piece's convex hull
        covered += 1
        # THROUGH only when the nearest surface is an OUTER wall (normal agrees with the body
        # normal) and the skin sits in front of it.  An inner wall (normal toward the body) or a
        # lateral face means the skin is still inside the garment; this is what makes a
        # double-walled shoe and a padded glove read as covered.
        dn = float(nor.dot(n))
        if dn <= 0.05:
            continue
        s = float((pv - loc).dot(nor))
        if s <= 0.001:
            continue
        depths.append(s)
        dots.append([float(p[0]), float(p[1]), float(p[2]),
                     float(n[0]), float(n[1]), float(n[2])])
    return {
        "covered": covered,
        "through": len(depths),
        "through_pct": 100.0 * len(depths) / max(1, covered),
        "depth_p95_mm": 1000.0 * (pct(depths, 0.95) or 0.0),
        "depth_max_mm": 1000.0 * (max(depths) if depths else 0.0),
        "boundary_margin_mm": 1000.0 * boundary_margin,
        "min_component_verts": min_component_verts,
        "dots": dots,
    }


# ------------------------------------------------------------------------------------------------
# UMA hide slots: the exporter's per-race frame solve, reused verbatim (not re-derived)
# ------------------------------------------------------------------------------------------------
def _bbox_centre(points):
    low = Vector((min(p[i] for p in points) for i in range(3)))
    high = Vector((max(p[i] for p in points) for i in range(3)))
    return (low + high) * 0.5


def _slot_kd(points):
    from mathutils import kdtree
    tree = kdtree.KDTree(len(points))
    for index, point in enumerate(points):
        tree.insert(point, index)
    tree.balance()
    return tree


def _median_nn(points, tree):
    distances = sorted(tree.find(point)[2] for point in points)
    return distances[len(distances) // 2]


def solve_slot_frame(slot_points, blend_points):
    """`blend ~= R * slot + offset` - the SAME solve as ExportShirtShellToBody.solve_frame.

    Copied rather than imported because that module runs `main()` at import time.  The rotation is the
    proven proper half turn about Z, diag(-1,-1,1); the offset is the bbox-centre estimate refined by
    the same 5x5x5 +/-2 cm grid search on median nearest-neighbour distance.  Residual is that median.
    """
    rotated = [Vector((-p.x, -p.y, p.z)) for p in slot_points]
    offset = _bbox_centre(blend_points) - _bbox_centre(rotated)
    tree = _slot_kd(blend_points)
    distance = _median_nn([point + offset for point in rotated], tree)
    step = 0.01
    best = offset
    for dx in (-2, -1, 0, 1, 2):
        for dy in (-2, -1, 0, 1, 2):
            for dz in (-2, -1, 0, 1, 2):
                candidate = offset + Vector((dx * step, dy * step, dz * step))
                d = _median_nn([point + candidate for point in rotated], tree)
                if d < distance:
                    distance = d
                    best = candidate
    return np.array([-1.0, -1.0, 1.0]), np.array(best, dtype=np.float64), float(distance)


def load_slot_json(path):
    payload = json.load(open(path, encoding="utf-8"))
    out = []
    for slot in payload["slots"]:
        raw = slot["triangles"]
        polys = [(raw[i], raw[i + 1], raw[i + 2]) for i in range(0, len(raw) - 2, 3)]
        out.append((slot["name"], np.asarray(slot["vertices"], dtype=np.float64), polys))
    return out


def slot_edges(polys):
    edges = set()
    for p in polys:
        for k in range(len(p)):
            a, b = int(p[k]), int(p[(k + 1) % len(p)])
            edges.add((a, b) if a < b else (b, a))
    return sorted(edges)


def _vertex_normals(verts, polys):
    nrm = np.zeros_like(verts)
    for p in polys:
        a, b, c = verts[p[0]], verts[p[1]], verts[p[2]]
        n = np.cross(b - a, c - a)
        for i in p:
            nrm[i] += n
    ln = np.linalg.norm(nrm, axis=1)
    ln[ln < 1e-12] = 1.0
    return nrm / ln[:, None]


def build_slot_frames(body_verts):
    """tag -> solved frame + the three hidden slots' surfaces, seam bands and visible BVHs."""
    frames = {}
    for tag in "MF":
        slots = load_slot_json(SLOT_JSON[tag])
        all_points = [Vector(p) for _n, verts, _p in slots for p in verts]
        sign, offset, residual = solve_slot_frame(all_points, [Vector(p) for p in body_verts[tag]])
        placed = {}
        for name, verts, polys in slots:
            placed[name] = {"verts": verts * sign + offset, "polys": polys}
        out = {"residual_m": residual, "offset": offset.tolist(), "slots": placed}
        for hide, names in SLOT_BY_HIDE.items():
            key = names[0] if tag == "M" else names[1]
            if key not in placed:
                continue
            slot = placed[key]
            vis = {}
            other_v, other_p = [], []
            for name, data in placed.items():
                if name == key:
                    continue
                base = len(other_v)
                other_v.extend(data["verts"])
                other_p.extend([tuple(i + base for i in p) for p in data["polys"]])
                vis[name] = (bvh_of(data["verts"], data["polys"]),
                             np.asarray(data["verts"]).mean(axis=0))
            vis_bvh = bvh_of(np.asarray(other_v), other_p)
            # THE SEAM IS THE STITCHED BOUNDARY.  UMA's slots meet at duplicated vertices (distance
            # ~0) rather than overlapping surfaces: a 1 mm cap on boundary vertices finds the wrist
            # (18 verts), ankle (22) and waist+ankle (43) rings.  Each seam vertex's "past the loop"
            # direction is toward the visible slot it touches: up at the waist, up at the ankle into
            # the boot shaft, proximal at the wrist.
            band, normals = [], []
            hidden_c = np.asarray(slot["verts"]).mean(axis=0)
            for i in sorted(boundary_verts(slot_edges(slot["polys"]), slot["polys"])):
                p = Vector(slot["verts"][i])
                best = None
                for name, (bv, bc) in vis.items():
                    loc, nor, _idx, d = bv.find_nearest(p, 0.10)
                    if loc is None or d is None:
                        continue
                    if best is None or d < best[0]:
                        best = (d, Vector(loc), np.asarray(bc))
                if best is None or best[0] > 0.001:
                    continue
                n = best[1] - p
                if n.length < 1e-7:
                    n = Vector(best[2]) - p
                if n.length < 1e-7:
                    n = Vector(hidden_c) - p
                if n.length <= 1e-9:
                    continue
                band.append(i)
                normals.append(tuple(n.normalized()))
            slot["visible_bvh"] = vis_bvh
            slot["vis_slots"] = vis
            slot["hit_slot"] = key
            slot["hide"] = hide
            slot["seam_band"] = band
            slot["seam_n"] = normals
            slot["edges"] = slot_edges(slot["polys"])
            slot["normals"] = _vertex_normals(slot["verts"], slot["polys"])
            slot["boundary"] = sorted(boundary_verts(slot["edges"], slot["polys"]))
            out[hide] = slot
        frames[tag] = out
    return frames


def _dist_point_seg(p, a, b):
    ab = b - a
    t = max(0.0, min(1.0, (p - a).dot(ab) / max(ab.length_squared, 1e-12)))
    return (p - (a + ab * t)).length


def finger_chains(rig):
    """[(side, digit, [bone names])] for the 10 body finger chains."""
    out = []
    for side in ("Left", "Right"):
        for digit in ("01", "02", "03", "04", "05"):
            names = ["%sHandFinger%s_%02d" % (side, digit, k) for k in (1, 2, 3)]
            if rig and all(n in rig.data.bones for n in names):
                out.append((side, digit, names))
    return out


def _chain_segments(rig, names):
    mw = rig.matrix_world
    segs = []
    for n in names:
        b = rig.data.bones.get(n)
        if b is not None:
            segs.append((mw @ b.head_local, mw @ b.tail_local))
    return segs


def digits_weighted(ob, rig):
    """Each glove finger tube dominantly weighted to its own body finger CHAIN (all three bones)."""
    chains = finger_chains(rig)
    if not chains:
        return {"n": 0, "of": 5, "worst_hand": 0, "tubes": [], "reason": "no finger bones"}
    segs = {i: _chain_segments(rig, c[2]) for i, c in enumerate(chains)}
    groups = {g.index: g.name for g in ob.vertex_groups}
    chain_of_group = {}
    for i, (_s, _d, names) in enumerate(chains):
        for n in names:
            chain_of_group[n] = i
    assignment = {}
    for v in ob.data.vertices:
        p = ob.matrix_world @ v.co
        best, best_d = None, 1e9
        for i, ss in segs.items():
            for a, b in ss:
                d = _dist_point_seg(p, a, b)
                if d < best_d:
                    best, best_d = i, d
        if best is not None and best_d <= 0.030:
            assignment.setdefault(best, []).append(v.index)
    tubes = []
    passed = {"Left": 0, "Right": 0}
    for i, (side, digit, names) in enumerate(chains):
        idx = assignment.get(i) or []
        votes = {j: 0.0 for j in range(len(chains))}
        for vi in idx:
            for g in ob.data.vertices[vi].groups:
                j = chain_of_group.get(groups.get(g.group, ""))
                if j is not None:
                    votes[j] += g.weight
        total_w = sum(votes.values())
        dom = max(votes, key=votes.get) if votes else None
        n = len(idx)
        share = (votes.get(i, 0.0) / total_w) if total_w > 1e-9 else 0.0
        ok = (n >= 6 and dom == i and share >= 0.5)
        passed[side] += int(ok)
        tubes.append({"side": side, "digit": digit, "n": n,
                      "chain_share": share, "dominant": chains[dom][0] + chains[dom][1]
                      if dom is not None else None, "ok": bool(ok)})
    worst = min(passed.values()) if passed else 0
    return {"n": worst, "of": 5, "worst_hand": worst, "per_hand": passed,
            "passed_total": sum(passed.values()), "tubes": tubes}


def reset_pose(rig):
    rig.data.pose_position = "POSE"
    for pb in rig.pose.bones:
        pb.matrix_basis = Matrix.Identity(4)
    bpy.context.view_layer.update()


def _rotate_local_x(rig, names, deg):
    for n in names:
        pb = rig.pose.bones.get(n)
        if pb is None:
            continue
        pb.rotation_mode = "XYZ"
        pb.rotation_euler = (math.radians(deg), 0.0, 0.0)


def _rotate_world_axis(rig, names, axis_world, deg):
    inv = rig.matrix_world.to_3x3().inverted()
    for n in names:
        pb = rig.pose.bones.get(n)
        if pb is None:
            continue
        axis_local = (pb.matrix.to_3x3().inverted() @ (inv @ axis_world)).normalized()
        pb.rotation_mode = "QUATERNION"
        pb.rotation_quaternion = Quaternion(axis_local, math.radians(deg))


def _grip_sign(rig, names, wrist):
    pb = rig.pose.bones.get(names[0])
    if pb is None:
        return 1.0
    x = (pb.matrix.to_3x3() @ Vector((1.0, 0.0, 0.0))).normalized()
    v = pb.tail - pb.head
    d = x.cross(v)
    return 1.0 if d.dot(wrist - pb.tail) > 0.0 else -1.0


def _edge_stretch(rest_v, rest_edges, posed_v):
    ratios = []
    for a, b in rest_edges:
        l0 = float(np.linalg.norm(rest_v[int(a)] - rest_v[int(b)]))
        if l0 < 1e-7:
            continue
        ratios.append(float(np.linalg.norm(posed_v[int(a)] - posed_v[int(b)])) / l0)
    return {"edges": len(ratios), "edge_max": max(ratios) if ratios else None,
            "edge_p99": pct(ratios, 0.99),
            "edge_over_2_5": int(sum(1 for r in ratios if r > 2.5))}


RIG_FOLLOW_BONES = ("LeftArm", "LeftUpLeg", "LowerBack", "Head")


def rig_follow(ob, rig, rest_v, deg=30.0):
    """Live re-run of the verifier's `follows its rig` test, in metres.

    The recorded check was written by a run whose pose test found no driving bone: it reports
    0.000 m with bone `-`, which is an instrument artifact, not an unweighted garment.  Turning
    each of the verifier's bones here and measuring the evaluated mesh separates that from a
    genuinely unweighted object (which does not move).  Returns None when there is no rig.
    """
    if rig is None:
        return None
    rest = np.asarray(rest_v, dtype=np.float64)
    best = 0.0
    try:
        for name in RIG_FOLLOW_BONES:
            pb = rig.pose.bones.get(name)
            if pb is None:
                continue
            reset_pose(rig)
            pb.rotation_mode = "XYZ"
            pb.rotation_euler = (math.radians(deg), 0.0, 0.0)
            bpy.context.view_layer.update()
            now = evaluated_mesh(ob)[0]
            if len(now) != len(rest):
                continue
            moved = np.linalg.norm(now - rest, axis=1)
            if len(moved):
                best = max(best, float(moved.max()))
    finally:
        rest_pose()
    return best


def flex_test(ob, rig, kind, rest_v, rest_edges):
    """Rest -> posed edge stretch: glove grip (60 deg), ankle +/-20 deg, hip 45 deg."""
    if rig is None:
        return {"applicable": False, "reason": "no rig"}
    reset_pose(rig)
    posed = [evaluated_mesh(ob)[0]]
    try:
        if kind == "grip":
            for side in ("Left", "Right"):
                hand = rig.pose.bones.get(side + "Hand")
                wrist = (rig.matrix_world @ hand.head) if hand else Vector((0, 0, 0))
                for _s, _d, names in finger_chains(rig):
                    if not names[0].startswith(side):
                        continue
                    sign = _grip_sign(rig, names, wrist)
                    _rotate_local_x(rig, names, sign * 20.0)
            bpy.context.view_layer.update()
            posed = [evaluated_mesh(ob)[0]]
            best = _edge_stretch(rest_v, rest_edges, posed[0])
            best["pose"] = "grip"
        else:
            bones = (["LeftFoot", "RightFoot"] if kind == "ankle"
                     else ["LeftUpLeg", "RightUpLeg"])
            angles = (20.0, -20.0) if kind == "ankle" else (-45.0, 45.0)
            best = None
            for ang in angles:
                reset_pose(rig)
                _rotate_world_axis(rig, bones, Vector((1.0, 0.0, 0.0)), ang)
                bpy.context.view_layer.update()
                m = _edge_stretch(rest_v, rest_edges, evaluated_mesh(ob)[0])
                m["pose"] = "%s %+.0f" % (kind, ang)
                if best is None or (m["edge_max"] or 0.0) > (best["edge_max"] or 0.0):
                    best = m
    finally:
        rest_pose()
    best["applicable"] = True
    return best


def _uncovered_regions(points, tag, cls, rig):
    """Coarse anatomical labels for the uncovered skin, with each label's share of the uncovered."""
    if not points:
        return []
    labels = []
    if cls == "gloves":
        chains = finger_chains(rig)
        segs = {i: _chain_segments(rig, c[2]) for i, c in enumerate(chains)}
        for p in points:
            best, bd = None, 1e9
            for i, ss in segs.items():
                for a, b in ss:
                    d = _dist_point_seg(p, a, b)
                    if d < bd:
                        best, bd = i, d
            if best is not None and bd <= 0.035:
                labels.append("finger %s%s" % (chains[best][0][0], chains[best][1]))
            else:
                labels.append("palm/back of hand")
    elif cls in ("shoes", "open_footwear"):
        toes = [rig.matrix_world @ rig.data.bones[n].head_local
                for n in ("LeftToeBase", "RightToeBase") if n in rig.data.bones]
        ankle = [rig.matrix_world @ rig.data.bones[n].head_local
                 for n in ("LeftFoot", "RightFoot") if n in rig.data.bones]
        for p in points:
            if toes and min((p - t).length for t in toes) <= 0.075:
                labels.append("toes")
            elif ankle and p.z <= min(a.z for a in ankle) - 0.02:
                labels.append("sole/heel")
            else:
                labels.append("instep/ankle")
    else:
        hip = [rig.matrix_world @ rig.data.bones[n].head_local
               for n in ("LeftUpLeg", "RightUpLeg") if n in rig.data.bones]
        knee = [rig.matrix_world @ rig.data.bones[n].head_local
                for n in ("LeftLeg", "RightLeg") if n in rig.data.bones]
        ankle = [rig.matrix_world @ rig.data.bones[n].head_local
                 for n in ("LeftFoot", "RightFoot") if n in rig.data.bones]
        hz = max(z.z for z in hip) if hip else 1e9
        kz = max(z.z for z in knee) if knee else 0.5
        az = max(z.z for z in ankle) if ankle else 0.1
        for p in points:
            if p.z >= hz - 0.10:
                labels.append("waist/hip")
            elif p.z >= kz:
                labels.append("thigh")
            elif p.z >= az:
                labels.append("calf")
            else:
                labels.append("ankle")
    counts = {}
    for x in labels:
        counts[x] = counts.get(x, 0) + 1
    total = max(1, len(labels))
    return ["%s %.0f%%" % (k, 100.0 * v / total) for k, v in
            sorted(counts.items(), key=lambda kv: -kv[1])[:5]]


def _inside_bvh(bvh, p, direction, limit=64):
    """Ray-parity point-in-mesh test (an odd number of forward hits = inside)."""
    count = 0
    origin = Vector(p)
    for _ in range(limit):
        loc, nor, idx, d = bvh.ray_cast(origin, direction, 2.0)
        if loc is None:
            break
        count += 1
        origin = Vector(loc) + direction * 1e-4
    return count % 2 == 1


_INSIDE_DIRS = (Vector((0.37, 0.53, 0.76)), Vector((-0.62, 0.31, 0.72)),
                Vector((0.19, -0.71, 0.68)))


def _inside_majority(bvh, p):
    return sum(1 for d in _INSIDE_DIRS if _inside_bvh(bvh, p, d)) >= 2


def _seam_dir(hide, vis_name, p, rig):
    """Unit direction from the seam ring into the visible neighbour (the limb's own axis)."""
    if hide == "Hands":
        for side in ("Left", "Right"):
            hand = rig.pose.bones.get(side + "Hand") if rig else None
            elbow = None
            if rig:
                fa = rig.data.bones.get(side + "ForeArm")
                arm = rig.data.bones.get(side + "Arm")
                if fa is not None:
                    elbow = rig.matrix_world @ fa.head_local
                elif arm is not None:
                    elbow = rig.matrix_world @ arm.tail_local
            if hand is None or elbow is None:
                continue
            wrist = rig.matrix_world @ hand.head
            if (Vector(p) - wrist).length <= 0.12:
                d = elbow - wrist
                if d.length > 1e-9:
                    return d.normalized()
    if hide == "Feet":
        return Vector((0.0, 0.0, 1.0))
    if vis_name and "Torso" in vis_name:
        return Vector((0.0, 0.0, 1.0))
    return Vector((0.0, 0.0, -1.0))


def measure_hide(garment_v, garment_polys, garment_edges, slot, tag, cls, rig):
    """Coverage of the hidden slot's DRAWN surface + the visible seam ring, for one cell.

    UMA's slots overlap: the top of MaleLegs is inside MaleTorso and the top of MaleFeet is inside
    MaleLegs, so those vertices are not drawn even today and cannot become a hole when the slot is
    removed.  They are excluded from the denominator (outside the visible body by >1 mm only), which
    is what turns Police_Pants' raw 93 % into the real coverage of the leg the player can see.
    """
    if slot is None:
        return {"applicable": False, "reason": "no solved slot"}
    gbvh = bvh_of(garment_v, garment_polys)
    slot_v = slot["verts"]
    vis_bvh = slot["visible_bvh"]
    n_v = len(slot_v)
    exposed = np.ones(n_v, dtype=bool)
    normals = slot.get("normals")
    for i, p in enumerate(slot_v):
        if cls in ("shoes", "open_footwear") and normals is not None \
                and float(normals[i][2]) < -0.45:
            exposed[i] = False      # sole-facing skin: never drawn in game, never a visible hole
            continue
        loc, nor, _idx, d = vis_bvh.find_nearest(Vector(p), 0.30)
        if loc is None or nor is None:
            continue
        signed = float((Vector(p) - loc).dot(nor))
        exposed[i] = signed > 0.001
    covered = np.zeros(n_v, dtype=bool)
    for i, p in enumerate(slot_v):
        if not exposed[i]:
            continue
        loc, nor, _idx, d = gbvh.find_nearest(Vector(p), 0.30)
        if loc is None or nor is None:
            continue
        signed = float((Vector(p) - loc).dot(nor))
        covered[i] = (d <= HIDE_STANDOFF_M) or (signed < -0.002) or _inside_majority(gbvh, Vector(p))
    total = covered_area = 0.0
    for p in slot["polys"]:
        q = [int(x) for x in p]
        a = slot_v[q[0]]
        area = 0.5 * float(np.linalg.norm(np.cross(slot_v[q[1]] - a, slot_v[q[2]] - a)))
        ex = sum(1 for x in q if exposed[x]) / 3.0
        total += area * ex
        covered_area += area * sum(1 for x in q if exposed[x] and covered[x]) / 3.0
    cov_pct = 100.0 * covered_area / max(total, 1e-12) if total > 1e-9 else None
    unc = [Vector(slot_v[i]) for i in range(n_v) if exposed[i] and not covered[i]]
    regions = _uncovered_regions(unc, tag, cls, rig)
    # The seam is the boundary of the EXPOSED patch - the ring where the hidden slot disappears
    # into its visible neighbour (wrist, ankle, waist).  It is not the raw mesh boundary, which also
    # carries the sole slit and the buried top ring.
    adj = adjacency(n_v, slot["edges"])
    for pass_i in range(2):
        if pass_i:
            # grow the buried region one ring so the seam sits where the two slots actually meet
            grown = exposed.copy()
            for i in range(n_v):
                if not exposed[i]:
                    for j in adj[i]:
                        grown[j] = False
            seam_ids = [i for i in range(n_v) if exposed[i] and not grown[i]]
        else:
            seam_ids = []
        if seam_ids:
            break
    if not seam_ids:
        seam_ids = [i for i in range(n_v) if exposed[i] and
                    any(not exposed[j] for j in adj[i])]
    vis_slots = slot.get("vis_slots") or {}
    gt = KDTree(len(garment_v))
    for i, p in enumerate(garment_v):
        gt.insert(p, i)
    gt.balance()
    overlaps, stands = [], []
    dbg = []
    for i in seam_ids:
        pv = Vector(slot_v[i])
        # "past the loop" points into whichever visible slot this bit of the ring touches.
        best = None
        for name, (bv, bc) in vis_slots.items():
            loc, nor, _idx, d = bv.find_nearest(pv, 0.10)
            if loc is None or d is None:
                continue
            if best is None or d < best[0]:
                best = (d, np.asarray(bc), name)
        if best is None:
            continue
        # A garment has ONE interface it is responsible for: the waist for trousers, the ankle for
        # footwear, the wrist for gloves.  The trousers' other interface is the ankle, which the boots
        # cover anyway - judging the trousers on it would reject every full-length pair.
        if slot.get("hide") == "Legs" and "Torso" not in (best[2] or ""):
            continue
        if slot.get("hide") == "Feet" and "Leg" not in (best[2] or ""):
            continue
        n = _seam_dir(slot.get("hide"), best[2], pv, rig)
        ln = float(n.length)
        if ln < 1e-9:
            continue
        n = np.asarray(n, dtype=np.float64) / ln
        loc, nor, _idx, d = gbvh.find_nearest(pv, 0.30)
        stands.append(d if loc is not None else 0.30)
        # how far the garment reaches from this seam vertex toward the visible neighbour
        hits = gt.find_range(pv, 0.05)
        if not hits:
            overlaps.append(0.0)
            if len(dbg) < 10:
                dbg.append({"p": list(pv), "n": list(n), "ov": 0.0, "vis": best[2]})
            continue
        ov = 1000.0 * max(float((np.asarray(co) - np.asarray(pv)).dot(n))
                          for co, _j, _dd in hits)
        overlaps.append(ov)
        if len(dbg) < 10:
            dbg.append({"p": list(pv), "n": list(n), "ov": ov, "vis": best[2],
                        "stand": float(d)})
    seam = {
        "band_n": len(seam_ids),
        "min_mm": min(overlaps) if overlaps else None,
        "p5_mm": pct(overlaps, 0.05),
        "overlap_p95_mm": pct(overlaps, 0.95),
        "standoff_p95_mm": 1000.0 * (pct(stands, 0.95) or 0.0),
        "standoff_max_mm": 1000.0 * (max(stands) if stands else 0.0),
        "debug": dbg,
    }
    return {"applicable": True, "slot": slot.get("hide"),
            "coverage_pct": cov_pct, "uncovered_pct": (100.0 - cov_pct) if cov_pct is not None else None,
            "covered_verts": int(covered.sum()), "exposed_verts": int(exposed.sum()),
            "slot_verts": n_v, "regions": regions, "seam": seam}


# ------------------------------------------------------------------------------------------------
# tear: fit vs pre-fit source, per edge / face / spike vertex
# ------------------------------------------------------------------------------------------------
def adjacency(n, edges):
    adj = [[] for _ in range(n)]
    for e in edges:
        i, j = int(e[0]), int(e[1])
        if i == j or i >= n or j >= n:
            continue
        adj[i].append(j)
        adj[j].append(i)
    return adj


def spike_ratios(verts, adj):
    """|v - neighbour centroid| / mean adjacent edge length, per vertex (scale-free)."""
    out = np.full(len(verts), np.nan, dtype=np.float64)
    for i, nb in enumerate(adj):
        if not nb:
            continue
        mean = verts[nb].mean(axis=0)
        edges = np.linalg.norm(verts[nb] - verts[i], axis=1)
        denom = float(edges.mean())
        if denom < 1e-12:
            continue
        out[i] = float(np.linalg.norm(verts[i] - mean) / denom)
    return out


def poly_area(pts):
    if len(pts) < 3:
        return 0.0
    total = 0.0
    p0 = pts[0]
    for k in range(1, len(pts) - 1):
        total += 0.5 * float(np.linalg.norm(np.cross(pts[k] - p0, pts[k + 1] - p0)))
    return total


def tear_metrics(fit_v, fit_edges, fit_polys, pre_v, pre_edges, pre_aligned, pre_polys, vmap):
    """Tearing against the pre-fit source: edge stretch, face growth, spike vertices.

    `vmap[i]` is the source vertex for fit vertex i (identity for the exact garments, nearest
    vertex for the other five).  Source lengths / areas are measured on the aligned source, so a
    garment that was uniformly scaled to the body is not called torn.  Source edges shorter than
    0.5 mm are excluded (they make the ratio explode); source faces under 0.01 mm^2 likewise.
    """
    fit_adj = adjacency(len(fit_v), fit_edges)
    pre_adj = adjacency(len(pre_v), pre_edges)
    fit_spike = spike_ratios(fit_v, fit_adj)
    pre_spike = spike_ratios(pre_v, pre_adj)
    ratios, degenerate = [], 0
    over = 0
    for e in fit_edges:
        i, j = int(e[0]), int(e[1])
        a, b = int(vmap[i]), int(vmap[j])
        if a == b:
            degenerate += 1
            continue
        ls = float(np.linalg.norm(pre_aligned[a] - pre_aligned[b]))
        if ls < 0.0005:
            degenerate += 1
            continue
        r = float(np.linalg.norm(fit_v[i] - fit_v[j])) / ls
        ratios.append(r)
        over += int(r > 2.5)
    area_ratios, area_degenerate, area_over = [], 0, 0
    for p in fit_polys:
        q = [int(i) for i in p]
        src = [int(vmap[i]) for i in q]
        if len(set(src)) < 3:
            area_degenerate += 1
            continue
        asrc = poly_area(pre_aligned[src])
        if asrc < 1e-8:
            area_degenerate += 1
            continue
        r = poly_area(fit_v[q]) / asrc
        area_ratios.append(r)
        area_over += int(r > 4.0)
    spikes = [i for i in range(len(fit_v))
              if np.isfinite(fit_spike[i]) and fit_spike[i] > 2.5
              and np.isfinite(pre_spike[int(vmap[i])]) and pre_spike[int(vmap[i])] < 1.0]
    spike_vals = [float(fit_spike[i]) for i in spikes]
    fit_finite = [float(x) for x in fit_spike if np.isfinite(x)]
    return {
        "edge_n": len(ratios), "edge_degenerate": degenerate,
        "edge_p99": pct(ratios, 0.99), "edge_max": max(ratios) if ratios else None,
        "edge_over_2_5": over,
        "edge_over_2_5_pct": 100.0 * over / max(1, len(ratios)),
        "face_n": len(area_ratios), "face_degenerate": area_degenerate,
        "face_p99": pct(area_ratios, 0.99), "face_max": max(area_ratios) if area_ratios else None,
        "face_over_4": area_over,
        "face_over_4_pct": 100.0 * area_over / max(1, len(area_ratios)),
        "spike_n": len(spikes), "spike_max": max(spike_vals) if spike_vals else None,
        "spike_pct": 100.0 * len(spikes) / max(1, len(fit_v)),
        "spike_fit_max": max(fit_finite) if fit_finite else None,
        "spike_fit_over": int(sum(1 for x in fit_finite if x > 2.5)),
    }


def weight_stats(ob):
    sums = []
    for v in ob.data.vertices:
        sums.append(sum(g.weight for g in v.groups))
    if not sums:
        return {"min": None, "max": None, "below": 0, "verts": 0}
    return {"min": float(min(sums)), "max": float(max(sums)),
            "below": int(sum(1 for s in sums if s < 0.999)), "verts": len(sums)}


def pct(values, q):
    if not values:
        return None
    a = sorted(values)
    return float(a[max(0, min(len(a) - 1, int(q * (len(a) - 1))))])


def roughness(verts, edges):
    n = len(verts)
    adj = [[] for _ in range(n)]
    for e in edges:
        i, j = int(e[0]), int(e[1])
        if i >= n or j >= n:
            continue
        adj[i].append(j)
        adj[j].append(i)
    vals = []
    for i in range(n):
        nb = adj[i]
        if not nb:
            continue
        mean = verts[nb].mean(axis=0)
        elen = [float(np.linalg.norm(verts[i] - verts[j])) for j in nb]
        denom = float(np.mean(elen))
        if denom < 1e-12:
            continue
        vals.append(float(np.linalg.norm(verts[i] - mean) / denom))
    return vals


def self_intersections(verts, polys):
    bvh = bvh_of(verts, polys)
    hits = 0
    for a, b in bvh.overlap(bvh):
        if a >= b:
            continue
        if set(polys[a]) & set(polys[b]):
            continue
        hits += 1
    return hits


def face_set(polys):
    return {tuple(sorted(int(i) for i in p)) for p in polys}


# ------------------------------------------------------------------------------------------------
# pre-fit correspondence (copied from artifacts/crumple/tools/measure.py)
# ------------------------------------------------------------------------------------------------
def kabsch(P, Q, allow_scale=True):
    pc, qc = P.mean(axis=0), Q.mean(axis=0)
    P0, Q0 = P - pc, Q - qc
    H = P0.T @ Q0
    U, S, Vt = np.linalg.svd(H)
    R = Vt.T @ U.T
    if np.linalg.det(R) < 0:
        Vt[-1, :] *= -1.0
        R = Vt.T @ U.T
    var = float((P0 * P0).sum())
    scale = float(S.sum() / var) if allow_scale and var > 1e-15 else 1.0
    align = lambda A: ((A - pc) @ R.T) * scale + qc
    rms = float(np.sqrt(np.mean(np.sum((align(P) - Q) ** 2, axis=1))))
    return align, rms, scale, float(np.linalg.det(R))


def pca_initial(P, Q):
    pc, qc = P.mean(0), Q.mean(0)
    P0, Q0 = P - pc, Q - qc
    wp, vp = np.linalg.eigh(P0.T @ P0)
    wq, vq = np.linalg.eigh(Q0.T @ Q0)
    vp = vp[:, np.argsort(wp)[::-1]]
    vq = vq[:, np.argsort(wq)[::-1]]
    if np.linalg.det(vp) < 0:
        vp[:, 2] *= -1
    if np.linalg.det(vq) < 0:
        vq[:, 2] *= -1
    scale = math.sqrt(max(1e-12, float(np.sum(wq) / max(1e-30, np.sum(wp)))))
    best = None
    for sx in (1, -1):
        for sy in (1, -1):
            for sz in (1, -1):
                R = vq @ np.diag([sx, sy, sz]) @ vp.T
                if np.linalg.det(R) < 0:
                    continue
                T = (P - pc) @ R.T * scale + qc
                kd = KDTree(len(Q))
                for i, q in enumerate(Q):
                    kd.insert(q, i)
                kd.balance()
                rms = float(np.sqrt(np.mean([kd.find(p)[2] ** 2 for p in T])))
                if best is None or rms < best[0]:
                    best = (rms, R, scale, T)
    return best


def nearest_map(P, Q, exact=False):
    if exact:
        align, _rms, _scale, _det = kabsch(P, Q)
        return np.arange(len(P), dtype=np.int64), 0.0, 0.0, 0.0, align(P)
    init = pca_initial(P, Q)
    if init is None:
        raise RuntimeError("PCA alignment failed")
    _, _R, _scale, T = init
    for _ in range(12):
        kd = KDTree(len(Q))
        for i, q in enumerate(Q):
            kd.insert(q, i)
        kd.balance()
        idx = np.array([kd.find(p)[1] for p in T], dtype=np.int64)
        align2, _rms2, _s2, _ = kabsch(P, Q[idx], allow_scale=True)
        T = align2(P)
        new_idx = np.array([kd.find(p)[1] for p in T], dtype=np.int64)
        if np.array_equal(new_idx, idx):
            break
    kd = KDTree(len(T))
    for i, p in enumerate(T):
        kd.insert(p, i)
    kd.balance()
    fit_idx = np.empty(len(Q), dtype=np.int64)
    dist = np.empty(len(Q), dtype=np.float64)
    for i, q in enumerate(Q):
        _co, j, d = kd.find(q)
        fit_idx[i] = j
        dist[i] = d
    return fit_idx, float(np.median(dist)), float(pct(dist.tolist(), 0.95)), float(dist.max()), T


def connected_components(n, edges):
    adj = [[] for _ in range(n)]
    for e in edges:
        i, j = int(e[0]), int(e[1])
        if i >= n or j >= n:
            continue
        adj[i].append(j)
        adj[j].append(i)
    seen = np.zeros(n, dtype=bool)
    comps = []
    for root in range(n):
        if seen[root]:
            continue
        stack = [root]
        seen[root] = True
        comp = []
        while stack:
            i = stack.pop()
            comp.append(i)
            for j in adj[i]:
                if not seen[j]:
                    seen[j] = True
                    stack.append(j)
        comps.append(comp)
    return comps


def align_components(pre_v, pre_edges, fit_v, global_aligned, exact):
    if not exact:
        return global_aligned
    out = global_aligned.copy()
    for comp in connected_components(len(pre_v), pre_edges):
        if len(comp) < 3:
            continue
        try:
            align, _rms, _s, _det = kabsch(pre_v[comp], fit_v[comp])
            out[comp] = align(pre_v[comp])
        except Exception:
            pass
    return out


def triangle_strain(fit_v, fit_polys, pre_v, pre_polys, vmap):
    a_log, aniso, area = [], [], []
    heat = np.zeros(len(fit_v), dtype=np.float64)
    skipped = 0
    for p in fit_polys:
        q = [int(i) for i in p]
        for k in range(1, len(q) - 1):
            tri = (q[0], q[k], q[k + 1])
            rest = [int(vmap[i]) for i in tri]
            if len(set(rest)) < 3:
                skipped += 1
                continue
            p0, p1, p2 = pre_v[rest[0]], pre_v[rest[1]], pre_v[rest[2]]
            q0, q1, q2 = fit_v[tri[0]], fit_v[tri[1]], fit_v[tri[2]]
            Er = np.column_stack((p1 - p0, p2 - p0))
            Ed = np.column_stack((q1 - q0, q2 - q0))
            Gr, Gd = Er.T @ Er, Ed.T @ Ed
            dr, dd = float(np.linalg.det(Gr)), float(np.linalg.det(Gd))
            if dr < 1e-18 or dd < 1e-18:
                skipped += 1
                continue
            try:
                ev = np.sort(np.real(np.linalg.eigvals(np.linalg.solve(Gr, Gd))))[::-1]
            except np.linalg.LinAlgError:
                skipped += 1
                continue
            if ev[0] <= 0 or ev[1] <= 0:
                skipped += 1
                continue
            s1, s2 = math.sqrt(float(ev[0])), math.sqrt(float(ev[1]))
            ar = math.sqrt(dd / dr)
            lg = abs(math.log(max(ar, 1e-12)))
            a_log.append(lg)
            aniso.append(s1 / max(s2, 1e-12))
            area.append(ar)
            for i in tri:
                heat[i] = max(heat[i], lg)
    return {
        "triangles": len(a_log), "skipped": skipped,
        "abs_log_area_median": pct(a_log, 0.5), "abs_log_area_p95": pct(a_log, 0.95),
        "anisotropy_median": pct(aniso, 0.5), "anisotropy_p95": pct(aniso, 0.95),
        "pct_area_below_0_7": 100.0 * sum(1 for x in area if x < COMPRESS) / max(1, len(area)),
    }, heat


def edge_faces(edges, polys):
    mapping = {}
    for fi, p in enumerate(polys):
        k = len(p)
        for a in range(k):
            i, j = int(p[a]), int(p[(a + 1) % k])
            key = (i, j) if i < j else (j, i)
            mapping.setdefault(key, []).append(fi)
    return mapping


def crease_angles(verts, edges, polys, efaces):
    normals, _c = face_frames(verts, polys)
    out = {}
    for e in edges:
        faces = efaces.get(tuple(sorted((int(e[0]), int(e[1])))), ())
        if len(faces) != 2:
            continue
        a, b = normals[faces[0]], normals[faces[1]]
        if a is None or b is None:
            continue
        c = max(-1.0, min(1.0, float(np.dot(a, b))))
        out[tuple(sorted((int(e[0]), int(e[1]))))] = math.degrees(math.acos(c))
    return out


# ------------------------------------------------------------------------------------------------
# body landmarks / shape metrics
# ------------------------------------------------------------------------------------------------
def dist_to_seg(p, a, b):
    ab = b - a
    t = max(0.0, min(1.0, (p - a).dot(ab) / max(ab.length_squared, 1e-12)))
    return (p - (a + ab * t)).length, t


def rig_of():
    for ob in bpy.data.objects:
        if ob.type == "ARMATURE":
            return ob
    return None


def bone_w(rig, name):
    b = rig.data.bones.get(name) if rig else None
    return rig.matrix_world @ b.head_local if b else None


def landmarks(rig):
    S = {k: bone_w(rig, n) for k, n in (("L", "LeftArm"), ("R", "RightArm"))}
    W = {k: bone_w(rig, n) for k, n in (("L", "LeftHand"), ("R", "RightHand"))}
    A = {k: bone_w(rig, n) for k, n in (("L", "LeftFoot"), ("R", "RightFoot"))}
    return {"S": S, "W": W, "ankle": A,
            "waist": bone_w(rig, "Spine") or bone_w(rig, "Hips")}


def arm_metrics(verts, lm, radius=0.12):
    """Sleeve length (metres along shoulder->wrist), worst cuff-to-wrist, station coverage %."""
    out = {}
    for k in ("L", "R"):
        S, W = lm["S"][k], lm["W"][k]
        if S is None or W is None:
            out[k] = None
            continue
        arm = (W - S).length
        near = []
        for p in verts:
            d, t = dist_to_seg(Vector(p), S, W)
            if d <= radius:
                near.append(t)
        tmax = max(near) if near else 0.0
        stations = [0.10 + 0.05 * i for i in range(19)]
        covered = [any(abs(t - s) <= 0.05 for t in near) for s in stations]
        out[k] = {"sleeve_m": tmax * arm, "cuff_to_wrist_m": max(0.0, (1.0 - tmax)) * arm,
                  "coverage_pct": 100.0 * sum(covered) / len(stations),
                  "arm_m": arm}
    return out


def hem_level(verts, cx, half):
    band = [p for p in verts if abs(p[0] - cx) <= half]
    return min((p[2] for p in band), default=None)


def shoulder_coverage(verts, polys, body_pts, cx, shoulder_top_z, outer_half):
    gbvh = bvh_of(verts, polys)
    shoulders = [p for p in body_pts
                 if shoulder_top_z - 0.10 <= p[2] <= shoulder_top_z + 0.005
                 and 0.10 <= abs(p[0] - cx) <= outer_half + 0.01]
    cov = 0
    cov30 = 0
    for p in shoulders:
        hit = gbvh.ray_cast(Vector((p[0], p[1], p[2] + 0.002)), Vector((0.0, 0.0, 1.0)), 0.40)
        if hit[0] is not None:
            dz = hit[0].z - p[2]
            cov += int(0.0 <= dz <= 0.015)
            cov30 += int(0.0 <= dz <= 0.030)
    return {"n": len(shoulders), "pct_above_15mm": 100.0 * cov / max(1, len(shoulders)),
            "pct_above_30mm": 100.0 * cov30 / max(1, len(shoulders))}


def leg_hem(verts, lm, side, radius=0.13):
    W = lm["ankle"][side]
    if W is None:
        return None
    sel = [p for p in verts
           if math.hypot(p[0] - W.x, p[1] - W.y) <= radius]
    return min((p[2] for p in sel), default=None)


def limb_coverage(body_v, body_polys, garment_v, garment_polys, cls, lm):
    """Share of the foot / hand covered by a shoe or glove."""
    gbvh = bvh_of(garment_v, garment_polys)
    if cls == "shoes":
        ankle = min(lm["ankle"]["L"].z, lm["ankle"]["R"].z)
        lo = float(body_v[:, 2].min())
        sel = [p for p in body_v if p[2] <= ankle + 0.04]
    else:
        sel = [p for p in body_v if any(lm["W"][k] is not None
                                        and (Vector(p) - lm["W"][k]).length <= 0.16
                                        for k in ("L", "R"))]
    if not sel:
        return {"n": 0, "covered_pct": None}
    cov = 0
    for p in sel:
        loc, nor, idx, d = gbvh.find_nearest(Vector(p), 0.10)
        if loc is None or nor is None:
            continue
        s = float((Vector(p) - loc).dot(nor))
        if d <= 0.012 or s < 0.0:
            cov += 1
    return {"n": len(sel), "covered_pct": 100.0 * cov / len(sel)}


# ------------------------------------------------------------------------------------------------
# pre-fit source catalog
# ------------------------------------------------------------------------------------------------
def _norm(p):
    return os.path.normcase(os.path.abspath(p))


def load_catalog():
    cat = {}
    for tag in ("a", "b", "c"):
        json_path = os.path.join(TOOLS, "prefits_%s.json" % tag)
        npz_path = os.path.join(TOOLS, "prefits_%s.npz" % tag)
        if not (os.path.exists(json_path) and os.path.exists(npz_path)):
            continue
        arrays = np.load(npz_path)
        for m in json.load(open(json_path, encoding="utf-8")):
            key = m["key"]
            if "v_" + key not in arrays:
                continue
            flat, lens = arrays["p_" + key], arrays["pl_" + key]
            polys, at = [], 0
            for ln in lens:
                polys.append(tuple(int(x) for x in flat[at:at + int(ln)]))
                at += int(ln)
            edges = [tuple(int(x) for x in e) for e in arrays["e_" + key]]
            mw = np.array(m["matrix_world"], dtype=np.float64).reshape(4, 4)
            local = arrays["v_" + key].astype(np.float64)
            world = local @ mw[:3, :3].T + mw[:3, 3]
            row = {"name": m["name"], "file": m["file"], "verts": world,
                   "polys": polys, "edges": edges}
            cat.setdefault((_norm(m["file"]), m["name"].lower()), []).append(row)
            cat.setdefault(("item", _norm(m["file"]), m["name"].lower()), row)
    return cat


def pick_catalog(cat, path, name):
    key = (_norm(path), name.lower())
    if key in cat:
        return cat[key][0]
    return None


def find_item_source(cat, item):
    """Fallback: any catalog entry for this item, preferring an assembled step then the base."""
    best = None
    for k, row in cat.items():
        if not (isinstance(k, tuple) and len(k) == 3 and k[0] == "item"):
            continue
        if k[2] != item.lower() and k[2] != (item + "_source").lower():
            continue
        f = row["file"].lower()
        rank = 0 if "03-assemble" in f else (1 if "04-fit" in f else (2 if "clothes-base" in f else 3))
        cand = (rank, -len(row["verts"]))
        if best is None or cand < best[0]:
            best = (cand, row)
    return best[1] if best else None


def read_run_notes_input(build):
    path = os.path.join(ROOT, "clothes-fit", "build%d" % build, "run-notes.txt")
    if not os.path.exists(path):
        return None
    import re
    for line in open(path, encoding="utf-8", errors="replace"):
        for marker in ("CLOTH_DRAPE|", "POSED_FIT|"):
            if marker in line:
                m = re.search(r'--background\s+"([^"]+)"', line)
                if m:
                    return m.group(1)
    return None


def extract_from_blend(path, item, tag=None):
    """Open a build blend read-only and return the source object (world verts/polys/edges)."""
    if not os.path.exists(path):
        return None
    bpy.ops.wm.open_mainfile(filepath=path, load_ui=False)
    rest_pose()
    force_visible()
    best = None
    for ob in bpy.data.objects:
        if ob.type != "MESH":
            continue
        base = ob.name
        for suffix in ("_retopo", "_source", "_M", "_F"):
            if base.endswith(suffix):
                base = base[: -len(suffix)]
        if base.lower() != item.lower() and ob.name.lower() != item.lower():
            continue
        v, p, e = evaluated_mesh(ob)
        rank = 0 if ob.name.lower() == item.lower() else 1
        if tag:
            # A template source is a RACE object in a build with both races: prefer the exact
            # suffix instead of taking whichever of _M / _F the object walk sees first.
            if ob.name.upper().endswith("_" + tag.upper()):
                rank = 0
            elif base.lower() == item.lower():
                rank = 1
            else:
                continue
        if best is None or rank < best[0]:
            best = (rank, {"name": ob.name, "file": path, "verts": v, "polys": p, "edges": e})
    return best[1] if best else None


def build_template_sources(manifest_rows, records):
    """Resolve the `template_source` mesh for a template-method fit (Fur -> Brown_Leather_Jacket).

    `spec.<race>.template_source` is `[item, build]`; the template is that build's fitted object,
    which is the shape the fit was actually copied from.  Kept out of `build_sources` because it
    opens a different blend and the sources cache is keyed by the item's own pre-fit mesh.
    """
    out, cache = {}, {}
    for row in manifest_rows:
        rec = records.get(row["item"]) or {}
        spec = (rec.get("spec") or {}).get(row["tag"]) or {}
        method = ((spec.get("fit_method") or {}).get(row["tag"]) or {}).get("method")
        pair = (spec.get("template_source") or {}).get(row["tag"])
        if method != "template" or not pair:
            continue
        item, build = pair[0], int(pair[1])
        path = os.path.join(ROOT, "clothes-fit", "build%d" % build,
                            "steps", "04-fit", "fitted.blend")
        key = (path, item, row["tag"])
        got = cache[key] if key in cache else extract_from_blend(path, item, row["tag"])
        cache[key] = got
        if not got:
            print("TEMPLATE_MISSING %s|%s -> %s build%d" % (row["item"], row["tag"], item, build),
                  flush=True)
            continue
        out["%s|%s" % (row["item"], row["tag"])] = {
            "verts": np.asarray(got["verts"], dtype=np.float64), "polys": got["polys"],
            "edges": got["edges"], "name": got["name"], "file": got["file"],
            "template_item": item, "template_build": build}
        print("TEMPLATE_SOURCE %-20s %s %s build%d -> %s" % (
            row["item"], row["tag"], item, build, got["name"]), flush=True)
    return out


def build_sources(manifest_rows, raw_rows, cache_npz, cache_json):
    """Resolve one pre-fit mesh per (item, tag); cache to our own npz so later runs are standalone."""
    if os.path.exists(cache_npz) and os.path.exists(cache_json):
        z = np.load(cache_npz)
        meta = json.load(open(cache_json, encoding="utf-8"))
        out = {}
        for k, m in meta.items():
            flat, lens = z["p_" + k], z["pl_" + k]
            polys, at = [], 0
            for ln in lens:
                polys.append(tuple(int(x) for x in flat[at:at + int(ln)]))
                at += int(ln)
            out[k] = {"verts": z["v_" + k].astype(np.float64), "polys": polys,
                      "edges": [tuple(int(x) for x in e) for e in z["e_" + k]],
                      "name": m["name"], "file": m["file"], "approx": m["approx"],
                      "stage_source": m.get("stage_source", "")}
        return out
    cat = load_catalog()
    raw = {(r["item"], r["tag"]): r for r in raw_rows}
    out, meta, arrays = {}, {}, {}
    extracted = {}
    for row in manifest_rows:
        item, tag = row["item"], row["tag"]
        key = "%s|%s" % (item, tag)
        r = raw.get((item, tag))
        src = None
        approx = False
        stage_source = ""
        if r and r.get("prefit_file"):
            src = pick_catalog(cat, r["prefit_file"], r.get("prefit_object") or item)
        # adopted-since cells have a different vertex count from the crumple fit; use the build input
        if r and row.get("verts") != r.get("fit_verts"):
            build = row.get("source_build")
            path = read_run_notes_input(build) if build else None
            stage_source = path or ""
            if path:
                got = extracted.get(_norm(path))
                if got is None:
                    got = extract_from_blend(path, item)
                    extracted[_norm(path)] = got
                if got:
                    src = got
                    approx = False
        if src is None:
            src = find_item_source(cat, item)
            approx = True
        if src is None:
            print("SOURCE_MISSING %s" % key, flush=True)
            continue
        out[key] = {"verts": np.asarray(src["verts"], dtype=np.float64), "polys": src["polys"],
                    "edges": src["edges"], "name": src["name"], "file": src["file"],
                    "approx": approx, "stage_source": stage_source}
        meta[key] = {"name": src["name"], "file": src["file"], "approx": approx,
                     "stage_source": stage_source}
        arrays["v_" + key] = np.asarray(src["verts"], dtype=np.float32)
        flat, lens = [], []
        for p in src["polys"]:
            flat.extend(int(i) for i in p)
            lens.append(len(p))
        arrays["p_" + key] = np.asarray(flat, dtype=np.int32)
        arrays["pl_" + key] = np.asarray(lens, dtype=np.int32)
        arrays["e_" + key] = np.asarray(src["edges"], dtype=np.int32)
        print("SOURCE %-28s %s %s approx=%s" % (key, src["name"], src["file"], approx), flush=True)
    if meta:
        np.savez_compressed(cache_npz, **arrays)
        json.dump(meta, open(cache_json, "w", encoding="utf-8"), indent=1)
    return out


# ------------------------------------------------------------------------------------------------
# per-cell measurement
# ------------------------------------------------------------------------------------------------
def measure_cell(ob, tag, item, source, body, body_bvh, rig, lm, records, cls, slot_frame=None,
                 mask_payload=None, all_slots=None, game_body=None, template=None):
    import sys
    sys.path.insert(0, os.path.join(ROOT, "scripts", "complete-asset"))
    import scorecard as SC
    fit_v, fit_polys, fit_edges = evaluated_mesh(ob)
    body_v, body_polys, _be = evaluated_mesh(body)
    body_pts = [tuple(p) for p in body_v]
    rec = records.get(item, {})
    checks = (rec.get("checks") or {}).get("Male" if tag == "M" else "Female") or {}
    row = {
        "object": ob.name, "item": item, "tag": tag,
        "verts": int(len(fit_v)), "polys": int(len(fit_polys)),
        "weights": weight_stats(ob),
        "verify": {"passed": checks.get("passed"), "total": checks.get("expected"),
                   "failing": list(checks.get("failing") or [])},
    }
    # The record stores only the check name.  Re-run the pose test so a `follows its rig` line
    # written by a run that found no driving bone is not treated as a fit failure (scorecard.py
    # decides applicability from this live number; a real non-follower stays a failure).
    if "follows its rig" in row["verify"]["failing"]:
        moved = rig_follow(ob, rig, fit_v)
        if moved is not None:
            row["verify"]["rig_follow_live_m"] = round(float(moved), 6)
    ff = face_against_body(fit_v, fit_polys, body_bvh)
    row.update({"orientation": {"mean_dot": ff["mean_dot"], "inward_pct": ff["inward_pct"]},
                "clearance": {"inside_pct": ff["inside_pct"], "max_depth_mm": ff["max_depth_mm"],
                              "depth_p95_mm": ff["depth_p95_mm"],
                              "standoff_p95_mm": ff["standoff_p95_mm"],
                              "faces": ff["faces"]}})
    if cls in ("shoes", "gloves"):
        bt = body_penetration(fit_v, fit_polys, fit_edges, body_v,
                              body_vertex_normals(body_v, body_polys))
    else:
        bt = {"applicable": False, "covered": None, "through": None, "through_pct": None,
              "depth_p95_mm": None, "depth_max_mm": None, "dots": []}
    row["body_through"] = bt

    # ---- v3 hide decision (wardrobe slot -> the base-recipe slot Unity removes)
    wardrobe = SC.item_slot(item)
    hide = {"applicable": False, "slot": None, "wardrobe_slot": wardrobe,
            "decision": None}
    slot = (slot_frame or {}).get(wardrobe) if wardrobe in SC.HIDE_WARDROBE_SLOTS else None
    if slot is not None:
        hide = measure_hide(fit_v, fit_polys, fit_edges, slot, tag, cls, rig)
        hide["wardrobe_slot"] = wardrobe
        if cls == "gloves":
            hide["digits"] = digits_weighted(ob, rig)
        kind = ("grip" if cls == "gloves"
                else ("ankle" if cls in ("shoes", "open_footwear") else "hip"))
        hide["flex"] = flex_test(ob, rig, kind, fit_v, fit_edges)
        hide["decision"] = SC.hide_decision({"hide": hide}) if hasattr(SC, "hide_decision") else None
    row["hide"] = hide

    # ---- per-triangle mask (--mask): live re-check against the garment + visible penetration
    row["mask"] = None
    if mask_payload is not None:
        import hidemask as HM
        cell = HM.mask_cell(mask_payload, item, tag)
        if cell is None:
            row["mask"] = {"present": False, "reason": "no mask cell"}
        else:
            wardrobe = SC.item_slot(item)
            try:
                row["mask"] = HM.evaluate_mask_cell(
                    cell, fit_v, fit_polys, fit_edges, cls, tag, all_slots,
                    game_body, wardrobe)
            except Exception as exc:
                import traceback
                print("MASK_FAIL %s %s: %s" % (item, tag, exc), flush=True)
                traceback.print_exc()
                row["mask"] = {"present": True, "error": str(exc), "holes": 1,
                               "ray_holes": 1, "hole_pixels": None, "invalid": 1}

    # ---- tear vs the pre-fit source
    row["tear"] = None

    # ---- source-relative shape / crumple
    heat = np.zeros(len(fit_v), dtype=np.float64)
    depth = np.zeros(len(fit_v), dtype=np.float64)
    inward = np.zeros(len(fit_v), dtype=np.float64)
    normals, centres = face_frames(fit_v, fit_polys)
    for i, c in enumerate(centres):
        if c is None:
            continue
        hit = body_bvh.find_nearest(Vector(c), 1.0)
        if hit[0] is None or hit[1] is None:
            continue
        s = float((c - np.array(hit[0])).dot(np.array(hit[1])))
        if s < 0:
            for vi in fit_polys[i]:
                depth[vi] = max(depth[vi], -s * 1000.0)
                if (normals[i] is not None and float(normals[i].dot(hit[1])) < 0):
                    inward[vi] = 1.0
    row["crumple"] = {"score": None, "parts": {}}
    row["shape"] = {}
    if source is not None and len(source["verts"]) >= 3:
        pre_v = np.asarray(source["verts"], dtype=np.float64)
        pre_polys, pre_edges = source["polys"], source["edges"]
        same_count = len(pre_v) == len(fit_v)
        topo = len(face_set(fit_polys) & face_set(pre_polys)) / max(1, len(fit_polys))
        exact = same_count and topo >= 0.995
        try:
            idx, med, p95, mx, pre_aligned = nearest_map(pre_v, fit_v, exact=exact)
            pre_aligned = align_components(pre_v, pre_edges, fit_v, pre_aligned, exact)
            if exact:
                vmap = np.arange(len(fit_v), dtype=np.int64)
            else:
                kd_src = KDTree(len(pre_aligned))
                for si, sp in enumerate(pre_aligned):
                    kd_src.insert(sp, si)
                kd_src.balance()
                vmap = np.array([kd_src.find(Vector(p))[1] for p in fit_v], dtype=np.int64)
            row["tear"] = tear_metrics(fit_v, fit_edges, fit_polys, pre_v, pre_edges,
                                       pre_aligned, pre_polys, vmap)
            row["tear"]["correspondence"] = "index" if exact else "nearest_vertex"
            strain, heat = triangle_strain(fit_v, fit_polys, pre_aligned, pre_polys, idx)
            fit_ef = edge_faces(fit_edges, fit_polys)
            fit_ang = crease_angles(fit_v, fit_edges, fit_polys, fit_ef)
            pre_ef = edge_faces(pre_edges, pre_polys)
            pre_ang = crease_angles(pre_aligned, pre_edges, pre_polys, pre_ef)
            new_n = old_n = 0
            for e, fa in fit_ang.items():
                if not (e[0] < len(idx) and e[1] < len(idx)):
                    continue
                a, b = int(idx[e[0]]), int(idx[e[1]])
                if a == b:
                    continue
                pa = pre_ang.get((a, b) if a < b else (b, a))
                if pa is None:
                    continue
                old_n += 1
                if fa > CREASE_NEW and pa < CREASE_OLD:
                    new_n += 1
            rfit = roughness(fit_v, fit_edges)
            rpre = roughness(pre_v, pre_edges)
            si_fit = self_intersections(fit_v, fit_polys)
            si_pre = self_intersections(pre_v, pre_polys)
            rfit_med, rpre_med = pct(rfit, 0.5), pct(rpre, 0.5)
            row["crumple"] = {"parts": {
                "inside": ff["inward_pct"],
                "strain_med": None if not exact else strain["abs_log_area_median"],
                "compressed": None if not exact else strain["pct_area_below_0_7"],
                "crease": None if not exact else 100.0 * new_n / max(1, old_n),
                "rough": (rfit_med / rpre_med) if rpre_med else None,
                "selfint": math.log1p(max(0, si_fit - si_pre)),
                "aniso_med": None if not exact else strain["anisotropy_median"],
                "_exact": exact, "_selfint_fit": si_fit, "_selfint_pre": si_pre,
                "_corr": "index" if exact else "nearest_vertex"},
                "score": None}
            # ---- shape vs the source, aligned by the same similarity
            align, _rms, s_scale, _det = kabsch(pre_v, fit_v if exact else pre_v)
            if not exact:
                # nearest-vertex alignment: fit pre to the fit's own frame via the ICP transform
                align = None
            if align is not None:
                src_aligned = align(pre_v)
            else:
                try:
                    _idx, _m, _p, _x, T = nearest_map(pre_v, fit_v, exact=False)
                    src_aligned = T
                except Exception:
                    src_aligned = None
            if src_aligned is not None:
                arm_fit = arm_metrics(fit_v, lm)
                arm_src = arm_metrics(src_aligned, lm)
                shape = {"source": source.get("name"), "source_file": source.get("file"),
                         "source_approx": bool(source.get("approx")),
                         "topology_match": round(float(topo), 4),
                         "correspondence": "index" if exact else "nearest_vertex"}
                for k in ("L", "R"):
                    if arm_fit.get(k) and arm_src.get(k) and arm_src[k]["sleeve_m"] > 0.15:
                        shape["sleeve_%s_m" % k] = arm_fit[k]["sleeve_m"]
                        shape["sleeve_%s_src_m" % k] = arm_src[k]["sleeve_m"]
                        shape["sleeve_%s_ratio" % k] = (arm_fit[k]["sleeve_m"]
                                                        / max(arm_src[k]["sleeve_m"], 1e-9))
                        shape["cuff_%s_m" % k] = arm_fit[k]["cuff_to_wrist_m"]
                        shape["armcov_%s_pct" % k] = arm_fit[k]["coverage_pct"]
                        shape["armcov_%s_src_pct" % k] = arm_src[k]["coverage_pct"]
                if "sleeve_L_ratio" in shape or "sleeve_R_ratio" in shape:
                    ratios = [shape["sleeve_%s_ratio" % k] for k in ("L", "R")
                              if "sleeve_%s_ratio" % k in shape]
                    shape["sleeve_ratio_min"] = min(ratios)
                    shape["sleeve_ratio_max"] = max(ratios)
                    cuff = [shape["cuff_%s_m" % k] for k in ("L", "R") if "cuff_%s_m" % k in shape]
                    cov = [shape["armcov_%s_pct" % k] for k in ("L", "R")
                           if "armcov_%s_pct" % k in shape]
                    shape["cuff_to_wrist_worst_m"] = max(cuff) if cuff else None
                    shape["arm_coverage_pct"] = min(cov) if cov else None
                    src_cov = [shape["armcov_%s_src_pct" % k] for k in ("L", "R")
                               if "armcov_%s_src_pct" % k in shape]
                    shape["arm_coverage_src_pct"] = min(src_cov) if src_cov else None
                    long_sleeve = max(shape["sleeve_%s_src_m" % k] for k in ("L", "R")
                                      if "sleeve_%s_src_m" % k in shape)
                    arm_len = arm_fit["L"]["arm_m"] if arm_fit.get("L") else None
                    # a short-sleeve garment is not asked to cover the forearm.  The expectation
                    # is derived from the SOURCE: its own arm coverage (and sleeve length), not
                    # a fixed 85 % that a short-sleeve source can never reach.
                    if arm_len and long_sleeve < 0.55 * arm_len:
                        shape["arm_coverage_pct"] = None
                        shape["sleeve_short"] = True
                    if (shape.get("arm_coverage_src_pct") is not None
                            and shape["arm_coverage_src_pct"] < 85.0):
                        shape["sleeve_short"] = True
                blo = [min(p[i] for p in fit_v) for i in range(3)]
                bhi = [max(p[i] for p in fit_v) for i in range(3)]
                cx = (blo[0] + bhi[0]) / 2.0
                shoulder_half = 0.5 * (bhi[0] - blo[0])
                half = max(0.05, min(0.35, 0.6 * shoulder_half))
                hem_fit = hem_level(fit_v, cx, half)
                # Hem reference: the fit's own source by default, or the TEMPLATE it was copied
                # from when fit_method=template (Fur -> Brown_Leather_Jacket 347).  The delta is
                # emitted only on index correspondence: a nearest-vertex Kabsch alignment shifts
                # the source vertically (Denim: topology_match 0.507, fake -158 mm), which reads
                # as a hem defect when it is an alignment artifact.
                hem_ref, hem_kind = src_aligned, "source"
                hem_corr = "index" if exact else "nearest_vertex"
                hem_topo = topo
                if template is not None:
                    tv = np.asarray(template["verts"], dtype=np.float64)
                    tpolys = template["polys"]
                    ttopo = (len(face_set(fit_polys) & face_set(tpolys))
                             / max(1, len(fit_polys)))
                    # The template is a COMPLETE fitted garment in the same rig frame as this fit,
                    # so its hem is an absolute height: no vertex correspondence and no Kabsch
                    # alignment is involved (alignment is what shifted the old Fur source by
                    # 126-159 mm).  `same_rig` marks that frame comparison.
                    hem_ref = tv
                    hem_kind = "template_source:%s %d" % (template["template_item"],
                                                          template["template_build"])
                    hem_corr = "same_rig"
                    hem_topo = ttopo
                hem_ref_z = hem_level(hem_ref, cx, half) if hem_ref is not None else None
                if hem_fit is not None and hem_ref_z is not None:
                    shape["hem_z_m"] = hem_fit
                    shape["hem_src_z_m"] = hem_ref_z
                    shape["hem_against"] = hem_kind
                    shape["hem_correspondence"] = hem_corr
                    shape["hem_topology_match"] = round(float(hem_topo), 4)
                    if hem_corr in ("index", "same_rig"):
                        shape["hem_delta_mm"] = 1000.0 * (hem_fit - hem_ref_z)
                top_z = float(bhi[2])
                shape["waist_z_m"] = top_z
                src_top = float(max(p[2] for p in src_aligned))
                shape["waist_z_delta_mm"] = 1000.0 * (top_z - src_top)
                if lm["waist"] is not None:
                    shape["waist_above_spine_mm"] = 1000.0 * (top_z - lm["waist"].z)
                if lm["ankle"]["L"] is not None:
                    ankle_z = min(lm["ankle"]["L"].z, lm["ankle"]["R"].z)
                    if hem_fit is not None:
                        shape["hem_to_ankle_mm"] = 1000.0 * (ankle_z - hem_fit)
                    if hem_ref_z is not None:
                        shape["hem_to_ankle_src_mm"] = 1000.0 * (ankle_z - hem_ref_z)
                    if hem_fit is not None and hem_ref_z is not None:
                        shape["hem_to_ankle_delta_mm"] = 1000.0 * (hem_ref_z - hem_fit)
                leg_fit = {k: leg_hem(fit_v, lm, k) for k in ("L", "R")}
                leg_src = {k: leg_hem(src_aligned, lm, k) for k in ("L", "R")}
                if all(leg_fit[k] is not None and leg_src[k] is not None for k in ("L", "R")):
                    shape["leg_hem_mm"] = min(leg_fit.values())
                    shape["leg_hem_src_mm"] = min(leg_src.values())
                    shape["leg_hem_delta_mm"] = 1000.0 * (min(leg_fit.values())
                                                         - min(leg_src.values()))
                if cls in ("shoes", "gloves"):
                    lc = limb_coverage(body_v, body_polys, fit_v, fit_polys, cls, lm)
                    shape["limb_coverage_pct"] = lc["covered_pct"]
                    shape["limb_verts"] = lc["n"]
                body_cx = (min(p[0] for p in body_pts) + max(p[0] for p in body_pts)) / 2.0
                shoulder_z = (lm["S"]["L"].z + 0.035) if lm["S"]["L"] is not None else max(
                    p[2] for p in body_pts) - 0.35
                outer = 0.5 * (max([abs(p[0] - body_cx) for p in body_pts
                                    if abs(p[2] - shoulder_z) < 0.05] or [0.25]))
                sc = shoulder_coverage(fit_v, fit_polys, body_pts, body_cx, shoulder_z, outer)
                shape["shoulder_cov_pct"] = sc["pct_above_30mm"]
                shape["shoulder_cov_15_pct"] = sc["pct_above_15mm"]
                shape["shoulder_n"] = sc["n"]
                row["shape"] = shape
        except Exception as exc:
            import traceback
            print("SHAPE_FAIL %s %s: %s" % (item, tag, exc), flush=True)
            traceback.print_exc()
    row["_heat"] = np.round(heat, 5).tolist()
    row["_depth"] = np.round(depth, 3).tolist()
    row["_inward"] = np.round(inward, 3).tolist()
    return row


def run_measure(out_dir, items_filter=None, limit=None, sources_dir=None, overlay=True,
                objects_filter=None, mask_path=None):
    script_dir = os.path.dirname(os.path.abspath(__file__))
    sys_path = os.path.join(ROOT, "scripts", "complete-asset")
    import sys
    if sys_path not in sys.path:
        sys.path.insert(0, sys_path)
    import scorecard as SC

    blend_dir = os.path.dirname(bpy.data.filepath)
    manifest_path = os.path.join(blend_dir, "manifest.json")
    manifest = json.load(open(manifest_path, encoding="utf-8")) if os.path.exists(manifest_path) else {}
    rows = manifest.get("objects_manifest") or []
    if not rows:
        rows = []
        for ob in bpy.data.objects:
            if ob.type != "MESH" or ob.name.startswith("UMA_Human"):
                continue
            item, tag = ob.name, ("M" if ob.name.endswith("_M") else "F")
            rows.append({"object": ob.name, "item": SC.strip_tag(ob.name), "tag": tag,
                         "verts": len(ob.data.vertices), "source_build": None})
    if objects_filter:
        want_obj = {s.strip() for s in objects_filter}
        rows = [r for r in rows if r["object"] in want_obj]
    if items_filter:
        want = {s.strip().lower() for s in items_filter}
        rows = [r for r in rows if r["item"].lower() in want]
    rows = sorted(rows, key=lambda r: (r["item"], r["tag"]))
    if limit:
        rows = rows[:int(limit)]

    os.makedirs(out_dir, exist_ok=True)
    records = {}
    if os.path.exists(RECORDS):
        for rec in json.load(open(RECORDS, encoding="utf-8")).get("items", []):
            records[rec["item"]] = rec
    raw_rows = []
    if os.path.exists(os.path.join(TOOLS, "raw_metrics.json")):
        raw_rows = json.load(open(os.path.join(TOOLS, "raw_metrics.json"), encoding="utf-8"))
    viewer = bpy.data.filepath
    cache_npz = os.path.join(out_dir, "sources.npz")
    cache_json = os.path.join(out_dir, "sources.json")
    if sources_dir and not (os.path.exists(cache_npz) and os.path.exists(cache_json)):
        for name in ("sources.npz", "sources.json"):
            src = os.path.join(sources_dir, name)
            if os.path.exists(src):
                import shutil
                os.makedirs(out_dir, exist_ok=True)
                shutil.copy2(src, os.path.join(out_dir, name))
    sources = build_sources(rows, raw_rows, cache_npz, cache_json)
    # Template-method fits open a second blend, so resolve them while we are still allowed to
    # switch files; the viewer is re-opened immediately below.
    templates = build_template_sources(rows, records)
    if bpy.data.filepath != viewer:
        bpy.ops.wm.open_mainfile(filepath=viewer, load_ui=False)

    rest_pose()
    force_visible()
    bodies = {}
    for tag, name in (("M", "UMA_Human_Male"), ("F", "UMA_Human_Female")):
        ob = bpy.data.objects.get(name)
        if ob is None:
            raise RuntimeError("body missing: %s" % name)
        v, p, e = evaluated_mesh(ob)
        bodies[tag] = (ob, v, p, bvh_of(v, p))
    slot_frames = build_slot_frames({tag: bodies[tag][1] for tag in "MF"})
    mask_payload = None
    all_slots, games = {}, {}
    if mask_path:
        import hidemask as HM
        if not os.path.exists(mask_path):
            raise RuntimeError("mask file missing: %s" % mask_path)
        mask_payload = HM.load_masks(mask_path)
        all_slots = {tag: HM.place_slots(tag, frames=slot_frames[tag]) for tag in "MF"}
        games = {tag: HM.build_game_body(all_slots[tag], tag) for tag in "MF"}
        print("MASK %s cells=%d" % (mask_path, len(mask_payload.get("cells") or [])),
              flush=True)
    for tag in "MF":
        print("SLOT_FRAME %s residual=%.4f m slots=%s" % (
            tag, slot_frames[tag]["residual_m"],
            ",".join(sorted(k for k in ("Hands", "Feet", "Legs") if k in slot_frames[tag]))),
            flush=True)
    rigs = {"M": bpy.data.objects.get("Hips"),
            "F": bpy.data.objects.get("Hips_Female")}
    for tag in "MF":
        if rigs[tag] is None:
            rigs[tag] = rig_of()
    lms = {tag: landmarks(rigs[tag]) for tag in "MF"}

    results = []
    for i, r in enumerate(rows, 1):
        item, tag = r["item"], r["tag"]
        ob = bpy.data.objects.get(r["object"])
        if ob is None:
            print("CELL_MISSING %s" % r["object"], flush=True)
            continue
        src = sources.get("%s|%s" % (item, tag))
        try:
            cls = SC.classify_item(item)
            row = measure_cell(ob, tag, item, src, bodies[tag][0], bodies[tag][3],
                               rigs[tag], lms[tag], records, cls, slot_frames[tag],
                               mask_payload=mask_payload,
                               all_slots=all_slots.get(tag),
                               game_body=games.get(tag),
                               template=templates.get("%s|%s" % (item, tag)))
            row["class"] = cls
            row["source_build"] = r.get("source_build")
            row["source_used"] = src.get("file") if src else None
            row["source_approx"] = bool(src.get("approx")) if src else None
            results.append(row)
            h = row.get("hide") or {}
            print("CELL %2d/%2d %-24s %s io=%5.1f dot=%6.3f clear=%4.0f%%/%5.1fmm "
                  "pen=%s/%5.1fmm cov=%s tear=%s/%s hide=%s cov=%s seam=%s flex=%s"
                  % (i, len(rows), item, tag, row["orientation"]["inward_pct"],
                     row["orientation"]["mean_dot"] or 0.0,
                     row["clearance"]["inside_pct"], row["clearance"]["max_depth_mm"],
                     row["body_through"]["through"], row["body_through"]["depth_max_mm"] or 0.0,
                     row["shape"].get("arm_coverage_pct", "n/a"),
                     row["tear"].get("edge_over_2_5") if row.get("tear") else "n/a",
                     row["tear"].get("spike_n") if row.get("tear") else "n/a",
                     h.get("decision") or "-",
                     "%.1f" % h["coverage_pct"] if h.get("coverage_pct") is not None else "-",
                     "%.1f" % h["seam"]["p5_mm"] if (h.get("seam") or {}).get("p5_mm") is not None else "-",
                     "%s/%s" % (h["flex"].get("edge_max"), h["flex"].get("edge_over_2_5"))
                     if h.get("flex") and h["flex"].get("applicable") else "-"), flush=True)
        except Exception as exc:
            import traceback
            print("CELL_FAIL %s %s: %s" % (item, tag, exc), flush=True)
            traceback.print_exc()
            results.append({"object": r["object"], "item": item, "tag": tag, "error": str(exc)})

    SC.write_outputs(results, out_dir)
    if overlay and len(rows) >= 80:
        render_slots_overlay(out_dir, slot_frames, bodies)
    print("MEASURE_DONE rows=%d -> %s" % (len(results), out_dir), flush=True)


# ------------------------------------------------------------------------------------------------
# render: tiles for the contact sheet + BAD/CLOSE close-ups
# ------------------------------------------------------------------------------------------------
def ensure_lighting():
    scene = bpy.context.scene
    try:
        scene.render.engine = "BLENDER_EEVEE_NEXT"
    except Exception:
        try:
            scene.render.engine = "BLENDER_EEVEE"
        except Exception:
            pass
    scene.render.film_transparent = False
    world = bpy.data.worlds.get("ScorecardWorld") or bpy.data.worlds.new("ScorecardWorld")
    scene.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes.get("Background")
    if bg:
        bg.inputs[0].default_value = (0.05, 0.05, 0.06, 1.0)
        bg.inputs[1].default_value = 1.0
    if not bpy.data.objects.get("SC_Lights"):
        root = bpy.data.objects.new("SC_Lights", None)
        bpy.context.scene.collection.objects.link(root)
        for name, loc, energy, size in (("key", (2.5, -3.0, 3.0), 900, 3.0),
                                        ("fill", (-3.0, -1.5, 2.0), 450, 3.0),
                                        ("rim", (0.0, 3.5, 2.8), 700, 3.0)):
            ld = bpy.data.lights.new(name, "AREA")
            ld.energy = energy
            ld.size = size
            lo = bpy.data.objects.new("SC_" + name, ld)
            lo.location = loc
            root.users_collection[0].objects.link(lo)
            d = Vector((0, 0, 1.0)) - Vector(loc)
            lo.rotation_euler = d.to_track_quat("-Z", "Y").to_euler()


def make_camera():
    cam = bpy.data.objects.get("SC_Cam")
    if cam is None:
        cd = bpy.data.cameras.new("SC_Cam")
        cam = bpy.data.objects.new("SC_Cam", cd)
        bpy.context.scene.collection.objects.link(cam)
    bpy.context.scene.camera = cam
    cam.data.type = "ORTHO"
    return cam


def body_front_sign(body_ob):
    """+1 if the body faces +Y, -1 if -Y, from the toes (lowest 8% of the body)."""
    v, _p, _e = evaluated_mesh(body_ob)
    zlo, zhi = v[:, 2].min(), v[:, 2].max()
    foot = v[v[:, 2] <= zlo + 0.08 * (zhi - zlo)]
    if len(foot) < 10:
        return 1.0
    return 1.0 if abs(foot[:, 1].max()) >= abs(foot[:, 1].min()) else -1.0


def frame_body(cam, body_ob, front, ortho=2.15):
    v, _p, _e = evaluated_mesh(body_ob)
    c = (v.min(0) + v.max(0)) / 2.0
    cam.data.ortho_scale = ortho
    cam.data.clip_start = 0.05
    cam.data.clip_end = 40.0
    return Vector((c[0], c[1], c[2]))


def aim(cam, centre, direction, dist=6.0):
    cam.location = centre + Vector(direction).normalized() * dist
    d = centre - cam.location
    cam.rotation_euler = d.to_track_quat("-Z", "Y").to_euler()


def textured_setup():
    """Make sure every material renders with its image textures (not a flat fallback)."""
    for mat in bpy.data.materials:
        try:
            mat.use_nodes = True
        except Exception:
            pass


def garment_bounds(ob):
    v, _p, _e = evaluated_mesh(ob)
    return v.min(axis=0), v.max(axis=0)


def emission_material(name, color, strength=1.2):
    mat = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    em = nt.nodes.new("ShaderNodeEmission")
    em.inputs["Color"].default_value = color
    em.inputs["Strength"].default_value = strength
    nt.links.new(em.outputs["Emission"], out.inputs["Surface"])
    return mat


def slot_object(name, slot, color, body_bvh, offset_m=0.030):
    verts = np.asarray(slot["verts"], dtype=np.float64)
    polys = slot["polys"]
    vv = np.empty_like(verts)
    for i, p in enumerate(verts):
        loc, nor, _idx, d = body_bvh.find_nearest(Vector(p), 0.25)
        if loc is None or nor is None:
            vv[i] = p
        else:
            vv[i] = np.asarray(p) + np.asarray(nor) * offset_m
    me = bpy.data.meshes.new("SC_" + name)
    me.from_pydata([tuple(v) for v in vv], [], [tuple(p) for p in polys])
    me.update()
    ob = bpy.data.objects.new("SC_" + name, me)
    bpy.context.scene.collection.objects.link(ob)
    ob.data.materials.append(emission_material("SC_" + name, color))
    return ob


def render_slots_overlay(out_dir, frames, bodies):
    """One check image: Hands red, Feet green, Legs blue, tinted over both Blender bodies."""
    ensure_lighting()
    cam = make_camera()
    scene = bpy.context.scene
    keep = {bodies[t][0].name for t in "MF"}
    for ob in bpy.data.objects:
        if ob.type == "MESH":
            ob.hide_render = ob.name not in keep
    colors = {"Hands": (0.95, 0.08, 0.05, 1.0), "Feet": (0.10, 0.95, 0.20, 1.0),
              "Legs": (0.10, 0.30, 1.00, 1.0)}
    made = []
    for tag in "MF":
        bbvh = bodies[tag][3]
        for hide, color in colors.items():
            slot = frames[tag].get(hide)
            if slot is not None:
                made.append(slot_object("%s_%s" % (tag, hide), slot, color, bbvh))
    lo = np.array([min(bodies[t][1][:, i].min() for t in "MF") for i in range(3)])
    hi = np.array([max(bodies[t][1][:, i].max() for t in "MF") for i in range(3)])
    c = Vector(((lo + hi) / 2.0).tolist())
    ext = hi - lo
    scene.render.resolution_x = 1800
    scene.render.resolution_y = 900
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.filepath = os.path.join(out_dir, "slots-overlay.png")
    cam.data.type = "ORTHO"
    cam.data.ortho_scale = max(float(ext[0]) * 1.12, float(ext[2]) * 1.1)
    cam.data.clip_start = 0.05
    cam.data.clip_end = 40.0
    cam.location = Vector((c[0], c[1] - 6.0, c[2]))
    cam.rotation_euler = (c - cam.location).to_track_quat("-Z", "Y").to_euler()
    bpy.ops.render.render(write_still=True)
    print("WROTE %s (male left, female right)" % scene.render.filepath, flush=True)
    for ob in made:
        bpy.data.objects.remove(ob, do_unlink=True)


def body_with_slot_removed(body_ob, slot, radius=0.012):
    """A render-only copy of the body with the hidden slot's region deleted, as Unity draws it."""
    import bmesh
    me = body_ob.data.copy()
    copy = body_ob.copy()
    copy.data = me
    bpy.context.scene.collection.objects.link(copy)
    mw = copy.matrix_world
    sbvh = bvh_of(slot["verts"], slot["polys"])
    bm = bmesh.new()
    bm.from_mesh(me)
    kill = []
    for f in bm.faces:
        c = mw @ f.calc_center_median()
        loc, _nor, _idx, d = sbvh.find_nearest(c, 0.06)
        if loc is not None and d <= radius:
            kill.append(f)
    if kill:
        bmesh.ops.delete(bm, geom=kill, context="FACES")
    bm.to_mesh(me)
    bm.free()
    me.update()
    copy.hide_render = False
    return copy


def frame_box(cam, lo, hi, view, margin=1.25):
    """Frame a bbox + `margin` (1.25 = 25 % of the largest projected extent)."""
    c = (np.asarray(lo) + np.asarray(hi)) / 2.0
    ext = np.asarray(hi) - np.asarray(lo)
    if view in ("front", "back"):
        span = max(float(ext[0]), float(ext[2]))
    elif view in ("side", "left", "right"):
        span = max(float(ext[1]), float(ext[2]))
    elif view == "bottom":
        span = max(float(ext[0]), float(ext[1]))
    else:
        span = float(max(ext))
    cam.data.ortho_scale = max(span * margin, 0.02)
    cam.data.clip_start = 0.01
    cam.data.clip_end = 40.0
    return Vector((float(c[0]), float(c[1]), float(c[2])))


def dot_material():
    mat = bpy.data.materials.get("SC_Dot")
    if mat is None:
        mat = bpy.data.materials.new("SC_Dot")
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    em = nt.nodes.new("ShaderNodeEmission")
    em.inputs["Color"].default_value = (1.0, 0.02, 0.02, 1.0)
    em.inputs["Strength"].default_value = 3.0
    nt.links.new(em.outputs["Emission"], out.inputs["Surface"])
    return mat


def add_dots(dots, radius):
    """One red emissive sphere per through body vertex, nudged out along its normal."""
    objs = []
    mat = dot_material()
    for d in dots:
        loc = (d[0] + d[3] * 0.003, d[1] + d[4] * 0.003, d[2] + d[5] * 0.003)
        bpy.ops.mesh.primitive_ico_sphere_add(subdivisions=1, radius=radius, location=loc)
        ob = bpy.context.active_object
        ob.data.materials.append(mat)
        objs.append(ob)
    if objs:
        bpy.context.view_layer.update()
    return objs


def remove_dots(objs):
    for ob in objs:
        bpy.data.objects.remove(ob, do_unlink=True)
    bpy.context.view_layer.update()


def render_view(cam, centre, view, path, res, facing=1.0):
    scene = bpy.context.scene
    scene.render.resolution_x = res
    scene.render.resolution_y = res
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.filepath = path
    direction = {"front": (0, facing, 0), "back": (0, -facing, 0),
                 "side": (facing, 0, 0), "left": (1, 0, 0), "right": (-1, 0, 0),
                 "bottom": (0.0, -0.001, -1.0)}[view]
    aim(cam, centre, direction)
    bpy.ops.render.render(write_still=True)


def heatmap_setup(ob, row, which):
    """Vertex colours from the deciding metric, with an emission material, on a COPY of the object."""
    import bmesh
    me = ob.data.copy()
    copy = ob.copy()
    copy.data = me
    bpy.context.scene.collection.objects.link(copy)
    for m in list(copy.modifiers):
        copy.modifiers.remove(m)
    vals = None
    if which == "clearance" and row.get("_depth"):
        vals = row["_depth"]
    elif which in ("orientation", "inside_out") and row.get("_inward"):
        vals = [1.0 if x > 0.5 else 0.0 for x in row["_inward"]]
    else:
        vals = row.get("_heat") or [0.0] * len(me.vertices)
    top = max(vals) if vals else 1.0
    attr = me.color_attributes.new(name="score_heat", type="FLOAT_COLOR", domain="POINT")
    for i, val in enumerate(vals[:len(me.vertices)]):
        t = 0.0 if not top else max(0.0, min(1.0, float(val) / max(top, 1e-6)))
        if which == "orientation":
            t = float(val)
        attr.data[i].color = (min(1.0, 1.5 * t), max(0.0, 1.0 - 1.6 * t), 0.12, 1.0)
    me.update()
    mat = bpy.data.materials.get("SC_Heat") or bpy.data.materials.new("SC_Heat")
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    attr = nt.nodes.new("ShaderNodeAttribute")
    attr.attribute_name = "score_heat"
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    nt.links.new(attr.outputs["Color"], bsdf.inputs["Base Color"])
    for name in ("Emission Color", "Emission"):
        if name in bsdf.inputs:
            nt.links.new(attr.outputs["Color"], bsdf.inputs[name])
            break
    if "Roughness" in bsdf.inputs:
        bsdf.inputs["Roughness"].default_value = 0.9
    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
    copy.data.materials.clear()
    copy.data.materials.append(mat)
    return copy


def run_render(out_dir):
    import sys
    out_dir = os.path.abspath(out_dir)
    sys.path.insert(0, os.path.join(ROOT, "scripts", "complete-asset"))
    import scorecard as SC
    data = json.load(open(os.path.join(out_dir, "scorecard.json"), encoding="utf-8"))
    rows = [r for r in data["rows"] if not r.get("error")]
    forced = os.environ.get("SC_FORCE_RENDER")
    force = {s.strip() for s in forced.split(",")} if forced else set()
    rest_pose()
    force_visible()
    textured_setup()
    ensure_lighting()
    cam = make_camera()
    tile_dir = os.path.join(out_dir, "tiles")
    close_dir = os.path.join(out_dir, "closeups")
    os.makedirs(tile_dir, exist_ok=True)
    os.makedirs(close_dir, exist_ok=True)
    body = {"M": bpy.data.objects.get("UMA_Human_Male"),
            "F": bpy.data.objects.get("UMA_Human_Female")}
    body_v = {tag: evaluated_mesh(body[tag])[0] for tag in "MF"}
    frames = build_slot_frames(body_v)
    game_cache = {}

    def game_body(tag, hide):
        key = (tag, hide)
        if key not in game_cache:
            slot = (frames.get(tag) or {}).get(hide)
            game_cache[key] = (body_with_slot_removed(body[tag], slot)
                               if slot is not None else None)
        return game_cache[key]

    def activate(tag, row):
        """Show this race's body - with the hidden slot's region removed when the item is HIDE-OK."""
        for gb0 in game_cache.values():
            if gb0 is not None:
                gb0.hide_render = True
        h = row.get("hide") or {}
        gb = None
        if h.get("decision") == "HIDE-OK" and h.get("slot") in ("Hands", "Feet", "Legs"):
            gb = game_body(tag, h["slot"])
        for other in "MF":
            body[other].hide_render = (other != tag) or (gb is not None and other == tag)
        if gb is not None:
            gb.hide_render = False
        return gb

    # UMA slot bodies face -Y (verified in a render; the toe-extent heuristic is wrong because the
    # heel is longer than the toe box).
    front_sign = {"M": -1.0, "F": -1.0}
    garments = [o for o in bpy.data.objects
                if o.type == "MESH" and not o.name.startswith("UMA_Human")]

    for o in garments:
        o.hide_render = True
    for tag in "MF":
        body[tag].hide_render = False
        tag_rows = [r for r in rows if r.get("tag") == tag]
        # ---- tiles: framed on the garment bbox + 25 % margin
        for r in tag_rows:
            if force and ("%s|%s" % (r["item"], r["tag"])) not in force:
                continue
            ob = bpy.data.objects.get(r["object"])
            if ob is None:
                continue
            activate(tag, r)
            ob.hide_render = False
            lo, hi = garment_bounds(ob)
            for view in ("front", "back"):
                look = frame_box(cam, lo, hi, view, 1.25)
                path = os.path.join(tile_dir, "%s_%s_%s.png" % (r["item"], r["tag"], view))
                render_view(cam, look, view, path, 320, front_sign[tag])
            ob.hide_render = True
        # ---- BAD/CLOSE close-ups: framed on the garment, same rig
        for r in tag_rows:
            if r["verdict"] == "GOOD":
                continue
            if force and ("%s|%s" % (r["item"], r["tag"])) not in force:
                continue
            ob = bpy.data.objects.get(r["object"])
            if ob is None:
                continue
            activate(tag, r)
            ob.hide_render = False
            lo, hi = garment_bounds(ob)
            for view in ("front", "side", "back"):
                look = frame_box(cam, lo, hi, view, 1.25)
                path = os.path.join(close_dir, "%s_%s_%s.png" % (r["item"], r["tag"], view))
                render_view(cam, look, view, path, 800, front_sign[tag])
            which = r.get("deciding_metric") or "crumple"
            copy = heatmap_setup(ob, r, which)
            ob.hide_render = True
            look = frame_box(cam, lo, hi, "front", 1.25)
            render_view(cam, look, "front", os.path.join(
                close_dir, "%s_%s_heat.png" % (r["item"], r["tag"])), 800, front_sign[tag])
            bpy.data.objects.remove(copy, do_unlink=True)
            ob.hide_render = True
        # ---- shoes / gloves: one side (left foot / left hand), 3 angles, penetration dots
        for r in tag_rows:
            if r.get("class") not in ("shoes", "gloves"):
                continue
            if force and ("%s|%s" % (r["item"], r["tag"])) not in force:
                continue
            ob = bpy.data.objects.get(r["object"])
            if ob is None:
                continue
            activate(tag, r)
            ob.hide_render = False
            v, _p, _e = evaluated_mesh(ob)
            lo, hi = v.min(axis=0), v.max(axis=0)
            if float(hi[0] - lo[0]) > 0.15:      # a pair: keep the +X (character left) half
                sel = v[:, 0] > (lo[0] + hi[0]) / 2.0
                lv = v[sel] if int(sel.sum()) >= 3 else v
            else:
                lv = v
            llo, lhi = lv.min(axis=0), lv.max(axis=0)
            bt = r.get("body_through") or {}
            dots = bt.get("dots") or []
            radius = 0.006 if r.get("class") == "shoes" else 0.004
            dot_objs = add_dots(dots, radius)
            views = (("front", "left", "bottom") if r.get("class") == "shoes"
                     else ("front", "left", "back"))
            for view in views:
                look = frame_box(cam, llo, lhi, view, 1.25)
                path = os.path.join(close_dir, "%s_%s_left_%s_dots.png"
                                    % (r["item"], r["tag"], view))
                render_view(cam, look, view, path, 800, front_sign[tag])
            remove_dots(dot_objs)
            ob.hide_render = True
    print("RENDER_DONE tiles=%s closeups=%s" % (tile_dir, close_dir), flush=True)










