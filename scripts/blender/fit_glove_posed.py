"""Variant B: fit a glove in its OWN authored (open) finger pose, then let the rig curl it.

THE PRINCIPLE (the one that worked for sleeves in `fit_posed_garment.py`): skin the cloth in the pose
it was authored for, then carry it to the body's rest pose through the same weights.  For a glove the
source pose is not the body's rest hand at all - the gloves are authored OPEN/FLAT while UMA's rest
hand is curled 9-26 degrees per digit - so no amount of placement can put a straight tube on a curled
finger.

What this script does, per item and per body:

  1. PLACE the source rigidly with the pipeline's own frame-matching glove placer (the Swat path) and
     measure each digit's authored OPEN pose from the placed tubes themselves: the hand is split into
     five geodesic basins, each basin's distal half gives a PCA tube axis, and the five axes are
     matched to the body's five digit chains.
  2. POSE the body's finger bones (proximal / middle / distal, all five digits of both hands) so every
     bone of a digit points down that digit's measured tube axis - i.e. the hand is opened to the
     glove instead of the glove being bent to the hand.
  3. Make a POSED COPY of the body (evaluated mesh + the body's own weights).  Run the Swat toolkit
     against it - slide, register (girth, lateral centring), constant offset, conform - so the glove
     is fitted to the OPEN hand.
  4. TRANSFER weights from that posed copy, then force every digit vertex onto its own chain (no
     cross-digit weight is left, sums are exactly 1.0), preserving the body's smooth joint blend and
     blending into Hand at the knuckle so the seam stays continuous.
  5. CARRY the fitted shape back through the armature: for every vertex, invert its own linear-blend
     skinning transform at the open pose.  The baked shape is therefore the REST-pose glove; at rest
     the armature shows the glove curled around the curled hand, and the shipped grip test curls it
     further with the hand.  The armature and its rest bind are untouched.
  6. FINAL clearance against the TRUE rest body (small, bounded), then write the object in the
     pipeline's own layout: same vertex count, UVs, materials and shading, vertex groups copied from
     the body, parented to the rig with an ARMATURE modifier.

Run (never saves over the input):
  blender --background <assembled.blend> --python scripts/blender/fit_glove_posed.py -- \
      --item Fire_Mans_Gloves --out artifacts/glovefit2/B/Fire_Mans_Gloves.blend \
      --report artifacts/glovefit2/B/Fire_Mans_Gloves.json
"""

import argparse
import importlib.util
import itertools
import json
import math
import os
import sys

import bpy
import numpy as np
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(HERE))
if HERE not in sys.path:
    sys.path.insert(0, HERE)

# Import the fit AS A MODULE, exactly as fit_posed_garment.py does: landmarks, body BVH, weight
# transfer, clearance and the winding repair are reused verbatim instead of copied.
_spec = importlib.util.spec_from_file_location(
    "equip_fit_module", os.path.join(HERE, "EquipClothesOnUmaBody.py"))
fit = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(fit)
import glove_register  # noqa: E402
import glove_conform   # noqa: E402

RACES = {
    "male": {"body": "UMA_Human_Male", "rig": "Hips", "tag": "M", "suffix": "_M",
             "collection": "Weighted_Optimised_Clothes_Male"},
    "female": {"body": "UMA_Human_Female", "rig": "Hips_Female", "tag": "F", "suffix": "_F",
               "collection": "Weighted_Optimised_Clothes_Female"},
}
CHAINS = ("01", "02", "03", "04", "05")
FINGER_BONES = tuple("%sHandFinger%s_%02d" % (s, c, k)
                     for s in ("Left", "Right") for c in CHAINS for k in (1, 2, 3))
# Swat toolkit, as measured on the control.
STANDOFF = 0.003
MAX_MOVE = 0.028
GIRTH = 2.8
OFFSET_MM = 2.0
GAIN = 0.5
WEIGHT_EPS = 1e-5


def log(msg=""):
    print(msg, flush=True)


def parse_args():
    argv = sys.argv
    sep = argv.index("--") if "--" in argv else len(argv)
    p = argparse.ArgumentParser(prog="fit_glove_posed")
    p.add_argument("--item", required=True)
    p.add_argument("--src", default="", help="source object name (default: --item)")
    p.add_argument("--race", default="both", choices=("both", "male", "female"))
    p.add_argument("--out", default="", help="save the fitted blend here")
    p.add_argument("--report", default="")
    p.add_argument("--skip-slide", action="store_true")
    p.add_argument("--skip-offset", action="store_true")
    p.add_argument("--skip-conform", action="store_true")
    p.add_argument("--no-digit-force", action="store_true")
    p.add_argument("--final-standoff", type=float, default=0.0015)
    p.add_argument("--aim", default="axis", choices=("axis", "tip"),
                   help="open the hand along each tube's axis, or aim the fingertip at the tube's tip")
    p.add_argument("--open-gain", type=float, default=1.0,
                   help="fraction of the measured open rotation to apply (1.0 = the glove's own pose)")
    p.add_argument("--probe-only", action="store_true")
    p.add_argument("--debug-open", action="store_true",
                   help="save the OPEN-pose fit with the body still posed (diagnostic only)")
    return p.parse_args(argv[sep + 1:] if sep < len(argv) else argv[1:])


