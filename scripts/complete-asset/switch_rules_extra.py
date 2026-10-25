"""Phase-2 helpers for the per-row switch rules: sizing, fitted jacket evidence, fin-rim outcome.

`switch_auto.py` imports the pure rules (no bpy); `scripts/blender/switch_measure.py` imports the
measurement helpers. `bpy`/`bmesh` are imported lazily, so a plain interpreter can import this.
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
# The gate itself (strip_fins.ALT_M / ASPECT / UV_AREA) and the rim-proximity skip distance.
FIN_ALT_M = 0.0015
FIN_ASPECT = 8.0
FIN_UV_AREA = 1e-5
# Proximity is reported, but the deciding measurement is the collapse OUTCOME (see fin_verdict):
# Fur_Rimmed's fins sit 0.4-2.8 mm off a rim and 2 of 4 change an opening loop; Button's sit 9.6 mm
# off a hem rim and none does, so a distance threshold alone cannot separate them.
FIN_RIM_SKIP_M = 0.012

# --- jacket separation ---------------------------------------------------------------------------
# Chest p90 of the FITTED garment vs the posed body (REPORT §2): 76.6-121.3 mm for six jackets,
# 16.4-26.0 mm for the measured shirts (female 69.5-121.3 vs 16.4-47.2). p50 overlaps; p90 decides.
JACKET_STANDOFF_P90_M = 0.050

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
    """(value, reason, needs_run). Decided by the collapse OUTCOME: strip_fins refuses the call when
    any fin's collapse changes an opening loop, so one unsafe fin makes the whole row False."""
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
    limit = 1000.0 * FIN_RIM_SKIP_M
    safe = fins.get("fin_safe")
    if safe is not None and len(safe) == collapsible:
        unsafe = [index for index, flag in enumerate(safe) if not flag]
        if unsafe:
            return False, "%d collapsible fin(s), %d would change an opening loop when collapsed " \
                          "-> strip_fins' boundary guard refuses the call (nearest rim %.2f mm)" % (
                              collapsible, len(unsafe), min(rim)), False
        return True, "%d collapsible fin(s), none changes an opening loop (nearest rim %.2f mm)" % (
            collapsible, min(rim)), False
    near = [d for d in rim if d < limit]
    keep = [d for d in rim if d >= limit]
    nearest = min(rim)
    if not keep:
        return False, "%d collapsible fin(s), all %d within %.0f mm of an opening rim (nearest " \
                      "%.2f mm) -> strip skips them, the rim survives" % (
                          collapsible, len(near), limit, nearest), False
    if near:
        return True, "%d collapsible fin(s), %d skipped within %.0f mm of a rim (nearest %.2f mm), " \
                     "%d clear -> strip those %d" % (collapsible, len(near), limit, nearest,
                                                     len(keep), len(keep)), False
    return True, "%d collapsible fin(s), all clear of every rim by >= %.0f mm (nearest %.2f mm)" % (
        collapsible, limit, nearest), False

def jacket_verdict(m):
    """(is_jacket, reason) from the FITTED chest p90 on both bodies, or None. p50 overlaps (Denim
    28.9 mm vs White 16.9), so the p90 tail decides; 50 mm sits 24 mm above the highest shirt."""
    fitted = m.get("fitted") or {}
    rows = [fitted.get(side) or {} for side in ("male", "female")]
    rows = [row for row in rows if ((row.get("chest") or {}).get("p90_m") is not None)]
    if not rows:
        return None
    verdicts = [row["chest"]["p90_m"] >= JACKET_STANDOFF_P90_M for row in rows]
    detail = "; ".join("%s p50 %.1f / p90 %.1f mm" % (
        row.get("side", "?"), 1000.0 * row["chest"]["p50_m"], 1000.0 * row["chest"]["p90_m"])
        for row in rows)
    return all(verdicts), "fitted chest stand-off %s (jacket if p90 >= %.0f mm on every body)" % (
        detail, 1000.0 * JACKET_STANDOFF_P90_M)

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
    if switch == "strip_fins":
        # The gate matched no face: strip_fins cannot change the mesh, so hand True and auto False
        # are the same bake.
        fins = m.get("fins") or (m.get("remesh") or {}).get("fins") or {}
        return not (fins.get("candidates") or 0)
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
    y_mid = 0.5 * (min(p.y for p in points) + max(p.y for p in points))
    waist_z, neck_z = rig_z(("LowerBack", "Hips")), rig_z(("Neck",))
    out = None
    if waist_z is not None and neck_z is not None:
        # bbox_of carries min_x/centre_x/width/min_z/height only - the old `bbox["min_y"]` raised
        # KeyError on every body, which is why the phase-2a probe reported size={}.
        out = garment_sizing.body_girths(points, polys, waist_z + 0.01, neck_z,
                                         (bbox["centre_x"], y_mid))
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

