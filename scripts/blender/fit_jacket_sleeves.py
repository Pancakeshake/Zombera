"""PROTOTYPE: put the authored Brown_Leather_Jacket sleeves ON the arms without bunching them.

Opt-in only; new file.  Does not import or change any pipeline default.  Run by hand:

  blender --background clothes-fit/build302/steps/03-assemble/assembled.blend \
      --python scripts/blender/fit_jacket_sleeves.py -- \
      --out artifacts/jacketsleeves/out/Brown_Leather_Jacket.blend \
      --report artifacts/jacketsleeves/out/Brown_Leather_Jacket.json

Pipeline:
  1. SEGMENT by geodesic distance from the two cuff boundary rings.  The ring where the contour opens
     into the torso is the armhole; report torso / sleeve_L / sleeve_R / blend vertex counts.
  2. TORSO: uniform scale from the source torso width to the body's shoulder width, centre X/Y, seat so
     the authored front hem lands at 1.02 m (between the 1.04 waistband and 0.90).  No collar-to-hem
     scale, no hem pin.
  3. SLEEVES: each sleeve has its own PCA/centre axis (armhole ring -> cuff centre).  Translate the
     armhole centre to the body shoulder joint, rotate the axis onto LeftArm->LeftHand, twist the
     sleeve's front onto the body's front, stretch along the axis so the cuff centre lands on the wrist,
     and taper the radius to arm radius + margin per station.  The armhole region is blended between the
     two transforms with a cosine falloff, so the one connected shell stays closed.
  4. WEIGHTS from the body (nearest-face inverse-distance), bounded conform for far vertices, 8 mm
     clearance, winding fix + outward island orientation.  Then the fit's OWN verify() and gates.gate_fit.

Textures survive because the new mesh copies the source UV layer, material slots and per-face material
indices; the material datablock carries its packed image.
"""

import argparse
import heapq
import importlib.util
import json
import math
import os
import sys
from collections import defaultdict

import bpy
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(HERE))
if HERE not in sys.path:
    sys.path.insert(0, HERE)

_spec = importlib.util.spec_from_file_location(
    "equip_fit_module", os.path.join(HERE, "EquipClothesOnUmaBody.py"))
fit = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(fit)

ITEM = "Brown_Leather_Jacket"
HEM_TARGET = 1.02
CLEARANCE = 0.008
CONFORM_LIMIT = 0.045
BOUNDARY_LIMIT = 0.010
ARM_MARGIN = 0.020


def log(msg=""):
    print(msg, flush=True)


def parse_args():
    argv = sys.argv
    sep = argv.index("--") if "--" in argv else len(argv)
    p = argparse.ArgumentParser(prog="fit_jacket_sleeves")
    p.add_argument("--item", default=ITEM)
    p.add_argument("--src", default="", help="source object name")
    p.add_argument("--out", default="")
    p.add_argument("--report", default="")
    p.add_argument("--d0", type=float, default=0.0,
                   help="armhole geodesic distance from the cuff (0 = measured)")
    p.add_argument("--margin", type=float, default=ARM_MARGIN)
    p.add_argument("--hem", type=float, default=HEM_TARGET)
    p.add_argument("--no-conform", action="store_true")
    return p.parse_args(argv[sep + 1:])


def unhide_all():
    def clear(lc):
        lc.exclude = False
        lc.hide_viewport = False
        try:
            lc.collection.hide_viewport = False
            lc.collection.hide_render = False
        except Exception:
            pass
        for ch in lc.children:
            clear(ch)
    clear(bpy.context.view_layer.layer_collection)
    for c in bpy.data.collections:
        c.hide_viewport = False
    for o in bpy.data.objects:
        o.hide_viewport = False
        try:
            o.hide_set(False)
        except Exception:
            pass
    bpy.context.view_layer.update()