# ------------------------------------------------------------------------------------------------
# geometry helpers
# ------------------------------------------------------------------------------------------------
def edge_list(tris):
    e = set()
    for f in tris:
        for k in range(len(f)):
            a, b = f[k], f[(k + 1) % len(f)]
            e.add((a, b) if a < b else (b, a))
    return sorted(e)


def adjacency(n, edges):
    adj = [[] for _ in range(n)]
    for a, b in edges:
        adj[a].append(b)
        adj[b].append(a)
    return adj


def dijkstra(n, adj, sources, points):
    """Multi-source geodesic distance over mesh edges (metres)."""
    import heapq
    dist = [float("inf")] * n
    heap = []
    for s in sources:
        dist[s] = 0.0
        heapq.heappush(heap, (0.0, s))
    while heap:
        d, a = heapq.heappop(heap)
        if d > dist[a] + 1e-12:
            continue
        pa = points[a]
        for b in adj[a]:
            nd = d + (points[b] - pa).length
            if nd < dist[b] - 1e-12:
                dist[b] = nd
                heapq.heappush(heap, (nd, b))
    return dist


def pca_axis(points):
    if len(points) < 3:
        return None
    P = np.asarray([tuple(p) for p in points], dtype=np.float64)
    C = P - P.mean(axis=0)
    w, v = np.linalg.eigh(C.T @ C)
    return Vector(tuple(float(x) for x in v[:, int(np.argmax(w))]))


def angle_deg(a, b):
    a = Vector(a).normalized()
    b = Vector(b).normalized()
    return math.degrees(math.acos(max(-1.0, min(1.0, a.dot(b)))))


def seg_dist(p, a, b):
    ab = b - a
    t = max(0.0, min(1.0, (p - a).dot(ab) / max(ab.length_squared, 1e-12)))
    return (p - (a + ab * t)).length, t


# ------------------------------------------------------------------------------------------------
# body / bones
# ------------------------------------------------------------------------------------------------
def chain_world(rig, side, chain):
    names = ["%sHandFinger%s_%02d" % (side, chain, k) for k in (1, 2, 3)]
    pbs = [rig.pose.bones.get(n) for n in names]
    if any(p is None for p in pbs):
        return None
    mw = rig.matrix_world
    pts = [mw @ pbs[0].head] + [mw @ p.tail for p in pbs]
    dirs = [(pts[k + 1] - pts[k]) for k in range(3)]
    return {"names": names, "pts": pts, "dirs": dirs,
            "len": sum(d.length for d in dirs), "base": pts[0], "tip": pts[3]}


def hand_world(rig, side):
    pb = rig.pose.bones.get("%sHand" % side)
    if pb is None:
        return None
    mw = rig.matrix_world
    return (mw @ pb.head, mw @ pb.tail)


def pose_bone_aim(rig, name, target_world, gain=1.0):
    """Rotate one pose bone about its own head so its Y axis points along target_world."""
    pb = rig.pose.bones.get(name)
    if pb is None:
        return None
    if rig.data.pose_position != "POSE":
        rig.data.pose_position = "POSE"
        bpy.context.view_layer.update()
    cur_a = (pb.matrix.to_3x3() @ Vector((0.0, 1.0, 0.0)))
    cur_w = (rig.matrix_world.to_3x3() @ cur_a).normalized()
    target = Vector(target_world).normalized()
    if cur_w.dot(target) > 0.999999:
        return 0.0
    q_w = cur_w.rotation_difference(target)
    if gain < 1.0:
        from mathutils import Quaternion
        q_w = Quaternion((1.0, 0.0, 0.0, 0.0)).slerp(q_w, max(0.0, gain))
    A = rig.matrix_world.to_3x3()
    R_a = A.inverted() @ q_w.to_matrix() @ A
    head = pb.matrix.translation.copy()
    M = Matrix.Translation(head) @ R_a.to_4x4() @ Matrix.Translation(-head) @ pb.matrix
    pb.matrix = M
    bpy.context.view_layer.update()
    return math.degrees(q_w.angle)


def save_pose(rig):
    out = {}
    for pb in rig.pose.bones:
        out[pb.name] = (pb.rotation_mode, pb.matrix_basis.copy())
    return out


def clear_pose(rig, saved):
    for pb in rig.pose.bones:
        mode, basis = saved.get(pb.name, (pb.rotation_mode, None))
        if basis is None:
            continue
        pb.rotation_mode = mode
        pb.matrix_basis = basis
    bpy.context.view_layer.update()


# ------------------------------------------------------------------------------------------------
# 1. measure the authored open pose from the placed glove tubes
# ------------------------------------------------------------------------------------------------
def hand_sides(points, tris, rig):
    """Left/Right per vertex, from the connected shell nearest each wrist (glove_register's rule)."""
    wrists = {}
    for side in ("Left", "Right"):
        hb = rig.pose.bones.get(side + "Hand")
        if hb is None:
            return None
        wrists[side] = rig.matrix_world @ hb.head
    side_of, fallback = glove_register._side_by_island(points, tris, wrists)
    if side_of is None:
        side_of = ["Left" if (p - wrists["Left"]).length <= (p - wrists["Right"]).length
                   else "Right" for p in points]
    return side_of, fallback