def evaluated_world_bm(obj):
    """World-space bmesh of the EVALUATED object - the posed body / armature-deformed garment."""
    bpy, bmesh, _tree = _blender()
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    mesh = ev.to_mesh()
    bm = bmesh.new()
    bm.from_mesh(mesh)
    bm.transform(obj.matrix_world)
    bm.verts.ensure_lookup_table()
    bm.faces.ensure_lookup_table()
    bm.edges.ensure_lookup_table()
    ev.to_mesh_clear()
    return bm

def _tree_of(body):
    _bpy, _bmesh, BVHTree = _blender()
    bm = evaluated_world_bm(body)
    return bm, BVHTree.FromBMesh(bm)

def rig_z(bone_names, rig_name=None):
    """World z of the first named bone, from the rig the fit uses (`Hips` / `Hips_Female`)."""
    bpy, _bmesh, _tree = _blender()
    rigs = []
    if rig_name:
        rig = bpy.data.objects.get(rig_name)
        if rig is not None and rig.type == "ARMATURE":
            rigs.append(rig)
    rigs += [ob for ob in bpy.data.objects if ob.type == "ARMATURE" and ob not in rigs]
    for candidate in rigs:
        for name in bone_names:
            if name in candidate.data.bones:
                return (candidate.matrix_world @ candidate.data.bones[name].head_local).z
    return None