def torso_width(points, centre_x):
    """fit-diag 10-band torso width; median of bands no wider than 72% of the widest (arms)."""
    zs = [p.z for p in points]
    zlo, zhi = min(zs), max(zs)
    h = max(zhi - zlo, 1e-6)
    bands = []
    for k in range(10):
        z0, z1 = zlo + h * k / 10.0, zlo + h * (k + 1) / 10.0
        bd = [p for p in points if z0 <= p.z <= z1]
        if len(bd) < 4:
            continue
        xs = [p.x for p in bd]
        ys = [p.y for p in bd]
        bands.append({"w": max(xs) - min(xs), "cy": (min(ys) + max(ys)) / 2.0})
    if not bands:
        return None, None
    xmax = max(b["w"] for b in bands)
    torso = [b for b in bands if b["w"] <= 0.72 * xmax] or bands
    torso.sort(key=lambda b: b["w"])
    pick = torso[len(torso) // 2]
    return pick["w"], pick["cy"]


def boundary_loops(polys):
    ef = defaultdict(list)
    for fi, f in enumerate(polys):
        n = len(f)
        for a in range(n):
            i, j = f[a], f[(a + 1) % n]
            k = (i, j) if i < j else (j, i)
            ef[k].append(fi)
    badj = defaultdict(set)
    for (i, j), fs in ef.items():
        if len(fs) == 1:
            badj[i].add(j)
            badj[j].add(i)
    seen, loops = set(), []
    for s in sorted(badj):
        if s in seen:
            continue
        comp, st = [], [s]
        seen.add(s)
        while st:
            v = st.pop()
            comp.append(v)
            for w in badj[v]:
                if w not in seen:
                    seen.add(w)
                    st.append(w)
        if len(comp) >= 3:
            loops.append(comp)
    return loops


def geodesic(seeds, tris, points):
    adj = defaultdict(list)
    for tri in tris:
        n = len(tri)
        for a in range(n):
            i, j = tri[a], tri[(a + 1) % n]
            d = (points[i] - points[j]).length
            adj[i].append((j, d))
            adj[j].append((i, d))
    dist = [1e9] * len(points)
    q = []
    for s in seeds:
        dist[s] = 0.0
        heapq.heappush(q, (0.0, s))
    while q:
        d, v = heapq.heappop(q)
        if d > dist[v] + 1e-9:
            continue
        for w, l in adj[v]:
            nd = d + l
            if nd < dist[w] - 1e-9:
                dist[w] = nd
                heapq.heappush(q, (nd, w))
    return dist


def uv_charts(src):
    """UV-chart islands: faces connected across edges whose UVs match on both endpoints.

    This is the authored armhole seam.  On the jacket it separates the torso panels (charts spanning
    both sides) from two side-specific sleeve charts per side, which is a much sharper segmentation
    than geodesic distance: the front/hem panels are geodesically close to the cuff through the
    pocket, but they are not in the sleeve's UV chart.
    """
    me = src.data
    uv = me.uv_layers.active
    if uv is None:
        return [], {}
    uv = uv.data
    corners = []
    for p in me.polygons:
        corners.append([(me.loops[li].vertex_index, uv[li].uv.copy()) for li in p.loop_indices])
    edge_rows = defaultdict(list)
    for fi, cc in enumerate(corners):
        n = len(cc)
        for a in range(n):
            i, ui = cc[a]
            j, uj = cc[(a + 1) % n]
            k = (i, j) if i < j else (j, i)
            if i < j:
                edge_rows[k].append((fi, i, ui, j, uj))
            else:
                edge_rows[k].append((fi, j, uj, i, ui))
    fadj = defaultdict(set)
    for k, rows in edge_rows.items():
        if len(rows) != 2:
            continue
        (f0, i0, u00, j0, u01), (f1, i1, u10, j1, u11) = rows
        if (u00 - u10).length < 1e-4 and (u01 - u11).length < 1e-4:
            fadj[f0].add(f1)
            fadj[f1].add(f0)
    seen, isl = set(), []
    for s in range(len(me.polygons)):
        if s in seen:
            continue
        comp, st = [], [s]
        seen.add(s)
        while st:
            f = st.pop()
            comp.append(f)
            for g in fadj[f]:
                if g not in seen:
                    seen.add(g)
                    st.append(g)
        isl.append(comp)
    face_to_isl = {}
    for ii, comp in enumerate(isl):
        for f in comp:
            face_to_isl[f] = ii
    return isl, face_to_isl


def sleeve_uv_weights(src, cx, cuffs):
    """Per-vertex sleeve weight from the fraction of incident faces in that side's sleeve UV charts."""
    isl, face_to_isl = uv_charts(src)
    if not isl:
        return None
    me = src.data
    verts = [src.matrix_world @ v.co for v in me.vertices]
    vfaces = defaultdict(list)
    for fi, p in enumerate(me.polygons):
        for v in p.vertices:
            vfaces[v].append(fi)
    chosen = {}
    info = {}
    for side in ("L", "R"):
        loop = set(cuffs[side])
        scores = defaultdict(int)
        for fi, p in enumerate(me.polygons):
            if any(v in loop for v in p.vertices):
                scores[face_to_isl[fi]] += 1
        cands = []
        for ii, score in scores.items():
            ids = set()
            for fi in isl[ii]:
                ids.update(me.polygons[fi].vertices)
            vs = [verts[i] for i in ids]
            xlo, xhi = min(p.x for p in vs), max(p.x for p in vs)
            zlo, zhi = min(p.z for p in vs), max(p.z for p in vs)
            # side-specific, reaches from cuff into the sleeve, substantial
            if not ((xlo - cx) * (xhi - cx) > 0.0):
                continue
            if zlo > -0.20 or zhi < 0.15 or len(isl[ii]) < 18:
                continue
            cands.append((score, len(isl[ii]), ii, xlo, xhi, zlo, zhi))
        cands.sort(reverse=True)
        chosen[side] = [row[2] for row in cands[:2]]
        info[side] = [{"island": row[2], "faces": len(isl[row[2]]), "cuff_hits": row[0],
                       "x": [row[3], row[4]], "z": [row[5], row[6]]} for row in cands[:2]]
    w = []
    for i in range(len(me.vertices)):
        fs = vfaces.get(i, [])
        if not fs:
            w.append((0.0, 0.0))
            continue
        nl = sum(1 for fi in fs if face_to_isl[fi] in chosen["L"])
        nr = sum(1 for fi in fs if face_to_isl[fi] in chosen["R"])
        w.append((nl / float(len(fs)), nr / float(len(fs))))
    return w, chosen, info
    c = sum(points, Vector()) / len(points)
    xx = xy = xz = yy = yz = zz = 0.0
    for p in points:
        d = p - c
        xx += d.x * d.x; xy += d.x * d.y; xz += d.x * d.z
        yy += d.y * d.y; yz += d.y * d.z; zz += d.z * d.z
    m = ((xx, xy, xz), (xy, yy, yz), (xz, yz, zz))
    v = Vector((0.2, 0.1, 1.0)).normalized()
    for _ in range(200):
        w = Vector((sum(m[0][k] * v[k] for k in range(3)),
                    sum(m[1][k] * v[k] for k in range(3)),
                    sum(m[2][k] * v[k] for k in range(3))))
        if w.length < 1e-12:
            break
        v = w.normalized()
    return c, v


def smooth_series(vals, passes=2):
    out = list(vals)
    for _ in range(max(0, passes)):
        nxt = list(out)
        for i in range(1, len(out) - 1):
            nxt[i] = (out[i - 1] + 2.0 * out[i] + out[i + 1]) / 4.0
        out = nxt
    return out


def arm_radius_series(body_pts, shoulder, hand, stations=17, near=0.14):
    axis = hand - shoulder
    length = axis.length
    vals = []
    for k in range(stations):
        t0 = k / float(stations - 1)
        acc = []
        for p in body_pts:
            t = (p - shoulder).dot(axis) / max(length * length, 1e-12)
            if abs(t - t0) > 0.035:
                continue
            d = (p - (shoulder + axis * t)).length
            if d <= near:
                acc.append(d)
        if acc:
            acc.sort()
            vals.append(acc[int(0.60 * (len(acc) - 1))])
        else:
            vals.append(vals[-1] if vals else 0.055)
    return smooth_series(vals, 2), length


def frame(axis, front=Vector((0.0, -1.0, 0.0))):
    u = axis.normalized()
    x = front - u * front.dot(u)
    if x.length < 1e-8:
        x = Vector((1.0, 0.0, 0.0)) - u * u.x
    x.normalize()
    y = u.cross(x)
    y.normalize()
    return x, y, u


def build_centerline(points, dist, allowed, cuff_ids, dmax=0.64, bins=17):
    """Follow the sleeve tube from cuff to armhole as a polyline of geodesic-shell centroids.

    The jacket sleeve is baggy and bent, so a straight cuff->seam line is up to 10 cm off the tube and
    a radial mask around it either misses the sleeve or keeps the side panel.  Growing the centreline
    shell by shell, each shell constrained to stay near the previous centre, follows the actual tube.
    """
    c0 = sum((points[i] for i in cuff_ids), Vector()) / len(cuff_ids)
    centres = [c0]
    prev = c0
    prev_dir = None
    for k in range(1, bins + 1):
        d = dmax * k / float(bins)
        shell = []
        for i in allowed:
            if abs(dist[i] - d) > 0.035:
                continue
            if (points[i] - prev).length <= 0.16:
                shell.append(i)
        if len(shell) >= 3:
            c = sum((points[i] for i in shell), Vector()) / len(shell)
        elif prev_dir is not None:
            c = prev + prev_dir * (dmax / bins)
        else:
            c = prev
        direction = c - prev
        if direction.length > 1e-6:
            prev_dir = direction.normalized()
        centres.append(c)
        prev = c
    # smooth the polyline, keeping the end points
    for _ in range(2):
        nxt = list(centres)
        for k in range(1, len(centres) - 1):
            nxt[k] = (centres[k - 1] + 2.0 * centres[k] + centres[k + 1]) / 4.0
        centres = nxt
    segs = []
    arc = 0.0
    for k in range(len(centres) - 1):
        a, b = centres[k], centres[k + 1]
        length = (b - a).length
        if length < 1e-9:
            continue
        segs.append({"a": a, "b": b, "len": length, "arc": arc, "u": (b - a).normalized()})
        arc += length
    return centres, segs, arc


def nearest_polyline(p, segs):
    best = (1e9, 0, 0.0, 0.0)
    for k, s in enumerate(segs):
        ab = s["b"] - s["a"]
        t = max(0.0, min(1.0, (p - s["a"]).dot(ab) / max(ab.length_squared, 1e-12)))
        q = s["a"] + ab * t
        r = (p - q).length
        if r < best[0]:
            best = (r, k, t, s["arc"] + t * s["len"])
    return best


def build_tube_map(points, dist, allowed, cuff_ids, shoulder, hand, body_pts, margin, dmax=0.64):
    centres, segs, total = build_centerline(points, dist, allowed, cuff_ids, dmax=dmax)
    v = (hand - shoulder).normalized()
    l_arm = (hand - shoulder).length
    k_axis = l_arm / max(total, 1e-6)

    # local source radius and target arm radius at stations along the polyline
    ns = 13
    src_r = []
    for k in range(ns):
        lo = total * k / float(ns)
        hi = total * (k + 1) / float(ns)
        acc = []
        for i in allowed:
            r, _si, _t, s = nearest_polyline(points[i], segs)
            if lo - 0.02 <= s <= hi + 0.02:
                acc.append(r)
        if acc:
            acc.sort()
            src_r.append(acc[len(acc) // 2])
        else:
            src_r.append(0.055)
    src_r = smooth_series(src_r, 2)
    arm_r, _ = arm_radius_series(body_pts, shoulder, hand, stations=ns)
    # s runs CUFF -> ARMHOLE, while the body arm radius table runs SHOULDER -> WRIST, so reverse it.
    kr = [max(0.55, min(2.30, (arm_r[ns - 1 - k] + margin) / max(src_r[k], 1e-6)))
          for k in range(ns)]
    kr = smooth_series(kr, 2)
    return {"centres": centres, "segs": segs, "total": total, "k_axis": k_axis,
            "v": v, "src_r": src_r, "arm_r": list(reversed(arm_r)),
            "target_r": [max(0.02, r + margin) for r in reversed(arm_r)],
            "kr": kr, "used_n": len(allowed), "shoulder": shoulder}


def tube_weight(p, m, w_uv, r_in=0.90, r_out=1.00):
    if w_uv <= 0.0:
        return 0.0
    r, _k, _t, _s = nearest_polyline(p, m["segs"])
    if r >= r_out:
        return 0.0
    if r <= r_in:
        return w_uv
    return w_uv * (1.0 - smoothstep(r_in, r_out, r))


def apply_tube_map(p, m, shoulder):
    r, k, t, s = nearest_polyline(p, m["segs"])
    seg = m["segs"][k]
    q = seg["a"] + (seg["b"] - seg["a"]) * t
    radial = p - q
    xs, ys, us = frame(seg["u"])
    xt, yt, ut = frame(m["v"])
    a = radial.dot(xs)
    b = radial.dot(ys)
    theta = math.atan2(b, a)
    ns = len(m["target_r"])
    f = max(0.0, min(1.0, s / max(m["total"], 1e-9))) * (ns - 1)
    i0 = min(ns - 1, int(math.floor(f)))
    i1 = min(ns - 1, i0 + 1)
    frac = f - i0
    target_r = m["target_r"][i0] * (1.0 - frac) + m["target_r"][i1] * frac
    # Put the sleeve ON the arm as a tube: keep the angular position, replace the source radial
    # distance by arm radius + margin.  Preserving the authored (flattened) radius turned the
    # sleeve into a wing when its wide axis rotated into the frontal plane.
    s_target = (m["total"] - s) * m["k_axis"]
    return (m["shoulder"] + m["v"] * s_target
            + (xt * math.cos(theta) + yt * math.sin(theta)) * target_r)


def make_sleeve_map(src_points, dist, d0, cuff_ids, shoulder, hand, body_pts, margin, sleeve_ids,
                    seam_ids):
    return build_tube_map(src_points, dist, sleeve_ids, cuff_ids, shoulder, hand, body_pts, margin)


def cosine_weight(d, d0, width):
    if d <= d0:
        return 1.0
    if d >= d0 + width:
        return 0.0
    return 0.5 * (1.0 + math.cos(math.pi * (d - d0) / width))


def smoothstep(e0, e1, x):
    if e1 <= e0:
        return 1.0 if x <= e0 else 0.0
    t = max(0.0, min(1.0, (x - e0) / (e1 - e0)))
    return t * t * (3.0 - 2.0 * t)


def sleeve_weight(p, m, d, d0, blend, r_in=0.105, r_out=0.16):
    t = (p - m["cs"]).dot(m["u"])
    if t < -0.05 or t > m["l_src"] + 0.05:
        return 0.0
    r = (p - m["cs"] - m["u"] * t).length
    if r >= r_out:
        return 0.0
    w_rad = 1.0 if r <= r_in else 1.0 - smoothstep(r_in, r_out, r)
    return cosine_weight(d, d0, blend) * w_rad


def radial_factor(p, m, r_in=0.085, r_out=0.125):
    """Keep the sleeve tube, not the torso side panel that shares the same UV chart at the shoulder."""
    t = (p - m["cs"]).dot(m["u"])
    if t < -0.05 or t > m["l_src"] + 0.05:
        return 0.0
    r = (p - m["cs"] - m["u"] * t).length
    if r >= r_out:
        return 0.0
    if r <= r_in:
        return 1.0
    return 1.0 - smoothstep(r_in, r_out, r)


def bounded_conform(points, bvh, boundary, threshold=0.075, limit=CONFORM_LIMIT):
    moved = 0
    worst = 0.0
    for i, p in enumerate(points):
        loc, nor, idx, dist = bvh.find_nearest(p, 0.60)
        if loc is None or nor is None:
            continue
        signed = (p - loc).dot(nor)
        if signed <= threshold:
            continue
        cap = BOUNDARY_LIMIT if i in boundary else limit
        delta = min(cap, signed - 0.06)
        if delta <= 0.0:
            continue
        points[i] = p - nor * delta
        moved += 1
        worst = max(worst, delta)
    return points, {"moved": moved, "worst": worst}


def face_center_clear(points, tris, bvh, standoff, rounds=2, gain=0.6):
    moved = set()
    worst = 0.0
    for _ in range(max(0, rounds)):
        push = [Vector((0.0, 0.0, 0.0)) for _ in points]
        count = 0
        for tri in tris:
            c = sum((points[i] for i in tri), Vector()) / len(tri)
            loc, nor, idx, dist = bvh.find_nearest(c, 0.60)
            if loc is None or nor is None:
                continue
            signed = (c - loc).dot(nor)
            if signed >= standoff:
                continue
            delta = nor * ((standoff - signed) * gain)
            if delta.length > 0.03:
                continue
            count += 1
            for i in tri:
                push[i] += delta
        if not count:
            break
        for i, d in enumerate(push):
            if d.length > 1e-9:
                points[i] += d
                moved.add(i)
                worst = max(worst, d.length)
    return points, {"faces": count if rounds else 0, "vertices": len(moved), "worst": worst}


def make_object(src, name, points, tris, rig, body, per_vertex, body_group_names,
                max_influences, collection, set_name):
    mesh = bpy.data.meshes.new(name)
    inverse = body.matrix_world.inverted()
    mesh.from_pydata([tuple(inverse @ p) for p in points], [], [tuple(t) for t in tris])
    mesh.update()
    for mat in src.data.materials:
        mesh.materials.append(mat)
    for pi, sp in enumerate(src.data.polygons):
        if pi < len(mesh.polygons):
            mesh.polygons[pi].material_index = min(sp.material_index,
                                                     max(0, len(mesh.materials) - 1))
            mesh.polygons[pi].use_smooth = sp.use_smooth
    # THE UV LAYER IS THE TEXTURE.  Dropping it makes the material sample (0,0) and renders flat.
    if src.data.uv_layers.active is not None:
        src_uv = src.data.uv_layers.active
        uv = mesh.uv_layers.new(name=src_uv.name)
        for pi, sp in enumerate(src.data.polygons):
            mp = mesh.polygons[pi]
            for li, sli in zip(mp.loop_indices, sp.loop_indices):
                uv.data[li].uv = src_uv.data[sli].uv
    obj = bpy.data.objects.new(name, mesh)
    set_coll = fit.set_collection(collection, set_name)
    set_coll.objects.link(obj)
    obj.matrix_world = body.matrix_world.copy()

    created = {}
    unweighted = 0
    for i, blend in enumerate(per_vertex):
        if not blend:
            unweighted += 1
            continue
        for gi, w in blend.items():
            gname = body_group_names.get(gi)
            if gname is None:
                continue
            vg = created.get(gname) or obj.vertex_groups.new(name=gname)
            created[gname] = vg
            vg.add([i], w, "REPLACE")
    bone_names = {b.name for b in rig.data.bones}
    unresolved = sorted(n for n in created if n not in bone_names)
    obj.parent = rig
    obj.parent_type = "OBJECT"
    obj.matrix_parent_inverse = rig.matrix_world.inverted()
    obj.matrix_world = body.matrix_world.copy()
    mod = obj.modifiers.new(name="Armature", type="ARMATURE")
    mod.object = rig
    mod.use_vertex_groups = True
    stats = {"source": src.name, "vertices": len(mesh.vertices), "unweighted": unweighted,
             "groups": len(created), "unresolved": len(unresolved), "rig": rig.name,
             "max_influences": max_influences}
    return obj, stats


def main():
    args = parse_args()
    item = args.item
    src_name = args.src or item
    log("=" * 96)
    log("JACKET SLEEVE FIT (prototype) | %s from %s" % (item, bpy.data.filepath))
    log("=" * 96)
    unhide_all()
    body = bpy.data.objects.get("UMA_Human_Male")
    rig = bpy.data.objects.get("Hips")
    src = bpy.data.objects.get(src_name)
    if body is None or rig is None or src is None:
        raise SystemExit("missing body/rig/source: %r / %r / %r" % (body, rig, src))
    L = fit.measure_body(body, rig)
    body_bvh = fit.body_bvh(body)
    body_group_names = {vg.index: vg.name for vg in body.vertex_groups}
    body_pts = body_bvh["verts"]

    pts0 = [src.matrix_world @ v.co for v in src.data.vertices]
    tris = [tuple(p.vertices) for p in src.data.polygons]
    e0 = fit.extents(pts0)
    cx0 = (e0[0] + e0[1]) / 2.0
    swidth, s_cy = torso_width(pts0, cx0)
    if swidth is None:
        raise SystemExit("could not measure source torso width")
    bwidth = 2.0 * L["shoulder_half_width"]
    scale = max(0.3, min(1.6, bwidth / max(swidth, 1e-6)))
    pivot = Vector(((e0[0] + e0[1]) / 2.0, (e0[2] + e0[3]) / 2.0, e0[4]))
    pts = [pivot + (p - pivot) * scale for p in pts0]
    e = fit.extents(pts)
    lower = [p for p in pts if p.z <= e[4] + 0.35 * (e[5] - e[4])]
    lc = (min(p.x for p in lower), max(p.x for p in lower),
          min(p.y for p in lower), max(p.y for p in lower))
    b_cy = L["torso_centre_y"]
    off = Vector((L["centre_x"] - (lc[0] + lc[1]) / 2.0,
                  b_cy - (lc[2] + lc[3]) / 2.0, L["shoulder_top_z"] - e[5]))
    pts = [p + off for p in pts]
    e = fit.extents(pts)
    hem_uniform = fit.hem_level(pts, L["centre_x"], 0.6 * L["shoulder_half_width"])
    dz = args.hem - hem_uniform
    pts = [p + Vector((0.0, 0.0, dz)) for p in pts]
    e = fit.extents(pts)
    hem = fit.hem_level(pts, L["centre_x"], 0.6 * L["shoulder_half_width"])
    log("placement: scale %.4f (body shoulder width %.4f / source torso %.4f)" %
        (scale, bwidth, swidth))
    log("  centre offset x %+.4f y %+.4f; hem %.4f -> %.4f (dz %+.4f), top %.4f, waist %.4f" %
        (off.x, off.y, hem_uniform, hem, dz, e[5], L["lower_back"].z - 0.03))

    loops = boundary_loops(tris)
    cuffs = {}
    for c in loops:
        ctr0 = sum((pts0[i] for i in c), Vector()) / len(c)
        if len(c) == 20 and ctr0.z < e0[4] + 0.20 * (e0[5] - e0[4]):
            side = "L" if ctr0.x > cx0 else "R"
            cuffs[side] = c
    log("segmentation: %d boundary loops %s; cuff rings L=%d R=%d" %
        (len(loops), sorted((len(c) for c in loops), reverse=True),
         len(cuffs.get("L", [])), len(cuffs.get("R", []))))
    if len(cuffs) != 2:
        raise SystemExit("could not identify both cuff rings: %r" % sorted(cuffs))
    dist = {}
    for side in ("L", "R"):
        dist[side] = geodesic(cuffs[side], tris, pts)
    # ARMHOLE = the ring where the geodesic contour stops being a tube and opens into the torso.
    # Measured on this jacket: tube radius ~0.03-0.06 m through D 0.50, then 0.079 at 0.54, 0.095 at
    # 0.58, and the torso at 0.64+.  D0=0.60 is the last narrow ring before that opening.
    d0 = args.d0 or 0.60

    uv_w = sleeve_uv_weights(src, cx0, cuffs)
    if uv_w is None:
        raise SystemExit("source has no UV charts - sleeve segmentation needs the authored armhole seam")
    wL = [row[0] for row in uv_w[0]]
    wR = [row[1] for row in uv_w[0]]
    uv_chosen = uv_w[1]
    uv_info = uv_w[2]
    log("  UV sleeve charts: L %s | R %s" %
        ([row["island"] for row in uv_info["L"]], [row["island"] for row in uv_info["R"]]))

    maps = {}
    for side in ("L", "R"):
        shoulder = L["left_arm"] if side == "L" else L["right_arm"]
        hand = L["left_hand"] if side == "L" else L["right_hand"]
        sleeve_ids = [i for i, w in enumerate(wL if side == "L" else wR) if w >= 0.30]
        maps[side] = make_sleeve_map(pts, dist[side], d0, cuffs[side],
                                      shoulder, hand, body_pts, args.margin,
                                      sleeve_ids, [])
    # tube mask on the chart weight (the chart alone includes the whole side panel)
    wL = [tube_weight(pts[i], maps["L"], wL[i]) for i in range(len(pts))]
    wR = [tube_weight(pts[i], maps["R"], wR[i]) for i in range(len(pts))]
    # one refinement with the tube-only vertices, so the radius table is not polluted by the panel
    for side in ("L", "R"):
        shoulder = L["left_arm"] if side == "L" else L["right_arm"]
        hand = L["left_hand"] if side == "L" else L["right_hand"]
        ww = wL if side == "L" else wR
        sleeve_ids = [i for i, w in enumerate(ww) if w >= 0.5]
        maps[side] = make_sleeve_map(pts, dist[side], d0, cuffs[side],
                                      shoulder, hand, body_pts, args.margin,
                                      sleeve_ids, [])
    wL = [tube_weight(pts[i], maps["L"], wL[i]) for i in range(len(pts))]
    wR = [tube_weight(pts[i], maps["R"], wR[i]) for i in range(len(pts))]
    for side in ("L", "R"):
        m = maps[side]
        ends = m["centres"][0], m["centres"][-1]
        u = ends[1] - ends[0]
        log("  sleeve %s: tube %d pts | %d segments | source axis %.2f deg | polyline %.4f -> %.4f m | "
            "axis scale %.4f | radial scale %.2f..%.2f" %
            (side, m["used_n"], len(m["segs"]),
             math.degrees(math.asin(max(-1.0, min(1.0, -u.normalized().z)))),
             m["total"], (L["left_hand"] - L["left_arm"]).length, m["k_axis"],
             min(m["kr"]), max(m["kr"])))

    seg = []
    for i in range(len(pts)):
        w = max(wL[i], wR[i])
        side = "L" if wL[i] >= wR[i] else "R"
        if w >= 0.5:
            seg.append("sleeve_" + side)
        elif w > 1e-4:
            seg.append("blend_" + side)
        else:
            seg.append("torso")
    counts = defaultdict(int)
    for s in seg:
        counts[s] += 1
    log("  vertex counts: torso %d, sleeve_L %d, sleeve_R %d, blend_L %d, blend_R %d" %
        (counts["torso"], counts["sleeve_L"], counts["sleeve_R"],
         counts["blend_L"], counts["blend_R"]))

    baked = []
    max_shift = 0.0
    for i, p in enumerate(pts):
        q = p
        for side, w in (("L", wL[i]), ("R", wR[i])):
            if w <= 0.0:
                continue
            m = maps[side]
            target = apply_tube_map(p, m, L["left_arm"] if side == "L" else L["right_arm"])
            q = q * (1.0 - w) + target * w
        baked.append(q)
        max_shift = max(max_shift, (q - p).length)
    log("sleeve transform: %d verts moved, max shift %.4f m" %
        (sum(1 for a, b in zip(pts, baked) if (a - b).length > 1e-5), max_shift))
    pts = baked

    boundary = set()
    for c in loops:
        boundary.update(c)
    if not args.no_conform:
        pts, cstats = bounded_conform(pts, body_bvh["bvh"], boundary)
        log("bounded conform: %d vertices, worst %.4f m (limit %.3f, boundary %.3f, threshold 0.075)" %
            (cstats["moved"], cstats["worst"], CONFORM_LIMIT, BOUNDARY_LIMIT))
    else:
        cstats = {"moved": 0, "worst": 0.0}
    pts, pen = fit.clear_penetration(pts, body_bvh["bvh"], CLEARANCE)
    log("clearance: %d moved, worst %.4f m, %d skipped (standoff %.3f)" %
        (pen["moved"], pen["worst"], pen["skipped"], CLEARANCE))
    pts, fclear = face_center_clear(pts, tris, body_bvh["bvh"], CLEARANCE)
    log("face-centre clearance: %d vertices, worst %.4f m" %
        (fclear["vertices"], fclear["worst"]))
    hem_final = fit.hem_level(pts, L["centre_x"], 0.6 * L["shoulder_half_width"])
    log("front hem after transforms/conform/clearance: %.4f m (target %.3f)" %
        (hem_final, args.hem))

    per_vertex, unmatched = fit.transfer_weights(pts, body_bvh, 4)
    per_vertex = fit.smooth_weights_spatial(per_vertex, pts, 2, 4, radius=0.02)
    log("weights: %d/%d matched, %d unmatched" % (len(pts) - unmatched, len(pts), unmatched))

    collection = bpy.data.collections.get("Weighted_Optimised_Clothes_Male")
    if collection is None:
        collection = bpy.data.collections.new("Weighted_Optimised_Clothes_Male")
        bpy.context.scene.collection.children.link(collection)
    name = item + "_M"
    old = bpy.data.objects.get(name)
    if old is not None:
        me = old.data
        bpy.data.objects.remove(old, do_unlink=True)
        if me is not None and me.users == 0:
            bpy.data.meshes.remove(me)
    set_name = fit.garment_set_name(src.name) + "_M"
    obj, stats = make_object(src, name, pts, tris, rig, body, per_vertex, body_group_names,
                             4, collection, set_name)
    flipped, nfaces = fit.fix_winding(obj)
    bverts = body_bvh["verts"]
    centroid = sum(bverts, Vector()) / max(1, len(bverts))
    facing = fit.orient_islands_outward(obj, centroid, log)
    # diagnostic groups (not bone names): render_side can colour exactly what moved
    for label in ("torso", "sleeve_L", "sleeve_R", "blend_L", "blend_R"):
        ids = [i for i, s in enumerate(seg) if s == label]
        if ids:
            vg = obj.vertex_groups.new(name="SEG_" + label)
            vg.add(ids, 1.0, "REPLACE")
    log("wrote %s: %d verts, %d groups, %d unweighted; winding flipped %d/%d; %s" %
        (obj.name, stats["vertices"], stats["groups"], stats["unweighted"],
         flipped, nfaces, facing))

    groups = [("Male", rig, body, [(obj, stats)])]
    checks = fit.verify(groups, {body.name: body_bvh})
    passed = sum(1 for v in checks.values() if v)
    failed = sorted(k for k, v in checks.items() if not v)
    log("  %d / %d checks passed" % (passed, len(checks)))
    if failed:
        log("  FAILED: %s" % ", ".join(failed))
    report_text = "\n".join(["sources : %s" % src.name,
                             "  %d / %d checks passed" % (passed, len(checks)),
                             "DONE_EQUIP verdict=%s" % ("PASS" if not failed else "FAIL")])
    gate_ok, gate_detail = False, "gates.py not importable"
    try:
        sys.path.insert(0, os.path.join(REPO, "scripts", "complete-asset"))
        import gates
        gate_ok, gate_detail = gates.gate_fit(report_text, [src.name], ["Male"])
    except Exception as exc:
        gate_detail = "gate_fit error: %s" % exc
    log("  gates.gate_fit: %s - %s" % ("PASS" if gate_ok else "FAIL", gate_detail))

    # texture provenance (the prototype's last failure mode on other garments)
    tex = {"uv_layer": src.data.uv_layers.active.name if src.data.uv_layers.active else None,
           "uv_transferred": obj.data.uv_layers.active is not None,
           "materials": [m.name for m in obj.data.materials if m],
           "images": []}
    for m in obj.data.materials:
        if m is None or not m.use_nodes:
            continue
        for n in m.node_tree.nodes:
            if n.type == "TEX_IMAGE" and n.image is not None:
                tex["images"].append({"node": n.name, "image": n.image.name,
                                      "size": list(n.image.size),
                                      "packed": n.image.packed_file is not None,
                                      "filepath": n.image.filepath})

    result = {
        "item": item, "source": src.name, "blend_input": bpy.data.filepath,
        "body": {"arm_angle_deg": L["arm_angle_deg"],
                 "shoulder_half_width_m": L["shoulder_half_width"],
                 "shoulder_top_z_m": L["shoulder_top_z"],
                 "arm_len_m": (L["left_hand"] - L["left_arm"]).length,
                 "left_arm": list(L["left_arm"]), "left_hand": list(L["left_hand"]),
                 "right_arm": list(L["right_arm"]), "right_hand": list(L["right_hand"])},
        "segmentation": {"loops": sorted((len(c) for c in loops), reverse=True),
                         "cuff_L_n": len(cuffs.get("L", [])),
                         "cuff_R_n": len(cuffs.get("R", [])),
                         "d0_m": d0, "uv_sleeve_charts": uv_info,
                         "counts": dict(counts), "vertices": len(pts)},
        "placement": {"scale": scale, "source_torso_width_m": swidth,
                      "body_shoulder_width_m": bwidth, "offset_xy": [off.x, off.y],
                      "hem_uniform_m": hem_uniform, "hem_seated_m": hem,
                      "hem_final_m": hem_final, "dz_m": dz,
                      "top_z_m": e[5]},
        "sleeves": {},
        "conform": cstats, "clearance": pen, "face_clearance": fclear,
        "weights": {"matched": len(pts) - unmatched, "unmatched": unmatched},
        "winding": {"flipped": flipped, "faces": nfaces, "facing": facing},
        "checks": {k: bool(v) for k, v in checks.items()},
        "checks_passed": passed, "checks_total": len(checks), "checks_failed": failed,
        "gate_fit": {"ok": bool(gate_ok), "detail": gate_detail},
        "stats": stats, "texture": tex,
    }
    for side in ("L", "R"):
        m = maps[side]
        u = m["centres"][-1] - m["centres"][0]
        xs, ys, us = frame(m["segs"][0]["u"])
        xt, yt, ut = frame(m["v"])
        result["sleeves"][side] = {
            "sleeve_vertices": m["used_n"], "centreline_segments": len(m["segs"]),
            "centreline": [list(c) for c in m["centres"]],
            "cuff_centre_m": list(m["centres"][0]),
            "armhole_centre_m": list(m["centres"][-1]),
            "source_axis": list(u.normalized()), "target_axis": list(m["v"]),
            "source_angle_deg": math.degrees(math.asin(max(-1.0, min(1.0, -u.normalized().z)))),
            "target_angle_deg": math.degrees(math.asin(max(-1.0, min(1.0, -m["v"].z)))),
            "source_len_m": m["total"], "target_len_m": (L["left_hand"] - L["left_arm"]).length,
            "axis_scale": m["k_axis"], "radial_scale_min": min(m["kr"]),
            "radial_scale_max": max(m["kr"]),
            "twist_deg": math.degrees(math.atan2(xs.dot(yt), xs.dot(xt))),
            "source_radius_m": m["src_r"], "arm_radius_m": m["arm_r"],
            "radial_scale_by_station": m["kr"],
        }
    if args.report:
        os.makedirs(os.path.dirname(os.path.abspath(args.report)), exist_ok=True)
        with open(args.report, "w", encoding="utf-8") as fh:
            json.dump(result, fh, indent=1)
    if args.out:
        out = os.path.abspath(args.out)
        os.makedirs(os.path.dirname(out), exist_ok=True)
        bpy.context.preferences.filepaths.save_version = 0
        bpy.ops.wm.save_as_mainfile(filepath=out)
        log("SAVED %s (%.1f MB)" % (out, os.path.getsize(out) / 1024 / 1024))
    log("DONE_JACKET_SLEEVES verdict=%s" % ("PASS" if not failed else "FAIL"))


if __name__ == "__main__":
    main()