def local_maxima(dist, adj, floor):
    out = []
    for i, d in enumerate(dist):
        if not math.isfinite(d) or d <= floor:
            continue
        if all(d >= dist[j] - 1e-9 for j in adj[i]):
            out.append((d, i))
    out.sort(reverse=True)
    return [i for _d, i in out]


def measure_tubes(points, tris, side_of, rig, side, min_sep=0.012):
    """Return {chain: {"axis", "tip", "n", "basin"}} for one hand, from the glove's own geodesics."""
    idx = [i for i, s in enumerate(side_of) if s == side]
    if len(idx) < 40:
        return {}
    idx_set = set(idx)
    edges = [(a, b) for a, b in edge_list([tuple(f) for f in tris])
             if a in idx_set and b in idx_set]
    adj = adjacency(len(points), edges)
    wrist = hand_world(rig, side)
    if wrist is None:
        return {}
    anchor = min(idx, key=lambda i: (points[i] - wrist[0]).length)
    dist = dijkstra(len(points), adj, [anchor], points)
    finite = [d for i, d in enumerate(dist) if i in idx_set and math.isfinite(d)]
    if not finite:
        return {}
    maxd = max(finite)
    cand = local_maxima(dist, adj, 0.55 * maxd)
    tips = []
    for i in cand:
        if all((points[i] - points[j]).length >= min_sep for j in tips):
            tips.append(i)
        if len(tips) == 5:
            break
    if len(tips) < 5:
        for i in cand:
            if i not in tips:
                tips.append(i)
            if len(tips) == 5:
                break
    if not tips:
        return {}
    # multi-source distance from the measured tips = the basin partition
    tip_dist = [dijkstra(len(points), adj, [t], points) for t in tips]
    basins = {t: [] for t in tips}
    for i in idx:
        k = min(range(len(tips)), key=lambda j: tip_dist[j][i])
        basins[tips[k]].append(i)
    out = {}
    for t in tips:
        basin = basins[t]
        if len(basin) < 8:
            continue
        sel = [i for i in basin if dist[i] >= 0.55 * dist[t]]
        if len(sel) < 8:
            sel = basin
        axis = pca_axis([points[i] for i in sel])
        if axis is None:
            continue
        centre = sum((points[i] for i in sel), Vector()) / len(sel)
        if axis.dot(centre - wrist[0]) < 0:
            axis = -axis
        out[t] = {"axis": axis, "tip": points[t], "n": len(basin), "sel": len(sel),
                  "length": max((points[i] - wrist[0]).length for i in basin)}
    return out


def assign_tubes_to_digits(tubes, rig, side, body_chains):
    """Match the five measured basins to the body's chains by lateral order + direction."""
    tips = list(tubes.keys())
    if len(tips) < 5:
        # A padded mitten can expose fewer than five tube tips. Map what was measured to its nearest
        # digit and leave the rest of the hand in its rest pose rather than refusing the fit.
        mapping = {}
        used = set()
        for t in sorted(tips, key=lambda k: -tubes[k]["n"]):
            best = None
            for c in CHAINS:
                if c in used or c not in body_chains:
                    continue
                cost = angle_deg(tubes[t]["axis"], body_chains[c]["tip"] - body_chains[c]["base"])
                if best is None or cost < best[0]:
                    best = (cost, c)
            if best is not None:
                mapping[best[1]] = t
                used.add(best[1])
        return mapping
    wrist = hand_world(rig, side)[0]
    # lateral axis of the body's four fingers (01-04 bases), robust to a curled rest hand
    bases = [body_chains[c]["base"] for c in ("01", "02", "03", "04") if c in body_chains]
    centre = sum(bases, Vector()) / max(1, len(bases))
    lat = pca_axis(bases) if len(bases) >= 3 else Vector((1.0, 0.0, 0.0))
    if lat is None:
        lat = Vector((1.0, 0.0, 0.0))
    body_lat = {c: (body_chains[c]["tip"] - centre).dot(lat) for c in CHAINS if c in body_chains}
    fingers = sorted(("01", "02", "03", "04"), key=lambda c: body_lat[c])
    g_lat = {t: (tubes[t]["tip"] - wrist).dot(lat) for t in tips}
    best = None
    for thumb in tips:
        others = sorted([t for t in tips if t != thumb], key=lambda t: g_lat[t])
        mapping = {fingers[k]: others[k] for k in range(4)}
        mapping["05"] = thumb
        cost = 0.0
        for c, t in mapping.items():
            bch = body_chains.get(c)
            if bch is None:
                continue
            cost += angle_deg(tubes[t]["axis"], bch["tip"] - bch["base"])
        if best is None or cost < best[0]:
            best = (cost, mapping)
    return best[1]


