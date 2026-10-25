"""Phase-2a helpers for the per-row switch rules: measured sizing, jacket evidence, fin-rim proximity.

Two audiences in one file (the per-file line budget):

  * `switch_auto.py` imports the pure rules - no bpy, safe under plain `python`;
  * `scripts/blender/switch_measure.py` imports the measurement helpers below. `bpy`/`bmesh` are
    imported lazily inside them, so importing this module from a plain interpreter still works.
"""
import math
import os
import sys

# --- size_from -----------------------------------------------------------------------------------
# |opening scale - bbox scale| above which the two sizing bases disagree (phase-1's threshold).
SIZE_DIFF_MAX = 0.30
# A trouser waistband may legitimately be smaller than the body's waist section (low rise, elastic),
# so "ring < body" is NOT evidence the source is undersized. Measured legwear opening scales:
# shrink rows Denim 1.495 / Gym 1.415 (hand on) vs inflate rows Suit 1.488 / Leather 1.347 /
# Camo 1.326 / Swat 1.311 (all hand off). 1.00 is >=0.31 from either side, on BOTH bodies.
LEGWEAR_MAX_INFLATE = 1.0

# --- strip_fins ----------------------------------------------------------------------------------
# A fin collapse that reaches within this of an opening boundary can eat the rim: Fur_Rimmed's
# collapse consumed a 7-vertex / 8.96 mm rim. Set from the measured per-fin rim distances.
FIN_RIM_SKIP_M = 0.012

# --- jacket separation ---------------------------------------------------------------------------
# A jacket stands off the body at the chest; a shirt sits on it. Set from the per-row measurement.
JACKET_STANDOFF_P10_M = 0.020


# Body sections at the height the ring must sit on, from the sizing report: male waist 1.1503 m /
# neck 0.5705 m, female 1.0025 / 0.3695. Used when the probe carries no per-body girth (`size`).
BODY = {"male": {"waist": 1.1503, "collar": 0.5705},
        "female": {"waist": 1.0025, "collar": 0.3695}}


def size_verdict(m, bbox_scale, kind, perimeters=None):
    """(value, reason, needs_run) from the placer's own per-body opening scale, or None.

    `None` means the measurement is absent (synthetic/old dicts) and the caller keeps phase-1's
    constant-based arithmetic. Both bodies must agree; a body-dependent answer is `needs_run`.
    """
    sizes = m.get("size") or {}
    rows = [(tag, (sizes.get(tag) or {}).get(kind)) for tag in ("male", "female")]
    if not all(row and row.get("scale") is not None for _tag, row in rows):
        basis = "waist" if kind == "legwear" else "collar"
        garment = (perimeters or {}).get(basis)
        if not garment:
            return None
        rows = [(tag, {"scale": BODY[tag][basis] / garment, "basis": basis,
                       "garment": garment, "body": BODY[tag][basis]})
                for tag in ("male", "female")]
    verdicts, parts = [], []
    for tag, row in rows:
        scale = row["scale"]
        if kind == "legwear" and scale > LEGWEAR_MAX_INFLATE:
            ok, why = False, "would inflate x%.3f (waistband below the body section is not evidence)" % scale
        elif abs(bbox_scale - scale) > SIZE_DIFF_MAX:
            ok, why = True, "x%.3f (%.3f from the bbox x%.3f)" % (scale, abs(bbox_scale - scale),
                                                                  bbox_scale)
        else:
            ok, why = False, "x%.3f (%.3f from the bbox x%.3f, within %.2f)" % (
                scale, abs(bbox_scale - scale), bbox_scale, SIZE_DIFF_MAX)
        verdicts.append(ok)
        parts.append("%s %s: %s" % (tag, row["basis"], why))
    reason = "opening scale vs bbox scale -- " + "; ".join(parts)
    if all(verdicts):
        return "openings", reason, False
    return "", reason + " (not both bodies -> keep the bbox)", False


def fin_verdict(fins):
    """(value, reason, needs_run) from the fin gate plus each collapsible fin's rim distance."""
    if fins is None:
        return None
    candidates = fins.get("candidates", 0)
    boundary = fins.get("boundary", 0)
    collapsible = fins.get("collapsible", max(0, candidates - boundary))
    rim = [d for d in (fins.get("fin_rim_mm") or []) if d is not None]
    if not candidates:
        return False, "fin gate matched no face", False
    if not collapsible:
        return False, "%d fin face(s), all %d on an opening boundary -> strip would skip them" % (
            candidates, boundary), False
    if not rim:
        # No rim distance measured (old artifact): keep phase-1's contact-only verdict.
        return True, "%d collapsible fin(s); rim proximity not measured" % collapsible, False
    keep = [d for d in rim if d >= 1000.0 * FIN_RIM_SKIP_M]
    nearest = min(rim)
    if keep:
        return True, "%d collapsible fin(s), %d clear of every rim by >= %.0f mm (nearest %.2f mm)" % (
            collapsible, len(keep), 1000.0 * FIN_RIM_SKIP_M, nearest), False
    return False, "%d collapsible fin(s), all within %.0f mm of an opening rim (nearest %.2f mm) " \
                  "-> collapse would eat the rim" % (collapsible, 1000.0 * FIN_RIM_SKIP_M,
                                                     nearest), False


def jacket_verdict(m):
    """(is_jacket, reason) from chest stand-off, or None when unmeasured."""
    stand = (m.get("source") or {}).get("standoff") or {}
    chest = stand.get("chest") or {}
    if chest.get("p10_m") is None:
        return None
    p10, p50 = chest["p10_m"], chest["p50_m"]
    return p10 >= JACKET_STANDOFF_P10_M, "chest stand-off p10 %.1f mm / p50 %.1f mm (jacket if p10 " \
                                         ">= %.0f mm)" % (1000.0 * p10, 1000.0 * p50,
                                                          1000.0 * JACKET_STANDOFF_P10_M)


