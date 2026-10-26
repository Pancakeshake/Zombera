"""Body-shell gloves: the SHAPE comes from UMA's own hand, the LOOK from the authored glove.

Why this exists. Two earlier attempts moved the authored glove's fingers onto the body hand and
failed: the sources are authored flat/open with a 42-62 mm tip spread against the body's 92 mm, so
their fingers cannot sit on the curled hand without tearing (artifacts/glovefit/diag.md,
artifacts/glovefit2/REPORT.md). This is the third approach, standard for tight gloves in games:

  1. take the body's own hand surface (vertices weighted mainly to Hand / HandFinger bones),
  2. cut it at the fitted authored glove's own cuff line, so the authored length and cuff survive,
  3. offset outward along the normals by a per-item thickness,
  4. simplify only if the body's hand region is over the authored glove's poly_budget (1000),
  5. UV-unwrap it,
  6. copy the body's weights verbatim (nearest body vertex, same bones, sums exactly 1.0).

Then transfer the authored glove's basecolor / roughness onto it TWO ways:

  * the palm, back and cuff keep a Cycles selected-to-active ray bake from the authored glove
    (unwarped - the digits never need to be moved for this any more);
  * each digit is transferred PARAMETRICALLY, with no ray casting between the meshes. Both the
    authored source finger tube and the shell finger are parametrised by (t, theta): t is the
    normalised arc length along that finger's own chain, theta the angle around the tube measured
    from the same world dorsal (back-of-hand) direction. A (t, theta) grid is rasterised over the
    source tube carrying its own UVs, the shell's UV texels are projected back to (t, theta) through
    their 3D position, and the source maps are sampled at the matching (t, theta). Fingertips clamp
    t near 1; a short smooth band at the knuckle blends into the ray-baked palm.

The finger normal maps are dropped to flat (0.5, 0.5, 1) -- a tangent-space normal transferred
through a different (t, theta) parameterisation has no reliable tangent frame to rotate into, and
flat is cleaner than a wrong one.

Boxing_Gloves is deliberately out of scope: its authored padded volume IS the asset, and a
body-surface shell at a few millimetres cannot reproduce a boxing glove's padding.

Usage:
  blender --background <blend> --python scripts/blender/fit_glove_bodyshell.py -- \
      --out artifacts/gloveshell2/out --items Fire_Mans_Gloves --races M

Read-only. The input blend is opened --background and never saved over; outputs are new files.
"""
import os
import sys
import json
import math
import argparse

import bpy
import bmesh
import numpy as np
from mathutils import Vector, Matrix
from mathutils.bvhtree import BVHTree
from mathutils.kdtree import KDTree

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
DEFAULT_BLEND = os.path.join(ROOT, "artifacts", "finished-fits", "finished-fits.blend")
DEFAULT_OUT = os.path.join(ROOT, "artifacts", "gloveshell2", "out")
DIGITS = ("01", "02", "03", "04", "05")       # UMA: 01-04 fingers, 05 thumb
THICKNESS = {
    "Surgical_Gloves": 0.0010,
    "Black_Tactical_Gloves": 0.0015,
    "Rubber_Gloves": 0.0020,
    "Brown_Leather_Gloves": 0.0020,
    "Fire_Mans_Gloves": 0.0025,
    "Swat_Gloves": 0.0025,
}
BUDGET = {  # items.py poly_budget for the glove rows
    "Black_Tactical_Gloves": 1000, "Brown_Leather_Gloves": 1000,
    "Fire_Mans_Gloves": 1000, "Rubber_Gloves": 1000,
    "Surgical_Gloves": 1000, "Swat_Gloves": 1000,
}
BAKE_RES = 1024
PAD_PX = 512
PARAM_NT = 512          # (t, theta) grid resolution along the digit
PARAM_NTH = 256         # around the digit (theta wraps)
PARAM_T0 = 0.05         # knuckle blend band start, in normalised digit arc length
PARAM_T1 = 0.16         # fully parametric from here distal


def log(*a):
    print(*a, flush=True)


def rest_pose():
    for ob in bpy.data.objects:
        if ob.type == "ARMATURE":
            ob.data.pose_position = "REST"
            for pb in ob.pose.bones:
                pb.matrix_basis = Matrix.Identity(4)
    bpy.context.view_layer.update()


def world_verts(ob):
    mw = ob.matrix_world
    return np.array([tuple(mw @ v.co) for v in ob.data.vertices], dtype=np.float64)


def world_polys(ob):
    return [tuple(p.vertices) for p in ob.data.polygons]


def world_edges(ob):
    return [tuple(e.vertices) for e in ob.data.edges]


def bone_seg(rig, name):
    b = rig.data.bones.get(name)
    if b is None:
        return None
    return (np.array(tuple(rig.matrix_world @ b.head_local)),
            np.array(tuple(rig.matrix_world @ b.tail_local)))


def dist_to_seg(p, a, b):
    ab = b - a
    t = np.clip(np.dot(p - a, ab) / max(float(np.dot(ab, ab)), 1e-12), 0.0, 1.0)
    return float(np.linalg.norm(p - (a + ab * t))), float(t)


def chain_points(rig, side, digit):
    names = ["%sHandFinger%s_%02d" % (side, digit, k) for k in (1, 2, 3)]
    segs = [bone_seg(rig, n) for n in names]
    if any(s is None for s in segs):
        return None
    return [segs[0][0]] + [s[1] for s in segs]


def chain_radius(rig, body_v, side, digit):
    names = ["%sHandFinger%s_%02d" % (side, digit, k) for k in (1, 2, 3)]
    pts = chain_points(rig, side, digit)
    if pts is None:
        return 0.008
    ds = []
    for p in body_v:
        d = min(dist_to_seg(p, pts[k], pts[k + 1])[0] for k in range(3))
        if d < 0.030:
            ds.append(d)
    return float(np.mean(ds)) if ds else 0.008


def palm_dir(rig, side):
    """A consistent palm/back reference used for BOTH the authored tube and the body chain.

    Same construction as glove_place_v2.hand_frame's `palm` column: the arm direction and the
    thumb-base offset define an `across`, and palm = fingers x across. Its absolute sign is
    irrelevant - what matters is that the same world vector is used on both sides of the warp, so
    a knuckle pad on the authored glove's back stays on the body hand's back.
    """
    hand = rig.data.bones.get(side + "Hand")
    arm = rig.data.bones.get(side + "Arm")
    if hand is None or arm is None:
        return np.array([0.0, 0.0, 1.0])
    mw = rig.matrix_world
    wrist = np.array(tuple(mw @ hand.head_local))
    arm_head = np.array(tuple(mw @ arm.head_local))
    fingers = wrist - arm_head
    if np.linalg.norm(fingers) < 1e-9:
        return np.array([0.0, 0.0, 1.0])
    fingers /= np.linalg.norm(fingers)
    bases = []
    for d in ("01", "02", "03", "04"):
        b = rig.data.bones.get("%sHandFinger%s_01" % (side, d))
        if b is not None:
            bases.append(np.array(tuple(mw @ b.head_local)))
    thumb = rig.data.bones.get("%sHandFinger05_01" % side)
    if len(bases) < 3 or thumb is None:
        return np.array([0.0, 0.0, 1.0])
    thumb_base = np.array(tuple(mw @ thumb.head_local))
    centroid = np.mean(bases, axis=0)
    across = thumb_base - centroid
    across = across - fingers * float(np.dot(across, fingers))
    if np.linalg.norm(across) < 1e-9:
        return np.array([0.0, 0.0, 1.0])
    across /= np.linalg.norm(across)
    palm = np.cross(fingers, across)
    n = np.linalg.norm(palm)
    return palm / n if n > 1e-9 else np.array([0.0, 0.0, 1.0])


def pca_axis(P):
    if len(P) < 3:
        return None
    C = P - P.mean(axis=0)
    w, v = np.linalg.eigh(C.T @ C)
    return v[:, int(np.argmax(w))]


def smoothstep(a, b, x):
    if b <= a:
        return 1.0 if x >= b else 0.0
    t = min(1.0, max(0.0, (x - a) / (b - a)))
    return t * t * (3.0 - 2.0 * t)