def open_hand_to_glove(rig, side, tubes_by_digit, body_chains, aim_mode="axis", gain=1.0, say=log):
    """Rotate each digit's three bones so the chain points down the glove's own tube axis."""
    rows = {}
    for chain in CHAINS:
        bch = body_chains.get(chain)
        g = tubes_by_digit.get(chain)
        if bch is None or g is None:
            continue
        if aim_mode == "tip":
            # Aim at the glove TIP: direction alone leaves the body's 92 mm tip spread against a
            # narrow authored 42-62 mm spread; pointing from the knuckle at the glove tip converges.
            aim = (g["tip"] - bch["base"])
            target = aim.normalized() if aim.length > 1e-4 else g["axis"]
            if target.dot(g["axis"]) < 0.0:
                target = g["axis"]
        else:
            target = g["axis"]
        before = [angle_deg(bch["dirs"][k], target) for k in range(3)]
        moved = []
        for name in bch["names"]:
            moved.append(pose_bone_aim(rig, name, target, gain))
        after = []
        for name in bch["names"]:
            pb = rig.pose.bones[name]
            d = (rig.matrix_world.to_3x3() @ (pb.matrix.to_3x3()
                                               @ Vector((0.0, 1.0, 0.0)))).normalized()
            after.append(angle_deg(d, target))
        rows[chain] = {"angle_before": before, "angle_after": after,
                       "rot_deg": moved}
        say("      open hand %s %s: tube axis vs rest bones %s -> %s deg; bone turns %s"
            % (side, chain, ["%.1f" % a for a in before], ["%.1f" % a for a in after],
               ["%.1f" % m for m in moved]))
    return rows


# ------------------------------------------------------------------------------------------------
# posed body copy
# ------------------------------------------------------------------------------------------------
def posed_body_copy(body):
    posed = body.copy()
    posed.data = body.data.copy()
    posed.name = "~GlovePosedBody"
    posed.data.name = "~GlovePosedBodyMesh"
    posed.parent = None
    posed.matrix_world = Matrix.Identity(4)
    for mod in list(posed.modifiers):
        posed.modifiers.remove(mod)
    dg = bpy.context.evaluated_depsgraph_get()
    ev = body.evaluated_get(dg)
    me = ev.to_mesh()
    mw = body.matrix_world
    if len(me.vertices) != len(posed.data.vertices):
        ev.to_mesh_clear()
        raise SystemExit("evaluated body vertex count changed")
    for i, v in enumerate(me.vertices):
        posed.data.vertices[i].co = mw @ v.co
    ev.to_mesh_clear()
    posed.data.update()
    return posed


def skin_by_digit(posed_obj):
    """(every hand point, {(side, chain): that digit's own skin points}) from the POSED mesh."""
    groups = {g.index: g.name for g in posed_obj.vertex_groups}
    every, per = [], {}
    for v in posed_obj.data.vertices:
        best, w = None, -1.0
        for g in v.groups:
            if g.weight > w:
                best, w = groups.get(g.group), g.weight
        if not best or not best.startswith(("LeftHand", "RightHand")):
            continue
        every.append(v.co.copy())
        for side in ("Left", "Right"):
            for chain in CHAINS:
                if best.startswith("%sHandFinger%s" % (side, chain)):
                    per.setdefault((side, chain), []).append(v.co.copy())
    return every, per


# ------------------------------------------------------------------------------------------------
# weights
# ------------------------------------------------------------------------------------------------
def normalise(blend):
    blend = {g: w for g, w in blend.items() if w > 0.0}
    s = sum(blend.values())
    if s <= 0:
        return {}
    return {g: w / s for g, w in blend.items()}


def enforce_digit_chains(points, per_vertex, gname, rig, side_of, say=log):
    """Every vertex on digit d may only carry d's chain (besides Hand/Arm), sums exactly 1.0."""
    own = {}
    for side in ("Left", "Right"):
        for chain in CHAINS:
            own[(side, chain)] = {"%sHandFinger%s_%02d" % (side, chain, k) for k in (1, 2, 3)}
    stats = {"cross_removed": 0, "vertices_forced": 0, "per_digit": {},
             "synthesised": 0, "zero_after": 0}
    for i, p in enumerate(points):
        side = side_of[i]
        if side is None:
            continue
        best = (1e9, None)
        segbest = (1e9, None, 0)
        for chain in CHAINS:
            ch = chain_world(rig, side, chain)
            if ch is None:
                continue
            for k in range(3):
                d, t = seg_dist(p, ch["pts"][k], ch["pts"][k + 1])
                if d < best[0]:
                    best = (d, chain)
                if d < segbest[0]:
                    segbest = (d, k, t)
        hw = hand_world(rig, side)
        dhand = seg_dist(p, hw[0], hw[1])[0] if hw else 1e9
        if best[1] is None or dhand <= best[0]:
            continue
        chain = best[1]
        allowed = own[(side, chain)]
        blend = {}
        removed = False
        for g, w in per_vertex[i].items():
            name = gname.get(g)
            if name is None:
                continue
            if name in FINGER_BONES and name not in allowed:
                removed = True
                continue
            blend[g] = blend.get(g, 0.0) + w
        if removed:
            stats["cross_removed"] += 1
        if not any(gname.get(g) in allowed for g in blend):
            # no chain weight survived: give the vertex its own nearest bone, blended across joints
            bones = ["%sHandFinger%s_%02d" % (side, chain, k) for k in (1, 2, 3)]
            target = bones[segbest[1]]
            gi = next((idx for idx, nm in gname.items() if nm == target), None)
            if gi is not None:
                blend[gi] = 1.0
                stats["synthesised"] += 1
        blend = normalise(blend)
        if not blend:
            stats["zero_after"] += 1
        per_vertex[i] = blend
        stats["vertices_forced"] += 1
        key = "%s_%s" % (side, chain)
        stats["per_digit"][key] = stats["per_digit"].get(key, 0) + 1
    return per_vertex, stats