def standoff(bm, body, rig_name=None, samples=250):
    """Chest/shoulder band distance from a garment bmesh to one body's EVALUATED surface.

    The band heights are the fit's own landmarks: `LowerBack` .. `Neck` on the rig the fit uses
    (`Hips` / `Hips_Female`). The body BVH is the posed mesh, because the garment is fitted to the
    pose the body is in, not to its rest mesh.
    """
    if body is None:
        return None
    waist_z, neck_z = (rig_z(("LowerBack", "Hips"), rig_name), rig_z(("Neck",), rig_name))
    if waist_z is None or neck_z is None:
        return None
    body_bm, tree = _tree_of(body)
    bands = {"chest": (waist_z + 0.10, waist_z + 0.35),
             "shoulder": (waist_z + 0.35, neck_z + 0.02)}
    out = {}
    for label, (lo, hi) in bands.items():
        pts = [v.co for v in bm.verts if lo <= v.co.z <= hi]
        step = max(1, len(pts) // samples)
        dist = sorted(tree.find_nearest(p)[3] for p in pts[::step])
        out[label] = None if not dist else {
            "n": len(dist), "p10_m": round(dist[len(dist) // 10], 4),
            "p50_m": round(dist[len(dist) // 2], 4),
            "p90_m": round(dist[min(len(dist) - 1, (9 * len(dist)) // 10)], 4),
            "min_m": round(dist[0], 4), "max_m": round(dist[-1], 4)}
    body_bm.free()
    return out

def _rim_signature(bm):
    import garment_openings as openings
    edges = openings.boundary_edges_from_bmesh(bm)
    return (len(openings.walk_loops(edges)),
            tuple(sorted(len(loop) for loop in openings.walk_loops(edges))))

def _collapse_keeps_rim(bm, face, before):
    """strip_fins' own guard per fin: True when collapsing its shortest edge leaves the loops alone.

    Proximity alone does not separate the rows (Button's fins sit 9.6 mm off a hem rim and collapse
    harmlessly; Fur's sit 0.4-2.8 mm and change a loop), so the outcome is measured, not thresholded.
    """
    _bpy, bmesh, _tree = _blender()
    duplicate = bm.copy()
    try:
        duplicate.faces.ensure_lookup_table()
        target = duplicate.faces[face.index]
        edge = min(target.edges, key=lambda item: item.calc_length())
        bmesh.ops.collapse(duplicate, edges=[edge], uvs=True)
        bmesh.ops.dissolve_degenerate(duplicate, dist=1e-6, edges=duplicate.edges[:])
        return _rim_signature(duplicate) == before
    except (IndexError, ValueError):
        return False
    finally:
        duplicate.free()

def _uv_area(face, uv_layer):
    total = 0.0
    face_loops = face.loops
    for i in range(1, len(face_loops) - 1):
        a, b, c = (face_loops[0][uv_layer].uv, face_loops[i][uv_layer].uv,
                   face_loops[i + 1][uv_layer].uv)
        total += abs((b.x - a.x) * (c.y - a.y) - (c.x - a.x) * (b.y - a.y)) * 0.5
    return total

def _uv_is_degenerate(bm, uv_layer, samples=200):
    """A pre-unwrap UV layer maps every face onto the same square; its areas are all 0.5."""
    faces = list(bm.faces)
    step = max(1, len(faces) // samples)
    areas = [_uv_area(face, uv_layer) for face in faces[::step]]
    if not areas:
        return True
    same = sum(1 for area in areas if abs(area - 0.5) < 1e-6)
    return same >= 0.9 * len(areas)

def fin_gate(bm):
    """strip_fins' joint gate, each collapsible fin's rim distance, and its collapse outcome.

    The rim is `garment_openings.walk_loops`' own loop set - the loops the openings gate names -
    not "edges with one linked face" read ad hoc. The old edge walk and this walk return the same
    vertices, but going through the gate's own loop function is what makes the rim the same rim the
    cut/clean stages keep, and it is what a re-probe can compare against a loop count.
    """
    import garment_openings as openings
    loops = openings.walk_loops(openings.boundary_edges_from_bmesh(bm))
    rim_points = [v.co.copy() for loop in loops for v in loop]
    before = _rim_signature(bm)
    uv_layer = bm.loops.layers.uv.active
    uv_mode = "unwrapped"
    if uv_layer is not None and _uv_is_degenerate(bm, uv_layer):
        # Stage-1 work meshes on some rows have not been unwrapped yet: the UV layer maps every face
        # to the same unit square, so its area carries no information and the gate's `uv < 1e-5`
        # test would reject every face. The gate runs after smart_project in the bake, so measure
        # the geometric fin set here and record that the UV term could not be applied.
        uv_layer, uv_mode = None, "degenerate"
    candidates, boundary, rim_mm, centre_mm, safe = 0, 0, [], [], []
    alts, aspects = [], []
    for face in bm.faces:
        area = face.calc_area()
        longest = max((e.calc_length() for e in face.edges), default=0.0)
        alt = 2.0 * area / longest if longest > 0 else 0.0
        aspect = longest / alt if alt > 1e-12 else float("inf")
        if not (alt < FIN_ALT_M and aspect > FIN_ASPECT):
            continue
        uv = None
        if uv_layer is not None:
            uv = _uv_area(face, uv_layer)
        if uv is not None and uv >= FIN_UV_AREA:
            continue
        candidates += 1
        alts.append(alt)
        aspects.append(aspect)
        if any(len(e.link_faces) == 1 for e in face.edges):
            boundary += 1
            continue
        centre = face.calc_center_median()
        near = min((v.co - p).length for v in face.verts for p in rim_points) if rim_points else None
        mid = min((centre - p).length for p in rim_points) if rim_points else None
        rim_mm.append(round(1000.0 * near, 2) if near is not None else None)
        centre_mm.append(round(1000.0 * mid, 2) if mid is not None else None)
        safe.append(_collapse_keeps_rim(bm, face, before))
    valid = [d for d in centre_mm if d is not None]
    unsafe = sum(1 for flag in safe if not flag)
    return {"candidates": candidates, "boundary": boundary, "collapsible": candidates - boundary,
            "rim_loops": len(loops), "rim_points": len(rim_points), "uv_layer": bool(uv_layer),
            "uv_mode": uv_mode,
            "fin_rim_mm": centre_mm, "fins_within_mm": sum(
                1 for d in valid if d < 1000.0 * FIN_RIM_SKIP_M),
            "fin_vertex_rim_mm": rim_mm, "fin_safe": safe, "fins_rim_unsafe": unsafe,
            "fin_rim_min_mm": min(valid) if valid else None,
            "min_alt_mm": round(1000.0 * min(alts), 3) if alts else None,
            "max_aspect": round(max(aspects), 1) if aspects else None}

def cuff_clearance(bm, loop_indices, bodies):
    body = next((b for b in bodies if b is not None), None)
    if body is None or not loop_indices:
        return None
    body_bm, tree = _tree_of(body)
    dist = sorted(tree.find_nearest(bm.verts[i].co)[3] for i in loop_indices)
    body_bm.free()
    return {"n": len(dist), "p10_m": round(dist[len(dist) // 10], 4),
            "p50_m": round(dist[len(dist) // 2], 4), "min_m": round(dist[0], 4)}