def vsmoothstep(a, b, x):
    t = np.clip((np.asarray(x, dtype=np.float64) - a) / max(b - a, 1e-12), 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


def chain_sample(pts, t):
    """Point and tangent at normalised arc length t on a 3-segment polyline."""
    segs = [(pts[k + 1] - pts[k]) for k in range(3)]
    lens = [float(np.linalg.norm(s)) for s in segs]
    L = sum(lens)
    s = min(max(t, 0.0), 1.0) * L
    acc = 0.0
    for k, ln in enumerate(lens):
        if s <= acc + ln or k == 2:
            u = (s - acc) / max(ln, 1e-12)
            u = min(max(u, 0.0), 1.0)
            return pts[k] + segs[k] * u, segs[k] / max(ln, 1e-12)
        acc += ln
    return pts[-1], segs[-1] / max(lens[-1], 1e-12)


def split_components(n, edges, min_verts=30):
    parent = list(range(n))

    def find(x):
        while parent[x] != x:
            parent[x] = parent[parent[x]]
            x = parent[x]
        return x

    for a, b in edges:
        ra, rb = find(a), find(b)
        if ra != rb:
            parent[ra] = rb
    groups = {}
    for i in range(n):
        groups.setdefault(find(i), []).append(i)
    return [np.array(v, dtype=np.int64) for v in groups.values() if len(v) >= min_verts]


# ------------------------------------------------------------------------------------------------
# 1-4. cut the body hand at the authored cuff, offset, budget, weights
# ------------------------------------------------------------------------------------------------
def glove_cuff_side(glove_v, glove_edges, wrist, axis, body_cx):
    """Per side: proximal limit of the fitted authored glove along the hand axis.

    A glove can be several disconnected islands per hand (Black_Tactical is 463 + 38 + 19 verts
    per side: shell, cuff band and a small trim). Taking the last island made the cut 8 mm short,
    so ALL islands on a side are aggregated before the cuff is measured.
    """
    groups = {"L": [], "R": []}
    for part in split_components(len(glove_v), glove_edges):
        side = "L" if float(glove_v[part, 0].mean()) > body_cx else "R"
        groups[side].append(part)
    out = {}
    for side, parts in groups.items():
        if not parts:
            continue
        idx = np.concatenate(parts)
        t = (glove_v[idx] - wrist[side]) @ axis[side]
        # 1st percentile: the cuff is a ring; a stray wrinkle must not become the cut.
        out[side] = {"indices": idx, "cuff_t": float(np.percentile(t, 1.0)),
                     "t_min": float(t.min()), "t_max": float(t.max())}
    return out


def body_hand_faces(body, body_v, rig, side, other, wrist, axis, cuff_t):
    """Faces of the body's hand/forearm surface that belong to `side`, distal to the cuff."""
    mw = body.matrix_world
    gname = {g.index: g.name for g in body.vertex_groups}
    hand_bones = {side + "Hand"}
    for d in DIGITS:
        for k in (1, 2, 3):
            hand_bones.add("%sHandFinger%s_%02d" % (side, d, k))
    side_segs = [bone_seg(rig, side + "ForeArm"), bone_seg(rig, side + "Hand")]
    for d in DIGITS:
        pts = chain_points(rig, side, d)
        if pts:
            side_segs += [(pts[k], pts[k + 1]) for k in range(3)]
    other_segs = [bone_seg(rig, other + "ForeArm"), bone_seg(rig, other + "Hand")]
    for d in DIGITS:
        pts = chain_points(rig, other, d)
        if pts:
            other_segs += [(pts[k], pts[k + 1]) for k in range(3)]
    side_segs = [s for s in side_segs if s is not None]
    other_segs = [s for s in other_segs if s is not None]

    def nearest(p, segs):
        return min(dist_to_seg(p, a, b)[0] for a, b in segs)

    n = len(body_v)
    ds = np.full(n, 1e9)
    do = np.full(n, 1e9)
    t = (body_v - np.array(wrist)) @ np.array(axis)
    for i, p in enumerate(body_v):
        ds[i] = nearest(p, side_segs)
        do[i] = nearest(p, other_segs)
    lower = cuff_t - 0.06
    cand = (ds < 0.15) & (ds <= do + 1e-6) & (t >= lower)

    seed = np.zeros(n, dtype=bool)
    for v in body.data.vertices:
        tot = sum(g.weight for g in v.groups)
        hw = sum(g.weight for g in v.groups if gname.get(g.group) in hand_bones)
        if tot > 1e-9 and hw / tot >= 0.5 and cand[v.index]:
            seed[v.index] = True
    if not seed.any():
        raise RuntimeError("no hand seed on %s" % side)

    adj = [[] for _ in range(n)]
    for a, b in world_edges(body):
        if cand[a] and cand[b]:
            adj[a].append(b)
            adj[b].append(a)
    seen = seed.copy()
    stack = list(np.flatnonzero(seed))
    while stack:
        i = stack.pop()
        for j in adj[i]:
            if not seen[j]:
                seen[j] = True
                stack.append(j)

    faces = []
    for poly in body.data.polygons:
        vs = list(poly.vertices)
        if all(seen[v] for v in vs):
            faces.append(vs)
    if not faces:
        raise RuntimeError("no faces selected on %s" % side)
    return faces, seen, float(ds[seen].max() if seen.any() else 0.0)


def make_side_bmesh(body_v, faces, axis, cuff_point, thickness):
    bm = bmesh.new()
    vmap = {}
    for vi in sorted({v for f in faces for v in f}):
        v = bm.verts.new(tuple(body_v[vi]))
        vmap[vi] = v
    bm.verts.index_update()
    for f in faces:
        try:
            bm.faces.new([vmap[v] for v in f])
        except ValueError:
            pass
    bm.normal_update()
    before = bm.copy()
    geom = bm.verts[:] + bm.edges[:] + bm.faces[:]
    bmesh.ops.bisect_plane(bm, geom=geom, plane_co=Vector(tuple(cuff_point)),
                           plane_no=Vector(tuple(axis)), clear_inner=True, clear_outer=False)
    bm.normal_update()
    if bm.verts:
        ts = [float((np.array(tuple(v.co)) - np.array(tuple(cuff_point))) @ np.array(tuple(axis)))
              for v in bm.verts]
        if min(ts) < -0.01:
            bm.free()
            bm = before
            geom = bm.verts[:] + bm.edges[:] + bm.faces[:]
            bmesh.ops.bisect_plane(bm, geom=geom, plane_co=Vector(tuple(cuff_point)),
                                   plane_no=Vector(tuple(axis)), clear_inner=False, clear_outer=True)
            bm.normal_update()
    else:
        bm.free()
        bm = before
    loose = [v for v in bm.verts if not v.link_faces]
    if loose:
        bmesh.ops.delete(bm, geom=loose, context="VERTS")
    bm.normal_update()
    for v in bm.verts:
        v.co = v.co + v.normal * thickness
    bm.normal_update()
    return bm


def object_from_bmesh(name, bm):
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    me.update()
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    return ob


def copy_weights_from_body(ob, body, body_v):
    kd = KDTree(len(body_v))
    for i, p in enumerate(body_v):
        kd.insert(Vector(tuple(p)), i)
    kd.balance()
    gname = {g.index: g.name for g in body.vertex_groups}
    names = set()
    for v in body.data.vertices:
        for g in v.groups:
            names.add(gname[g.group])
    groups = {n: (ob.vertex_groups.get(n) or ob.vertex_groups.new(name=n)) for n in names}
    for v in ob.data.vertices:
        p = ob.matrix_world @ v.co
        hits = kd.find_n(p, 12)
        picked = None
        for _co, idx, _d in hits:
            if body.data.vertices[idx].groups:
                picked = body.data.vertices[idx]
                break
        weights = {}
        if picked is not None:
            for g in picked.groups:
                weights[gname[g.group]] = weights.get(gname[g.group], 0.0) + g.weight
        if not weights:
            weights = {"%sHand" % ("Left" if p.x > 0 else "Right"): 1.0}
        # One vertex must not be driven by two different finger chains: keep the chain whose
        # total weight is largest and drop the others. (The body's own weights are already
        # per-chain; this only cleans a nearest-vertex cross-boundary sample.)
        chains = {}
        for n, w in weights.items():
            if "HandFinger" in n:
                key = n.split("_")[0]
                chains[key] = chains.get(key, 0.0) + w
        if chains:
            keep = max(chains, key=chains.get)
            weights = {n: w for n, w in weights.items()
                       if "HandFinger" not in n or n.split("_")[0] == keep}
        tot = sum(weights.values())
        if tot <= 1e-12:
            weights = {"%sHand" % ("Left" if p.x > 0 else "Right"): 1.0}
            tot = 1.0
        for n, w in weights.items():
            groups[n].add([v.index], w / tot, "REPLACE")
    # verify and normalise exactly (float32 vertex weights)
    for v in ob.data.vertices:
        s = sum(g.weight for g in v.groups)
        if s <= 1e-12:
            continue
        if abs(s - 1.0) > 1e-7:
            for g in v.groups:
                g.weight = g.weight / s


def unwrap(ob):
    bpy.ops.object.select_all(action="DESELECT")
    ob.select_set(True)
    bpy.context.view_layer.objects.active = ob
    if not ob.data.uv_layers:
        ob.data.uv_layers.new(name="UVMap")
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.smart_project(angle_limit=1.15, island_margin=0.006)
    bpy.ops.object.mode_set(mode="OBJECT")
    bpy.context.view_layer.update()


def decimate_to(ob, budget):
    faces = len(ob.data.polygons)
    if faces <= budget * 1.05:
        return faces, faces
    ratio = max(0.05, budget / float(faces))
    bpy.ops.object.select_all(action="DESELECT")
    ob.select_set(True)
    bpy.context.view_layer.objects.active = ob
    mod = ob.modifiers.new("budget", "DECIMATE")
    mod.decimate_type = "COLLAPSE"
    mod.ratio = ratio
    mod.use_collapse_triangulate = True
    bpy.ops.object.modifier_apply(modifier=mod.name)
    bpy.context.view_layer.update()
    return faces, len(ob.data.polygons)


def build_shell(item, tag, body, rig, glove, body_v, glove_v, glove_e):
    thickness = THICKNESS.get(item, 0.002)
    budget = BUDGET.get(item, 1000)
    mw = body.matrix_world
    cx = float((body_v[:, 0].min() + body_v[:, 0].max()) / 2.0)
    wrist = {}
    axis = {}
    for side in ("Left", "Right"):
        hb = rig.data.bones[side + "Hand"]
        fb = rig.data.bones[side + "HandFinger03_03"]
        skey = "L" if side == "Left" else "R"
        wrist[skey] = np.array(tuple(rig.matrix_world @ hb.head_local))
        tip = np.array(tuple(rig.matrix_world @ fb.tail_local))
        axis[skey] = (tip - wrist[skey]) / np.linalg.norm(tip - wrist[skey])
    cuffs = glove_cuff_side(glove_v, glove_e, wrist, axis, cx)
    side_obs = []
    info = {"item": item, "tag": tag, "thickness_mm": 1000.0 * thickness,
            "budget": budget, "sides": {}}
    for side, other in (("Left", "Right"), ("Right", "Left")):
        skey = "L" if side == "Left" else "R"
        if skey not in cuffs:
            raise RuntimeError("%s %s: no authored glove component on side %s" % (item, tag, skey))
        cuff_t = cuffs[skey]["cuff_t"]
        cuff_point = wrist[skey] + axis[skey] * cuff_t
        faces, seen, maxd = body_hand_faces(body, body_v, rig, side, other, wrist[skey],
                                            axis[skey], cuff_t)
        bm = make_side_bmesh(body_v, faces, axis[skey], cuff_point, thickness)
        ob = object_from_bmesh("%s_%s_%s_part" % (item, tag, skey), bm)
        side_obs.append(ob)
        info["sides"][skey] = {"cuff_t_mm": 1000.0 * cuff_t,
                               "body_hand_faces": len(faces),
                               "selected_max_bone_dist_mm": 1000.0 * maxd,
                               "part_faces": len(ob.data.polygons)}
        log("SHELL_PART %s %s %s cuff_t=%.1fmm faces=%d part_faces=%d" %
            (item, tag, skey, 1000.0 * cuff_t, len(faces), len(ob.data.polygons)))
    # join the two hands into one pair object, exactly like the shipped pair objects
    bpy.ops.object.select_all(action="DESELECT")
    for ob in side_obs:
        ob.select_set(True)
    bpy.context.view_layer.objects.active = side_obs[0]
    bpy.ops.object.join()
    ob = bpy.context.view_layer.objects.active
    ob.name = "SHELL_%s_%s" % (item, tag)
    ob.data.name = ob.name
    pre, post = decimate_to(ob, budget)
    info["faces_before_budget"] = pre
    info["faces_after_budget"] = post
    copy_weights_from_body(ob, body, body_v)
    unwrap(ob)
    for p in ob.data.polygons:
        p.use_smooth = True
    info["verts"] = len(ob.data.vertices)
    info["polys"] = len(ob.data.polygons)
    sums = [sum(g.weight for g in v.groups) for v in ob.data.vertices]
    info["weight_sum_min"] = float(min(sums))
    info["weight_sum_max"] = float(max(sums))
    info["weight_sum_bad"] = int(sum(1 for s in sums if abs(s - 1.0) > 1e-6))
    info["uv_layers"] = [uv.name for uv in ob.data.uv_layers]
    log("SHELL %s %s verts=%d polys=%d (budget %d, was %d) weights %.6f..%.6f bad=%d" %
        (item, tag, info["verts"], info["polys"], budget, pre,
         info["weight_sum_min"], info["weight_sum_max"], info["weight_sum_bad"]))
    return ob, info


# ------------------------------------------------------------------------------------------------
# parametric (t, theta) finger transfer -- no ray casting between the meshes on the digits
# ------------------------------------------------------------------------------------------------
def dorsal_dir(rig, side):
    """World direction of the back of the hand.

    `palm_dir`'s absolute sign is arbitrary but IDENTICAL on both sides of the transfer, so a
    global flip cancels: what matters is that source and shell measure theta from the same vector.
    """
    return -np.asarray(palm_dir(rig, side), dtype=np.float64)


def make_bake_source(item, tag, glove):
    """A bake-only copy of the authored glove in world space, UNWARPED.

    The digits no longer need to be mapped onto the body for the ray bake, so the palm/back/cuff
    are baked from the authored geometry exactly as fitted. This removes the 87-degree tube
    rotations and overlapping tubes that produced the shattered finger texels.
    """
    gw = world_verts(glove)
    me = glove.data.copy()
    ob = bpy.data.objects.new("%s_%s_bakesrc" % (item, tag), me)
    bpy.context.scene.collection.objects.link(ob)
    ob.matrix_world = Matrix.Identity(4)
    for i, v in enumerate(me.vertices):
        v.co = Vector(tuple(gw[i]))
    me.update()
    return ob


def chain_frame(rig, side, digit):
    pts = chain_points(rig, side, digit)
    if pts is None:
        return None
    pts = [np.asarray(p, dtype=np.float64) for p in pts]
    lens = [float(np.linalg.norm(pts[k + 1] - pts[k])) for k in range(3)]
    L = sum(lens)
    if L < 1e-9:
        return None
    d = pts[3] - pts[0]
    return {"pts": pts, "lens": lens, "cum": [0.0, lens[0], lens[0] + lens[1]], "L": L,
            "dir": d / max(float(np.linalg.norm(d)), 1e-12)}


def polyline_project_k(pts, P):
    """Nearest point on a polyline: (dist, t, q, tangent, segment index)."""
    n = len(P)
    best_d = np.full(n, 1e9)
    best_t = np.zeros(n)
    best_q = np.zeros((n, 3))
    best_T = np.zeros((n, 3))
    best_k = np.zeros(n, dtype=np.int32)
    pts = [np.asarray(p, dtype=np.float64) for p in pts]
    lens = [float(np.linalg.norm(pts[k + 1] - pts[k])) for k in range(len(pts) - 1)]
    L = sum(lens)
    if L < 1e-12:
        return best_d, best_t, best_q, best_T, best_k
    cum = 0.0
    for k, ln in enumerate(lens):
        if ln < 1e-12:
            cum += ln
            continue
        a = pts[k]
        ab = pts[k + 1] - a
        u = np.clip(((P - a) @ ab) / (ln * ln), 0.0, 1.0)
        q = a[None, :] + u[:, None] * ab[None, :]
        d = np.linalg.norm(P - q, axis=1)
        take = d < best_d
        best_d[take] = d[take]
        best_t[take] = (cum + u[take] * ln) / L
        best_q[take] = q[take]
        best_T[take] = ab / ln
        best_k[take] = k
        cum += ln
    return best_d, best_t, best_q, best_T, best_k


def polyline_project(pts, P):
    d, t, q, T, _k = polyline_project_k(pts, P)
    return d, t, q, T


def parallel_theta(C, Q, q, T, k, D):
    """theta about a parallel-transported frame -- no twist along a curved centreline.

    Projecting the fixed dorsal vector onto each local tangent rotates the reference as the
    tangent turns, which folds the (t, theta) map on a bent authored finger. Transporting the
    first frame along the centreline keeps the angle continuous.
    """
    segs = [C[j + 1] - C[j] for j in range(len(C) - 1)]
    lens = [float(np.linalg.norm(s)) for s in segs]
    N = []
    prev = None
    for j, s in enumerate(segs):
        Tj = s / max(lens[j], 1e-12)
        if prev is None:
            nn = np.asarray(D, dtype=np.float64) - Tj * float(np.dot(D, Tj))
        else:
            nn = prev - Tj * float(np.dot(prev, Tj))
        ln = float(np.linalg.norm(nn))
        nn = nn / ln if ln > 1e-9 else np.array([0.0, 0.0, 1.0])
        N.append(nn)
        prev = nn
    Nb = np.array(N)
    Tb = np.array([s / max(lens[j], 1e-12) for j, s in enumerate(segs)])
    Bb = np.cross(Tb, Nb)
    kk = np.clip(k, 0, len(segs) - 1).astype(np.int64)
    rad = Q - q
    Tk = T  # tangent of the chosen segment
    rad = rad - Tk * np.sum(rad * Tk, axis=1, keepdims=True)
    n = Nb[kk]
    b = Bb[kk]
    return np.arctan2(np.sum(rad * b, axis=1), np.sum(rad * n, axis=1))


def chain_project(fr, P):
    """Nearest point on the body finger chain for every row of P."""
    return polyline_project(fr["pts"], P)


def frame_theta(P, Q, T, D):
    """Angle around the tube, measured from D (the same dorsal world vector on both meshes)."""
    T = np.asarray(T, dtype=np.float64)
    if T.ndim == 1:
        T = np.tile(T, (len(P), 1))
    T = T / np.maximum(np.linalg.norm(T, axis=1, keepdims=True), 1e-12)
    D = np.asarray(D, dtype=np.float64)[None, :]
    n = D - T * np.sum(T * D, axis=1, keepdims=True)
    ln = np.linalg.norm(n, axis=1, keepdims=True)
    fallback = np.array([0.0, 0.0, 1.0], dtype=np.float64)[None, :]
    n = np.where(ln > 1e-9, n / np.maximum(ln, 1e-12), fallback)
    b = np.cross(T, n)
    rad = P - Q
    rad = rad - T * np.sum(rad * T, axis=1, keepdims=True)
    return np.arctan2(np.sum(rad * b, axis=1), np.sum(rad * n, axis=1))


def tube_param(Q, fr, D, rounds=2, cut=0.020):
    """(t, theta) for one authored digit, with the palm sheet trimmed off.

    The authored glove's palm is connected to the finger at the knuckle, and a finger-adjacent
    ring of it always falls inside the seed Voronoi cell. Fitting the centreline once, then
    dropping vertices farther than `cut` from it and refitting, leaves the tube. Returns the kept
    rows of Q, their (t, theta), the residual distance and the centreline.
    """
    idx = np.arange(len(Q))
    q = np.zeros_like(Q)
    T = np.zeros_like(Q)
    dist = np.zeros(len(Q))
    C = None
    for r in range(rounds + 1):
        _, u, _, _ = chain_project(fr, Q)
        nb = 8
        edges = np.linspace(0.0, 1.0, nb + 1)
        cents, para = [], []
        for b in range(nb):
            m = (u >= edges[b]) & (u <= edges[b + 1])
            if int(m.sum()) >= 2:
                cents.append(Q[m].mean(axis=0))
                para.append(float(u[m].mean()))
        if len(cents) >= 2:
            C = np.array(cents)[np.argsort(np.asarray(para))]
        else:
            ax = pca_axis(Q)
            if ax is None:
                return idx, Q, np.zeros(len(Q)), np.zeros(len(Q)), dist, C
            if float(np.dot(ax, fr["dir"])) < 0:
                ax = -ax
            c = Q.mean(axis=0)
            C = np.array([c - ax * 0.01, c + ax * 0.01])
        dist, t, q, T, kk = polyline_project_k(C, Q)
        if r >= rounds:
            break
        keep = dist < (cut if r == 0 else 0.014)
        if int(keep.sum()) < max(8, int(0.4 * len(Q))) or int(keep.sum()) == len(Q):
            break
        idx = idx[keep]
        Q = Q[keep]
    lo, hi = np.percentile(t, 1.0), np.percentile(t, 99.0)
    span = max(float(hi - lo), 1e-6)
    t = np.clip((t - lo) / span, 0.0, 1.0)
    # Quantise t to the authored tube's cross-section rings. Per-vertex arc length puts two
    # vertices of the same low-poly ring at slightly different t, which folds the (t, theta)
    # triangles and leaves holes; a shared ring t makes the tube tile the domain.
    nr = int(np.clip(round(len(Q) / 8.0), 3, 8))
    ri = np.clip(np.round(t * (nr - 1)).astype(np.int64), 0, nr - 1)
    cent = np.zeros((nr, 3))
    have = np.zeros(nr, dtype=bool)
    for r in range(nr):
        m = ri == r
        if int(m.sum()) >= 1:
            cent[r] = Q[m].mean(axis=0)
            have[r] = True
    good = np.flatnonzero(have)
    for r in range(nr):
        if not have[r] and len(good) >= 2:
            cent[r] = (np.interp(r, good, cent[good, 0]),
                       np.interp(r, good, cent[good, 1]),
                       np.interp(r, good, cent[good, 2]))
    th = np.zeros(len(Q))
    for r in range(nr):
        m = ri == r
        if not m.any():
            continue
        lo_r = max(0, r - 1)
        hi_r = min(nr - 1, r + 1)
        Tr = cent[hi_r] - cent[lo_r]
        nT = float(np.linalg.norm(Tr))
        Tr = Tr / nT if nT > 1e-9 else np.array([0.0, 0.0, 1.0])
        n = np.asarray(D, dtype=np.float64) - Tr * float(np.dot(D, Tr))
        ln = float(np.linalg.norm(n))
        n = n / ln if ln > 1e-9 else np.array([0.0, 0.0, 1.0])
        b = np.cross(Tr, n)
        rad = Q[m] - cent[r]
        rad = rad - Tr * (rad @ Tr)[:, None]
        th[m] = np.arctan2(rad @ b, rad @ n)
    t = ri / float(nr - 1)
    return idx, Q, t, th, dist, C


def digit_source_index(glove, rig, body_v, body_cx):
    """Per authored-glove vertex: (t, theta) inside its own digit tube, plus the digit key.

    Key = 10 (left) / 20 (right) + digit number.

    Segmentation seeds each authored digit at the authored vertex closest to the matching BODY
    fingertip (the place where five splayed, differently-sized authored fingers are unambiguous),
    assigns by distance to those seeds, then trims the palm sheet off with `tube_param`: the
    authored glove's own weights and the nearest-bone rule both smear one digit across several
    fingers (measured: radial residual 13-20 mm for a ~6 mm tube). t is the authored tube's own
    normalised arc length through a binned centreline, theta is measured about its local tangent
    from the same world dorsal vector used on the shell.
    """
    gw = world_verts(glove)
    n = len(gw)
    vt = np.full(n, np.nan)
    vth = np.full(n, np.nan)
    vkey = np.zeros(n, dtype=np.int32)
    report = {}
    for side, skey in (("Left", "L"), ("Right", "R")):
        chains = {d: chain_points(rig, side, d) for d in DIGITS}
        side_verts = np.flatnonzero(((gw[:, 0] > body_cx) == (side == "Left")))
        # Seed each authored digit at the authored vertex closest to the BODY fingertip.
        # The authored glove is a different (shorter, splayed) hand, so exact proximity to the
        # body bones smears the weight groups across several fingers; the tips are the one place
        # where the five digits are unambiguous.
        seed = {}
        used = set()
        for d in DIGITS:
            if chains[d] is None:
                continue
            tip = chains[d][3]
            best, bestd = None, 1e9
            for i in side_verts:
                dd = float(np.linalg.norm(gw[i] - tip))
                if dd < bestd and int(i) not in used:
                    best, bestd = int(i), dd
            if best is not None and bestd < 0.090:
                seed[d] = best
                used.add(best)
        assigned = {d: [] for d in DIGITS}
        if seed:
            sk = list(seed)
            S = np.array([gw[seed[d]] for d in sk])
            for i in side_verts:
                dd = np.linalg.norm(S - gw[i], axis=1)
                k = int(np.argmin(dd))
                if float(dd[k]) < 0.075:
                    assigned[sk[k]].append(int(i))
        D = dorsal_dir(rig, side)
        for d in DIGITS:
            idx = np.asarray(assigned[d], dtype=np.int64)
            if len(idx) < 8:
                continue
            Q = gw[idx]
            fr = chain_frame(rig, side, d)
            if fr is None:
                continue
            keep, Qk, t, th, dist, C = tube_param(Q, fr, D, rounds=1, cut=0.030)
            if len(keep) < 8:
                continue
            idx = idx[keep]
            key = (10 if side == "Left" else 20) + int(d)
            vt[idx] = t
            vth[idx] = th
            vkey[idx] = key
            L_center = float(np.sum(np.linalg.norm(np.diff(C, axis=0), axis=1)))
            report["%s%s" % (skey, d)] = {
                "n": int(len(idx)), "authored_tube_mm": 1000.0 * L_center,
                "radial_mm": 1000.0 * float(np.mean(dist)),
                "centerline_bins": int(len(C))}
    return vt, vth, vkey, report


def digit_source_triangles(glove, vt, vth, vkey):
    """Authored triangles wholly inside one digit, with (t, theta, u, v) at each corner."""
    me = glove.data
    me.calc_loop_triangles()
    uv = me.uv_layers.active.data
    tris = {}
    for tri in me.loop_triangles:
        vs = list(tri.vertices)
        ls = list(tri.loops)
        key = int(vkey[vs[0]])
        if key == 0 or int(vkey[vs[1]]) != key or int(vkey[vs[2]]) != key:
            continue
        if not all(np.isfinite(vt[v]) for v in vs):
            continue
        row = [(float(vt[v]), float(vth[v]), float(uv[l].uv[0]), float(uv[l].uv[1]))
               for v, l in zip(vs, ls)]
        tris.setdefault(key, []).append(row)
    return tris


def digit_uv_affine(tris):
    """Least-squares affine (t, theta) -> (u, v) for one authored digit.

    The authored atlas lays every finger out as a flat, roughly rectangular strip, so the
    authored UV is an affine function of the tube coordinates. Fitting it directly is smoother
    and complete compared with rasterising a (t, theta) grid from a 15-60 vertex low-poly tube
    (that grid folds and leaves holes on a curved authored finger).
    """
    A, B = [], []
    for tri in tris:
        for t, th, u, v in tri:
            A.append((t, th, 1.0))
            B.append((u, v))
    A = np.asarray(A, dtype=np.float64)
    B = np.asarray(B, dtype=np.float64)
    M, *_ = np.linalg.lstsq(A, B, rcond=None)
    res = np.abs(A @ M - B)
    uv_min = B.min(axis=0)
    uv_max = B.max(axis=0)
    return {"M": M, "res_mean": float(res.mean()), "res_max": float(res.max()),
            "uv_min": uv_min.tolist(), "uv_max": uv_max.tolist(),
            "n_tri": len(tris), "n_corner": len(A)}


def rasterize_digit(tris, nt=PARAM_NT, nth=PARAM_NTH):
    """Rasterise the source tube into a (t, theta) grid carrying its authored UVs."""
    gu = np.zeros((nt, nth), np.float64)
    gv = np.zeros((nt, nth), np.float64)
    ok = np.zeros((nt, nth), dtype=bool)
    for (t0, a0, u0, v0), (t1, a1, u1, v1), (t2, a2, u2, v2) in tris:
        a1 = a0 + ((a1 - a0 + math.pi) % (2.0 * math.pi)) - math.pi
        a2 = a0 + ((a2 - a0 + math.pi) % (2.0 * math.pi)) - math.pi
        den = (a1 - a2) * (t0 - t2) + (t2 - t1) * (a0 - a2)
        if abs(den) < 1e-12:
            continue
        it0 = max(0, int(math.floor(min(t0, t1, t2) * (nt - 1))))
        it1 = min(nt - 1, int(math.ceil(max(t0, t1, t2) * (nt - 1))))
        ia0 = int(math.floor((min(a0, a1, a2) + math.pi) / (2.0 * math.pi) * nth))
        ia1 = int(math.ceil((max(a0, a1, a2) + math.pi) / (2.0 * math.pi) * nth))
        if it1 < it0 or ia1 < ia0:
            continue
        ti = np.arange(it0, it1 + 1)
        ai = np.arange(ia0, ia1 + 1)
        TT = (ti / float(nt - 1))[:, None]
        AA = (-math.pi + (ai + 0.5) * 2.0 * math.pi / nth)[None, :]
        p = ((a1 - a2) * (TT - t2) + (t2 - t1) * (AA - a2)) / den
        q = ((a2 - a0) * (TT - t2) + (t0 - t2) * (AA - a2)) / den
        r = 1.0 - p - q
        inside = (p >= -1e-6) & (q >= -1e-6) & (r >= -1e-6)
        if not inside.any():
            continue
        I = np.ix_(ti, np.mod(ai, nth))
        U = p * u0 + q * u1 + r * u2
        V = p * v0 + q * v1 + r * v2
        gu[I] = np.where(inside, U, gu[I])
        gv[I] = np.where(inside, V, gv[I])
        ok[I] = ok[I] | inside
    filled0 = float(ok.mean())
    for _ in range(80):
        if ok.all():
            break
        acc_u = np.zeros_like(gu)
        acc_v = np.zeros_like(gv)
        cnt = np.zeros_like(gu)
        for shift in (1, -1):
            okn = np.roll(ok, shift, axis=1)
            acc_u += np.roll(np.where(ok, gu, 0.0), shift, axis=1)
            acc_v += np.roll(np.where(ok, gv, 0.0), shift, axis=1)
            cnt += okn
            okn = np.zeros_like(ok)
            pu = np.zeros_like(gu)
            pv = np.zeros_like(gv)
            if shift > 0:
                okn[1:, :] = ok[:-1, :]
                pu[1:, :] = np.where(ok, gu, 0.0)[:-1, :]
                pv[1:, :] = np.where(ok, gv, 0.0)[:-1, :]
            else:
                okn[:-1, :] = ok[1:, :]
                pu[:-1, :] = np.where(ok, gu, 0.0)[1:, :]
                pv[:-1, :] = np.where(ok, gv, 0.0)[1:, :]
            acc_u += pu
            acc_v += pv
            cnt += okn
        fill = (~ok) & (cnt > 0)
        gu[fill] = acc_u[fill] / cnt[fill]
        gv[fill] = acc_v[fill] / cnt[fill]
        ok[fill] = True
    if not ok.all():
        mu = float(gu[ok].mean()) if ok.any() else 0.5
        mv = float(gv[ok].mean()) if ok.any() else 0.5
        gu[~ok] = mu
        gv[~ok] = mv
        ok[:] = True
    return gu, gv, ok, filled0


def sample_param_grid(gu, gv, ok, t, theta, nt=PARAM_NT, nth=PARAM_NTH):
    """Bilinear (t, theta) lookup; t is clamped so the tip rows cap the fingertip."""
    n = len(t)
    x = np.clip(t, 0.0, 1.0) * (nt - 1)
    y = ((theta + math.pi) / (2.0 * math.pi)) * nth - 0.5
    x0 = np.floor(x).astype(np.int64)
    y0 = np.floor(y).astype(np.int64)
    fx = x - x0
    fy = y - y0
    x0 = np.clip(x0, 0, nt - 2)
    x1 = x0 + 1
    y0m = np.mod(y0, nth)
    y1m = np.mod(y0 + 1, nth)
    su = np.zeros(n)
    sv = np.zeros(n)
    sw = np.zeros(n)
    for xi, yi, wgt in ((x0, y0m, (1 - fx) * (1 - fy)), (x1, y0m, fx * (1 - fy)),
                        (x0, y1m, (1 - fx) * fy), (x1, y1m, fx * fy)):
        good = ok[xi, yi]
        su += np.where(good, gu[xi, yi], 0.0) * wgt
        sv += np.where(good, gv[xi, yi], 0.0) * wgt
        sw += np.where(good, wgt, 0.0)
    valid = sw > 1e-6
    u = np.where(valid, su / np.maximum(sw, 1e-12), 0.0)
    v = np.where(valid, sv / np.maximum(sw, 1e-12), 0.0)
    return u, v, valid


def bilinear_image(pix, u, v):
    """Wrap-around bilinear sample of an (h, w, 4) authored image at UV (u, v)."""
    h, w = pix.shape[0], pix.shape[1]
    x = u * w - 0.5
    y = v * h - 0.5
    x0 = np.floor(x).astype(np.int64)
    y0 = np.floor(y).astype(np.int64)
    fx = (x - x0)[:, None]
    fy = (y - y0)[:, None]
    x0m = np.mod(x0, w)
    x1m = np.mod(x0 + 1, w)
    y0m = np.mod(y0, h)
    y1m = np.mod(y0 + 1, h)
    return (pix[y0m, x0m] * (1 - fx) * (1 - fy) + pix[y0m, x1m] * fx * (1 - fy) +
            pix[y1m, x0m] * (1 - fx) * fy + pix[y1m, x1m] * fx * fy)


def authored_images(glove):
    found = {}
    for mat in glove.data.materials:
        if not mat or not mat.use_nodes:
            continue
        for nd in mat.node_tree.nodes:
            if nd.type != "TEX_IMAGE" or nd.image is None:
                continue
            nm = nd.image.name.lower()
            for key in ("basecolor", "roughness", "normal"):
                if key in nm and key not in found:
                    found[key] = nd.image
    return found


def shell_texel_points(shell, res):
    """3D position at every shell UV texel centre, as flat (res*res) indices + points."""
    me = shell.data
    me.calc_loop_triangles()
    if not me.uv_layers:
        return np.zeros(0, np.int64), np.zeros((0, 3))
    uv = me.uv_layers.active.data
    V = world_verts(shell)
    idxs, pts = [], []
    for tri in me.loop_triangles:
        ls = list(tri.loops)
        vs = list(tri.vertices)
        p = [uv[l].uv for l in ls]
        xs = [float(q[0]) * (res - 1) for q in p]
        ys = [float(q[1]) * (res - 1) for q in p]
        x0, x1 = int(math.floor(min(xs))), int(math.ceil(max(xs)))
        y0, y1 = int(math.floor(min(ys))), int(math.ceil(max(ys)))
        x0, y0 = max(0, x0), max(0, y0)
        x1, y1 = min(res - 1, x1), min(res - 1, y1)
        if x1 < x0 or y1 < y0:
            continue
        x = np.arange(x0, x1 + 1)
        y = np.arange(y0, y1 + 1)
        xx, yy = np.meshgrid(x + 0.5, y + 0.5)
        d = (ys[1] - ys[2]) * (xs[0] - xs[2]) + (xs[2] - xs[1]) * (ys[0] - ys[2])
        if abs(d) < 1e-12:
            continue
        a = ((ys[1] - ys[2]) * (xx - xs[2]) + (xs[2] - xs[1]) * (yy - ys[2])) / d
        b = ((ys[2] - ys[0]) * (xx - xs[2]) + (xs[0] - xs[2]) * (yy - ys[2])) / d
        c = 1.0 - a - b
        inside = (a >= -1e-6) & (b >= -1e-6) & (c >= -1e-6)
        if not inside.any():
            continue
        flat = (y[:, None] * res + x[None, :])
        idxs.append(flat[inside])
        P = (a[..., None] * V[vs[0]] + b[..., None] * V[vs[1]] + c[..., None] * V[vs[2]])
        pts.append(P[inside])
    if not idxs:
        return np.zeros(0, np.int64), np.zeros((0, 3))
    return np.concatenate(idxs), np.concatenate(pts)


def parametric_maps(shell, glove, rig, body_v, body_cx, res):
    """Per-shell-texel finger weight + sampled authored basecolor/roughness at (t, theta)."""
    imgs = authored_images(glove)
    if "basecolor" not in imgs or "roughness" not in imgs:
        raise RuntimeError("authored basecolor/roughness image not found on %s" % glove.name)
    flat, P = shell_texel_points(shell, res)
    n = len(flat)
    if n == 0:
        raise RuntimeError("no shell UV texels on %s" % shell.name)
    best_d = np.full(n, 1e9)
    best_t = np.zeros(n)
    best_th = np.zeros(n)
    best_dig = np.zeros(n, dtype=np.int32)
    best_key = np.zeros(n, dtype=np.int32)
    for side in ("Left", "Right"):
        sel = (P[:, 0] > body_cx) if side == "Left" else (P[:, 0] <= body_cx)
        if not sel.any():
            continue
        D = dorsal_dir(rig, side)
        Ps = P[sel]
        for d in DIGITS:
            fr = chain_frame(rig, side, d)
            if fr is None:
                continue
            dvec, tvec, qvec, Tvec = chain_project(fr, Ps)
            r = chain_radius(rig, body_v, side, d)
            thr = max(0.030, 4.0 * r)
            take = (dvec < best_d[sel]) & (dvec < thr)
            if not take.any():
                continue
            sub = np.flatnonzero(sel)[take]
            best_d[sub] = dvec[take]
            best_t[sub] = tvec[take]
            best_dig[sub] = int(d)
            best_key[sub] = (10 if side == "Left" else 20) + int(d)
            best_th[sub] = frame_theta(Ps[take], qvec[take], Tvec[take], D)
    mask = (best_dig > 0) & (best_t > 0.03)
    weight = np.zeros((res, res), np.float32)
    prgb = np.zeros((res, res, 3), np.float32)
    prou = np.zeros((res, res, 3), np.float32)

    vt, vth, vkey, sreport = digit_source_index(glove, rig, body_v, body_cx)
    tris = digit_source_triangles(glove, vt, vth, vkey)
    bpix = None
    rpix = None
    for img, name in ((imgs["basecolor"], "bpix"), (imgs["roughness"], "rpix")):
        w, h = img.size
        arr = np.empty(w * h * 4, np.float32)
        img.pixels.foreach_get(arr)
        arr = arr.reshape(h, w, 4)
        if name == "bpix":
            bpix = arr
        else:
            rpix = arr

    # Per-digit colour profile along t. The authored atlas is fragmented into 46 UV islands and
    # several scattered copies of the hand, so the authored UV is not a continuous function of
    # (t, theta): a full 2D lookup tears into streaks at every island seam (measured 63 % raw
    # (t, theta) coverage, 19 % UV residual). Averaging the authored texels at each t ring
    # through the authored UVs keeps the glove's finger colour/bands and is continuous around
    # theta; theta only shifts the colour slightly via the per-ring spread.
    NB = 32
    profiles = {}
    for key, tl in tris.items():
        pb = np.zeros((NB, 3), np.float64)
        pr = np.zeros((NB, 3), np.float64)
        cnt = np.zeros(NB)
        for tri in tl:
            for t, th, u, v in tri:
                b = min(NB - 1, max(0, int(t * (NB - 1))))
                cu = np.array([u])
                cv = np.array([v])
                pb[b] += bilinear_image(bpix, cu, cv)[0, :3]
                pr[b] += bilinear_image(rpix, cu, cv)[0, :3]
                cnt[b] += 1.0
        good = cnt > 0
        if not good.any():
            continue
        for b in range(NB):
            if cnt[b] > 0:
                pb[b] /= cnt[b]
                pr[b] /= cnt[b]
        gi = np.flatnonzero(good)
        for b in range(NB):
            if not good[b] and len(gi) >= 2:
                pb[b] = [np.interp(b, gi, pb[gi, c]) for c in range(3)]
                pr[b] = [np.interp(b, gi, pr[gi, c]) for c in range(3)]
        profiles[key] = (pb, pr)

    sel = np.flatnonzero(mask)
    w = np.zeros(n)
    sampled = np.zeros(n, dtype=bool)
    # A digit whose authored seed/tube could not be isolated inherits the mean profile of the
    # others rather than falling back to the ray bake (which is what leaves shards).
    if profiles:
        fb_b = np.mean([p[0] for p in profiles.values()], axis=0)
        fb_r = np.mean([p[1] for p in profiles.values()], axis=0)
    else:
        fb_b = fb_r = np.zeros((NB, 3))
    for key in np.unique(best_key[sel]):
        key = int(key)
        pb, pr = profiles.get(key, (fb_b, fb_r))
        m = sel[best_key[sel] == key]
        tt = np.clip(best_t[m], 0.0, 1.0)
        ww = vsmoothstep(PARAM_T0, PARAM_T1, best_t[m])
        x = tt * (NB - 1)
        b0 = np.clip(np.floor(x).astype(np.int64), 0, NB - 2)
        fx = (x - b0)[:, None]
        col_b = pb[b0] * (1 - fx) + pb[b0 + 1] * fx
        col_r = pr[b0] * (1 - fx) + pr[b0 + 1] * fx
        sampled[m] = True
        w[m] = ww
        prgb.reshape(-1, 3)[m] = col_b
        prou.reshape(-1, 3)[m] = col_r
    weight.ravel()[sel[sampled[sel]]] = w[sel[sampled[sel]]]
    stats = {
        "param_texels": int(mask.sum()),
        "param_sampled": int(sampled[sel].sum()),
        "param_empty_pct": 100.0 * float((~sampled[sel]).sum()) / max(1, int(mask.sum())),
        "finger_uv_pct": 100.0 * float(mask.sum()) / max(1, n),
        "blend_band_pct": 100.0 * float(((w > 0.0) & (w < 1.0)).sum()) / max(1, int(mask.sum())),
        "profile_bins": NB,
        "source_digits": sreport,
    }
    return {"weight": weight, "basecolor": prgb, "roughness": prou, "stats": stats}


def source_clearance(src, shell, margin=0.0020):
    """Push the bake SOURCE outside the shell only where the authored surface is inside it.

    A selected-to-active bake casts rays OUT of the target. Where the authored glove is narrower
    than the body hand (Rubber M, Surgical M/F measured 2-6% missed UV texels) those rays leave
    the source behind them and the island is never sampled. The shift is PER VERTEX along that
    vertex's nearest shell normal, and only for vertices closer than `margin`: the old per-hand
    uniform 8.5-13.4 mm shift moved the (unwarped) cuff and strap too, which is what faded the
    Black_Tactical strap. Vertices already outside the shell -- the cuff, and the strap relief --
    are left exactly where the authored glove put them.
    """
    sv = world_verts(shell)
    sp = world_polys(shell)
    bvh = BVHTree.FromPolygons([tuple(v) for v in sv], sp)
    me = src.data
    edges = [tuple(e.vertices) for e in me.edges]
    comps = split_components(len(me.vertices), edges, min_verts=10)
    report = {"shifted_components": 0, "shift_mm": [], "moved_verts": 0}
    for part in comps:
        signed = []
        nors = []
        for vi in part:
            p = np.array(tuple(me.vertices[vi].co))
            loc, nor, _idx, _d = bvh.find_nearest(Vector(tuple(p)), 0.25)
            if loc is None or nor is None:
                signed.append(1.0)
                nors.append(np.array([0.0, 0.0, 1.0]))
                continue
            signed.append(float((p - np.array(tuple(loc))).dot(np.array(tuple(nor)))))
            nors.append(np.array(tuple(nor)))
        deltas = np.clip(margin - np.asarray(signed, dtype=np.float64), 0.0, 0.030)
        moved = 0
        for k, vi in enumerate(part):
            if deltas[k] > 1e-9:
                me.vertices[vi].co += Vector(tuple(nors[k] * float(deltas[k])))
                moved += 1
        if moved:
            report["shifted_components"] += 1
            report["shift_mm"].append(1000.0 * float(deltas.max()))
            report["moved_verts"] += moved
    me.update()
    return report


# ------------------------------------------------------------------------------------------------
# 5. bake basecolor / normal / roughness
# ------------------------------------------------------------------------------------------------
def uv_coverage_mask(ob, res):
    me = ob.data
    me.calc_loop_triangles()
    if not me.uv_layers:
        return np.zeros((res, res), dtype=bool)
    uv = me.uv_layers.active.data
    mask = np.zeros((res, res), dtype=bool)
    for tri in me.loop_triangles:
        try:
            p = [uv[l].uv for l in tri.loops]
        except Exception:
            continue
        xs = [q[0] * (res - 1) for q in p]
        ys = [q[1] * (res - 1) for q in p]
        x0, x1 = int(math.floor(min(xs))), int(math.ceil(max(xs)))
        y0, y1 = int(math.floor(min(ys))), int(math.ceil(max(ys)))
        x0, y0 = max(0, x0), max(0, y0)
        x1, y1 = min(res - 1, x1), min(res - 1, y1)
        if x1 < x0 or y1 < y0:
            continue
        x = np.arange(x0, x1 + 1)
        y = np.arange(y0, y1 + 1)
        xx, yy = np.meshgrid(x + 0.5, y + 0.5)
        d = ((ys[1] - ys[2]) * (xs[0] - xs[2]) + (xs[2] - xs[1]) * (ys[0] - ys[2]))
        if abs(d) < 1e-12:
            continue
        a = ((ys[1] - ys[2]) * (xx - xs[2]) + (xs[2] - xs[1]) * (yy - ys[2])) / d
        b = ((ys[2] - ys[0]) * (xx - xs[2]) + (xs[0] - xs[2]) * (yy - ys[2])) / d
        c = 1.0 - a - b
        inside = (a >= -0.001) & (b >= -0.001) & (c >= -0.001)
        mask[y0:y1 + 1, x0:x1 + 1] |= inside
    return mask


def pad_and_stats(img, res, label, uv_mask):
    arr = np.empty(res * res * 4, dtype=np.float32)
    img.pixels.foreach_get(arr)
    arr = arr.reshape(res, res, 4)
    alpha = arr[..., 3]
    cov = uv_mask
    # A texel is "baked" when the bake wrote alpha there AND it is inside a UV island. Alpha is
    # reliable on the roughness/normal passes (it matched the rasterised UV mask to 0.01 %); the
    # diffuse pass can write alpha over its margin, so `& uv_mask` is what makes the count honest.
    # Black is NOT emptiness: Black_Tactical's basecolor is legitimately black.
    alpha_hit = alpha > 0.5
    if alpha_hit.mean() < 0.01 or alpha_hit.mean() > 0.995:
        hit = cov
    else:
        hit = alpha_hit & cov
    empty = cov & ~hit
    island_empty = 100.0 * float(empty.sum()) / max(1, int(cov.sum()))
    atlas_empty_pre = 100.0 * float((~hit).sum()) / float(res * res)
    valid = hit
    # nearest-colour flood into the padding, bounded: this is stage 2b's rule (pad by nearest
    # colour, never by repeated averaging, which decays brightness and leaves black cores).
    from collections import deque
    flat_rgb = arr[..., :3].reshape(-1, 3)
    validf = valid.reshape(-1)
    dst = np.full((res * res, 3), -1.0, dtype=np.float32)
    dst[validf] = flat_rgb[validf]
    # seed only island-edge texels; interior ones cannot reach unknown texels in one step.
    er = valid.copy()
    er[1:, :] &= valid[:-1, :]
    er[:-1, :] &= valid[1:, :]
    er[:, 1:] &= valid[:, :-1]
    er[:, :-1] &= valid[:, 1:]
    edge = valid & ~er
    dist = np.full(res * res, 10 ** 9, dtype=np.int32)
    q = deque()
    for i in np.flatnonzero(edge.reshape(-1)):
        dist[i] = 0
        q.append(int(i))
    while q:
        i = q.popleft()
        dcur = dist[i]
        if dcur >= PAD_PX:
            continue
        x, y = i % res, i // res
        for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            nx, ny = x + dx, y + dy
            if nx < 0 or ny < 0 or nx >= res or ny >= res:
                continue
            k = ny * res + nx
            if dst[k, 0] < 0.0:
                dst[k] = dst[i]
                dist[k] = dcur + 1
                q.append(k)
    filled = dst.reshape(res, res, 3)
    missing = filled[..., 0] < 0.0
    if missing.any():
        # anything still blank (a fully missed island or a far atlas corner) gets a neutral value
        if label == "normal":
            filled[missing] = (0.5, 0.5, 1.0)
        else:
            filled[missing] = (0.35, 0.35, 0.35)
    arr[..., :3] = filled
    arr[..., 3] = 1.0
    img.pixels.foreach_set(arr.reshape(-1))
    img.update()
    atlas_empty_post = 100.0 * float(missing.sum()) / float(res * res)
    return {"label": label, "uv_covered_pct": 100.0 * float(cov.mean()),
            "island_black_pct": island_empty,
            "atlas_black_pre_pad_pct": atlas_empty_pre,
            "atlas_black_post_pad_pct": atlas_empty_post}


def bake_one(label, bake_type, target, source, res, colorspace, uv_mask, zero_metallic,
             param=None):
    img = bpy.data.images.new("bake_%s_%s" % (target.name, label), width=res, height=res,
                              alpha=True)
    img.colorspace_settings.name = colorspace
    bake_mat = bpy.data.materials.new("bake_%s_mat" % target.name)
    bake_mat.use_nodes = True
    nt = bake_mat.node_tree
    tex_node = nt.nodes.new("ShaderNodeTexImage")
    tex_node.image = img
    nt.nodes.active = tex_node
    saved_target = list(target.data.materials)
    target.data.materials.clear()
    target.data.materials.append(bake_mat)

    added = []
    metallic_saved = []
    for mat in source.data.materials:
        if not mat or not mat.use_nodes:
            continue
        nt_s = mat.node_tree
        node = nt_s.nodes.new("ShaderNodeTexImage")
        node.image = img
        nt_s.nodes.active = node
        added.append((nt_s, node))
        if zero_metallic:
            bsdf = next((n for n in nt_s.nodes if n.type == "BSDF_PRINCIPLED"), None)
            sock = bsdf.inputs.get("Metallic") if bsdf else None
            if sock is not None:
                from_socket = sock.links[0].from_socket if sock.is_linked else None
                val = sock.default_value
                metallic_saved.append((nt_s, sock, from_socket, val))
                if from_socket is not None:
                    nt_s.links.remove(sock.links[0])
                sock.default_value = 0.0

    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 4
    scene.cycles.use_denoising = False
    scene.render.bake.margin = 32
    scene.render.bake.use_clear = True
    source.hide_render = False
    source.hide_viewport = False
    bpy.ops.object.select_all(action="DESELECT")
    target.select_set(True)
    source.select_set(True)
    bpy.context.view_layer.objects.active = target
    kwargs = dict(type=bake_type, use_selected_to_active=True, cage_extrusion=0.080,
                  use_clear=True, margin=32, max_ray_distance=0.20)
    if bake_type == "DIFFUSE":
        kwargs["pass_filter"] = {"COLOR"}
    try:
        bpy.ops.object.bake(**kwargs)
        err = None
    except Exception as exc:                                   # noqa: BLE001
        err = "%s: %s" % (type(exc).__name__, exc)

    for nt_s, sock, from_socket, val in metallic_saved:
        for link in list(sock.links):
            nt_s.links.remove(link)
        if from_socket is not None:
            nt_s.links.new(from_socket, sock)
        sock.default_value = val
    for nt_s, node in added:
        try:
            nt_s.nodes.remove(node)
        except Exception:
            pass
    target.data.materials.clear()
    for m in saved_target:
        target.data.materials.append(m)
    if err is not None:
        bpy.data.materials.remove(bake_mat)
        bpy.data.images.remove(img)
        raise RuntimeError("BAKE_FAILED %s %s: %s" % (target.name, label, err))
    param_pct = None
    if param is not None:
        w = param["weight"]
        wx = float(w.max()) if w is not None and w.size else 0.0
        if wx > 0.0:
            arr = np.empty(res * res * 4, np.float32)
            img.pixels.foreach_get(arr)
            arr = arr.reshape(res, res, 4)
            msk = w > 0.0
            wm = w[msk][:, None]
            if label == "normal":
                flat = np.array([0.5, 0.5, 1.0], dtype=np.float32)[None, :]
                arr[..., :3][msk] = arr[..., :3][msk] * (1.0 - wm) + flat * wm
            else:
                src_rgb = param["basecolor"] if label == "basecolor" else param["roughness"]
                arr[..., :3][msk] = arr[..., :3][msk] * (1.0 - wm) + src_rgb[msk] * wm
            arr[..., 3][msk] = 1.0
            img.pixels.foreach_set(arr.reshape(-1))
            img.update()
            if label == "basecolor":
                param_pct = 100.0 * float(msk.mean())
    stats = pad_and_stats(img, res, label, uv_mask)
    stats["param_written_pct"] = param_pct
    return img, bake_mat, stats


def finish_material(ob, item, tag, out_tex, images, res):
    mat = bpy.data.materials.new("%s_%s_shell_baked" % (item, tag))
    mat.use_nodes = True
    nt = mat.node_tree
    nodes, links = nt.nodes, nt.links
    nodes.clear()
    out = nodes.new("ShaderNodeOutputMaterial")
    bsdf = nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.inputs["Metallic"].default_value = 0.0
    # Finger normals are dropped to flat. The authored normal map cannot be transferred through
    # the fragmented atlas without the ray-baked shards surviving in texels the parameter map
    # does not write, so the shell uses its geometric normal and a constant roughness. The
    # basecolor carries the authored colour language; the maps remain on disk for the UV sheet.
    bsdf.inputs["Roughness"].default_value = 0.68
    links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
    # Base color
    tex = nodes.new("ShaderNodeTexImage")
    tex.image = images["basecolor"]
    tex.image.colorspace_settings.name = "sRGB"
    tex.location = (-700, 300)
    links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
    ob.data.materials.clear()
    ob.data.materials.append(mat)
    return mat


def bake_shell(item, tag, shell, source, glove, rig, body_v, body_cx, res, out_tex,
               use_param=True):
    uv_mask = uv_coverage_mask(shell, res)
    param = None
    if use_param:
        param = parametric_maps(shell, glove, rig, body_v, body_cx, res)
        st = param["stats"]
        log("PARAM %s %s texels=%d uv=%.1f%% sampled=%d empty=%.3f%% band=%.1f%% bins=%d" %
            (item, tag, st["param_texels"], st["finger_uv_pct"], st["param_sampled"],
             st["param_empty_pct"], st["blend_band_pct"], st["profile_bins"]))
        # the authored basecolor atlas, for the flat UV-space comparison sheet
        try:
            imgs = authored_images(glove)
            bimg = imgs.get("basecolor")
            if bimg is not None:
                d = os.path.join(os.path.dirname(out_tex), "source_uv")
                os.makedirs(d, exist_ok=True)
                cp = bimg.copy()
                cp.filepath_raw = os.path.join(d, "%s_%s_basecolor.png" % (item, tag))
                cp.file_format = "PNG"
                cp.save()
                bpy.data.images.remove(cp)
        except Exception as exc:                              # noqa: BLE001
            log("SOURCE_UV_SAVE_FAILED %s %s: %s" % (item, tag, exc))
    images = {}
    stats = []
    for label, bake_type, colorspace, zero_metallic in (
            ("basecolor", "DIFFUSE", "sRGB", True),):
        img, bake_mat, st = bake_one(label, bake_type, shell, source, res, colorspace,
                                     uv_mask, zero_metallic, param)
        path = os.path.join(out_tex, "%s_%s_%s.png" % (item, tag, label))
        img.filepath_raw = path
        img.file_format = "PNG"
        img.save()
        try:
            img.pack()
        except Exception:
            pass
        bpy.data.materials.remove(bake_mat)
        images[label] = img
        stats.append(st)
        log("BAKE %s %s %s island_black=%.3f%% atlas_pre=%.2f%% atlas_post=%.3f%% uv=%.1f%% param=%.1f%%" %
            (item, tag, label, st["island_black_pct"], st["atlas_black_pre_pad_pct"],
             st["atlas_black_post_pad_pct"], st["uv_covered_pct"], st["param_written_pct"] or 0.0))
    # The shell material uses basecolor only: finger normals are flat (see finish_material).
    # The flat normal/roughness maps are written for completeness without a bake.
    for label, value in (("normal", (0.5, 0.5, 1.0, 1.0)), ("roughness", (0.68, 0.68, 0.68, 1.0))):
        img = bpy.data.images.new("flat_%s_%s_%s" % (item, tag, label), width=res, height=res,
                                  alpha=True)
        img.colorspace_settings.name = "Non-Color"
        arr = np.empty(res * res * 4, np.float32)
        arr = arr.reshape(res, res, 4)
        arr[:] = value
        img.pixels.foreach_set(arr.reshape(-1))
        path = os.path.join(out_tex, "%s_%s_%s.png" % (item, tag, label))
        img.filepath_raw = path
        img.file_format = "PNG"
        img.save()
        try:
            img.pack()
        except Exception:
            pass
        images[label] = img
        stats.append({"label": label, "flat": True, "uv_covered_pct": 100.0 * float(uv_mask.mean()),
                      "island_black_pct": 0.0, "atlas_black_pre_pad_pct": 0.0,
                      "atlas_black_post_pad_pct": 0.0, "param_written_pct": None})
    finish_material(shell, item, tag, out_tex, images, res)
    return stats, param


# ------------------------------------------------------------------------------------------------
# output plumbing
# ------------------------------------------------------------------------------------------------
def to_body_space(ob, body):
    mw = body.matrix_world.copy()
    inv = mw.inverted()
    for v in ob.data.vertices:
        v.co = inv @ v.co
    ob.parent = body.parent
    ob.matrix_parent_inverse = body.matrix_parent_inverse.copy()
    ob.matrix_world = mw
    mod = ob.modifiers.new("Armature", "ARMATURE")
    mod.object = body.parent
    mod.use_vertex_groups = True
    bpy.context.view_layer.update()


def purge_unused():
    for _ in range(4):
        bpy.data.orphans_purge(do_recursive=True)


def prune_scene(keep_mesh, keep_types=("ARMATURE",)):
    for ob in list(bpy.data.objects):
        if ob.type == "MESH":
            if ob.name not in keep_mesh:
                bpy.data.objects.remove(ob, do_unlink=True)
        elif ob.type in ("LIGHT", "CAMERA", "EMPTY"):
            bpy.data.objects.remove(ob, do_unlink=True)
        elif ob.type not in keep_types:
            bpy.data.objects.remove(ob, do_unlink=True)
    purge_unused()


def write_sources(score_dir, records):
    os.makedirs(score_dir, exist_ok=True)
    arrays = {}
    meta = {}
    for (item, tag), src in records.items():
        key = "%s|%s" % (item, tag)
        arrays["v_" + key] = np.asarray(src["verts"], dtype=np.float32)
        flat, lens = [], []
        for p in src["polys"]:
            flat.extend(int(i) for i in p)
            lens.append(len(p))
        arrays["p_" + key] = np.asarray(flat, dtype=np.int32)
        arrays["pl_" + key] = np.asarray(lens, dtype=np.int32)
        arrays["e_" + key] = np.asarray(src["edges"], dtype=np.int32)
        meta[key] = {"name": src["name"], "file": src["file"], "approx": False,
                     "stage_source": "pre-bake body shell"}
    np.savez_compressed(os.path.join(score_dir, "sources.npz"), **arrays)
    with open(os.path.join(score_dir, "sources.json"), "w", encoding="utf-8") as fh:
        json.dump(meta, fh, indent=1)
    log("WROTE_SOURCES %s (%d cells)" % (score_dir, len(meta)))


# ------------------------------------------------------------------------------------------------
def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--blend", default=DEFAULT_BLEND)
    ap.add_argument("--out", default=DEFAULT_OUT)
    ap.add_argument("--items", default="Fire_Mans_Gloves,Black_Tactical_Gloves,Brown_Leather_Gloves,"
                                      "Rubber_Gloves,Surgical_Gloves,Swat_Gloves")
    ap.add_argument("--races", default="M,F")
    ap.add_argument("--res", type=int, default=BAKE_RES)
    ap.add_argument("--no-bake", action="store_true")
    ap.add_argument("--no-param", action="store_true")
    ap.add_argument("--no-clearance", action="store_true")
    # PIPELINE DRIVING ONLY.  The defaults above are the accepted method and are unchanged.  A build
    # can ask for the 1024 maps in its own folder and for the shells to replace the authored gloves in
    # a full copy of its fitted blend; neither flag changes a shell vertex or a texel.
    ap.add_argument("--tex-dir", default="", help="map directory (default: <out>/textures)")
    ap.add_argument("--blend-out", default="", help="save the full input scene, gloves replaced, here")
    ap.add_argument("--replace", action="store_true",
                    help="with --blend-out: replace <Item>_<tag> with the shell and save the full scene")
    args = ap.parse_args(sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else [])
    items = [s.strip() for s in args.items.split(",") if s.strip()]
    races = [s.strip() for s in args.races.split(",") if s.strip()]
    args.out = os.path.abspath(args.out)
    args.blend = os.path.abspath(args.blend)
    os.makedirs(args.out, exist_ok=True)
    tex_dir = os.path.abspath(args.tex_dir) if args.tex_dir else os.path.join(args.out, "textures")
    os.makedirs(tex_dir, exist_ok=True)
    score_dir = os.path.join(args.out, "score")
    os.makedirs(score_dir, exist_ok=True)

    log("OPEN %s" % args.blend)
    bpy.ops.wm.open_mainfile(filepath=args.blend, load_ui=False)
    rest_pose()
    bodies = {"M": bpy.data.objects["UMA_Human_Male"], "F": bpy.data.objects["UMA_Human_Female"]}
    rigs = {"M": bpy.data.objects["Hips"], "F": bpy.data.objects["Hips_Female"]}
    body_cache = {}
    for tag, body in bodies.items():
        v = world_verts(body)
        body_cache[tag] = {"v": v, "cx": float((v[:, 0].min() + v[:, 0].max()) / 2.0)}
        log("BODY %s verts=%d polys=%d cx=%.4f" % (tag, len(v), len(body.data.polygons),
                                                   body_cache[tag]["cx"]))

    made = {}
    shell_info = {}
    param_info = {}
    bake_stats = {}
    sources = {}
    for item in items:
        for tag in races:
            body = bodies[tag]
            rig = rigs[tag]
            glove = bpy.data.objects.get("%s_%s" % (item, tag))
            if glove is None:
                log("MISSING %s %s" % (item, tag))
                continue
            bv = body_cache[tag]["v"]
            gv = world_verts(glove)
            ge = world_edges(glove)
            log("BUILD %s %s glove verts=%d polys=%d" % (item, tag, len(gv), len(glove.data.polygons)))
            shell, info = build_shell(item, tag, body, rig, glove, bv, gv, ge)
            shell_info["%s|%s" % (item, tag)] = info
            # pre-bake source cache for tear (before any bake; topology and geometry are final)
            sources[(item, tag)] = {"verts": world_verts(shell), "polys": world_polys(shell),
                                    "edges": world_edges(shell), "name": shell.name,
                                    "file": args.blend}
            if args.no_bake:
                to_body_space(shell, body)
                made[(item, tag)] = shell
                continue
            src = make_bake_source(item, tag, glove)
            if args.no_clearance:
                clr = {"skipped": True, "moved_verts": 0}
            else:
                clr = source_clearance(src, shell)
            log("SOURCE_CLEARANCE %s %s shifted=%d moved=%d shifts=%s" %
                (item, tag, clr.get("shifted_components", 0), clr.get("moved_verts", 0),
                 [round(x, 2) for x in clr.get("shift_mm", [])]))
            stats, param = bake_shell(item, tag, shell, src, glove, rig, bv,
                                      body_cache[tag]["cx"], args.res, tex_dir,
                                      use_param=not args.no_param)
            bake_stats["%s|%s" % (item, tag)] = stats
            if param is not None:
                param["stats"]["source_clearance"] = clr
                param_info["%s|%s" % (item, tag)] = param["stats"]
            # source is a bake-only duplicate
            m = src.data
            bpy.data.objects.remove(src, do_unlink=True)
            if m.users == 0:
                bpy.data.meshes.remove(m)
            to_body_space(shell, body)
            made[(item, tag)] = shell

    write_sources(score_dir, sources)
    with open(os.path.join(args.out, "build_report.json"), "w", encoding="utf-8") as fh:
        json.dump({"blend": args.blend, "items": items, "races": races,
                   "thickness_mm": THICKNESS, "budget": BUDGET, "bake_res": args.res,
                   "param": {"nt": PARAM_NT, "nth": PARAM_NTH,
                             "t0": PARAM_T0, "t1": PARAM_T1,
                             "normal": "flat (0.5, 0.5, 1) on the digit band"},
                   "shells": shell_info, "param_cells": param_info,
                   "bake": bake_stats}, fh, indent=1)

    # ---- pipeline mode: put the shells into the build's OWN fitted blend.  This is the same `made`
    # geometry and the same maps as the accepted artifact; only the save target differs.
    if args.replace:
        if not args.blend_out:
            raise SystemExit("--replace needs --blend-out")
        args.blend_out = os.path.abspath(args.blend_out)
        replaced = []
        for (item, tag), ob in made.items():
            name = "%s_%s" % (item, tag)
            old = bpy.data.objects.get(name)
            collections = list(old.users_collection) if old is not None else []
            if old is not None:
                bpy.data.objects.remove(old, do_unlink=True)
            for collection in list(ob.users_collection):
                collection.objects.unlink(ob)
            for collection in collections or [bpy.context.scene.collection]:
                collection.objects.link(ob)
            ob.name = name
            ob.data.name = name
            ob.hide_render = False
            ob.hide_viewport = False
            ob.hide_set(False)
            replaced.append(name)
        bpy.context.preferences.filepaths.save_version = 0
        bpy.ops.wm.save_as_mainfile(filepath=args.blend_out, copy=True)
        log("SAVED %s" % args.blend_out)
        log("BODYSHELL_SAVED|%s|cells=%d|maps=%d" %
            (args.blend_out, len(replaced), len([n for n in os.listdir(tex_dir) if n.endswith(".png")])))
        log("DONE")
        return

    # ---- sheets blend: bodies + the shipped pair + the shell pair (shells renamed *_shell)
    for (item, tag), ob in made.items():
        ob.name = "%s_%s_shell" % (item, tag)
        ob.data.name = ob.name
    keep = {"UMA_Human_Male", "UMA_Human_Female"}
    for item in items:
        for tag in races:
            keep.add("%s_%s" % (item, tag))
            keep.add("%s_%s_shell" % (item, tag))
    prune_scene(keep)
    bpy.context.preferences.filepaths.save_version = 0
    sheets_blend = os.path.join(args.out, "sheets.blend")
    bpy.ops.wm.save_as_mainfile(filepath=sheets_blend, copy=True)
    log("SAVED %s" % sheets_blend)

    # ---- score blend: bodies + shells named exactly <Item>_<tag> so scorecard derives the item.
    # Remove the shipped pairs FIRST: naming a shell <Item>_<tag> while the shipped object still
    # holds that name silently gives the shell a .001 suffix and the scorecard then measures the
    # shipped glove (measured on the first Fire M run).
    keep = {"UMA_Human_Male", "UMA_Human_Female"}
    for (item, tag) in made:
        keep.add("%s_%s_shell" % (item, tag))
    prune_scene(keep)
    for (item, tag), ob in made.items():
        ob.name = "%s_%s" % (item, tag)
        ob.data.name = ob.name
    keep = {"UMA_Human_Male", "UMA_Human_Female"}
    for (item, tag) in made:
        keep.add("%s_%s" % (item, tag))
    prune_scene(keep)
    score_blend = os.path.join(args.out, "gloveshell.blend")
    bpy.ops.wm.save_as_mainfile(filepath=score_blend, copy=True)
    log("SAVED %s" % score_blend)
    log("DONE")


if __name__ == "__main__":
    main()