def fill_unweighted(points, tris, per_vertex, gname):
    """BFS any zero-sum vertex from its weighted neighbours, then renormalise everyone."""
    n = len(points)
    sums = [sum(b.values()) for b in per_vertex]
    bad = [i for i, s in enumerate(sums) if s < WEIGHT_EPS]
    filled = 0
    if bad:
        adj = adjacency(n, edge_list(tris))
        frontier = [i for i, s in enumerate(sums) if s >= WEIGHT_EPS]
        seen = set(bad)
        layer = 0
        while frontier and seen:
            nxt = []
            for a in frontier:
                for b in adj[a]:
                    if b not in seen:
                        continue
                    per_vertex[b] = dict(per_vertex[a])
                    seen.discard(b)
                    filled += 1
                    nxt.append(b)
            frontier = nxt
            layer += 1
    for i in range(n):
        per_vertex[i] = normalise(per_vertex[i])
    sums = [sum(b.values()) for b in per_vertex]
    return per_vertex, {"filled": filled, "still_zero": sum(1 for s in sums if s < WEIGHT_EPS),
                        "sum_min": min(sums) if sums else 0.0,
                        "sum_max": max(sums) if sums else 0.0}


def bake_open_pose_back(points, per_vertex, gname, rig, saved_pose):
    """Carry the open-pose fit back to the rest pose: p_rest = sum_b w_b * (M_rest_b @ M_pose_b^-1) @ p.

    THE INVERSES ARE BLENDED, NOT THE TRANSFORMS INVERTED. `(sum w_b D_b)^-1` is wrong for skinning:
    near a joint two opposing rotations average to a near-singular matrix and its inverse collapses the
    tube (measured: the glove's fingers flattened into the palm). Each `D_b` is rigid, so blending
    `D_b^-1` by the same weights is exact on one bone and stays volume-preserving across a joint.
    """
    pose_m = {}
    rest_mats = {}
    for pb in rig.pose.bones:
        pose_m[pb.name] = rig.matrix_world @ pb.matrix
        rest_mats[pb.name] = rig.matrix_world @ pb.bone.matrix_local
    rest_inv = {k: v.inverted() for k, v in rest_mats.items()}
    out = []
    moved = 0
    worst = 0.0
    singular = 0
    for i, p in enumerate(points):
        D = Matrix(((0.0, 0.0, 0.0, 0.0), (0.0, 0.0, 0.0, 0.0),
                    (0.0, 0.0, 0.0, 0.0), (0.0, 0.0, 0.0, 0.0)))
        inv_blend = Vector((0.0, 0.0, 0.0))
        total = 0.0
        for g, w in per_vertex[i].items():
            name = gname.get(g)
            if name not in pose_m:
                continue
            D = D + (pose_m[name] @ rest_inv[name]) * w
            inv_blend += (rest_mats[name] @ pose_m[name].inverted() @ p) * w
            total += w
        if total <= 1e-9:
            out.append(p.copy())
            continue
        try:
            if abs(D.to_3x3().determinant()) < 1e-4:
                raise ValueError("near-singular blend")
            q = D.inverted() @ p
        except ValueError:
            # A joint whose rotations nearly cancel makes (sum w D) singular; fall back to blending
            # the rigid inverses, which cannot collapse.
            q = inv_blend / total
            singular += 1
        if (q - p).length > 1e-6:
            moved += 1
            worst = max(worst, (q - p).length)
        out.append(q)
    return out, {"moved": moved, "worst": worst, "singular_fallback": singular}


# ------------------------------------------------------------------------------------------------
# build the object exactly like the fit does
# ------------------------------------------------------------------------------------------------
def clean_previous(name):
    old = bpy.data.objects.get(name)
    if old is not None:
        me = old.data
        bpy.data.objects.remove(old, do_unlink=True)
        if me is not None and me.users == 0:
            bpy.data.meshes.remove(me)


def reveal_collection(coll):
    """Un-exclude/unhide the collection path so the depsgraph evaluates the new object.

    A hidden collection is not merely invisible: its objects are outside the depsgraph, so
    `obj.matrix_world` keeps its default identity and the saved mesh reads as if it lived in the
    source's authoring space.  The assembled blends hide `General_M` (and most others).
    """
    coll.hide_viewport = False
    coll.hide_render = False

    def walk(lc, path):
        if lc.collection == coll:
            for x in path + [lc]:
                x.exclude = False
                x.hide_viewport = False
                x.collection.hide_viewport = False
                x.collection.hide_render = False
            return True
        return any(walk(c, path + [lc]) for c in lc.children)

    walk(bpy.context.view_layer.layer_collection, [])