def inert_pair(switch, hand, auto, m):
    """True when a hand/auto difference cannot change the mesh (so it is an inert AGREE)."""
    if switch == "source_clean":
        source = m.get("source") or {}
        loops = source.get("loops") or []
        rips = source.get("rips")
        if rips is None:
            rips = sum(1 for row in loops if row.get("radius_mm", 1e9) <= 10.0)
        if not loops:
            return hand in (False, "rips", "False", "None") or hand is None
        if rips == 0 and hand in (False, "rips", "False"):
            return True
        return False
    if switch == "drop_invented":
        cut = m.get("cut")
        if cut is not None and (cut.get("faces") or 0) == 0:
            return True
        return False
    return False


# --- Blender measurement helpers (lazy bpy) -------------------------------------------------------
_GIRTHS = {}
BODY_NAMES = ("UMA_Human_Male", "UMA_Human_Female")


def _blender():
    import bmesh
    import bpy
    from mathutils.bvhtree import BVHTree
    here = os.path.dirname(os.path.abspath(__file__))
    for path in (os.path.join(os.path.dirname(here), "blender"), here):
        if path not in sys.path:
            sys.path.insert(0, path)
    return bpy, bmesh, BVHTree


def world_bm(obj):
    _bpy, bmesh, _tree = _blender()
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bm.transform(obj.matrix_world)
    bm.verts.ensure_lookup_table()
    bm.faces.ensure_lookup_table()
    bm.edges.ensure_lookup_table()
    return bm


def body_pair():
    bpy, _bmesh, _tree = _blender()
    return [bpy.data.objects.get(name) for name in BODY_NAMES]


def rig_z(bone_names):
    bpy, _bmesh, _tree = _blender()
    for candidate in bpy.data.objects:
        if candidate.type != "ARMATURE":
            continue
        for name in bone_names:
            if name in candidate.data.bones:
                return (candidate.matrix_world @ candidate.data.bones[name].head_local).z
    return None


def _girths(body):
    """garment_sizing.body_girths on this body, cached - the placer's own waist/collar sections."""
    if body is None:
        return None
    key = "girths:" + body.name
    if key in _GIRTHS:
        return _GIRTHS[key]
    import garment_openings as openings
    import garment_sizing
    bm = world_bm(body)
    points = [v.co.copy() for v in bm.verts]
    polys = [tuple(v.index for v in face.verts) for face in bm.faces]
    bbox = openings.bbox_of(points)
    waist_z, neck_z = rig_z(("lower_back", "LowerBack", "Hips")), rig_z(("neck", "Neck"))
    out = None
    if waist_z is not None and neck_z is not None:
        out = garment_sizing.body_girths(points, polys, waist_z + 0.01, neck_z,
                                         (bbox["centre_x"], 0.5 * (bbox["min_y"] + bbox["max_y"])))
    bm.free()
    _GIRTHS[key] = out
    return out


def body_sizes(points, polys, bodies):
    """{body_tag: {kind: garment_sizing info}} - the scale the placer would apply per body."""
    import garment_sizing
    out = {}
    for body in bodies:
        girths = _girths(body) if body is not None else None
        if not girths:
            continue
        row = {}
        for kind in ("shirt", "legwear", "singlet"):
            info = garment_sizing.scale_for(kind, points, polys, girths, body.name)
            if info is not None:
                row[kind] = {"scale": round(info["scale"], 4), "raw": round(info["raw"], 4),
                             "basis": info["basis"], "garment_m": round(info["garment"], 4),
                             "body_m": round(info["body"], 4), "applied": info["applied"]}
        out["male" if "Male" in body.name else "female"] = row
    return out


def _tree_of(body):
    _bpy, _bmesh, BVHTree = _blender()
    bm = world_bm(body)
    return bm, BVHTree.FromBMesh(bm)


def standoff(bm, bodies):
    """Distance from the garment chest/shoulder bands to the body surface."""
    body = next((b for b in bodies if b is not None), None)
    waist_z, neck_z = rig_z(("lower_back", "LowerBack", "Hips")), rig_z(("neck", "Neck"))
    if body is None or waist_z is None or neck_z is None:
        return None
    body_bm, tree = _tree_of(body)
    bands = {"chest": (waist_z + 0.10, waist_z + 0.35),
             "shoulder": (waist_z + 0.35, neck_z + 0.02)}
    out = {}
    for label, (lo, hi) in bands.items():
        pts = [v.co for v in bm.verts if lo <= v.co.z <= hi]
        step = max(1, len(pts) // 250)
        dist = sorted(tree.find_nearest(p)[3] for p in pts[::step])
        out[label] = None if not dist else {
            "n": len(dist), "p10_m": round(dist[len(dist) // 10], 4),
            "p50_m": round(dist[len(dist) // 2], 4),
            "min_m": round(dist[0], 4), "max_m": round(dist[-1], 4)}
    body_bm.free()
    return out


def cuff_clearance(bm, loop_indices, bodies):
    body = next((b for b in bodies if b is not None), None)
    if body is None or not loop_indices:
        return None
    body_bm, tree = _tree_of(body)
    dist = sorted(tree.find_nearest(bm.verts[i].co)[3] for i in loop_indices)
    body_bm.free()
    return {"n": len(dist), "p10_m": round(dist[len(dist) // 10], 4),
            "p50_m": round(dist[len(dist) // 2], 4), "min_m": round(dist[0], 4)}
