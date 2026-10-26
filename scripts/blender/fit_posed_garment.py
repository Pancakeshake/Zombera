"""PROTOTYPE: "pose, don't sculpt" fit for sleeved / long garments.

Opt-in only. This file does not change any pipeline default and nothing imports it; it is run by hand:

  blender --background <assembled.blend> --python scripts/blender/fit_posed_garment.py -- \
      --item Brown_Leather_Jacket --out artifacts/sleevefit/out/Brown_Leather_Jacket.blend \
      --report artifacts/sleevefit/out/Brown_Leather_Jacket.json

What it does, and what it deliberately does NOT do
--------------------------------------------------
1. PLACE rigidly. Uniform scale from SHOULDER/CHEST WIDTH (the source's torso width against the body's
   chest width), then seat the top at the body's shoulder line and centre the chest band. Never
   collar-to-hem, so a short sleeve cannot shrink the torso and a long jacket cannot be scaled up by its
   own length.
2. SKIN in the SOURCE's pose. The body's arm angle is measured from `LeftArm`->`LeftHand`; the garment's
   authored sleeve angle is measured from its own cuff geometry (boundary loop when it has one, geometric
   distal-centroid otherwise - the leather jacket's front/cuffs are folds, not mesh borders). If they
   differ, a COPY of the body is posed to the garment's angle, the nearest-face weight transfer runs
   against that posed copy, and the garment's arm-weighted vertices are then rotated back to the body's
   angle through those same weights. This is linear-blend skinning: every arm bone shares the rotation, so
   the sleeve rotates as a tube about the shoulder and its length is preserved. No vertex is sculpted.
3. HEM. The authored hem is kept. Only tee/tank classes get a floor: if the placed hem is above the
   waistband (`lower_back - 0.03`) the whole garment is moved down to it. Jackets and button-ups keep the
   authored length - the shipped `--hem-restore --hem-below-hip 0.03` pinned every shaped garment to the
   waistband, which is why the jacket hem rose to 1.043 m.
4. LIGHT clearance. One `clear_penetration` at an 8 mm stand-off, two Laplacian smoothing passes limited to
   the vertices that moved, then one more clearance pass. No conform-to-chords, no sleeve trim, no collar
   dip, no sleeve landmark rebuild.
5. WRITE the pipeline's own layout: `<Item>_M` in `Weighted_Optimised_Clothes_Male`, vertex groups copied
   from the body, parented to `Hips` with the same matrix_parent_inverse, ARMATURE modifier. Then the
   fit's OWN `verify()` runs on it (imported from EquipClothesOnUmaBody.py, which supports being imported
   as a module) and its report text is scored by `gates.gate_fit`, i.e. the same checks the pipeline gates
   on - not a re-implementation.

Hardening added for the SHIRT/TANK class (2026-10-26):
  * UVs are copied from the source mesh. `from_pydata` builds no UV layer, and with none EEVEE samples
    generated coordinates - that was the blocky patchwork / dark-grey texture on the prototype renders.
  * Arm-chain weights are the body's `*Adjust` DNA groups (LeftArmAdjust, LeftForeArmAdjust,
    LeftForeArmTwistAdjust, LeftHand) and are matched by side + Arm/Hand, not by the plain Mecanim
    names (there is no `LeftForeArm` group). The transferred weights are then gated: a sleeveless
    garment keeps no arm weight (that was the armpit membrane at arms +30); a sleeve keeps weight only
    in the tube along the arm, ramped from the shoulder joint, and loses it on the torso side of the
    armhole. This is also what makes the measured T-side drop actually rotate the sleeve.
  * A bounded conform pulls vertices standing off more than 40 mm toward a 30 mm shell, 35 mm total per
    vertex and 10 mm on every protected hem/neck/cuff boundary. Sleeve reach and the front hem are
    measured before/after and reported.
  * The fit's own `fix_winding` + `orient_islands_outward` run on the built object.
  * `--race female` uses UMA_Human_Female / Hips_Female, the female collection, `_F` suffix and that
    body's own shoulder width/arm angle.
"""


import argparse
import bmesh
import importlib.util
import json
import math
import os
import sys

import bpy
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(HERE))
if HERE not in sys.path:
    sys.path.insert(0, HERE)

# The fit is importable as a module on purpose (`opts = parse_args([])` under __name__ != "__main__"),
# so its landmark/weight/clearance/verify code is reused verbatim instead of copied.
_spec = importlib.util.spec_from_file_location("equip_fit_module",
                                               os.path.join(HERE, "EquipClothesOnUmaBody.py"))
fit = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(fit)
import garment_pose  # noqa: E402  (sleeve angles, pure geometry)

# THE BODY'S DEFORM GROUPS ARE THE `*Adjust` DNA BONES, not `LeftArm`/`LeftForeArm` (measured: the male
# body has LeftArmAdjust / LeftForeArmAdjust / LeftForeArmTwistAdjust / LeftShoulderAdjust and NO plain
# `LeftForeArm` group; only `LeftHand` is exact). Matching the plain Mecanim names missed every sleeve
# group, so the pose-back carried a ~0.07 weight and the measured drop was never applied. Name test:
# same side prefix, contains "Arm" or "Hand", and NOT the clavicle/trapezius (those do not rotate with
# the arm). See `side_weight`.
RACES = {
    "male": {"body": "UMA_Human_Male", "rig": "Hips", "tag": "Male", "suffix": "_M",
             "collection": "Weighted_Optimised_Clothes_Male"},
    "female": {"body": "UMA_Human_Female", "rig": "Hips_Female", "tag": "Female", "suffix": "_F",
               "collection": "Weighted_Optimised_Clothes_Female"},
}
# tee / tank only: the hem must reach the waistband. Jackets and button-ups keep their authored length.
HEM_FLOOR_ITEMS = {"White_Shirt", "Singlet_Shirt"}
# The class stand-off limit the conform pulls to. The fit's own `stand-off as designed` check allows a
# 50 mm median/p95 and 100 mm max for these rows, so 40 mm is the limit, the target is a little inside it.
CONFORM_LIMIT_M = 0.040
CONFORM_TARGET_M = 0.030
CONFORM_STEP_M = 0.015
CONFORM_TOTAL_M = 0.035
CONFORM_BOUNDARY_M = 0.010
# A vertex "has no weight" when its deform weights SUM to less than this. Counting weight ENTRIES is
# wrong: a zero-valued entry is not a weight, and that is exactly how build 310 shipped 42 vertices
# whose only weights were arm bones that `limit_arm_weights` had scaled to 0.
WEIGHT_EPS = 1e-4


def log(msg=""):
    print(msg, flush=True)


def parse_args():
    argv = sys.argv
    sep = argv.index("--") if "--" in argv else len(argv)
    p = argparse.ArgumentParser(prog="fit_posed_garment")
    p.add_argument("--item", required=True)
    p.add_argument("--src", default="", help="source object name (default: --item)")
    p.add_argument("--race", default="male", choices=sorted(RACES),
                   help="which body/rig to fit. The pipeline solves each race's frame separately; the "
                        "female rig is parked away in X and has its own shoulder width and arm angle.")
    p.add_argument("--out", default="", help="save the prototype blend here")
    p.add_argument("--report", default="", help="write the measurement/check JSON here")
    p.add_argument("--probe-only", action="store_true")
    p.add_argument("--standoff", type=float, default=0.008)
    p.add_argument("--smooth-iters", type=int, default=2)
    p.add_argument("--smooth-strength", type=float, default=0.35)
    p.add_argument("--weight-smooth", type=int, default=6)
    p.add_argument("--max-influences", type=int, default=4)
    p.add_argument("--conform-limit", type=float, default=CONFORM_LIMIT_M)
    p.add_argument("--conform-target", type=float, default=CONFORM_TARGET_M)
    p.add_argument("--conform-step", type=float, default=CONFORM_STEP_M)
    p.add_argument("--conform-max", type=float, default=CONFORM_TOTAL_M)
    p.add_argument("--conform-boundary-max", type=float, default=CONFORM_BOUNDARY_M)
    p.add_argument("--conform-rounds", type=int, default=3)
    p.add_argument("--no-conform", action="store_true", help="control: skip the bounded conform")
    p.add_argument("--no-arm-limit", action="store_true",
                   help="control: keep the raw transferred arm weights (reproduces the armpit membrane)")
    p.add_argument("--no-sleeve-pose", action="store_true",
                   help="control: leave the authored sleeve angle untouched (delta 0)")
    return p.parse_args(argv[sep + 1:])