def build_object(src, name, points, tris, rig, body, per_vertex, gname, collection, set_name):
    mesh = bpy.data.meshes.new(name)
    inverse = body.matrix_world.inverted()
    mesh.from_pydata([tuple(inverse @ p) for p in points], [], [tuple(t) for t in tris])
    mesh.update()
    # UVs and materials, 1:1 because the topology is the source's
    uvs = []
    if len(mesh.loops) == len(src.data.loops):
        for lay in src.data.uv_layers:
            dst = mesh.uv_layers.new(name=lay.name)
            for i, d in enumerate(lay.data):
                dst.data[i].uv = d.uv
            dst.active_render = lay.active_render
            uvs.append(lay.name)
        if src.data.uv_layers.active is not None:
            mesh.uv_layers.active = mesh.uv_layers.get(src.data.uv_layers.active.name)
    for mat in src.data.materials:
        mesh.materials.append(mat)
    # shading flags / sharp edges / custom normals
    for p, sp in zip(mesh.polygons, src.data.polygons):
        p.use_smooth = sp.use_smooth
        p.material_index = sp.material_index
    edge_map = {}
    for e in mesh.edges:
        a, b = e.vertices
        edge_map[(a, b) if a < b else (b, a)] = e
    for e in src.data.edges:
        if not e.use_edge_sharp:
            continue
        a, b = e.vertices
        de = edge_map.get((a, b) if a < b else (b, a))
        if de is not None:
            de.use_edge_sharp = True
    if src.data.has_custom_normals and len(src.data.corner_normals) == len(mesh.loops):
        try:
            mesh.normals_split_custom_set([tuple(nv.vector) for nv in src.data.corner_normals])
        except Exception as exc:
            log("  WARNING: custom normals not copied: %s" % exc)

    obj = bpy.data.objects.new(name, mesh)
    set_coll = fit.set_collection(collection, set_name)
    set_coll.objects.link(obj)
    reveal_collection(set_coll)
    obj.hide_viewport = False
    obj.hide_render = False
    bpy.context.view_layer.update()
    obj.matrix_world = body.matrix_world.copy()

    created = {}
    for i, blend in enumerate(per_vertex):
        for gi, w in blend.items():
            if w <= 0.0:
                continue
            nm = gname.get(gi)
            if nm is None:
                continue
            vg = created.get(nm) or obj.vertex_groups.new(name=nm)
            created[nm] = vg
            vg.add([i], w, "REPLACE")
    sums = [sum(g.weight for g in v.groups) for v in mesh.vertices]
    bones = {b.name for b in rig.data.bones}
    stats = {"vertices": len(mesh.vertices), "groups": len(created),
             "unresolved": sorted(n for n in created if n not in bones),
             "unweighted": sum(1 for s in sums if s < 0.999),
             "sum_min": min(sums) if sums else 0.0,
             "sum_max": max(sums) if sums else 0.0,
             "uv_layers": uvs}
    obj.parent = rig
    obj.parent_type = "OBJECT"
    obj.matrix_parent_inverse = rig.matrix_world.inverted()
    obj.matrix_world = body.matrix_world.copy()
    bpy.context.view_layer.update()
    mod = obj.modifiers.new(name="Armature", type="ARMATURE")
    mod.object = rig
    mod.use_vertex_groups = True
    return obj, stats


# ------------------------------------------------------------------------------------------------
# main
# ------------------------------------------------------------------------------------------------
def fit_one(args, race):
    item = args.item
    src_name = args.src or item
    body = bpy.data.objects.get(race["body"])
    rig = bpy.data.objects.get(race["rig"])
    src = bpy.data.objects.get(src_name)
    if body is None or rig is None or src is None:
        raise SystemExit("missing body/rig/source: %r / %r / %r" % (race["body"], race["rig"], src_name))
    log("=" * 96)
    log("FIT GLOVE POSED | %s %s | %s" % (item, race["tag"], bpy.data.filepath))
    log("=" * 96)
    bpy.context.view_layer.objects.active = body
    # The assembled blend can be left in REST display mode; a pose edit then changes nothing.
    for ob in bpy.data.objects:
        if ob.type == "ARMATURE":
            ob.data.pose_position = "POSE"
    bpy.context.view_layer.update()
    saved = save_pose(rig)
    clear_pose(rig, saved)
    # The open pose is defined from a clean finger basis, so `base` below is the parent-posed rest.
    for name in FINGER_BONES:
        pb = rig.pose.bones.get(name)
        if pb is None:
            continue
        pb.rotation_mode = "QUATERNION"
        pb.rotation_quaternion = (1.0, 0.0, 0.0, 0.0)
        pb.location = (0.0, 0.0, 0.0)
        pb.scale = (1.0, 1.0, 1.0)
    bpy.context.view_layer.update()

    L = fit.measure_body(body, rig)
    L["_rig"] = rig
    L["_surface"] = None
    fit._PLACING_ITEM[0] = item
    fit.opts.glove_placer = "frames"
    fit.opts.glove_scale = 1.06
    fit.opts.glove_roll = 0.0
    fit.opts.glove_swap = False
    fit.opts.glove_no_mirror = False
    body_bvh = fit.body_bvh(body)

    pts0 = [src.matrix_world @ v.co for v in src.data.vertices]
    tris = [tuple(p.vertices) for p in src.data.polygons]
    log("source: %d verts / %d polys; src.mw scale %s; body.mw scale %s; pts0 bbox %s..%s"
        % (len(pts0), len(tris), tuple(round(x, 4) for x in src.matrix_world.to_scale()),
           tuple(round(x, 4) for x in body.matrix_world.to_scale()),
           tuple(round(min(p[i] for p in pts0), 3) for i in range(3)),
           tuple(round(max(p[i] for p in pts0), 3) for i in range(3))))
    placed = fit.place_gloves(pts0, L, src)
    log("placed: rigid frame seat")

    # ---- 1. measured open pose of every digit, from the placed tubes
    sides, fallback = hand_sides(placed, tris, rig)
    body_chains = {"Left": {}, "Right": {}}
    for side in ("Left", "Right"):
        for chain in CHAINS:
            ch = chain_world(rig, side, chain)
            if ch is not None:
                body_chains[side][chain] = ch
    tubes = {"Left": measure_tubes(placed, tris, sides, rig, "Left"),
             "Right": measure_tubes(placed, tris, sides, rig, "Right")}
    assign = {}
    for side in ("Left", "Right"):
        mapping = assign_tubes_to_digits(tubes[side], rig, side, body_chains[side])
        if mapping is None:
            raise SystemExit("%s: could not match the five glove tubes to the %s hand" % (item, side))
        assign[side] = mapping
        for chain, t in sorted(mapping.items(), key=lambda kv: kv[0]):
            g = tubes[side][t]
            log("  measured %s %s: axis (%+.3f %+.3f %+.3f), basin %d verts, vs rest chain %.1f deg"
                % (side, chain, g["axis"].x, g["axis"].y, g["axis"].z, g["n"],
                   angle_deg(g["axis"], body_chains[side][chain]["tip"]
                             - body_chains[side][chain]["base"])))
    tubes_by_side = {side: {chain: tubes[side][t] for chain, t in assign[side].items()}
                     for side in ("Left", "Right")}

    # ---- 2. open the hand to the glove
    pose_log = {}
    for side in ("Left", "Right"):
        row = open_hand_to_glove(rig, side, tubes_by_side[side], body_chains[side],
                                 args.aim, args.open_gain, log)
        pose_log.update({"face_%s_%s" % (side, c): row[c] for c in row})
    bpy.context.view_layer.update()

    # ---- 3. posed body copy, then the Swat pass set against it
    posed = posed_body_copy(body)
    posed_bvh = fit.body_bvh(posed)
    hand_points, hand_digits = skin_by_digit(posed)
    log("posed body copy: %d verts, %d hand skin points, %d digit groups"
        % (len(posed.data.vertices), len(hand_points), len(hand_digits)))
    stage = {"place": 0}
    if not args.skip_slide:
        placed, s = glove_register.slide_fingers(placed, rig, say=log, tris=tris)
        stage["slide"] = s
    if not args.skip_offset:
        placed, s = glove_register.register_glove(
            placed, rig, knuckle=glove_register.KNUCKLE, sample_from=glove_register.SAMPLE_FROM,
            gain=GAIN, body_digits=hand_digits, body_points=hand_points, include_thumb=True,
            widen_cap=GIRTH, standoff=STANDOFF, tris=tris, say=log)
        stage["register1"] = s
        placed, s = glove_register.register_glove(
            placed, rig, knuckle=glove_register.KNUCKLE, sample_from=glove_register.SAMPLE_FROM,
            gain=GAIN, body_digits=hand_digits, body_points=hand_points, include_thumb=True,
            widen_cap=GIRTH, standoff=STANDOFF, tris=tris, say=log)
        stage["register2"] = s
    if not args.skip_offset:
        placed, s = glove_register.offset_digits(
            placed, rig, tris, posed, offset=OFFSET_MM / 1000.0, include_thumb=True, say=log)
        stage["offset"] = s
    if not args.skip_conform:
        placed, _t, _u, s = glove_conform.conform_glove(
            placed, tris, posed, posed_bvh, L, rig=rig, say=log,
            standoff=STANDOFF, max_move=MAX_MOVE)
        stage["conform"] = s

    # ---- 4. weights from the posed copy, every digit on its own chain
    per_vertex, unmatched = fit.transfer_weights(placed, posed_bvh, 4)
    gname = {g.index: g.name for g in body.vertex_groups}
    log("weights: %d/%d vertices matched, %d unmatched" % (len(placed) - unmatched, len(placed), unmatched))
    if not args.no_digit_force:
        per_vertex, wstats = enforce_digit_chains(placed, per_vertex, gname, rig, sides, log)
    else:
        wstats = {"disabled": True}
    per_vertex, fill = fill_unweighted(placed, tris, per_vertex, gname)
    log("weights forced: cross-digit removed on %d, synthesised %d, per digit %s"
        % (wstats.get("cross_removed", 0), wstats.get("synthesised", 0),
           wstats.get("per_digit")))
    log("weight fill: %d filled, %d still zero, sums %.6f..%.6f"
        % (fill.get("filled", 0), fill.get("still_zero", 0), fill.get("sum_min", 0),
           fill.get("sum_max", 0)))

    # ---- 5. carry the open-pose fit back to the true rest pose through those weights
    if args.debug_open:
        collection = bpy.data.collections.get(race["collection"])
        if collection is None:
            collection = bpy.data.collections.new(race["collection"])
            bpy.context.scene.collection.children.link(collection)
        name = item + race["suffix"]
        clean_previous(name)
        obj, stats = build_object(src, name, placed, tris, rig, body, per_vertex, gname,
                                  collection, fit.garment_set_name(src.name) + race["suffix"])
        fit.fix_winding(obj)
        log("DEBUG OPEN: saved with the body still posed; %d verts" % stats["vertices"])
        pm = posed.data
        bpy.data.objects.remove(posed, do_unlink=True)
        if pm.users == 0:
            bpy.data.meshes.remove(pm)
        return {"item": item, "race": race["tag"], "debug_open": True, "object": stats}

    rest_pts, back = bake_open_pose_back(placed, per_vertex, gname, rig, saved)
    log("pose-back: %d of %d vertices moved, worst %.4f m" % (back["moved"], len(placed), back["worst"]))
    clear_pose(rig, saved)

    # ---- 6. bounded final clearance against the REST body
    rest_bvh = fit.body_bvh(body)
    rest_pts, c1 = fit.clear_penetration(rest_pts, rest_bvh["bvh"], args.final_standoff)
    if not args.skip_conform:
        rest_pts, _t, _u, c2 = glove_conform.conform_glove(
            rest_pts, tris, body, rest_bvh, L, rig=rig, say=log,
            standoff=args.final_standoff, max_move=0.006, face_rounds=4)
    else:
        c2 = {}
    log("final rest clearance: moved %d worst %.4f; conform %s"
        % (c1.get("moved", 0), c1.get("worst", 0.0), {k: c2.get(k) for k in ("moved", "worst")}))

    # ---- 7. write the object in the pipeline layout
    collection = bpy.data.collections.get(race["collection"])
    if collection is None:
        collection = bpy.data.collections.new(race["collection"])
        bpy.context.scene.collection.children.link(collection)
    name = item + race["suffix"]
    clean_previous(name)
    set_name = fit.garment_set_name(src.name) + race["suffix"]
    log("before build: body.mw scale %s; rest_pts bbox %s..%s"
        % (tuple(round(x, 4) for x in body.matrix_world.to_scale()),
           tuple(round(min(p[i] for p in rest_pts), 3) for i in range(3)),
           tuple(round(max(p[i] for p in rest_pts), 3) for i in range(3))))
    obj, stats = build_object(src, name, rest_pts, tris, rig, body, per_vertex, gname,
                              collection, set_name)
    log("after build: %s mw scale %s basis scale %s parent %s; rig.mw scale %s; body.mw scale %s"
        % (obj.name, tuple(round(x, 4) for x in obj.matrix_world.to_scale()),
           tuple(round(x, 4) for x in obj.matrix_basis.to_scale()),
           obj.parent.name if obj.parent else None,
           tuple(round(x, 4) for x in rig.matrix_world.to_scale()),
           tuple(round(x, 4) for x in body.matrix_world.to_scale())))
    winding_flipped, winding_faces = fit.fix_winding(obj)
    inside = sum(rest_bvh["verts"], Vector()) / max(1, len(rest_bvh["verts"]))
    islands = fit.orient_islands_outward(obj, inside, log)
    log("wrote %s: %d verts, %d groups, %d unweighted, UVs %s, sums %.6f..%.6f"
        % (obj.name, stats["vertices"], stats["groups"], stats["unweighted"],
           stats["uv_layers"], stats["sum_min"], stats["sum_max"]))
    log("winding: %d/%d faces consistent, islands %s" % (winding_flipped, winding_faces, islands))

    # temp objects never reach the saved blend
    pm = posed.data
    bpy.data.objects.remove(posed, do_unlink=True)
    if pm.users == 0:
        bpy.data.meshes.remove(pm)

    result = {
        "item": item, "race": race["tag"], "source": src.name,
        "source_pose": {k: {"axis": [round(float(x), 6) for x in v["axis"]],
                            "basin_verts": v["n"], "selected": v["sel"]}
                        for side in ("Left", "Right")
                        for k, v in tubes_by_side[side].items()},
        "tube_assignment": {s: {c: t for c, t in assign[s].items()} for s in assign},
        "open_hand": pose_log,
        "passes": {k: {kk: vv for kk, vv in v.items() if not isinstance(vv, (list, dict))}
                   for k, v in stage.items() if isinstance(v, dict)},
        "weights": {"matched": len(placed) - unmatched, "unmatched": unmatched,
                    "forced": wstats, "fill": fill},
        "pose_back": back,
        "final_clearance": {"move": c1, "conform": c2},
        "object": stats, "winding": {"faces": winding_flipped, "islands": islands,
                                     "evaluated_faces": winding_faces},
    }
    return result