def unhide_all():
    """Stale matrix_world on a hidden/excluded collection is a documented trap; clear it first."""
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
    """(width, centre_y) of the torso, by the fit-diag 10-band method: the widest band is the arms, so
    the torso is the median width of the bands no wider than 72% of that. Works on A-pose and T-pose."""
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
        bands.append({"z": (z0 + z1) / 2.0, "w": max(xs) - min(xs),
                      "cx": (min(xs) + max(xs)) / 2.0, "cy": (min(ys) + max(ys)) / 2.0})
    if not bands:
        return None, None, []
    xmax = max(b["w"] for b in bands)
    torso = [b for b in bands if b["w"] <= 0.72 * xmax] or bands
    torso.sort(key=lambda b: b["w"])
    pick = torso[len(torso) // 2]
    return pick["w"], pick["cy"], bands


def shoulder_seam_z(points, centre_x, half_width):
    band = [p for p in points if 0.55 * half_width <= abs(p.x - centre_x) <= 0.90 * half_width]
    if not band:
        return max(p.z for p in points)
    return max(p.z for p in band)


def arm_alignment(points, left_arm, left_hand, right_arm, right_hand):
    """Does the authored sleeve already LIE ON the body's arm (A-pose), or does it stick out (T-pose)?

    Pure measurement: fraction of the sleeve lobe within 11 cm of the body's own shoulder->hand segment
    and how far along it the fabric reaches. A T-pose sleeve leaves that tube after t~0.2 and its cuff
    sits 20-40 cm above the arm, so both numbers are tiny. This decides whether a sleeve drop is needed
    AT ALL - which is the first question, and the one the pipeline never asks (it applies the full
    41.63 deg body angle as an increment to every axis-weighted sleeve).
    """
    out = {}
    for side, a, b in (("L", left_arm, left_hand), ("R", right_arm, right_hand)):
        ab = b - a
        length = max(ab.length, 1e-6)
        near = []
        for p in points:
            t = (p - a).dot(ab) / (length * length)
            if not (0.10 <= t <= 1.20):
                continue
            d = (p - (a + ab * t)).length
            if d <= 0.11:
                near.append(t)
        tmax = max(near) if near else 0.0
        out[side] = {"n": len(near), "t_max": tmax, "reach_m": tmax * length,
                     "aligned": len(near) >= 6 and tmax >= 0.35}
    return out


def sleeve_axis_angle(points, centre_x, torso_half, seam_z, hem):
    """Fallback authored angle (no usable cuff loop): shoulder proxy -> distal centroid, EXPORT the hem.

    Without the hem exclusion the jacket's hem (as wide as the torso and 0.79 m below the shoulder)
    dominates the distal 15% and reads 80 deg for a sleeve that follows a 42 deg arm. Verified against
    the fit-stages sleeve extent (Brown 0.449 m along the arm at source).
    """
    out = {}
    floor = (hem + 0.08) if hem is not None else None
    for side, sign in (("L", +1), ("R", -1)):
        ext = [p for p in points if (p.x - centre_x) * sign > torso_half
               and (floor is None or p.z > floor)]
        if len(ext) < 12:
            out[side] = None
            continue
        sx = centre_x + sign * torso_half
        shoulder = Vector((sx, sum(p.y for p in ext) / len(ext), seam_z))
        ds = sorted(((p - shoulder).length, p) for p in ext)
        cut = ds[int(0.85 * (len(ds) - 1))][0]
        distal = [p for d, p in ds if d >= cut]
        cuff = sum(distal, Vector()) / len(distal)
        run = abs(cuff.x - shoulder.x)
        drop = shoulder.z - cuff.z
        out[side] = {"angle_deg": math.degrees(math.atan2(drop, max(run, 1e-6))),
                     "cuff_centre": list(cuff), "length_m": (cuff - shoulder).length,
                     "torso_half_m": torso_half, "n": len(ext)}
    return out


def authored_angles(points, tris, centre_x, torso_half, seam_z, hem, shoulder_L, shoulder_R, say=None):
    """Sleeve axis below horizontal, SHOULDER JOINT -> CUFF CENTRE (the task's own definition).

    Cuff candidates are boundary loops that are (a) outboard of the torso end, (b) a plausible cuff
    radius 2-14 cm, and (c) at least 15% of the garment height above the hem. Filter (c) is the one that
    matters: on the cut jacket the hem ring is also a boundary hole, and its side lobes are the most
    lateral loops on the mesh - picked as "cuffs" they read a 2 m shoulder->cuff length and a 28 deg
    "pose" that lifts the hem 0.42 m. A hem hole is at the hem; a cuff is not.
    """
    height = max(p.z for p in points) - min(p.z for p in points)
    rows = garment_pose._loop_rows(points, tris, None)
    usable = []
    for row in rows:
        c = row["centre"]
        if not (0.02 <= row["radius"] <= 0.14):
            continue
        if hem is not None and c.z < hem + 0.15 * height:
            continue
        if abs(c.x - centre_x) <= torso_half:
            continue
        usable.append(row)
    if say is not None:
        say("  cuff candidates: %s"
            % (", ".join("%dv r%.3f at (%.3f, %.3f)" % (r["verts"], r["radius"], r["centre"].x, r["centre"].z)
                         for r in sorted(usable, key=lambda r: -r["verts"])[:6]) or "none"))
    out = {}
    for side, sign, shoulder in (("L", +1, shoulder_L), ("R", -1, shoulder_R)):
        pool = [row for row in usable if (row["centre"].x - centre_x) * sign > 0]
        if not pool:
            continue
        row = max(pool, key=lambda r: abs(r["centre"].x - centre_x))
        c = row["centre"]
        run = abs(c.x - shoulder.x)
        drop = shoulder.z - c.z
        out[side] = {"angle_deg": math.degrees(math.atan2(drop, max(run, 1e-6))),
                     "cuff_centre": list(c), "cuff_radius": row["radius"],
                     "length_m": (c - shoulder).length,
                     "method": "cuff loop from the body shoulder", "n": row["verts"]}
    if len(out) == 2:
        return out
    fallback = sleeve_axis_angle(points, centre_x, torso_half, seam_z, hem)
    for side in ("L", "R"):
        if fallback.get(side):
            fallback[side]["method"] = "distal centroid (no cuff loop)"
    return fallback


def chord_clear(points, tris, bvh, standoff, rounds=3, gain=0.65):
    """Face-centre clearance for a coarse mesh: vertex clearance alone leaves a body poking through the
    middle of a 6-19 cm facet. Every face centre still inside the stand-off shell pushes its three
    vertices out along the body normal by `gain` of the deficit. Vertices only; no topology, no sculpt."""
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
                points[i] = points[i] + d
                moved.add(i)
                worst = max(worst, d.length)
    return points, {"faces_moved": count if rounds else 0, "vertices_moved": len(moved), "worst": worst}


def rotated(point, pivot, degrees, side):
    """Rotate a point about pivot in the frontal (XZ) plane; positive = arm swings DOWN.
    Mirror the angle for the right arm because the pivot is on the other side of x."""
    ang = math.radians(degrees) * (1.0 if side == "L" else -1.0)
    m = Matrix.Rotation(ang, 4, "Y")
    return pivot + (m @ (point - pivot))


def is_arm_group(name, side):
    """A group that ROTATES when this arm rotates: same side, an Arm/Hand bone, not the clavicle.

    The body's deform groups are LeftArmAdjust, LeftForeArmAdjust, LeftForeArmTwistAdjust and LeftHand;
    LeftShoulderAdjust/LeftTrapezius are the clavicle/trapezius and must NOT be counted as arm rotation
    (they are children of the clavicle, which UpperArm rotation does not move).
    """
    prefix = "Left" if side == "L" else "Right"
    if not name.startswith(prefix):
        return False
    if "Shoulder" in name or "Trapezius" in name:
        return False
    return "Arm" in name or "Hand" in name


def side_weight(blend, names_by_index, side):
    total = 0.0
    for gi, w in blend.items():
        if is_arm_group(names_by_index.get(gi) or "", side):
            total += w
    return min(1.0, total)


def arm_axis(L, side):
    a = L["left_arm" if side == "L" else "right_arm"]
    b = L["left_hand" if side == "L" else "right_hand"]
    ab = b - a
    return a, ab.normalized(), max(ab.length, 1e-6)


def arm_gate(p, side, L, centre_x, torso_half, has_sleeve, arm_radius):
    """Fraction of the transferred arm weight this vertex is ALLOWED to keep.

    The membrane the architect saw at arms +30 is the armhole rim of the tank: the body's own armpit
    verts carry arm weight, the nearest-face transfer copies it, and lifting the arm then drags the
    whole side of the garment out as a sheet of cloth. A garment with no sleeve must not follow the
    arm at all, so that case returns 0 outright.

    For a sleeved garment the sleeve is the tube along the arm. The gate is a ramp from the shoulder
    joint (0 at t=0, full by 14 % of the arm, so the shoulder cap still blends), zero inboard of the
    shoulder-joint plane close to the armpit (the torso side of the armhole), and zero outside a
    generous tube radius (the sheet down the side). Nothing here moves a vertex; it only decides
    which bone may carry it.
    """
    if not has_sleeve:
        return 0.0
    a, u, length = arm_axis(L, side)
    rel = p - a
    t = rel.dot(u) / length
    d = (rel - u * rel.dot(u)).length
    if t <= 0.0 or d > max(0.20, 2.2 * arm_radius):
        return 0.0
    ramp = min(1.0, max(0.0, (t - 0.0) / 0.14))
    sign = 1.0 if side == "L" else -1.0
    outboard = (p.x - centre_x) * sign - torso_half
    if t < 0.20 and outboard < -0.010:
        return 0.0
    return ramp


def limit_arm_weights(points, per_vertex, names_by_index, L, centre_x, torso_half,
                      has_sleeve, arm_radius):
    """Scale every arm-chain weight by `arm_gate` and renormalise. Returns stats for the report."""
    scaled = zeroed = 0
    before = []
    after = []
    for i, p in enumerate(points):
        blend = per_vertex[i]
        if not blend:
            continue
        b = sum(w for gi, w in blend.items() if is_arm_group(names_by_index.get(gi) or "", "L")
                or is_arm_group(names_by_index.get(gi) or "", "R"))
        before.append(b)
        for side in ("L", "R"):
            frac = arm_gate(p, side, L, centre_x, torso_half, has_sleeve, arm_radius)
            if frac >= 0.999:
                continue
            touched = False
            for gi in list(blend):
                if is_arm_group(names_by_index.get(gi) or "", side):
                    blend[gi] *= frac
                    touched = touched or blend[gi] > 1e-9
                    scaled += 1
            if frac <= 1e-9 and not touched:
                zeroed += 1
        total = sum(blend.values())
        if total > 1e-9:
            for gi in blend:
                blend[gi] /= total
        after.append(sum(w for gi, w in blend.items() if is_arm_group(names_by_index.get(gi) or "", "L")
                         or is_arm_group(names_by_index.get(gi) or "", "R")))
    keep = sorted(after)

    def q(vals, qq):
        return vals[min(len(vals) - 1, int(qq * len(vals)))] if vals else 0.0
    return {"vertices": len(before), "scaled": scaled,
            "arm_weight_before_p50": q(sorted(before), 0.50),
            "arm_weight_before_p95": q(sorted(before), 0.95),
            "arm_weight_after_p50": q(keep, 0.50),
            "arm_weight_after_p95": q(keep, 0.95)}


def weight_total(blend):
    """A vertex's deform weight SUM. A zero-valued entry is NOT a weight.

    This is the distinction that hid build 310's defect: `limit_arm_weights` leaves an all-zero
    dict, and the old `unweighted` counter counted dict entries, so 42 armhole-rim vertices whose
    only transferred weights were arm bones read as "weighted".
    """
    return sum(w for w in blend.values() if w > 0.0)


def normalise_weights(per_vertex):
    """Scale every vertex's deform weights to sum exactly 1. Returns how many needed it."""
    changed = 0
    for i, blend in enumerate(per_vertex):
        kept = {gi: w for gi, w in blend.items() if w > 0.0}
        total = sum(kept.values())
        if total <= 0.0:
            per_vertex[i] = {}
            continue
        if abs(total - 1.0) > 1e-9:
            changed += 1
        per_vertex[i] = {gi: w / total for gi, w in kept.items()}
    return changed


def flood_fill_weights(points, tris, per_vertex, floor=WEIGHT_EPS, max_influences=4):
    """Give every vertex whose deform weight SUM is below `floor` the weights of its nearest
    weighted neighbours along mesh edges (multi-source BFS, nearest layer first), then normalise
    every vertex's weights to sum to 1.

    THE DEFECT THIS FIXES: `limit_arm_weights` strips ALL arm weight from a sleeveless garment. An
    armhole-rim vertex whose only transferred weights were `*ArmAdjust` is left with nothing, and a
    skinned vertex is `sum(w_i * bone_i)` - UMA's root sits at the feet, so a zero-weight vertex
    collapses toward the ankles in Unity. `ProbeGarmentWeights.py` measures the sums; every shipped
    garment measures 1.000.

    Runs AFTER `limit_arm_weights` and after every other place this fit removes weight, and after
    the sleeve pose-back, so repairing weights cannot move a vertex.
    """
    adjacency = [set() for _ in points]
    for tri in tris:
        n = len(tri)
        for a in range(n):
            i, j = tri[a], tri[(a + 1) % n]
            adjacency[i].add(j)
            adjacency[j].add(i)
    known = [weight_total(blend) >= floor for blend in per_vertex]
    frontier = [i for i, ok in enumerate(known) if ok]
    filled = layers = 0
    while frontier:
        nxt = {}
        for i in frontier:
            for j in adjacency[i]:
                if known[j] or j in nxt:
                    continue
                acc = {}
                for k in adjacency[j]:
                    if not known[k]:
                        continue
                    total = weight_total(per_vertex[k])
                    if total <= 0.0:
                        continue
                    for gi, w in per_vertex[k].items():
                        if w > 0.0:
                            acc[gi] = acc.get(gi, 0.0) + w / total
                if acc:
                    nxt[j] = acc
        if not nxt:
            break
        for j, blend in nxt.items():
            top = sorted(blend.items(), key=lambda kv: -kv[1])[:max_influences]
            total = sum(w for _, w in top)
            per_vertex[j] = {gi: w / total for gi, w in top}
            known[j] = True
            filled += 1
        frontier = list(nxt)
        layers += 1
    normalised = normalise_weights(per_vertex)
    return per_vertex, {"filled": filled, "layers": layers,
                        "unreachable": sum(1 for ok in known if not ok),
                        "normalised": normalised, "floor": floor}


def boundary_vertices(tris, count=None):
    """Vertices on an open edge (hem, neck, cuffs, front opening, armholes) - the authored boundaries."""
    edges = {}
    for tri in tris:
        n = len(tri)
        for a in range(n):
            e = (tri[a], tri[(a + 1) % n])
            key = (e[0], e[1]) if e[0] < e[1] else (e[1], e[0])
            edges[key] = edges.get(key, 0) + 1
    out = set()
    for (i, j), c in edges.items():
        if c == 1:
            out.add(i)
            out.add(j)
    return out


def boundary_loops(tris):
    """Connected components of the open edges, as vertex-index sets."""
    parent = {}

    def find(a):
        parent.setdefault(a, a)
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a

    edges = {}
    for tri in tris:
        n = len(tri)
        for a in range(n):
            e = (tri[a], tri[(a + 1) % n])
            key = (e[0], e[1]) if e[0] < e[1] else (e[1], e[0])
            edges[key] = edges.get(key, 0) + 1
    for (i, j), c in edges.items():
        if c != 1:
            continue
        ri, rj = find(i), find(j)
        if ri != rj:
            parent[rj] = ri
    loops = {}
    for v in parent:
        loops.setdefault(find(v), set()).add(v)
    return [s for s in loops.values() if len(s) >= 2]


def boundary_caps(points, tris, L, protected_cap, other_cap):
    """Per-boundary-vertex displacement cap: 10 mm on the authored hem/neck/sleeve boundaries.

    A loop is PROTECTED when it is the neck opening (nearest the Neck bone), a cuff/armhole (near an
    arm segment), or the hem (its lowest vertex is the garment's lowest). Everything else that happens
    to be an open edge - a pinhole left by a cut, a front placket that is authored loose - is an open
    boundary too, but not one of the three the task protects, so it may still conform normally.
    """
    zmin = min((p.z for p in points), default=0.0)
    arms = [(L["left_arm"], L["left_hand"]), (L["right_arm"], L["right_hand"])]
    caps, kinds = {}, {}
    for loop in boundary_loops(tris):
        pts = [points[i] for i in loop]
        c = sum(pts, Vector()) / len(pts)
        zlo = min(p.z for p in pts)
        kind = "other"
        # A 4-vertex pinhole is a cut artifact, not an authored hem/neck/sleeve opening: protecting it
        # at 10 mm would leave a one-vertex 100 mm spike that fails the fit's own max stand-off gate.
        if len(loop) < 8:
            kind = "other"
        elif zlo <= zmin + 0.06:
            kind = "hem"
        elif (c - L["neck"]).length <= 0.24:
            kind = "neck"
        else:
            for a, b in arms:
                ab = b - a
                t = max(0.0, min(1.0, (c - a).dot(ab) / max(ab.length_squared, 1e-12)))
                if (c - (a + ab * t)).length <= 0.22 and t <= 1.25:
                    kind = "sleeve"
                    break
        caps_here = protected_cap if kind in ("hem", "neck", "sleeve") else other_cap
        kinds[kind] = kinds.get(kind, 0) + len(loop)
        for i in loop:
            caps[i] = min(caps.get(i, other_cap), caps_here)
    return caps, kinds


def conform_toward_body(points, tris, bvh, limit, target, step, total_max, caps,
                        protected, rounds):
    """Bounded conform: only vertices standing off MORE than `limit` move, toward a `target` shell.

    Per-vertex displacement is capped (`step` per round, `given cap` in total). `caps` supplies the
    per-vertex total; the authored hem/neck/sleeve loops get a 10 mm cap so they are not rewritten.
    Nothing is snapped onto the body: a vertex at 135 mm ends near `limit`, not at 0.
    """
    n = len(points)
    cumulative = [0.0] * n
    moved = set()
    worst = 0.0
    for _ in range(max(0, rounds)):
        count = 0
        nxt = list(points)
        for i, p in enumerate(points):
            loc, nor, idx, dist = bvh.find_nearest(p, 1.0)
            if loc is None or nor is None:
                continue
            signed = (p - loc).dot(nor)
            if signed <= limit:
                continue
            goal = loc + nor * target
            delta = goal - p
            if delta.length < 1e-6:
                continue
            d = min(delta.length, step, max(0.0, caps.get(i, total_max) - cumulative[i]))
            if d <= 1e-6:
                continue
            nxt[i] = p + delta.normalized() * d
            cumulative[i] += d
            moved.add(i)
            worst = max(worst, cumulative[i])
            count += 1
        points = nxt
        if not count:
            break
    return points, {"moved": len(moved), "worst": worst,
                    "boundary_moved": len(moved & protected),
                    "boundary_max": max((cumulative[i] for i in moved & protected), default=0.0),
                    "limit": limit, "target": target}


def gap_percentiles(points, bvh):
    vals = []
    for p in points:
        loc, nor, idx, dist = bvh.find_nearest(p, 1.0)
        if loc is not None:
            vals.append(dist)
    vals.sort()

    def q(qq):
        return vals[min(len(vals) - 1, int(qq * len(vals)))] if vals else None
    return {"p50": q(0.50), "p95": q(0.95), "max": vals[-1] if vals else None, "n": len(vals)}


def moved_smooth(points, tris, moved_ids, iters, strength):
    if not moved_ids or iters <= 0:
        return points
    adjacency = [set() for _ in points]
    for tri in tris:
        n = len(tri)
        for a in range(n):
            i, j = tri[a], tri[(a + 1) % n]
            adjacency[i].add(j)
            adjacency[j].add(i)
    ids = [i for i in moved_ids if adjacency[i]]
    for _ in range(iters):
        nxt = list(points)
        for i in ids:
            nb = [points[j] for j in adjacency[i]]
            avg = sum(nb, Vector()) / len(nb)
            nxt[i] = points[i] + (avg - points[i]) * strength
        points = nxt
    return points


def clean_previous(name):
    old = bpy.data.objects.get(name)
    if old is not None:
        me = old.data
        bpy.data.objects.remove(old, do_unlink=True)
        if me is not None and me.users == 0:
            bpy.data.meshes.remove(me)


def copy_shading(src, mesh):
    """Copy the source's shading attributes onto the rebuilt mesh.

    `from_pydata` carries geometry only: it produced an all-FLAT mesh with zero sharp edges, which is
    why every prototype render showed facets while the shipped fit (same material, same normals setup)
    rendered smooth. The shipped objects in `finished-fits.blend` were measured before writing this:
    every polygon `use_smooth`, an explicit `sharp_edge` attribute (16 edges on White, 38 on Button,
    2 on Singlet), NO custom split normals, NO auto-smooth modifier. The assembled source object has
    exactly that same pattern, so copying the source flags reproduces the shipped shading without
    inventing an angle. Custom split normals are copied when the source has them; when it does not,
    the per-face smooth flags + sharp edges ARE the shipped auto-smooth behaviour.

    Only if a source is fully flat with no sharp edges at all (not the case for these cuts) does the
    fallback shade all-smooth and mark edges sharp by a 30 degree dihedral, the shipped objects'
    smooth-and-author-sharp pattern.
    """
    smooth = 0
    for p, sp in zip(mesh.polygons, src.data.polygons):
        p.use_smooth = sp.use_smooth
        p.material_index = sp.material_index
        smooth += 1 if p.use_smooth else 0
    edge_map = {}
    for e in mesh.edges:
        a, b = e.vertices
        edge_map[(a, b) if a < b else (b, a)] = e
    sharp = 0
    for e in src.data.edges:
        if not e.use_edge_sharp:
            continue
        a, b = e.vertices
        de = edge_map.get((a, b) if a < b else (b, a))
        if de is not None:
            de.use_edge_sharp = True
            sharp += 1
    custom = False
    if src.data.has_custom_normals and len(src.data.corner_normals) == len(mesh.loops):
        try:
            mesh.normals_split_custom_set([tuple(nv.vector) for nv in src.data.corner_normals])
            custom = True
        except Exception as exc:                                # pragma: no cover
            log("  WARNING: custom split normals NOT copied: %s" % exc)
    elif smooth == 0 and sharp == 0:
        # Fallback: no authored smooth/sharp data at all. Shade smooth and sharp by a 30 deg dihedral,
        # which is the shipped objects' "all polygons smooth + authored sharp edges" pattern.
        for p in mesh.polygons:
            p.use_smooth = True
        bm = bmesh.new()
        bm.from_mesh(mesh)
        for e in bm.edges:
            if len(e.link_faces) == 2:
                e.smooth = abs(e.calc_face_angle(0.0)) < math.radians(30.0)
        bm.to_mesh(mesh)
        bm.free()
        smooth = sum(1 for p in mesh.polygons if p.use_smooth)
        sharp = sum(1 for e in mesh.edges if e.use_edge_sharp)
        log("  source had no smooth/sharp data: shaded smooth with 30 deg sharp edges")
    mesh.update()
    return {"smooth_polys": smooth, "flat_polys": len(mesh.polygons) - smooth,
            "sharp_edges": sharp, "custom_normals": custom,
            "source_smooth_polys": sum(1 for p in src.data.polygons if p.use_smooth),
            "source_sharp_edges": sum(1 for e in src.data.edges if e.use_edge_sharp),
            "source_custom_normals": bool(src.data.has_custom_normals)}


def make_object(src, name, points, tris, rig, body, per_vertex, body_group_names,
                max_influences, collection, set_name):
    mesh = bpy.data.meshes.new(name)
    inverse = body.matrix_world.inverted()
    mesh.from_pydata([tuple(inverse @ p) for p in points], [], [tuple(t) for t in tris])
    mesh.update()
    # SHADING DEFECT: from_pydata also drops the source's per-face smooth flags and sharp_edge
    # attribute (and any custom split normals), leaving an all-flat mesh - the faceted prototype
    # renders. Copy them exactly; the shipped objects use the same smooth+authored-sharp pattern.
    shading = copy_shading(src, mesh)
    for mat in src.data.materials:
        mesh.materials.append(mat)

    # THE TEXTURE DEFECT: `from_pydata` builds geometry only, so the new mesh had ZERO UV layers while
    # the material's image nodes are wired to the active UV map. With no UV map EEVEE falls back to
    # generated coordinates - that is the blocky patchwork on Button/Singlet and the dark grey on White
    # (the generated position sampled the black part of the atlas). The material, image and colour space
    # were already identical; the UVs were the missing link. The topology is the source's, polygon for
    # polygon and in the same vertex order, so loop UVs copy 1:1.
    uv_copied = []
    if len(mesh.loops) == len(src.data.loops):
        for lay in src.data.uv_layers:
            dst = mesh.uv_layers.new(name=lay.name)
            for i, d in enumerate(lay.data):
                dst.data[i].uv = d.uv
            dst.active_render = lay.active_render
            uv_copied.append(lay.name)
        if src.data.uv_layers.active is not None:
            mesh.uv_layers.active = mesh.uv_layers.get(src.data.uv_layers.active.name)
    else:
        log("  WARNING: loop count %d != source %d - UVs NOT copied"
            % (len(mesh.loops), len(src.data.loops)))
    obj = bpy.data.objects.new(name, mesh)
    # same collection layout the fit writes: Weighted_Optimised_Clothes_Male/<Set>
    set_coll = fit.set_collection(collection, set_name)
    set_coll.objects.link(obj)
    obj.matrix_world = body.matrix_world.copy()

    created = {}
    for i, blend in enumerate(per_vertex):
        for gi, w in blend.items():
            if w <= 0.0:
                continue
            gname = body_group_names.get(gi)
            if gname is None:
                continue
            vg = created.get(gname) or obj.vertex_groups.new(name=gname)
            created[gname] = vg
            vg.add([i], w, "REPLACE")
    bone_names = {b.name for b in rig.data.bones}
    unresolved = sorted(n for n in created if n not in bone_names)

    # THE COUNTER DEFECT: this used to count a vertex as weighted when its `blend` dict held an
    # entry, even a zero-valued one, so build 310 reported 0 unweighted while 42 vertices summed
    # to 0. Count by the weight SUM that was actually written, and report the range.
    sums = [sum(g.weight for g in v.groups) for v in mesh.vertices]
    unweighted = sum(1 for s in sums if s < WEIGHT_EPS)

    obj.parent = rig
    obj.parent_type = "OBJECT"
    obj.matrix_parent_inverse = rig.matrix_world.inverted()
    obj.matrix_world = body.matrix_world.copy()
    mod = obj.modifiers.new(name="Armature", type="ARMATURE")
    mod.object = rig
    mod.use_vertex_groups = True
    stats = {"source": src.name, "vertices": len(mesh.vertices), "unweighted": unweighted,
             "weight_sum_min": min(sums) if sums else 0.0,
             "weight_sum_max": max(sums) if sums else 0.0,
             "weight_sum_below_eps": sum(1 for s in sums if s < WEIGHT_EPS),
             "groups": len(created), "unresolved": len(unresolved), "rig": rig.name,
             "max_influences": max_influences, "uv_layers": uv_copied, "shading": shading}
    return obj, stats


def main():
    args = parse_args()
    item = args.item
    src_name = args.src or item
    race = RACES[args.race]
    log("=" * 96)
    log("FIT POSED GARMENT (prototype) | %s on %s from %s" % (item, race["tag"], bpy.data.filepath))
    log("=" * 96)

    unhide_all()
    body = bpy.data.objects.get(race["body"])
    rig = bpy.data.objects.get(race["rig"])
    src = bpy.data.objects.get(src_name)
    if body is None or rig is None or src is None:
        raise SystemExit("missing body/rig/source: %r / %r / %r" % (body, rig, src))

    L = fit.measure_body(body, rig)
    body_bvh = fit.body_bvh(body)
    body_group_names = {vg.index: vg.name for vg in body.vertex_groups}
    body_names_by_index = {i: n for i, n in body_group_names.items()}

    body_pts = body_bvh["verts"]
    zs = [p.z for p in body_pts]
    bb = [q for q in body_pts if L["lower_back"].z + 0.10 <= q.z <= L["lower_back"].z + 0.35
          and abs(q.x - L["centre_x"]) < 0.30]
    # SHOULDER WIDTH, from the body's own shoulder joints (LeftArm..RightArm), NOT the chest bbox and
    # NOT collar-to-hem. The bbox at the chest is deltoid-wide (0.59 m on this body) and inflated every
    # garment by ~25%: the tank came out 1.15 m long with its hem at mid-shin.
    bwidth = 2.0 * L["shoulder_half_width"]
    b_cy = (max(p.y for p in bb) + min(p.y for p in bb)) / 2.0 if bb else L["torso_centre_y"]
    waist = L["lower_back"].z - 0.03
    log("body: arm angle %.2f deg | shoulder half width %.4f m | shoulder width %.4f m | waist %.4f m"
        % (L["arm_angle_deg"], L["shoulder_half_width"], bwidth, waist))

    # ------------------------------------------------------------------ 1. measure the SOURCE pose
    pts0 = [src.matrix_world @ v.co for v in src.data.vertices]
    tris = [tuple(p.vertices) for p in src.data.polygons]
    e0 = fit.extents(pts0)
    swidth, s_cy, sbands = torso_width(pts0, (e0[0] + e0[1]) / 2.0)
    if swidth is None:
        raise SystemExit("could not measure the source torso width")
    torso_half0 = swidth / 2.0
    seam0 = shoulder_seam_z(pts0, (e0[0] + e0[1]) / 2.0, torso_half0)
    hem0 = fit.hem_level(pts0, (e0[0] + e0[1]) / 2.0, 0.6 * torso_half0)
    src_cx = (e0[0] + e0[1]) / 2.0
    src_sh = {"L": Vector((src_cx + torso_half0, 0.0, seam0)),
              "R": Vector((src_cx - torso_half0, 0.0, seam0))}
    axis0 = authored_angles(pts0, tris, src_cx, torso_half0, seam0, hem0,
                            src_sh["L"], src_sh["R"], log)
    loops0 = garment_pose.sleeve_angles(pts0, tris, (e0[0] + e0[1]) / 2.0, "normal", log)
    log("source: %d verts, torso width %.4f m, height %.4f m" % (len(pts0), swidth, e0[5] - e0[4]))
    for side in ("L", "R"):
        row = axis0.get(side)
        log("  authored sleeve %s: %s (%s)"
            % (side, "none" if row is None else
               "%.2f deg below horizontal, shoulder->cuff %.4f m" % (row["angle_deg"], row["length_m"]),
               "-" if row is None else row["method"]))
    if loops0:
        log("  cuff-loop local angles: centre L %.2f / R %.2f, normal L %.2f / R %.2f deg"
            % (loops0["detail"]["centre"]["left"], loops0["detail"]["centre"]["right"],
               loops0["detail"]["normal"]["left"], loops0["detail"]["normal"]["right"]))
    else:
        log("  cuff-loop local angles: n/a (no two qualifying cuff loops)")

    # ------------------------------------------------------------------ 2. rigid placement
    scale = max(0.3, min(1.6, bwidth / max(swidth, 1e-6)))
    pivot = Vector(((e0[0] + e0[1]) / 2.0, (e0[2] + e0[3]) / 2.0, e0[4]))
    pts = [pivot + (p - pivot) * scale for p in pts0]
    e = fit.extents(pts)
    lower = [p for p in pts if p.z <= e[4] + 0.35 * (e[5] - e[4])]
    lc = (min(p.x for p in lower), max(p.x for p in lower),
          min(p.y for p in lower), max(p.y for p in lower))
    off = Vector((((lc[0] + lc[1]) / 2.0),  # chest band centre is already body-centred by construction
                  b_cy - (lc[2] + lc[3]) / 2.0,
                  L["shoulder_top_z"] - e[5]))
    off.x = L["centre_x"] - (lc[0] + lc[1]) / 2.0
    pts = [p + off for p in pts]
    e = fit.extents(pts)
    hem = fit.hem_level(pts, L["centre_x"], 0.6 * L["shoulder_half_width"])
    hem_floor_applied = False
    if item in HEM_FLOOR_ITEMS and hem is not None and hem > waist + 1e-4:
        pts = [p + Vector((0.0, 0.0, waist - hem)) for p in pts]
        hem_floor_applied = True
        e = fit.extents(pts)
        hem = fit.hem_level(pts, L["centre_x"], 0.6 * L["shoulder_half_width"])
    log("placement: scale %.4f (chest width %.4f / source %.4f), offset (%.4f, %.4f, %.4f)"
        % (scale, bwidth, swidth, off.x, off.y, off.z))
    log("  top %.4f m | hem %.4f m (waist %.4f, floor %s)"
        % (e[5], hem if hem is not None else -1.0, waist,
           "APPLIED" if hem_floor_applied else ("kept" if item not in HEM_FLOOR_ITEMS else "not needed")))

    # ------------------------------------------------------------------ 3. pose copy of the body, skin, pose back
    torso_half = swidth * scale / 2.0
    seam = shoulder_seam_z(pts, L["centre_x"], torso_half)
    axis_placed = authored_angles(pts, tris, L["centre_x"], torso_half, seam, hem,
                                  L["left_arm"], L["right_arm"])
    align = arm_alignment(pts, L["left_arm"], L["left_hand"], L["right_arm"], L["right_hand"])
    for side in ("L", "R"):
        log("  placed sleeve %s: %d points within 11 cm of the arm, reaches %.3f m along it (%.3f of the "
            "shoulder->hand length) -> %s"
            % (side, align[side]["n"], align[side]["reach_m"], align[side]["t_max"],
               "ON THE ARM (no drop needed)" if align[side]["aligned"] else "OFF the arm (pose it)"))
    garment_angle = {"L": L["arm_angle_deg"], "R": L["arm_angle_deg"]}
    authored = {"L": None, "R": None}
    for side in ("L", "R"):
        if axis_placed.get(side) is not None:
            authored[side] = axis_placed[side]["angle_deg"]
    has_sleeve = (any(align[s]["n"] >= 6 for s in ("L", "R"))
                  or all(axis_placed.get(s) and axis_placed[s].get("cuff_radius") for s in ("L", "R")))
    # A sleeve authored SHALLOWER than the arm is a T-pose-ish sleeve and must drop onto the arm. One
    # authored STEEPER than the arm is already draping past it; rotating it up about the shoulder turns
    # the tube into a flat wing (measured on this jacket: 37 deg up, 0.24 m stand-off p95). So the drop is
    # one-directional, and only when the measured difference is real (>8 deg).
    need_pose = ([s for s in ("L", "R")
                  if authored.get(s) is not None and authored[s] < L["arm_angle_deg"] - 8.0]
                 if has_sleeve else [])
    for side in need_pose:
        garment_angle[side] = authored[side]
    if not has_sleeve:
        log("  no sleeve (no arm fabric, no cuff loop): the tank's armholes are left exactly as authored")
    elif not need_pose:
        log("  authored sleeve is already at/steeper than the arm: kept as authored (no drop)")
    if args.no_sleeve_pose:
        for side in ("L", "R"):
            garment_angle[side] = L["arm_angle_deg"]
        log("  --no-sleeve-pose: authored sleeve left where it is (control)")
    log("skin: sleeve angle used L %.2f / R %.2f deg vs body %.2f deg (pose delta L %+.2f / R %+.2f)"
        % (garment_angle["L"], garment_angle["R"], L["arm_angle_deg"],
           L["arm_angle_deg"] - garment_angle["L"], L["arm_angle_deg"] - garment_angle["R"]))

    # pose a COPY of the body (vertex list only; same polys/weights) to the garment's angle
    bnames = body_group_names
    posed = []
    for i, p in enumerate(body_pts):
        blend = body_bvh["weights"][i]
        wl = side_weight(blend, bnames, "L")
        wr = side_weight(blend, bnames, "R")
        q = p
        if wl > 1e-4:
            q = rotated(q, L["left_arm"], (garment_angle["L"] - L["arm_angle_deg"]) * wl, "L")
        if wr > 1e-4:
            q = rotated(q, L["right_arm"], (garment_angle["R"] - L["arm_angle_deg"]) * wr, "R")
        posed.append(q)
    posed_data = {"bvh": BVHTree.FromPolygons(posed, body_bvh["polys"], all_triangles=False),
                  "verts": posed, "polys": body_bvh["polys"], "weights": body_bvh["weights"]}
    per_vertex, unmatched = fit.transfer_weights(pts, posed_data, args.max_influences)
    log("  weights: %d/%d vertices matched, %d unmatched" % (len(pts) - unmatched, len(pts), unmatched))
    # FIX 2: the transferred weights come from the body's own armpit, which is arm-weighted, so a tank's
    # armhole rim (and a shirt's torso side) follows the arm and lifts into a sheet at arms +30. Only
    # vertices on the sleeve/armhole side of the arm may keep arm weight; a sleeveless garment keeps none.
    if args.no_arm_limit:
        gate_stats = {"disabled": True}
        log("  arm-weight limit DISABLED (control)")
    else:
        gate_stats = limit_arm_weights(pts, per_vertex, bnames, L, L["centre_x"], torso_half,
                                        has_sleeve, L["arm_radius"])
        log("  arm-weight limit: arm weight p50 %.2f -> %.2f, p95 %.2f -> %.2f (%d vertex-weights scaled, "
            "sleeve=%s)"
            % (gate_stats["arm_weight_before_p50"], gate_stats["arm_weight_after_p50"],
               gate_stats["arm_weight_before_p95"], gate_stats["arm_weight_after_p95"],
               gate_stats["scaled"], "yes" if has_sleeve else "no - tank"))

    def arm_reach(points_):
        out = {}
        for side in ("L", "R"):
            a, u, length = arm_axis(L, side)
            ts = [(p - a).dot(u) for p in points_ if (p - a).dot(u) > 0
                  and ((p - a) - u * (p - a).dot(u)).length <= 0.18]
            out[side] = (max(ts) if ts else 0.0) / length
        return out
    reach_before = arm_reach(pts)

    # pose back to the body's rest angle THROUGH those weights: LBS carries the sleeves with the arm
    back = []
    for i, p in enumerate(pts):
        blend = per_vertex[i]
        wl = side_weight(blend, bnames, "L")
        wr = side_weight(blend, bnames, "R")
        q = p
        if wl > 1e-4:
            q = rotated(q, L["left_arm"], (L["arm_angle_deg"] - garment_angle["L"]) * wl, "L")
        if wr > 1e-4:
            q = rotated(q, L["right_arm"], (L["arm_angle_deg"] - garment_angle["R"]) * wr, "R")
        back.append(q)
    moved_by_pose = sum(1 for a, b in zip(pts, back) if (a - b).length > 0.001)
    log("  sleeve pose-back moved %d of %d vertices (max %.4f m)"
        % (moved_by_pose, len(pts), max(((a - b).length for a, b in zip(pts, back)), default=0.0)))
    pts = back
    reach_posed = arm_reach(pts)
    log("  along-arm reach before/after the set-back: L %.3f -> %.3f m (%.3f -> %.3f of the arm), "
        "R %.3f -> %.3f m"
        % (reach_before["L"] * (L["left_hand"] - L["left_arm"]).length,
           reach_posed["L"] * (L["left_hand"] - L["left_arm"]).length, reach_before["L"],
           reach_posed["L"], reach_before["R"] * (L["right_hand"] - L["right_arm"]).length,
           reach_posed["R"] * (L["right_hand"] - L["right_arm"]).length))

    # ------------------------------------------------------------------ 3b. repair zero-weight vertices
    # Every weight-removal site has now run: `transfer_weights` can drop an unmatched vertex, and
    # `limit_arm_weights` zeroes the arm-only ones. A zero-sum vertex is skinned to the armature
    # origin (UMA's root is at the feet), so it collapses toward the ankles. Flood-fill those from
    # the nearest weighted neighbours along mesh edges, then normalise everyone to sum 1. This runs
    # AFTER the sleeve pose-back, so the repair is weights-only and the silhouette is unchanged.
    per_vertex, fill_stats = flood_fill_weights(pts, tris, per_vertex,
                                                max_influences=args.max_influences)
    sums = [weight_total(blend) for blend in per_vertex]
    fill_stats["weight_sum_min"] = min(sums) if sums else 0.0
    fill_stats["weight_sum_max"] = max(sums) if sums else 0.0
    fill_stats["weight_sum_below_eps"] = sum(1 for s in sums if s < WEIGHT_EPS)
    log("  weight repair: %d vertex(es) with sum < %.0e filled from %d BFS layer(s), %d unreachable; "
        "%d normalised; weight sums min %.6f / max %.6f, %d still below %.0e"
        % (fill_stats["filled"], WEIGHT_EPS, fill_stats["layers"], fill_stats["unreachable"],
           fill_stats["normalised"], fill_stats["weight_sum_min"], fill_stats["weight_sum_max"],
           fill_stats["weight_sum_below_eps"], WEIGHT_EPS))

    # ------------------------------------------------------------------ 4. light clearance
    pts, cstats = fit.clear_penetration(pts, body_bvh["bvh"], args.standoff)
    log("clearance: %d moved, worst %.4f m, %d skipped (limit 0.12 m)"
        % (cstats["moved"], cstats["worst"], cstats["skipped"]))
    moved_ids = [i for i, (a, b) in enumerate(zip(pts, back)) if (a - b).length > 1e-6]
    pts = moved_smooth(pts, tris, moved_ids, args.smooth_iters, args.smooth_strength)
    pts, cstats2 = fit.clear_penetration(pts, body_bvh["bvh"], args.standoff)
    log("  smoothed %d moved vertices x%d; second clearance moved %d (worst %.4f m)"
        % (len(moved_ids), args.smooth_iters, cstats2["moved"], cstats2["worst"]))

    # ------------------------------------------------------------------ 4b. bounded conform
    # The architect's stand-off defect: nothing conforms, so a loose garment reads p95 62-135 mm against
    # a 50 mm allowance. This pulls ONLY vertices standing farther off than the class limit, toward a
    # 30 mm shell, with a per-vertex cap and a 10 mm cap on every open boundary (hem, neck, cuff,
    # front edge, armhole) so the authored hem/sleeve/neck are not rewritten. The sleeve reach and the
    # front hem are measured before and after to prove that.
    boundary = boundary_vertices(tris)
    caps, cap_kinds = boundary_caps(pts, tris, L, args.conform_boundary_max, args.conform_max)
    protected = {i for i, c in caps.items() if c <= args.conform_boundary_max + 1e-9}
    hem_before_conform = fit.hem_level(pts, L["centre_x"], 0.6 * L["shoulder_half_width"])
    gap_before = gap_percentiles(pts, body_bvh["bvh"])
    if args.no_conform:
        conform_stats = {"disabled": True}
        log("conform DISABLED (control)")
    else:
        log("  open boundary vertices: %d, kinds %s (hem/neck/sleeve capped at %.4f m)"
            % (len(boundary), cap_kinds, args.conform_boundary_max))
        pts, conform_stats = conform_toward_body(
            pts, tris, body_bvh["bvh"], args.conform_limit, args.conform_target,
            args.conform_step, args.conform_max, caps, protected, args.conform_rounds)
        conform_stats["boundary_kinds"] = cap_kinds
        log("conform: %d vertices moved beyond %.0f mm toward %.0f mm (worst %.4f m), %d boundary "
            "vertices (max %.4f m, cap %.4f)"
            % (conform_stats["moved"], args.conform_limit * 1000, args.conform_target * 1000,
               conform_stats["worst"], conform_stats["boundary_moved"],
               conform_stats["boundary_max"], args.conform_boundary_max))
        # Smooth only what the conform moved, so the transition is not a crease, then re-clear.
        conform_ids = [i for i, (a, b) in enumerate(zip(pts, back)) if (a - b).length > 1e-6]
        pts = moved_smooth(pts, tris, conform_ids, 1, 0.20)
        pts, cstats4 = fit.clear_penetration(pts, body_bvh["bvh"], args.standoff)
        conform_stats["clearance_after"] = cstats4
        gap_after = gap_percentiles(pts, body_bvh["bvh"])
        hem_after_conform = fit.hem_level(pts, L["centre_x"], 0.6 * L["shoulder_half_width"])
        conform_stats.update({"gap_before": gap_before, "gap_after": gap_after,
                              "hem_before": hem_before_conform, "hem_after": hem_after_conform,
                              "reach_before": reach_posed, "reach_after": arm_reach(pts)})
        log("  gap p50/p95/max %.1f / %.1f / %.1f -> %.1f / %.1f / %.1f mm; hem %.4f -> %.4f m; "
            "along-arm L %.3f -> %.3f m"
            % (gap_before["p50"] * 1000, gap_before["p95"] * 1000, gap_before["max"] * 1000,
               gap_after["p50"] * 1000, gap_after["p95"] * 1000, gap_after["max"] * 1000,
               hem_before_conform, hem_after_conform,
               reach_posed["L"] * (L["left_hand"] - L["left_arm"]).length,
               conform_stats["reach_after"]["L"] * (L["left_hand"] - L["left_arm"]).length))
    pts, fstats = chord_clear(pts, tris, body_bvh["bvh"], args.standoff)
    pts, cstats3 = fit.clear_penetration(pts, body_bvh["bvh"], args.standoff)
    log("  face-centre clearance: %d vertices moved, worst %.4f m; final vertex clearance %d"
        % (fstats["vertices_moved"], fstats["worst"], cstats3["moved"]))

    # hem floor still true after clearance: report it
    hem_final = fit.hem_level(pts, L["centre_x"], 0.6 * L["shoulder_half_width"])

    result = {
        "item": item, "race": args.race, "source": src.name,
        "source_pose": {
            "axis_deg": {s: (axis0[s]["angle_deg"] if axis0.get(s) else None) for s in ("L", "R")},
            "axis_length_m": {s: (axis0[s]["length_m"] if axis0.get(s) else None) for s in ("L", "R")},
            "cuff_loop_deg": ({"L": loops0["left"], "R": loops0["right"]} if loops0 else None),
            "torso_width_m": swidth, "height_m": e0[5] - e0[4],
            "placed_angle_deg": authored,
            "arm_alignment": align,
            "angle_used_deg": garment_angle,
            "has_sleeve": has_sleeve,
            "pose_delta_deg": {s: L["arm_angle_deg"] - garment_angle[s] for s in ("L", "R")},
        },
        "body": {"arm_angle_deg": L["arm_angle_deg"], "shoulder_half_width_m": L["shoulder_half_width"],
                 "chest_width_m": bwidth, "waist_z_m": waist, "shoulder_top_z_m": L["shoulder_top_z"]},
        "placement": {"scale": scale, "offset": list(off), "hem_z_m": hem, "hem_floor_applied": hem_floor_applied},
        "skin": {"garment_angle_deg": garment_angle, "unmatched": unmatched,
                 "moved_by_pose": moved_by_pose, "arm_limit": gate_stats,
                 "weight_fill": fill_stats,
                 "reach_before": reach_before, "reach_posed": reach_posed},
        "clearance": {"standoff_m": args.standoff, "first": cstats, "second": cstats2,
                      "face_centre": fstats, "third": cstats3,
                      "smoothed_vertices": len(moved_ids), "conform": conform_stats},
        "hem_final_z_m": hem_final,
    }

    if args.probe_only:
        log("PROBE|%s|%s" % (item, json.dumps(result, sort_keys=True)))
        if args.report:
            with open(args.report, "w", encoding="utf-8") as fh:
                json.dump(result, fh, indent=1)
        return

    # ------------------------------------------------------------------ 5. write the pipeline layout + checks
    collection = bpy.data.collections.get(race["collection"])
    if collection is None:
        collection = bpy.data.collections.new(race["collection"])
        bpy.context.scene.collection.children.link(collection)
    name = item + race["suffix"]
    clean_previous(name)
    set_name = fit.garment_set_name(src.name) + race["suffix"]
    obj, stats = make_object(src, name, pts, tris, rig, body, per_vertex, bnames,
                             args.max_influences, collection, set_name)
    log("wrote %s: %d verts, %d groups, %d unweighted, UVs %s, parent %s, modifier %s"
        % (obj.name, stats["vertices"], stats["groups"], stats["unweighted"],
           stats["uv_layers"], obj.parent.name if obj.parent else "-",
           [m.object.name for m in obj.modifiers if m.type == "ARMATURE"]))

    # FIX 4: the fit's own winding repair, not a re-implementation. `fix_winding` makes faces consistent
    # within an island; `orient_islands_outward` then decides which side is front by signed volume about
    # a point INSIDE the body, which is the only test that survives an open shell (neck/hem/cuffs).
    winding_flipped, winding_faces = fit.fix_winding(obj)
    inside_body = sum(body_bvh["verts"], Vector()) / max(1, len(body_bvh["verts"]))
    winding_islands = fit.orient_islands_outward(obj, inside_body, log)
    winding = {"faces_consistent_flipped": winding_flipped, "faces": winding_faces,
               "islands": winding_islands}
    log("winding: %d/%d faces made consistent, islands %s"
        % (winding_flipped, winding_faces, winding_islands))

    # the fit's own verification, imported - not re-implemented
    groups = [(race["tag"], rig, body, [(obj, stats)])]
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
        gate_ok, gate_detail = gates.gate_fit(report_text, [src.name], [race["tag"]])
    except Exception as exc:                                    # pragma: no cover
        gate_detail = "gate_fit error: %s" % exc
    log("  gates.gate_fit: %s - %s" % ("PASS" if gate_ok else "FAIL", gate_detail))

    result.update({"checks": {k: bool(v) for k, v in checks.items()},
                   "checks_passed": passed, "checks_total": len(checks), "checks_failed": failed,
                   "gate_fit": {"ok": bool(gate_ok), "detail": gate_detail},
                   "winding": winding, "stats": stats})
    if args.report:
        os.makedirs(os.path.dirname(os.path.abspath(args.report)), exist_ok=True)
        with open(args.report, "w", encoding="utf-8") as fh:
            json.dump(result, fh, indent=1)
    if args.out:
        # Final additive step: a second even-density tiling UV set; UV0 is untouched and stays active.
        from tiling_uv import add_tiling_uv
        add_tiling_uv(obj)
        out = os.path.abspath(args.out)
        os.makedirs(os.path.dirname(out), exist_ok=True)
        bpy.context.preferences.filepaths.save_version = 0
        bpy.ops.wm.save_as_mainfile(filepath=out)
        log("SAVED %s (%.1f MB)" % (out, os.path.getsize(out) / 1024 / 1024))
    log("DONE_POSED_FIT verdict=%s" % ("PASS" if not failed else "FAIL"))


if __name__ == "__main__":
    main()