def main():
    args = parse_args()
    races = [RACES["male"], RACES["female"]] if args.race == "both" else [RACES[args.race]]
    results = []
    for race in races:
        results.append(fit_one(args, race))
    out = {"blend": bpy.data.filepath, "item": args.item, "rows": results}
    if args.report:
        os.makedirs(os.path.dirname(os.path.abspath(args.report)), exist_ok=True)
        json.dump(out, open(args.report, "w", encoding="utf-8"), indent=1)
        log("WROTE %s" % args.report)
    if args.probe_only:
        log("PROBE_ONLY: not saving")
        return
    if args.out:
        bpy.context.preferences.filepaths.save_version = 0
        out_path = os.path.abspath(args.out)
        os.makedirs(os.path.dirname(out_path), exist_ok=True)
        log("before save: rig.mw scale %s; body.mw scale %s"
            % (tuple(round(x, 4) for x in bpy.data.objects[RACES["male"]["rig"]].matrix_world.to_scale()),
               tuple(round(x, 4) for x in bpy.data.objects[RACES["male"]["body"]].matrix_world.to_scale())))
        bpy.ops.wm.save_as_mainfile(filepath=out_path)
        log("SAVED %s (%.1f MB)" % (out_path, os.path.getsize(out_path) / 1024 / 1024))
    log("DONE_GLOVE_POSED")


if __name__ == "__main__":
    main()
