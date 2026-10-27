"""PROTOTYPE: cloth-drape the Brown leather jacket's sleeves onto the male arms.

Opt-in only. Reads `clothes-fit/build302/steps/03-assemble/assembled.blend` read-only and writes
only under artifacts/ (or an explicit --outdir). No pipeline default changes, no existing .blend saved.

Pipeline:
  1 PLACE  scale the torso by body shoulder-joint width / authored torso width (the same 0.7723 as
           fit_jacket_sleeves.py), seat it at the shoulders, keep the authored hem length and shift it
           to a 1.02 m front hem (inside the requested 0.90-1.04 band).
  2 SEAT   the authored sleeve centreline is measured from each cuff by mesh geodesic. Centring each
           cross-section on the body's own shoulder->hand axis (translation only, no radial scaling,
           no cut, no retopology) is the placement fix required before simulation: without it 85% of
           the arm-chain vertices start OUTSIDE the sleeve. The fix is iterated five times.
  3 POSE   a copy of the body's rig is posed so each arm points down its own placed sleeve axis.
  4 SIM    cloth on the jacket (leather-ish, self-collision), body as a deforming collision object,
           pin group on the collar/shoulder yoke, arms animated from the jacket pose to rest A-pose
           over 60 frames, then 30 settle frames.
  5 BUILD  snapshot the evaluated cloth with `bpy.data.meshes.new_from_object` (UVs, materials and
           smooth shading survive), transfer body weights, 8 mm clearance, fix_winding,
           orient_islands_outward, write `<Item>_M` in the pipeline layout, then run the fit's own
           verify()/gates.gate_fit.
"""
import argparse
import heapq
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

_spec = importlib.util.spec_from_file_location("fit_posed", os.path.join(HERE, "fit_posed_garment.py"))
fp = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(fp)
fit = fp.fit
import garment_sizing  # noqa: E402  (opening-perimeter sizing, the shipped fit's collar basis)
import sleeve_zip  # noqa: E402  (opt-in post-pass on the FINISHED object; inert without the argv)

ITEM = "Brown_Leather_Jacket"
BODY = "UMA_Human_Male"
RIG = "Hips"
ARM_GROUPS = None
# Sleeve-opening detection rule; `--cuff-rule` sets it in main. `jacket` keeps the 20-vertex ring rule.
CUFF_RULE = "jacket"

RACES = {
    "male": {"body": "UMA_Human_Male", "rig": "Hips", "tag": "Male", "suffix": "_M",
             "collection": "Weighted_Optimised_Clothes_Male"},
    "female": {"body": "UMA_Human_Female", "rig": "Hips_Female", "tag": "Female", "suffix": "_F",
               "collection": "Weighted_Optimised_Clothes_Female"},
}

# Effective defaults per garment class. The jacket numbers are exactly the previous parser defaults and
# the reference run (C); `--preset shirt` is a cotton-like set: lower tension/compression, low bending,
# lighter mass, radial sleeve seat and no hem shift (the authored shirt length is kept).
PRESETS = {
    "jacket": {"mass": 0.50, "tension": 60.0, "compression": 60.0, "bending": 25.0, "shear": 20.0,
               "shrink": 0.06, "collision_outer": 0.006, "self_distance": 0.004,
               "friction": 0.8, "seat_mode": "translate", "seat_gain": 1.0, "seat_cut": 0.52,
               "seat_iters": 3, "seat_clearance": 0.020, "seat_blend": 0.36, "hem_target": 1.020,
               "depth_fit": False, "pre_clear": 0.0},
    "shirt": {"mass": 0.20, "tension": 30.0, "compression": 25.0, "bending": 4.0, "shear": 8.0,
              "shrink": 0.01, "collision_outer": 0.005, "self_distance": 0.003,
              "friction": 0.6, "seat_mode": "radial", "seat_gain": 1.0, "seat_cut": 0.40,
              "seat_iters": 2, "seat_clearance": 0.020, "seat_blend": 0.32, "hem_target": 0.0,
              "depth_fit": True, "pre_clear": 0.006},
}


def log(msg=""):
    print(msg, flush=True)


def args():
    argv = sys.argv
    sep = argv.index("--") if "--" in argv else len(argv)
    p = argparse.ArgumentParser(prog="fit_cloth_drape")
    p.add_argument("--item", default=ITEM)
    p.add_argument("--race", default="male", choices=sorted(RACES))
    p.add_argument("--preset", default="jacket", choices=sorted(PRESETS),
                   help="garment class; jacket is the previous default and is unchanged")
    p.add_argument("--variant", default="A")
    p.add_argument("--outdir", default=os.path.join(REPO, "artifacts", "jacketdrape"))
    p.add_argument("--out-blend", default="")
    p.add_argument("--report", default="")
    p.add_argument("--transition", type=int, default=60)
    p.add_argument("--hold", type=int, default=30)
    p.add_argument("--quality", type=int, default=15)
    # None -> take the preset's value, so the jacket preset keeps the old CLI defaults verbatim.
    p.add_argument("--mass", type=float, default=None)
    p.add_argument("--tension", type=float, default=None)
    p.add_argument("--compression", type=float, default=None)
    p.add_argument("--bending", type=float, default=None)
    p.add_argument("--shear", type=float, default=None)
    p.add_argument("--shrink", type=float, default=None)
    p.add_argument("--collision-outer", type=float, default=None)
    p.add_argument("--self-distance", type=float, default=None)
    p.add_argument("--friction", type=float, default=None)
    p.add_argument("--seat-gain", type=float, default=None)
    p.add_argument("--seat-cut", type=float, default=None)
    p.add_argument("--seat-iters", type=int, default=None)
    p.add_argument("--seat-mode", default=None, choices=("translate", "radial"))
    p.add_argument("--seat-clearance", type=float, default=None)
    p.add_argument("--seat-blend", type=float, default=None,
                   help="geodesic distance from the cuff at which the radial seat fades out")
    p.add_argument("--hem-target", type=float, default=None,
                   help="shift the placed hem to this z; 0 keeps the authored length")
    p.add_argument("--depth-fit", dest="depth_fit", action="store_true", default=None,
                   help="scale the placed garment's Y (front-back) to the body's own torso depth")
    p.add_argument("--no-depth-fit", dest="depth_fit", action="store_false")
    p.add_argument("--sleeveless", action="store_true",
                   help="the garment has armholes, not sleeves: skip the sleeve seat / arm-in-sleeve "
                        "test and report armhole clearance instead (Singlet_Shirt)")
    p.add_argument("--seat-only", action="store_true",
                   help="stop after the start-pose arm-in-sleeve measurement (placement probe)")
    p.add_argument("--no-self-collision", dest="self_collision", action="store_false", default=True)
    p.add_argument("--pre-clear", type=float, default=None,
                   help="push vertices inside the posed body out to this stand-off before the cloth starts")
    # --- placement v2 (opt-in; the v1 default keeps every previous number) -------------------------
    p.add_argument("--placement", default="v1", choices=("v1", "v2", "v3"),
                   help="v2 scales by the body's back width + ease and seats the yoke on the shoulder "
                        "surface at +5 mm; v3 scales from a SLEEVE-FREE basis (--scale-basis) and then "
                        "uses the same shoulder-surface seat; v1 is the previous joint-width scale")
    p.add_argument("--scale-basis", default="collar",
                   choices=("collar", "shoulder", "median", "back", "acromion", "auto"),
                   help="v3: garment width basis. collar = garment neck opening vs the body's collar "
                        "section (the shipped fit's rule); shoulder = top (sleeve-free) height band vs "
                        "the body's shoulder-joint width; median = the previous buggy 10-band median; "
                        "back = the jacketdrape2 rule (body back width + 2*ease over the same band); "
                        "acromion = the garment's widest sub-max band (the acromion/sleeve-cap band) "
                        "vs the body's OUTER shoulder width - the shoulder-band basis that is not "
                        "contaminated by a tall collar in the top 10%; auto = measure every candidate "
                        "and pick the one whose SEATED hem is closest to the hip goal, preferring the "
                        "widest yoke")
    p.add_argument("--v3-seat", default="yoke", choices=("yoke", "top", "auto"),
                   help="v3: yoke = drop until upward-facing yoke vertices rest +5 mm above the body "
                        "(jacketdrape2 rule); top = seat the bbox top on the body shoulder line (v1 seat); "
                        "auto = pick the seat whose seated hem is closest to the hip goal")
    p.add_argument("--v3-y-scale-override", type=float, default=0.0,
                   help="v3: override the Y depth-fit scale (0 solves it, 1 disables the depth fit)")
    p.add_argument("--back-ease", type=float, default=0.025,
                   help="v2: garment back panel width = body back width + 2 * this (m per side)")
    p.add_argument("--yoke-clearance", type=float, default=0.005,
                   help="v2: lowest yoke-to-shoulder clearance after the drop (m)")
    p.add_argument("--scale", type=float, default=0.0,
                   help="v2: uniform scale override; 0 solves it from the back-width rule")
    p.add_argument("--pin-distance", type=float, default=0.030,
                   help="v2: pin garment vertices within this distance of the shoulder/upper-back surface")
    p.add_argument("--front-pin", default="none", choices=("none", "keep", "release"),
                   help="v2: softly pin the front-edge vertices at chest height (keep) or leave them free")
    p.add_argument("--front-pin-stiffness", type=float, default=0.20,
                   help="v2: PIN weight for the soft front-edge pins")
    p.add_argument("--front-pin-lower", type=float, default=0.0,
                   help="v2: extend the soft front-edge pin zone this far BELOW the armpit (m). The "
                        "default 0 keeps the previous armpit +/-10 cm zone")
    p.add_argument("--front-pin-width", type=float, default=0.0,
                   help="v2: also pin front-facing vertices within this distance (m) of the innermost "
                        "one per z bin, giving the pin a strip to hold instead of one column (0 = off)")
    p.add_argument("--conform", action="store_true",
                   help="bounded post-sim conform toward a target stand-off shell (the adopted posed "
                        "fit's own conform_toward_body); off keeps every previous number")
    p.add_argument("--conform-limit", type=float, default=0.050,
                   help="conform: only vertices standing off more than this move (m)")
    p.add_argument("--conform-target", type=float, default=0.032,
                   help="conform: the shell they move toward (m)")
    p.add_argument("--conform-step", type=float, default=0.012,
                   help="conform: per-round displacement cap (m)")
    p.add_argument("--conform-max", type=float, default=0.040,
                   help="conform: per-vertex total displacement cap (m)")
    p.add_argument("--conform-boundary-max", type=float, default=0.010,
                   help="conform: total cap for the authored hem/neck/cuff boundaries (m)")
    p.add_argument("--conform-rounds", type=int, default=3)
    p.add_argument("--clearance-last", action="store_true",
                   help="run the face-centre chord clearance AFTER the conform as well (the report's "
                        "ordering fix: the conform can re-introduce chords the earlier pass removed). "
                        "Off keeps every previous number")
    p.add_argument("--post-sim-hem", action="store_true",
                   help="decide the seat from the POST-sim hem: the first sim is the probe, and if the "
                        "cloth rose more than --post-sim-hem-tol above the seated hem the lower garment "
                        "is lowered by the measured rise once (ramped out at the armpit). Off keeps "
                        "every previous number")
    p.add_argument("--post-sim-hem-tol", type=float, default=0.020,
                   help="post-sim hem correction: only a rise above this triggers the one correction (m)")
    p.add_argument("--post-sim-hem-fade", type=float, default=0.10,
                   help="post-sim hem correction: the correction fades to zero this far above the "
                        "armpit (m)")
    p.add_argument("--pre-clear-smooth", type=int, default=0,
                   help="smooth the pre-clear displacement over this many iterations before the sim "
                        "(0 = the previous single push), so a deep pre-clear cannot leave folded facets")
    p.add_argument("--pre-settle", type=int, default=0,
                   help="hold the start pose this many frames before animating to the A-pose")
    p.add_argument("--cuff-reach", type=float, default=0.0,
                   help="v2: translate the distal sleeve along the arm axis until the cuff reaches the "
                        "wrist (blend distance in m; 0 = off)")
    p.add_argument("--no-cuff-shorten", action="store_true",
                   help="never pull an already-long sleeve BACK to --cuff-target: the shear folds the "
                        "distal tube and the sim slides it up the arm. A short sleeve is still extended")
    p.add_argument("--sleeve-stretch", type=float, default=1.0,
                   help="stretch each sleeve ALONG its own axis by this factor (1 = off) before the "
                        "sim, fading to zero at the shoulder. Use when the torso basis that puts the hem "
                        "on the hip is smaller than the acromion basis, which shortens the authored "
                        "sleeves below the arm (Hi_Vis M: basis 0.842 vs acromion 1.157)")
    p.add_argument("--forearm-target", type=float, default=80.0,
                   help="re-seat the sleeve until this %% of elbow->wrist arm vertices are enclosed")
    p.add_argument("--start-blend", type=float, default=0.0,
                   help="start the arms this far (0..1) from the jacket's own sleeve axis toward the "
                        "body's A-pose axis. 0 is the previous start pose; a half-way start halves the "
                        "arm rotation the cloth has to survive, which is what keeps the cuff at the wrist")
    p.add_argument("--cuff-target", type=float, default=0.98,
                   help="cuff centre target as a fraction of shoulder->hand (1.0 = the wrist)")
    p.add_argument("--cuff-rule", default="jacket", choices=("jacket", "auto", "geometric"),
                   help="sleeve-opening detection: jacket = the 20-vertex ring rule (previous "
                        "default); geometric = any 8+-vertex loop with a 1.5-20 cm radius outboard "
                        "of the torso (shirt rule); auto = ring first, then geometric")
    # OPT-IN, pre-sim perturbation of the INPUT garment (the drape-seed mechanism). It exists because
    # the drape is deterministic but CHAOTIC in its input: a 0.0003 m rigid nudge moves the finished
    # cloth by 0.15-0.45 m. Absent (the default) means the recipe is byte-identical to before.
    p.add_argument("--input-xform", default="",
                   help="one semicolon-separated rigid motion of the loaded source garment, applied in "
                        "world space BEFORE placement: 'rot_x_deg=0.01;pivot=x,y,z[;region=...]' or "
                        "'translate=dx,dy,dz[;region=...]'. Region: all (default), sleeve_L, sleeve_R, "
                        "hem, yoke, front. Metres / degrees. Absent = no change")
    # OPT-IN post-pass on the FINISHED object. The value is the registry row's `sleeve_zip` argv,
    # passed through verbatim by pipeline.method_command; "" (the default) is every other row and is
    # completely inert. `sleeve_zip.parse_options` refuses unknown flags.
    p.add_argument("--sleeve-zip-args", default="",
                   help="registry row argv for the sleeve-zip post-pass (empty = off)")
    a = p.parse_args(argv[sep + 1:])
    preset = PRESETS[a.preset]
    for key, value in preset.items():
        if getattr(a, key) is None:
            setattr(a, key, value)
    return a


INPUT_XFORM_REGIONS = ("all", "sleeve_L", "sleeve_R", "hem", "yoke", "front")
INPUT_XFORM_AXES = ("x", "y", "z")


def parse_input_xform(text):
    """`--input-xform` -> None (absent) or a rigid-motion spec.

    Pure Python (no bpy / mathutils), so `pipeline.py --check` can execute this function alone
    against the same source text the Blender run parses. Format, one motion per spec:

        rot_x_deg=0.01;pivot=x,y,z[;region=...]
        rot_y_deg=-0.01;pivot=x,y,z
        rot_z_deg=0.02;pivot=x,y,z
        translate=dx,dy,dz[;region=...]

    `region` defaults to `all` and names the same regions the drape-seed search used
    (`sleeve_L`/`sleeve_R` are the vertices within 0.30 m geodesic of that side's own cuff loop).
    Metres and degrees, world space. An absent value returns None: no vertex is touched.
    """
    if not text or not str(text).strip():
        return None
    spec = {"region": "all", "rotation": [], "delta": None}
    for part in str(text).split(";"):
        part = part.strip()
        if not part:
            continue
        if "=" not in part:
            raise SystemExit("--input-xform: %r is not key=value" % part)
        key, value = [x.strip() for x in part.split("=", 1)]
        try:
            if key == "pivot":
                vals = [float(x) for x in value.split(",")]
                if len(vals) != 3:
                    raise SystemExit("--input-xform: pivot needs x,y,z")
                spec["pivot"] = vals
            elif key in ("rot_x_deg", "rot_y_deg", "rot_z_deg"):
                spec["rotation"].append((key[4], float(value)))
            elif key == "translate":
                vals = [float(x) for x in value.split(",")]
                if len(vals) != 3:
                    raise SystemExit("--input-xform: translate needs dx,dy,dz")
                spec["delta"] = vals
            elif key == "region":
                known = ("all", "sleeve_L", "sleeve_R", "hem", "yoke", "front")
                if value not in known:
                    raise SystemExit("--input-xform: unknown region %r (known: %s)"
                                     % (value, ", ".join(known)))
                spec["region"] = value
            else:
                raise SystemExit("--input-xform: unknown key %r" % key)
        except ValueError:
            raise SystemExit("--input-xform: %r is not a number" % value)
    if spec["rotation"] and spec["delta"] is not None:
        raise SystemExit("--input-xform: one motion per spec (rotation or translate)")
    if not spec["rotation"] and spec["delta"] is None:
        raise SystemExit("--input-xform: no motion (rot_*_deg= or translate=)")
    if spec["rotation"] and "pivot" not in spec:
        raise SystemExit("--input-xform: a rotation needs pivot=x,y,z")
    return spec


def input_xform_region(src, region, preset):
    """Vertex ids a seed moves. Mirrors `artifacts/drapeseed/code/seedlib.build_regions` exactly."""
    count = len(src.data.vertices)
    if region == "all":
        return list(range(count))
    pts = [src.matrix_world @ v.co for v in src.data.vertices]
    tris = [tuple(poly.vertices) for poly in src.data.polygons]
    xs = [p.x for p in pts]
    ys = [p.y for p in pts]
    zs = [p.z for p in pts]
    e0 = (min(xs), max(xs), min(ys), max(ys), min(zs), max(zs))
    cx0 = 0.5 * (e0[0] + e0[1])
    if region in ("sleeve_L", "sleeve_R"):
        torso_half = 0.5 * fp.torso_width(pts, cx0)[0]
        cuffs = cuff_loops(pts, tris, e0, cx0, preset, torso_half, CUFF_RULE)
        if len(cuffs) != 2:
            raise SystemExit("--input-xform: region %r needs both cuff loops" % region)
        side = region[-1]
        other = "R" if side == "L" else "L"
        dist = {k: dijkstra(pts, tris, cuffs[k]) for k in ("L", "R")}
        return [i for i in range(count)
                if dist[side][i] <= 0.30 and dist[side][i] < dist[other][i]]
    if region == "hem":
        return [i for i, p in enumerate(pts) if p.z <= e0[4] + 0.10 * (e0[5] - e0[4])]
    if region == "yoke":
        return [i for i, p in enumerate(pts) if p.z >= e0[5] - 0.12 * (e0[5] - e0[4])]
    if region == "front":
        ymid = 0.5 * (e0[2] + e0[3])
        xmid = 0.5 * (e0[0] + e0[1])
        half = 0.5 * (e0[1] - e0[0])
        return [i for i, p in enumerate(pts)
                if p.y < ymid and abs(p.x - xmid) <= 0.55 * half]
    raise SystemExit("--input-xform: unknown region %r" % region)


def apply_input_xform(src, spec, preset="jacket"):
    """Move the loaded source garment's vertices in place, exactly as the recorded seed did.

    Same arithmetic as `artifacts/drapeseed/code/seedlib.apply_seed`: p is the WORLD point, the
    motion is applied in world space, and the result is written back through the object's inverse
    matrix, so the mesh data ends up where that seed's run put it.
    """
    if not spec:
        return {"applied": False, "moved_vertices": 0, "max_vertex_move_m": 0.0}
    pts = [src.matrix_world @ v.co for v in src.data.vertices]
    ids = input_xform_region(src, spec["region"], preset)
    if not ids:
        raise SystemExit("--input-xform: region %r has no vertices" % spec["region"])
    matrix = None
    pivot = None
    delta = None
    if spec["rotation"]:
        matrix = Matrix.Identity(4)
        for axis, degrees in spec["rotation"]:
            matrix = Matrix.Rotation(math.radians(degrees), 4,
                                     {"x": Vector((1, 0, 0)), "y": Vector((0, 1, 0)),
                                      "z": Vector((0, 0, 1))}[axis]) @ matrix
        pivot = Vector(spec["pivot"])
    else:
        delta = Vector(spec["delta"])
    inv = src.matrix_world.inverted()
    for i in ids:
        p = src.matrix_world @ src.data.vertices[i].co
        q = pivot + matrix @ (p - pivot) if matrix is not None else p + delta
        src.data.vertices[i].co = inv @ q
    src.data.update()
    after = [src.matrix_world @ v.co for v in src.data.vertices]
    moves = [(after[i] - pts[i]).length for i in ids]
    return {"applied": True, "region": spec["region"], "region_vertices": len(ids),
            "rotation": spec["rotation"], "delta": spec["delta"], "pivot": spec["pivot"],
            "moved_vertices": sum(1 for m in moves if m > 0.0),
            "max_vertex_move_m": max(moves or [0.0])}


def sleeveless_loops(pts0, tris, cx0, torso_half):
    """Armhole boundary loops of a sleeveless garment, per side, most lateral wins.

    A singlet's armholes are the two large side boundary loops (mean radius 0.05-0.30 m). They are
    used only as geodesic seeds and for the armhole-clearance report - never seated onto the arm,
    because there is no sleeve tube to centre.
    """
    picked = {}
    for c in boundary_loops(tris):
        if len(c) < 6:
            continue
        ctr = sum((pts0[i] for i in c), Vector()) / len(c)
        radius = sum((pts0[i] - ctr).length for i in c) / len(c)
        if not (0.04 <= radius <= 0.30):
            continue
        if abs(ctr.x - cx0) <= 0.45 * torso_half:
            continue
        side = "L" if ctr.x > cx0 else "R"
        if side not in picked or abs(ctr.x - cx0) > picked[side][0]:
            picked[side] = (abs(ctr.x - cx0), c)
    return {k: v[1] for k, v in picked.items()}


def armhole_clearance(body_pts, arm_sets, g_pts, g_tris, L, t0=0.05, t1=0.40):
    """Nearest garment-surface distance for the arm-chain vertices at/inside the armhole (mm)."""
    bvh = BVHTree.FromPolygons([tuple(p) for p in g_pts], [tuple(t) for t in g_tris])
    out = {}
    vals_all = []
    for side, key in (("Left", "L"), ("Right", "R")):
        sh = L["left_arm"] if key == "L" else L["right_arm"]
        hand = L["left_hand"] if key == "L" else L["right_hand"]
        axis = hand - sh
        vals = []
        for i in arm_sets[side]:
            p = body_pts[i]
            t = (p - sh).dot(axis) / max(axis.length_squared, 1e-9)
            if not (t0 <= t <= t1):
                continue
            loc, nor, idx, d = bvh.find_nearest(p, 0.50)
            if loc is not None:
                vals.append(d)
        vals.sort()
        vals_all += vals
        out[side] = {"n": len(vals),
                     "min_mm": 1000 * vals[0] if vals else None,
                     "p50_mm": 1000 * vals[len(vals) // 2] if vals else None,
                     "p95_mm": 1000 * vals[min(len(vals) - 1, int(0.95 * len(vals)))] if vals else None}
    vals_all.sort()
    out["total"] = {"n": len(vals_all),
                    "min_mm": 1000 * vals_all[0] if vals_all else None,
                    "p50_mm": 1000 * vals_all[len(vals_all) // 2] if vals_all else None,
                    "p95_mm": 1000 * vals_all[min(len(vals_all) - 1, int(0.95 * len(vals_all)))]
                    if vals_all else None}
    return out


def dijkstra(points, tris, seeds):
    adj = [[] for _ in points]
    for tri in tris:
        n = len(tri)
        for a in range(n):
            i, j = tri[a], tri[(a + 1) % n]
            adj[i].append(j)
            adj[j].append(i)
    dist = [1e9] * len(points)
    heap = []
    for s in seeds:
        dist[s] = 0.0
        heapq.heappush(heap, (0.0, s))
    while heap:
        d, i = heapq.heappop(heap)
        if d != dist[i]:
            continue
        for j in adj[i]:
            nd = d + (points[i] - points[j]).length
            if nd < dist[j]:
                dist[j] = nd
                heapq.heappush(heap, (nd, j))
    return dist


def boundary_loops(tris):
    return [set(s) for s in fp.boundary_loops(tris) if len(s) >= 3]


def mesh_components(tris, count):
    adj = [set() for _ in range(count)]
    for tri in tris:
        n = len(tri)
        for a in range(n):
            i, j = tri[a], tri[(a + 1) % n]
            adj[i].add(j)
            adj[j].add(i)
    seen, comps = set(), []
    for s in range(count):
        if s in seen:
            continue
        stack, comp = [s], []
        seen.add(s)
        while stack:
            v = stack.pop()
            comp.append(v)
            for n in adj[v]:
                if n not in seen:
                    seen.add(n)
                    stack.append(n)
        comps.append(comp)
    return comps


def cuff_loops(pts0, tris, e0, cx0, preset, torso_half, rule="jacket"):
    """Boundary loops that are the two cuff openings, per side.

    The jacket's own cuffs are 20-vertex rings just above the hem band and the previous behaviour is
    kept verbatim for that preset (`rule=jacket`). A jacket source whose cuff is a different ring (or
    which has a front/collar loop instead) is found by the geometric shirt rule: a boundary loop of
    >=8 vertices, mean radius 0.015-0.20 m, outboard of the torso end, most lateral per side.
    `rule=auto` tries the jacket ring first and falls back to the geometric one.
    """
    out = {}
    if preset == "jacket" and rule in ("jacket", "auto"):
        for c in boundary_loops(tris):
            ctr = sum((pts0[i] for i in c), Vector()) / len(c)
            if len(c) == 20 and ctr.z < e0[4] + 0.20 * (e0[5] - e0[4]):
                out["L" if ctr.x > cx0 else "R"] = c
        if len(out) == 2 or rule == "jacket":
            return out
        out = {}
    picked = {}
    for c in boundary_loops(tris):
        if len(c) < 8:
            continue
        ctr = sum((pts0[i] for i in c), Vector()) / len(c)
        radius = sum((pts0[i] - ctr).length for i in c) / len(c)
        if not (0.015 <= radius <= 0.20):
            continue
        if abs(ctr.x - cx0) <= 0.50 * torso_half:
            continue
        side = "L" if ctr.x > cx0 else "R"
        if side not in picked or abs(ctr.x - cx0) > picked[side][0]:
            picked[side] = (abs(ctr.x - cx0), c, radius, ctr)
    for side, (_d, c, _r, _ctr) in picked.items():
        out[side] = c
    return out



def smoothstep(a, b, x):
    t = max(0.0, min(1.0, (x - a) / max(b - a, 1e-9)))
    return t * t * (3.0 - 2.0 * t)


def place(src, body, L, preset, hem_target, depth_fit=False):
    pts0 = [src.matrix_world @ v.co for v in src.data.vertices]
    tris = [tuple(p.vertices) for p in src.data.polygons]
    e0 = fit.extents(pts0)
    cx0 = (e0[0] + e0[1]) / 2.0
    swidth, s_cy, _bands = fp.torso_width(pts0, cx0)
    scale = 2.0 * L["shoulder_half_width"] / swidth
    pivot = Vector((cx0, (e0[2] + e0[3]) / 2.0, e0[4]))
    pts = [pivot + (p - pivot) * scale for p in pts0]
    # The assembled shirt sources are authored SHALLOWER than the body: measured on Long_shirt, after a
    # 0.7656 width match the torso is 0.23 m deep against a ~0.30 m body, so the chest and back start
    # inside the cloth and no amount of simulation can pull them out. `depth_fit` scales Y only to the
    # body's own chest-band depth. The jacket preset leaves this off (Y scale 1.0).
    yscale = 1.0
    body_depth = src_depth = None
    if depth_fit:
        z0 = L["lower_back"].z + 0.08
        z1 = L["shoulder_top_z"] - 0.08
        band = [body.matrix_world @ v.co for v in body.data.vertices]
        band = [p for p in band if z0 <= p.z <= z1
                and abs(p.x - L["centre_x"]) <= 0.90 * L["shoulder_half_width"]]
        h0 = e0[5] - e0[4]
        core = [p for p in pts0 if abs(p.x - cx0) <= 0.50 * swidth
                and e0[4] + 0.05 * h0 <= p.z <= e0[4] + 0.55 * h0]
        if band and core:
            body_depth = max(p.y for p in band) - min(p.y for p in band)
            src_depth = max(p.y for p in core) - min(p.y for p in core)
            if src_depth > 1e-6 and body_depth > 1e-6:
                yscale = max(0.70, min(1.80, body_depth / (src_depth * scale)))
                sy = sum(p.y for p in core) / len(core)
                pts = [Vector((p.x, sy + (p.y - sy) * yscale, p.z)) for p in pts]
    e = fit.extents(pts)
    lower = [p for p in pts if p.z <= e[4] + 0.35 * (e[5] - e[4])]
    lc = (min(p.x for p in lower), max(p.x for p in lower),
          min(p.y for p in lower), max(p.y for p in lower))
    off = Vector((L["centre_x"] - (lc[0] + lc[1]) / 2.0,
                  L["torso_centre_y"] - (lc[2] + lc[3]) / 2.0,
                  L["shoulder_top_z"] - e[5]))
    pts = [p + off for p in pts]
    hem_seated = fit.hem_level(pts, L["centre_x"], 0.6 * L["shoulder_half_width"])
    # The jacket seats its front hem in the requested 0.90-1.04 m band. A shirt keeps its authored length
    # (hem_target 0), which is what the posed fit and the shipped fit both do.
    dz = (hem_target - hem_seated) if hem_target > 0.0 else 0.0
    pts = [p + Vector((0.0, 0.0, dz)) for p in pts]
    hem = fit.hem_level(pts, L["centre_x"], 0.6 * L["shoulder_half_width"])
    cuffs = cuff_loops(pts0, tris, e0, cx0, preset, 0.5 * swidth, CUFF_RULE)
    if len(cuffs) != 2:
        raise SystemExit("could not identify both cuff loops")
    dists = {k: dijkstra(pts, tris, c) for k, c in cuffs.items()}
    return (pts, pts0, tris, e0, scale, off, hem_seated, dz, hem, cuffs, dists,
            {"yscale": yscale, "body_depth_m": body_depth, "source_depth_m": src_depth})


def pose_axis(rig, side):
    sh = rig.matrix_world @ rig.pose.bones[side + "Arm"].head
    hand = rig.matrix_world @ rig.pose.bones[side + "Hand"].head
    return sh, hand


def set_arm_target(rig, side, target_world):
    pb = rig.pose.bones[side + "Arm"]
    target_local = (rig.matrix_world.to_3x3().inverted() @ target_world).normalized()
    old = pb.matrix.copy()
    cur = (pb.tail - pb.head).normalized()
    q = cur.rotation_difference(target_local)
    pb.matrix = Matrix.Translation(old.translation) @ q.to_matrix().to_4x4() @ \
        Matrix.Translation(-old.translation) @ old
    bpy.context.view_layer.update()


def pose_down(rig, L, pts, cuffs):
    for pb in rig.pose.bones:
        pb.matrix_basis = Matrix.Identity(4)
    for side, key in (("Left", "L"), ("Right", "R")):
        ctr = sum((pts[i] for i in cuffs[key]), Vector()) / len(cuffs[key])
        sh = L["left_arm"] if key == "L" else L["right_arm"]
        set_arm_target(rig, side, (ctr - sh).normalized())


def pose_fixed(rig, L, dirs):
    for pb in rig.pose.bones:
        pb.matrix_basis = Matrix.Identity(4)
    for side, key in (("Left", "L"), ("Right", "R")):
        set_arm_target(rig, side, dirs[key])


def centre_sleeve(pts, cuffs, dists, L, dirs, gain, cut, blend=0.36):
    """Translate each sleeve cross-section until its centreline lies on the arm's fixed start axis.

    A translation only: ring circumference, authored length and tube shape are untouched. The bin target
    is clamped at t=0.95 of the arm so the cuff's authored overhang below the wrist is not pulled up.
    """
    out = list(pts)
    arm_len = (L["left_hand"] - L["left_arm"]).length
    for side, key in (("Left", "L"), ("Right", "R")):
        sh = L["left_arm"] if key == "L" else L["right_arm"]
        u = dirs[key]
        ids = [i for i, d in enumerate(dists[key]) if d <= cut]
        ts = {i: (pts[i] - sh).dot(u) / max(arm_len, 1e-9) for i in ids}
        lo, hi = min(ts.values()), max(ts.values())
        bins = [[] for _ in range(7)]
        for i in ids:
            k = min(6, max(0, int((ts[i] - lo) / max(hi - lo, 1e-9) * 7)))
            bins[k].append(i)
        for b in bins:
            if len(b) < 3:
                continue
            c = sum((pts[i] for i in b), Vector()) / len(b)
            t = min(0.95, sum(ts[i] for i in b) / len(b))
            target = sh + u * (t * arm_len)
            delta = target - c
            for i in b:
                w = smoothstep(cut, blend, dists[key][i]) if dists[key][i] > blend else 1.0
                out[i] = pts[i] + delta * (gain * w)
    return out


def radial_seat(pts, cuffs, dists, L, dirs, arm_r, clearance, cut, blend=0.36):
    """Pull each sleeve cross-section radially to (arm radius + clearance) about the fixed arm axis.

    This is the placement fallback for a sleeve authored as a wide cone that does not enclose the arm.
    It is still a per-vertex translation onto a measured body radius - no cut, no retopology, no length
    change - and the cloth simulation then does the drape.
    """
    out = list(pts)
    arm_len = (L["left_hand"] - L["left_arm"]).length
    for side, key in (("Left", "L"), ("Right", "R")):
        sh = L["left_arm"] if key == "L" else L["right_arm"]
        u = dirs[key]
        target_r = arm_r + clearance
        for i, d in enumerate(dists[key]):
            if d > cut:
                continue
            p = pts[i]
            t = max(0.02, min(0.98, (p - sh).dot(u) / max(arm_len, 1e-9)))
            q = sh + u * (t * arm_len)
            r = p - q
            radial = r - u * r.dot(u)
            if radial.length < 1e-9:
                radial = Vector((0.0, -1.0, 0.0))
            delta = radial.normalized() * (target_r - radial.length)
            w = smoothstep(cut, blend, d) if d > blend else 1.0
            out[i] = p + delta * w
    return out


def arm_vertices(body):
    gidx = {vg.index: vg.name for vg in body.vertex_groups}
    out = {}
    for side in ("Left", "Right"):
        names = {n for i, n in gidx.items() if n.startswith(side) and ("Arm" in n or "Hand" in n)
                 and "Shoulder" not in n}
        ids = set()
        for v in body.data.vertices:
            if sum(g.weight for g in v.groups if gidx.get(g.group) in names) >= 0.5:
                ids.add(v.index)
        out[side] = ids
    return out


def arm_enclosure(rig, body, pts, tris, cuffs, dists, arm_sets, cut=0.63):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = body.evaluated_get(dg)
    me = ev.to_mesh()
    bp = [ev.matrix_world @ v.co for v in me.vertices]
    ev.to_mesh_clear()
    keymap = {"Left": "L", "Right": "R"}
    out = {}
    total_n = total_en = total_cov = total_cov_en = total_signed_in = 0
    reach_t = {}
    for side in ("Left", "Right"):
        sh, hand = pose_axis(rig, side)
        axis = hand - sh
        key = keymap[side]
        ids = {i for i, d in enumerate(dists[key]) if d <= cut}
        near = []
        for t in tris:
            if not all(i in ids for i in t):
                continue
            c = sum((pts[i] for i in t), Vector()) / len(t)
            tt = max(0.0, min(1.0, (c - sh).dot(axis) / max(axis.length_squared, 1e-9)))
            if (c - (sh + axis * tt)).length <= 0.22:
                near.append(t)
        bvh = BVHTree.FromPolygons([tuple(p) for p in pts], near)
        a = axis.normalized()
        ref = Vector((0, 0, 1))
        if abs(a.dot(ref)) > 0.9:
            ref = Vector((1, 0, 0))
        e1 = a.cross(ref).normalized()
        e2 = a.cross(e1).normalized()
        n = en = 0
        samples = []
        signed = []
        signed_marks = []
        bins = [0] * 8
        bins_en = [0] * 8
        for i in arm_sets[side]:
            p = bp[i]
            t = (p - sh).dot(axis) / max(axis.length_squared, 1e-9)
            if not (0.08 <= t <= 0.92):
                continue
            n += 1
            hits = 0
            for k in range(8):
                ang = 2 * math.pi * k / 8
                d = (e1 * math.cos(ang) + e2 * math.sin(ang)).normalized()
                if bvh.ray_cast(p, d, 0.35)[0] is not None:
                    hits += 1
            good = hits >= 7
            if good:
                en += 1
            samples.append((t, good))
            b = min(7, max(0, int(t * 8)))
            bins[b] += 1
            if good:
                bins_en[b] += 1
            loc, nor, idx, dist = bvh.find_nearest(p, 0.5)
            if loc is not None:
                s = (p - loc).dot(nor)
                signed.append(s)
                signed_marks.append((t, s < -0.002))
        # Where the sleeve actually exists: the arm parameter of the CUFF CENTRE. A short-sleeve cuff that
        # stops at 0.42 of the arm cannot enclose the forearm beyond it; counting those vertices as "arm
        # outside the sleeve" measures the garment class, not the placement. `reach` is the sleeve mesh's
        # farthest projection and can include side-seam vertices pulled in by the geodesic cut, so it is
        # reported beside the cuff-based span rather than used as the denominator.
        cuff_ctr = sum((pts[i] for i in cuffs[key]), Vector()) / len(cuffs[key])
        cuff_t = (cuff_ctr - sh).dot(axis) / max(axis.length_squared, 1e-9)
        reach = 0.0
        for i in ids:
            t = (pts[i] - sh).dot(axis) / max(axis.length_squared, 1e-9)
            if 0.0 <= t <= 1.30 and (pts[i] - (sh + axis * t)).length <= 0.25:
                reach = max(reach, t)
        covered = [g for t, g in samples if t <= cuff_t]
        cov_signed = [s for t, s in signed_marks if t <= cuff_t]
        signed.sort()
        out_side = {"n": n, "enclosed": en, "pct": 100.0 * en / max(1, n),
                    "cuff_t": cuff_t, "sleeve_reach_t": reach,
                    "n_in_sleeve_span": len(covered),
                    "enclosed_in_sleeve_span": sum(1 for g in covered if g),
                    "pct_in_sleeve_span": 100.0 * sum(1 for g in covered if g) / max(1, len(covered)),
                    "inside_by_signed_pct_in_sleeve_span": (100.0 * sum(1 for s in cov_signed if s)
                                                            / max(1, len(cov_signed))),
                    "inside_by_signed_n_in_sleeve_span": sum(1 for s in cov_signed if s),
                    "t_bins": [{"t0": b / 8.0, "t1": (b + 1) / 8.0, "n": bins[b], "en": bins_en[b]}
                               for b in range(8)],
                    "signed_median_m": signed[len(signed) // 2] if signed else None}
        out[side] = out_side
        total_n += n
        total_en += en
        total_cov += len(covered)
        total_cov_en += sum(1 for g in covered if g)
        total_signed_in += sum(1 for s in cov_signed if s)
        reach_t[side] = reach
    out["total"] = {"n": total_n, "enclosed": total_en, "pct": 100.0 * total_en / max(1, total_n),
                    "n_in_sleeve_span": total_cov,
                    "enclosed_in_sleeve_span": total_cov_en,
                    "pct_in_sleeve_span": 100.0 * total_cov_en / max(1, total_cov),
                    "inside_by_signed_pct_in_sleeve_span": 100.0 * total_signed_in / max(1, total_cov),
                    "inside_by_signed_n_in_sleeve_span": total_signed_in,
                    "sleeve_reach_t": reach_t}
    return out, bp


def surface_refs(body, L):
    """Body surface references for placement v2, all measured on the body itself."""
    pts = fit.evaluated_world_points(body)
    aids = arm_vertices(body)
    arm = aids["Left"] | aids["Right"]
    torso = [p for i, p in enumerate(pts) if i not in arm]
    cx, cy = L["centre_x"], L["torso_centre_y"]
    armpit = L["left_arm"].z - L["arm_radius"]
    back = [p for p in torso if armpit - 0.06 <= p.z <= armpit + 0.02 and p.y >= cy + 0.02]
    back_w = (max(p.x for p in back) - min(p.x for p in back)) if len(back) >= 3 else None
    band_t = [p for p in torso if armpit - 0.06 <= p.z <= armpit + 0.02]
    torso_half = (0.5 * (max(p.x for p in band_t) - min(p.x for p in band_t))
                  if len(band_t) >= 3 else 0.22)
    # outer shoulder: widest body surface 15-45 mm above the shoulder joint (acromion/deltoid top)
    band = [p for p in pts if L["left_arm"].z + 0.015 <= p.z <= L["left_arm"].z + 0.045]
    outer_half = max(abs(p.x - cx) for p in band) if band else L["shoulder_half_width"]
    return {"back_width": back_w, "back_band": (armpit - 0.06, armpit + 0.02),
            "armpit_z": armpit, "outer_half": outer_half, "torso_half": torso_half,
            "centre_x": cx, "centre_y": cy, "shoulder_top_z": L["shoulder_top_z"]}


def yoke_clearances(pts, refs, body_bvh, norms, band=0.20):
    """Vertical clearance from each garment yoke vertex to the body surface directly below it.

    A downward ray is the honest test of "rests on the shoulder/trapezius": it hits the skin under
    that (x, y), not the nearest point anywhere on the body. Only upward-facing vertices are
    candidates - a hanging sleeve wall near the same x would otherwise drag the whole jacket up.
    """
    top = max(p.z for p in pts)
    cx, cy = refs["centre_x"], refs["centre_y"]
    lim = 0.82 * refs["outer_half"]
    out = []
    for i, p in enumerate(pts):
        if p.z < top - band:
            continue
        if norms is not None and norms[i].z < 0.25:
            continue
        if abs(p.x - cx) < 0.55 * refs["outer_half"] or abs(p.x - cx) > lim:
            continue
        if abs(p.y - cy) > 0.20:
            continue
        hit = body_bvh.ray_cast(Vector((p.x, p.y, 3.0)), Vector((0.0, 0.0, -1.0)), 4.0)
        if hit[0] is None:
            continue
        out.append(p.z - hit[0].z)
    return out


def placed_back_width(pts, body_bvh, refs):
    """Width of the placed back panel at shoulder-blade height (back-facing body normals only)."""
    z0, z1 = refs["back_band"]
    out = []
    for p in pts:
        if not (z0 <= p.z <= z1):
            continue
        loc, nor, idx, d = body_bvh.find_nearest(p, 0.50)
        if loc is not None and nor.y > 0.50:
            out.append(p.x)
    if len(out) < 3:
        return None
    return max(out) - min(out)


def scale_bases(src, body, L, ease=0.025):
    """Every placement-scale basis, measured on the source and the body.

    The previous rule used `fp.torso_width()`, the MEDIAN of 10 height bands. On a source whose
    sleeves hang down beside the torso (Long_shirt, 62.6 deg) that median band contains the sleeves
    and reports 0.5405 m instead of a torso ~0.42 m, so the garment was placed 1.46x too small.
    Two sleeve-free alternatives are measured here and all three are logged:
      * shoulder - the TOP height band (top 10%), which on an arms-down source is the trapezius/
        shoulder band and cannot reach the cuffs;
      * collar   - the garment's classified neck opening against the body's collar section, which is
        the basis the shipped Long_shirt fit actually used (0.5090 / 0.5705 = 1.1208).
    `back` is the jacketdrape2 rule: body back width + 2*ease over the SAME band the median rule uses
    (which on a jacket includes the sleeve caps), so it is reported with that caveat.
    """
    pts0 = [src.matrix_world @ v.co for v in src.data.vertices]
    tris = [tuple(p.vertices) for p in src.data.polygons]
    e0 = fit.extents(pts0)
    cx0 = (e0[0] + e0[1]) / 2.0
    sw, _scy, bands = fp.torso_width(pts0, cx0)
    top = bands[-1] if bands else None
    body_pts = fit.evaluated_world_points(body)
    polys = [tuple(p.vertices) for p in body.data.polygons]
    girths = garment_sizing.body_girths(body_pts, polys, L["lower_back"].z - 0.03, L["neck"].z)
    loops = garment_sizing.opening_perimeters(pts0, tris, "shirt")
    gc = None
    for label in ("collar", "neck"):
        if loops.get(label):
            gc = loops[label]
            break
    bwidth = 2.0 * L["shoulder_half_width"]
    refs = surface_refs(body, L)
    back_target = (refs["back_width"] + 2.0 * ease) if refs["back_width"] else None
    out = {"median": (bwidth / sw) if sw else None,
           "shoulder": (bwidth / top["w"]) if top and top["w"] else None,
           "collar": (girths.get("collar") / gc) if gc and girths.get("collar") else None,
           "back": (back_target / sw) if back_target and sw else None,
           "median_width_m": sw,
           "shoulder_width_m": top["w"] if top else None,
           "shoulder_band_z": top["z"] if top else None,
           "garment_collar_perimeter_m": gc,
           "body_collar_perimeter_m": girths.get("collar"),
           "body_shoulder_joint_width_m": bwidth,
           "body_back_width_m": refs["back_width"], "back_target_m": back_target,
           "body_outer_shoulder_width_m": 2.0 * refs["outer_half"],
           "outer_shoulder_scale": ((2.0 * refs["outer_half"]) / sw) if sw else None,
           "acromion": ((2.0 * refs["outer_half"]) / sw) if sw else None,
           "openings_m": loops}
    return out, pts0, tris, e0, cx0


def place_v3(src, body, L, preset, refs, scale, depth_fit, body_bvh, yoke_clearance, seat_kind,
             y_override=0.0, pts0=None, tris=None, e0=None, cx0=None, sleeveless=False):
    """Scale by the chosen sleeve-free basis, then seat on the shoulder.

    Uniform scale (no torso stretch beyond the uniform placement scale), the same shallow-source Y
    depth fit as v1 (the assembled shirt sources are ~7 cm shallower than the body), then either the
    jacketdrape2 yoke rule (drop until upward-facing yoke vertices rest +5 mm above the skin) or the
    plain v1 bbox-top seat. `v3-seat top` is the control that keeps the authored hem where the
    shipped-fit scale puts it.
    """
    if pts0 is None:
        pts0 = [src.matrix_world @ v.co for v in src.data.vertices]
        tris = [tuple(p.vertices) for p in src.data.polygons]
        e0 = fit.extents(pts0)
        cx0 = (e0[0] + e0[1]) / 2.0
    pivot = Vector((cx0, (e0[2] + e0[3]) / 2.0, e0[4]))
    norms = [v.normal.copy() for v in src.data.vertices]
    yscale = 1.0
    body_depth = src_depth = None
    if depth_fit or y_override > 0.0:
        z0 = L["lower_back"].z + 0.08
        z1 = L["shoulder_top_z"] - 0.08
        band = [body.matrix_world @ v.co for v in body.data.vertices]
        band = [p for p in band if z0 <= p.z <= z1
                and abs(p.x - L["centre_x"]) <= 0.90 * L["shoulder_half_width"]]
        h0 = e0[5] - e0[4]
        sw0, _scy, _bands = fp.torso_width(pts0, cx0)
        core = [p for p in pts0 if abs(p.x - cx0) <= 0.50 * sw0
                and e0[4] + 0.05 * h0 <= p.z <= e0[4] + 0.55 * h0]
        if band and core:
            body_depth = max(p.y for p in band) - min(p.y for p in band)
            src_depth = max(p.y for p in core) - min(p.y for p in core)
            if src_depth > 1e-6 and body_depth > 1e-6:
                yscale = max(0.70, min(1.80, body_depth / (src_depth * scale)))
        if y_override > 0.0:
            yscale = y_override
    sy = sum(p.y for p in pts0) / max(1, len(pts0)) if pts0 else 0.0
    if depth_fit:
        sw0, _scy, _bands = fp.torso_width(pts0, cx0)
        core = [p for p in pts0 if abs(p.x - cx0) <= 0.50 * sw0
                and e0[4] + 0.05 * (e0[5] - e0[4]) <= p.z <= e0[4] + 0.55 * (e0[5] - e0[4])]
        if core:
            sy = sum(p.y for p in core) / len(core)

    def build(s):
        pts = [Vector((pivot.x + (p.x - pivot.x) * s,
                       sy + (p.y - sy) * s * yscale,
                       pivot.z + (p.z - pivot.z) * s)) for p in pts0]
        e = fit.extents(pts)
        lower = [p for p in pts if p.z <= e[4] + 0.35 * (e[5] - e[4])]
        lc = (min(p.x for p in lower), max(p.x for p in lower),
              min(p.y for p in lower), max(p.y for p in lower))
        off = Vector((refs["centre_x"] - (lc[0] + lc[1]) / 2.0,
                      refs["centre_y"] - (lc[2] + lc[3]) / 2.0,
                      refs["shoulder_top_z"] - e[5]))
        pts = [p + off for p in pts]
        clear = []
        dz = 0.0
        if seat_kind == "yoke":
            clear = yoke_clearances(pts, refs, body_bvh, norms)
            if clear:
                dz = yoke_clearance - min(clear)
            else:
                dz = refs["shoulder_top_z"] - max(p.z for p in pts) + yoke_clearance
            pts = [p + Vector((0.0, 0.0, dz)) for p in pts]
        return pts, off, dz, clear

    pts, off, dz, clear = build(scale)
    ys = sorted(clear)
    log("  v3 seated (%s): scale %.4f, y-scale %.4f (body depth %s / source depth %s), top %.4f, "
        "dz %+.4f, yoke clearance pre-drop min/med %s/%s"
        % (seat_kind, scale, yscale,
           "-" if body_depth is None else "%.4f" % body_depth,
           "-" if src_depth is None else "%.4f" % src_depth,
           max(p.z for p in pts) if len(pts) else -1.0, dz,
           "-" if not ys else "%.4f" % ys[0],
           "-" if not ys else "%.4f" % ys[len(ys) // 2]))
    hem = fit.hem_level(pts, refs["centre_x"], 0.6 * L["shoulder_half_width"])
    sw0 = fp.torso_width(pts0, cx0)[0]
    if sleeveless:
        cuffs = sleeveless_loops(pts0, tris, cx0, 0.5 * sw0)
    else:
        cuffs = cuff_loops(pts0, tris, e0, cx0, preset, 0.5 * sw0, CUFF_RULE)
    if len(cuffs) != 2:
        raise SystemExit("could not identify both %s loops" % ("armhole" if sleeveless else "cuff"))
    dists = {k: dijkstra(pts, tris, c) for k, c in cuffs.items()}
    depth = {"yscale": yscale, "body_depth_m": body_depth, "source_depth_m": src_depth}
    return (pts, pts0, tris, e0, scale, off, hem, 0.0, hem, cuffs, dists, depth), clear


def place_v2(src, body, L, preset, refs, ease, yoke_clearance, scale_override, body_bvh,
             hem_target, depth_fit):
    """Placement v2: back-panel width + ease, yoke outer point over the shoulder, drop to contact.

    No hem target is applied - the authored torso length is kept, so the hem lands where the scale and
    the shoulder seat put it.
    """
    pts0 = [src.matrix_world @ v.co for v in src.data.vertices]
    tris = [tuple(p.vertices) for p in src.data.polygons]
    e0 = fit.extents(pts0)
    cx0 = (e0[0] + e0[1]) / 2.0
    sw, _scy, _bands = fp.torso_width(pts0, cx0)
    target = (refs["back_width"] + 2.0 * ease) if refs["back_width"] else None
    scale = scale_override if scale_override > 0 else (target / sw if target else 0.7723)
    pivot = Vector((cx0, (e0[2] + e0[3]) / 2.0, e0[4]))
    norms = [v.normal.copy() for v in src.data.vertices]

    def build(s):
        pts = [pivot + (p - pivot) * s for p in pts0]
        e = fit.extents(pts)
        lower = [p for p in pts if p.z <= e[4] + 0.35 * (e[5] - e[4])]
        lc = (min(p.x for p in lower), max(p.x for p in lower),
              min(p.y for p in lower), max(p.y for p in lower))
        off = Vector((refs["centre_x"] - (lc[0] + lc[1]) / 2.0,
                      refs["centre_y"] - (lc[2] + lc[3]) / 2.0,
                      refs["shoulder_top_z"] - e[5]))
        pts = [p + off for p in pts]
        clear = yoke_clearances(pts, refs, body_bvh, norms)
        if clear:
            dz = yoke_clearance - min(clear)
        else:
            dz = refs["shoulder_top_z"] - max(p.z for p in pts) + yoke_clearance
        pts = [p + Vector((0.0, 0.0, dz)) for p in pts]
        return pts, off, dz, clear

    off = dz = None
    clear = []
    for it in range(4):
        pts, off, dz, clear = build(scale)
        if scale_override > 0:
            break
        w = placed_back_width(pts, body_bvh, refs)
        log("  v2 scale %.4f: placed back width %s (target %.4f), yoke min clear %s"
            % (scale, "-" if w is None else "%.4f" % w,
               target if target else -1,
               "-" if not clear else "%.4f" % min(clear)))
        if not w or not target:
            break
        ns = scale * target / w
        if abs(ns - scale) < 0.004:
            scale = ns
            pts, off, dz, clear = build(scale)
            break
        scale = ns
    if scale_override <= 0:
        pts, off, dz, clear = build(scale)
    ys = sorted(clear) if clear else []
    log("  v2 seated: scale %.4f, top %.4f, dz %+.4f, yoke clearance pre-drop min/med %s/%s"
        % (scale, max(p.z for p in pts), dz,
           "-" if not ys else "%.4f" % ys[0],
           "-" if not ys else "%.4f" % ys[len(ys) // 2]))
    e = fit.extents(pts)
    hem = fit.hem_level(pts, refs["centre_x"], 0.6 * L["shoulder_half_width"])
    cuffs = cuff_loops(pts0, tris, e0, cx0, preset, 0.5 * sw, CUFF_RULE)
    if len(cuffs) != 2:
        raise SystemExit("could not identify both cuff loops")
    dists = {k: dijkstra(pts, tris, c) for k, c in cuffs.items()}
    depth = {"yscale": 1.0, "body_depth_m": None, "source_depth_m": None}
    return (pts, pts0, tris, e0, scale, off, hem, 0.0, hem, cuffs, dists, depth), clear


def forearm_enclosure(body_pts, arm_ids, g_pts, g_tris, sh, hand, t_elbow):
    """Elbow->wrist enclosure of the body's arm-chain vertices by a garment mesh.

    Two tests are reported side by side because they fail in opposite directions: 8 rays can escape
    through an open cuff that the arm is genuinely inside, while the signed test is biased by the
    nearest surface at a fold. A vertex counts as enclosed when either says it is.
    """
    bvh = BVHTree.FromPolygons([tuple(p) for p in g_pts], g_tris)
    axis = hand - sh
    a = axis.normalized()
    ref = Vector((0, 0, 1)) if abs(a.z) < 0.9 else Vector((1, 0, 0))
    e1 = a.cross(ref).normalized()
    e2 = a.cross(e1).normalized()
    res = {"n": 0, "ray": 0, "signed": 0, "combined": 0, "bins": []}
    bins = [{"t0": round(0.45 + 0.05 * k, 2), "n": 0, "ray": 0, "signed": 0,
             "combined": 0} for k in range(11)]
    for i in arm_ids:
        p = body_pts[i]
        t = (p - sh).dot(axis) / max(axis.length_squared, 1e-9)
        if t < t_elbow or t > 1.02:
            continue
        res["n"] += 1
        hits = 0
        for k in range(8):
            ang = 2 * math.pi * k / 8
            d = (e1 * math.cos(ang) + e2 * math.sin(ang)).normalized()
            if bvh.ray_cast(p, d, 0.30)[0] is not None:
                hits += 1
        ray = hits >= 7
        loc, nor, idx, dist = bvh.find_nearest(p, 0.40)
        signed = loc is not None and (p - loc).dot(nor) < -0.002
        comb = ray or signed
        res["ray"] += int(ray)
        res["signed"] += int(signed)
        res["combined"] += int(comb)
        k = min(10, max(0, int((t - 0.45) / 0.05)))
        bins[k]["n"] += 1
        bins[k]["ray"] += int(ray)
        bins[k]["signed"] += int(signed)
        bins[k]["combined"] += int(comb)
    res["bins"] = [b for b in bins if b["n"]]
    for key in ("ray", "signed", "combined"):
        res[key + "_pct"] = 100.0 * res[key] / max(1, res["n"])
    return res


def cuff_reach_seat(pts, cuffs, dists, L, dirs, arm_len, target_t=0.98, blend=0.20, shorten=True):
    """Translate the distal sleeve along its own arm axis until the cuff reaches the wrist.

    A translation-only re-seat (as in v1): the near-cuff vertices get the full shift, fading to zero
    `blend` metres up the sleeve, so the tube is lengthened/shortened smoothly and the cross-sections
    are not scaled. A short authored sleeve (the jacket's is ~8 cm short at v2's scale) is extended; a
    long one (the same jacket at a larger placement scale) is pulled back, which is the same fix with
    the opposite sign and keeps the cuff at the wrist instead of dangling past the hand.
    """
    out = list(pts)
    for side, key in (("Left", "L"), ("Right", "R")):
        sh = L["left_arm"] if key == "L" else L["right_arm"]
        u = dirs[key]
        ids = list(cuffs[key])
        ctr = sum((out[i] for i in ids), Vector()) / max(1, len(ids))
        t = (ctr - sh).dot(u) / max(arm_len[key], 1e-9)
        if abs(t - target_t) < 0.004:
            continue
        if t > target_t and not shorten:
            # A shear pull-back of a sleeve that is already long folds the distal tube; the sim then
            # slides the loose fabric up the forearm (measured: Fur M right 0.351 m, High_Collared M
            # 0.224-0.268 m). Leave a long sleeve long instead of compressing it.
            log("  cuff reach %s: t %.3f already past %.3f, left long (no compression)"
                % (side, t, target_t))
            continue
        delta = u * ((target_t - t) * arm_len[key])
        for i, d in enumerate(dists[key]):
            if d > blend:
                continue
            w = 1.0 - smoothstep(0.0, blend, d)
            out[i] = out[i] + delta * w
        log("  cuff reach %s: t %.3f -> %.3f, translated %+.4f m along the arm axis (blend %.2f)"
            % (side, t, target_t, delta.length * (1.0 if target_t > t else -1.0), blend))
    return out


def make_cloth(src, pts, tris, pin_ids, name, pin_weights=None):
    me = src.data.copy()
    me.name = "CLOTH_" + name
    obj = bpy.data.objects.new("CLOTH_" + name, me)
    bpy.context.scene.collection.objects.link(obj)
    obj.matrix_world = Matrix.Identity(4)
    for i, v in enumerate(me.vertices):
        v.co = pts[i]
    me.update()
    vg = obj.vertex_groups.new(name="PIN")
    if pin_weights:
        for i in pin_ids:
            vg.add([i], float(pin_weights.get(i, 1.0)), "REPLACE")
    else:
        vg.add(list(pin_ids), 1.0, "REPLACE")
    return obj


def collision_bvh(body):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = body.evaluated_get(dg)
    me = ev.to_mesh()
    verts = [ev.matrix_world @ v.co for v in me.vertices]
    polys = [tuple(p.vertices) for p in me.polygons]
    ev.to_mesh_clear()
    return BVHTree.FromPolygons(verts, polys, all_triangles=False), verts, polys


def distribution(points, body_bvh):
    vals = []
    for p in points:
        loc, nor, idx, d = body_bvh.find_nearest(p, 1.0)
        if loc is not None:
            vals.append(d)
    vals.sort()
    if not vals:
        return None, None
    return vals[min(len(vals) - 1, int(0.50 * len(vals)))], vals[min(len(vals) - 1, int(0.95 * len(vals)))]


def finite_cleanup(points, tris, label=""):
    """Replace non-finite cloth vertices with finite neighbours.

    A low-poly garment with many islands and self-collision can blow up on a single frame and leave a
    NaN vertex; that then kills the weight/measurement pass downstream (`int(nan)`), which is exactly what
    happened on the first Police run. This does not hide the instability - the count is logged and stored
    in the report - but it keeps the deliverable and the measurements well-defined.
    """
    bad = [i for i, p in enumerate(points) if not all(math.isfinite(c) for c in p)]
    if not bad:
        return points, 0
    adj = [set() for _ in points]
    for tri in tris:
        n = len(tri)
        for a in range(n):
            i, j = tri[a], tri[(a + 1) % n]
            adj[i].add(j)
            adj[j].add(i)
    finite = [i for i in range(len(points)) if i not in set(bad)]
    fallback = (sum((points[i] for i in finite), Vector()) / max(1, len(finite))
                if finite else Vector((0.0, 0.0, 0.0)))
    out = list(points)
    for i in bad:
        # nearest finite vertex up to 4 graph rings, else the finite centroid
        frontier, seen, found = {i}, {i}, None
        for _ in range(4):
            frontier = {n for v in frontier for n in adj[v] if n not in seen}
            seen |= frontier
            good = [n for n in frontier if n in finite]
            if good:
                found = sum((points[n] for n in good), Vector()) / len(good)
                break
        out[i] = found if found is not None else fallback
    log("  NON-FINITE cloth vertices repaired: %d (%s)" % (len(bad), label or "post-sim"))
    return out, len(bad)


def chord_clear_last(points, tris, bvh, standoff=0.008, rounds=4, gain=0.65, step_cap=0.030):
    """Face-centre clearance for the LAST pass, tolerant of a deep chord.

    `fp.chord_clear` SKIPS any face whose required push exceeds 30 mm (its per-round safety clamp).
    That is exactly the face the `no body through the cloth` gate fails on: measured on Fur M/F the
    deepest chord was 49-80 mm, so the pass reported "moved" while leaving it untouched. Here the
    oversized push is applied AT the cap instead of being dropped, and the summed per-vertex push is
    capped too, so a deep chord closes over a few rounds without launching the mesh.
    """
    moved = set()
    worst = 0.0
    faces = 0
    for _ in range(max(1, rounds)):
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
            if delta.length > step_cap:
                delta = delta * (step_cap / delta.length)
            count += 1
            for i in tri:
                push[i] += delta
        if not count:
            break
        faces = count
        for i, d in enumerate(push):
            if d.length <= 1e-9:
                continue
            if d.length > step_cap:
                d = d * (step_cap / d.length)
            points[i] = points[i] + d
            moved.add(i)
            worst = max(worst, d.length)
    return points, {"faces_moved": faces, "vertices_moved": len(moved), "worst": worst}


def body_through(body_pts, body_polys, gverts, gpolys, reach=0.06):
    bvh = BVHTree.FromPolygons(gverts, gpolys, all_triangles=False)
    through = near = 0
    for p in body_pts:
        loc, nor, idx, d = bvh.find_nearest(p, 0.20)
        if loc is None or d > reach:
            continue
        near += 1
        if (p - loc).dot(nor) > 0.002:
            through += 1
    return 100.0 * through / max(1, near), through, near


def front_gap(pts, refs, L):
    """Front opening at chest height: innermost front-facing vertex per panel (m). Same rule as
    `measure().front_gap_chest`, available before the deliverable exists so the sim and the
    post-processing can be told apart."""
    if not refs:
        return None
    cx, cy = refs["centre_x"], refs["centre_y"]
    zc = refs["armpit_z"]
    front = [p for p in pts if p.y < cy - 0.05 and abs(p.z - zc) <= 0.04
             and abs(p.x - cx) <= refs["torso_half"] + 0.04]
    lf = [p for p in front if p.x > cx]
    rf = [p for p in front if p.x < cx]
    if not lf or not rf:
        return {"gap_x_m": None, "n_front": len(front)}
    pl = min(lf, key=lambda q: q.x - cx)
    pr = max(rf, key=lambda q: q.x - cx)
    return {"gap_x_m": (pl.x - cx) - (pr.x - cx), "nearest_3d_m": (pl - pr).length,
            "edge_x": (pr.x - cx, pl.x - cx), "n_front": len(front)}


def measure(sim_rig, orig_body, obj, body_bvh, L, arm_sets, arm_len, cuffs, refs=None, t_elbow=0.5,
            sleeveless=False):
    pts, tris = fit.evaluated_world_mesh(obj)
    loops = []
    for c in boundary_loops(tris):
        ps = [pts[i] for i in c]
        ctr = sum(ps, Vector()) / len(ps)
        per = sum((ps[(i + 1) % len(ps)] - ps[i]).length for i in range(len(ps)))
        loops.append((len(c), ctr, per))
    sleeve = {}
    for key, side in (("L", "Left"), ("R", "Right")):
        sh = L["left_arm"] if key == "L" else L["right_arm"]
        hand = L["left_hand"] if key == "L" else L["right_hand"]
        ab = hand - sh
        near = []
        for p in pts:
            t = (p - sh).dot(ab) / max(ab.length_squared, 1e-9)
            if 0.20 <= t <= 1.30 and (p - (sh + ab * t)).length <= 0.18:
                near.append(t)
        sleeve[key] = max(near) * arm_len[key] if near else 0.0
    cuff = {}
    cuff_wrist = {}
    for key, side in (("L", "Left"), ("R", "Right")):
        hand = L["left_hand"] if key == "L" else L["right_hand"]
        # Cloth does not change topology, so the authored cuff rings keep their vertex ids.
        ids = sorted(cuffs[key])
        ctr = sum((pts[i] for i in ids), Vector()) / len(ids)
        cuff[key] = None if sleeveless else (ctr - hand).length
        cuff_wrist[key] = cuff[key]
    hem = fit.hem_level(pts, L["centre_x"], 0.6 * L["shoulder_half_width"])
    gaps = []
    signed_in = 0
    for p in pts:
        loc, nor, idx, d = body_bvh.find_nearest(p, 1.0)
        if loc is None:
            continue
        gaps.append(d)
        if (p - loc).dot(nor) < -0.002:
            signed_in += 1
    gaps.sort()
    p50 = gaps[min(len(gaps) - 1, int(0.50 * len(gaps)))] if gaps else None
    p95 = gaps[min(len(gaps) - 1, int(0.95 * len(gaps)))] if gaps else None
    bpts, bpolys = fit.evaluated_world_mesh(orig_body)
    through_pct, through, near_body = body_through(bpts, bpolys, pts, tris)
    out = {
        "verts": len(pts), "polys": len(tris),
        "sleeve_along_arm_m": sleeve,
        "cuff_centre_to_wrist_m": cuff,
        "cuff_to_wrist_m": cuff_wrist,
        "front_hem_z_m": hem,
        "gap_p50_m": p50, "gap_p95_m": p95,
        "garment_vertices_inside_pct": 100.0 * signed_in / max(1, len(pts)),
        "body_through_cloth_pct": through_pct,
        "body_through_n": through, "body_near_n": near_body,
    }
    if refs:
        cx, cy = refs["centre_x"], refs["centre_y"]
        gbvh = BVHTree.FromPolygons([tuple(p) for p in pts], tris)
        # Shoulder tops: the body band across the trapezius/acromion, excluding the neck/head column.
        shoulders = [p for p in bpts
                     if L["shoulder_top_z"] - 0.10 <= p.z <= L["shoulder_top_z"] + 0.005
                     and 0.10 <= abs(p.x - cx) <= refs["outer_half"] + 0.01]
        cov30 = cov50 = 0
        for p in shoulders:
            loc, nor, idx, d = gbvh.find_nearest(p, 0.30)
            if loc is None:
                continue
            cov30 += int(d <= 0.030)
            cov50 += int(d <= 0.050)
        out["shoulder_coverage"] = {"n": len(shoulders),
                                    "pct_within_30mm": 100.0 * cov30 / max(1, len(shoulders)),
                                    "pct_within_50mm": 100.0 * cov50 / max(1, len(shoulders))}
        # The target metric: cloth ABOVE a body shoulder-top vertex, vertical gap <= 15 mm. A nearest
        # distance counts cloth under the acromion (which is not coverage); an upward ray does not.
        cov15 = cov30u = 0
        for p in shoulders:
            hit = gbvh.ray_cast(p + Vector((0.0, 0.0, 0.002)), Vector((0.0, 0.0, 1.0)), 0.40)
            if hit[0] is None:
                continue
            dz = hit[0].z - p.z
            cov15 += int(0.0 <= dz <= 0.015)
            cov30u += int(0.0 <= dz <= 0.030)
        out["shoulder_coverage"].update(
            {"pct_above_15mm": 100.0 * cov15 / max(1, len(shoulders)),
             "pct_above_30mm": 100.0 * cov30u / max(1, len(shoulders)),
             "n_above_15mm": cov15})
        # Front opening at chest height: the innermost front-facing vertex on each panel. This source has
        # no boundary at the front opening (the panels are one surface), so a boundary test reads nothing.
        out["front_gap_chest"] = dict(front_gap(pts, refs, L) or {}, z=refs["armpit_z"])
        # Back panel width at shoulder-blade height: torso-region vertices only (sleeves are outboard).
        z0, z1 = refs["back_band"]
        torso = [p for p in pts if z0 <= p.z <= z1 and abs(p.x - cx) <= refs["torso_half"] + 0.02]
        out["back_width_sb_m"] = ((max(p.x for p in torso) - min(p.x for p in torso))
                                  if len(torso) >= 3 else None)
        band = [p for p in pts if L["left_arm"].z + 0.010 <= p.z <= L["shoulder_top_z"]]
        if band:
            lx = max(p.x for p in band)
            out["yoke_outer"] = {"x_half_m": lx - cx, "x_abs_m": lx,
                                 "z_m": max(p.z for p in band if p.x == lx),
                                 "body_outer_half_m": refs["outer_half"],
                                 "inboard_m": refs["outer_half"] - (lx - cx)}
        gids = arm_sets["Left"] | arm_sets["Right"]
        fa = {}
        for side in ("Left", "Right"):
            sh = L["left_arm"] if side == "Left" else L["right_arm"]
            hand = L["left_hand"] if side == "Left" else L["right_hand"]
            fa[side] = forearm_enclosure(bpts, arm_sets[side], pts, tris, sh, hand, t_elbow)
        out["forearm_final"] = fa
        if sleeveless:
            out["armhole_clearance"] = armhole_clearance(bpts, arm_sets, pts, tris, L)
    return out


def main():
    a = args()
    global CUFF_RULE
    CUFF_RULE = a.cuff_rule
    item = a.item
    race = RACES[a.race]
    outdir = os.path.abspath(a.outdir)
    os.makedirs(outdir, exist_ok=True)
    out_blend = os.path.abspath(a.out_blend or os.path.join(
        outdir, "%s_drape_%s_%s.blend" % (item, race["suffix"].strip("_"), a.variant)))
    report_path = os.path.abspath(a.report or os.path.join(
        outdir, "%s_drape_%s_%s.json" % (item, race["suffix"].strip("_"), a.variant)))
    log("=" * 96)
    log("CLOTH DRAPE | %s | %s | %s | variant %s | %s"
        % (item, a.preset, race["tag"], a.variant, bpy.data.filepath))
    log("settings: q=%d mass=%.2f tension=%.0f compression=%.0f bending=%.0f shear=%.0f shrink=%.3f "
        "coll=%.3f self=%.3f friction=%.2f seat=%s cut=%.2f"
        % (a.quality, a.mass, a.tension, a.compression, a.bending, a.shear, a.shrink,
           a.collision_outer, a.self_distance, a.friction, a.seat_mode, a.seat_cut))
    log("=" * 96)
    fp.unhide_all()
    body = bpy.data.objects.get(race["body"])
    rig = bpy.data.objects.get(race["rig"])
    src = bpy.data.objects.get(item)
    if body is None or rig is None or src is None:
        raise SystemExit("missing body/rig/source: %r / %r / %r"
                         % (race["body"], race["rig"], item))
    # THE RING TABLE IS READ BEFORE THE INPUT XFORM: it is a property of the SOURCE garment as the
    # recorded assembled blend carries it, which is exactly what source_rings.py measured. The pass
    # itself runs on the FINISHED object at the end (see the call before the save).
    zip_opts = sleeve_zip.parse_options(a.sleeve_zip_args) if a.sleeve_zip_args else None
    zip_rings = sleeve_zip.sleeve_zip_ring_table(src) if zip_opts else None
    xform = parse_input_xform(a.input_xform)
    if xform:
        applied = apply_input_xform(src, xform, a.preset)
        log("input-xform: %s -> region %s, moved %d/%d vertices, max move %.9f m"
            % (a.input_xform, applied["region"], applied["moved_vertices"],
               applied["region_vertices"], applied["max_vertex_move_m"]))
    L = fit.measure_body(body, rig)
    body_bvh_rest = fit.body_bvh(body)
    body_pts_rest = body_bvh_rest["verts"]
    arm_sets = arm_vertices(body)
    arm_len = {"L": (L["left_hand"] - L["left_arm"]).length,
               "R": (L["right_hand"] - L["right_arm"]).length}
    t_elbow = ((L["left_elbow"] - L["left_arm"]).length / max(arm_len["L"], 1e-9) +
               (L["right_elbow"] - L["right_arm"]).length / max(arm_len["R"], 1e-9)) / 2.0
    refs = surface_refs(body, L) if a.placement in ("v2", "v3") else None
    if refs:
        log("body refs: back width %.4f m at z %.4f-%.4f, outer shoulder half %.4f m, armpit z %.4f"
            % (refs["back_width"], refs["back_band"][0], refs["back_band"][1],
               refs["outer_half"], refs["armpit_z"]))

    # 1. place -------------------------------------------------------------------------------------
    seat_v2 = []
    bases = None
    basis_chosen = None
    if a.placement == "v3":
        bases, p0, t3, e3, cx3 = scale_bases(src, body, L, a.back_ease)
        log("scale bases: median %.4f (10-band width %.4f), shoulder %.4f (top band %.4f at z %.3f), "
            "collar %.4f (garment %.4f / body %.4f), back %.4f (body back %.4f + 2*%.3f), "
            "acromion %.4f (body outer shoulder %.4f)"
            % (bases["median"] or -1, bases["median_width_m"] or -1,
               bases["shoulder"] or -1, bases["shoulder_width_m"] or -1,
               bases["shoulder_band_z"] or -1,
               bases["collar"] or -1, bases["garment_collar_perimeter_m"] or -1,
               bases["body_collar_perimeter_m"] or -1,
               bases["back"] or -1, bases["body_back_width_m"] or -1, a.back_ease,
               bases["acromion"] or -1, bases["body_outer_shoulder_width_m"] or -1))
        log("  body outer shoulder %.4f m -> outer-shoulder scale %.4f (reported, not a basis)"
            % (bases["body_outer_shoulder_width_m"] or -1, bases["outer_shoulder_scale"] or -1))
        if a.scale > 0:
            chosen = a.scale
            basis_chosen = "override"
        elif a.scale_basis == "auto":
            # THE SELECTION RULE, measured instead of guessed: build the placed garment for every
            # candidate basis (and both seats when --v3-seat auto) and pick the one whose SEATED hem
            # is closest to the hip goal (waist_target - 0.045); among candidates within 20 mm of that
            # goal prefer the widest placed yoke (shoulder coverage). No simulation is run here.
            goal = (L["lower_back"].z - 0.03) - 0.045
            seats = ("yoke", "top") if a.v3_seat == "auto" else (a.v3_seat,)
            rows = []
            for bname in ("acromion", "shoulder", "back", "median", "collar"):
                s = bases.get(bname)
                if not s or not (0.55 <= s <= 1.55):
                    continue
                for seat_k in seats:
                    try:
                        pl, _cl = place_v3(src, body, L, a.preset, refs, s, a.depth_fit,
                                           body_bvh_rest["bvh"], a.yoke_clearance, seat_k,
                                           a.v3_y_scale_override, p0, t3, e3, cx3, a.sleeveless)
                    except SystemExit:
                        continue
                    h = pl[6]   # tuple index 6 is the seated hem
                    band = [p for p in pl[0] if p.z >= refs["armpit_z"]]
                    yoke_half_x = (max(abs(p.x - refs["centre_x"]) for p in band)
                                   if band else 0.0)
                    rows.append({"basis": bname, "scale": s, "seat": seat_k, "hem": h,
                                 "yoke_half": yoke_half_x})
                    log("  auto candidate: %-8s scale %.4f seat %-4s seated hem %.4f "
                        "(goal %.4f, delta %+.4f), placed yoke half %.4f"
                        % (bname, s, seat_k, h, goal, h - goal, yoke_half_x))
            if not rows:
                raise SystemExit("auto scale basis found no usable candidate")
            near = [r for r in rows if abs(r["hem"] - goal) <= 0.020]
            if near:
                # Only when a candidate is actually near the hip goal does shoulder coverage break the tie.
                best = max(near, key=lambda r: (r["yoke_half"], -abs(r["hem"] - goal)))
                rule = "widest yoke among the %d candidate(s) within 20 mm" % len(near)
            else:
                # THE FALLBACK FIX. No candidate is near the goal, so take the CLOSEST seated hem, not the
                # widest yoke: the widest yoke is what put Hi_Vis M's hem at 0.7575 against a 0.9982 goal
                # (a long coat), while the closest candidate sat 5.4 cm above the goal (a hip hem).
                best = min(rows, key=lambda r: (abs(r["hem"] - goal), -r["yoke_half"]))
                rule = "closest seated hem (no candidate within 20 mm)"
            chosen = best["scale"]
            basis_chosen = best["basis"]
            if a.v3_seat == "auto":
                a.v3_seat = best["seat"]
            log("scale chosen: %.4f (basis %s, seat %s, %s, auto from %d candidate(s))"
                % (chosen, basis_chosen, a.v3_seat, rule, len(rows)))
        else:
            chosen = bases.get(a.scale_basis) or bases.get("collar") or bases.get("shoulder")
            basis_chosen = a.scale_basis
            if chosen is None:
                raise SystemExit("no usable v3 scale basis (%s)" % a.scale_basis)
        chosen = max(0.50, min(1.60, chosen))
        log("scale chosen: %.4f (basis %s, no torso stretch)" % (chosen, basis_chosen))
        placed, seat_v2 = place_v3(src, body, L, a.preset, refs, chosen, a.depth_fit,
                                   body_bvh_rest["bvh"], a.yoke_clearance, a.v3_seat,
                                   a.v3_y_scale_override, p0, t3, e3, cx3, a.sleeveless)
    elif a.placement == "v2":
        placed, seat_v2 = place_v2(src, body, L, a.preset, refs, a.back_ease, a.yoke_clearance,
                                   a.scale, body_bvh_rest["bvh"], a.hem_target, a.depth_fit)
    else:
        placed = place(src, body, L, a.preset, a.hem_target, a.depth_fit)
    (pts, pts0, tris, e0, scale, off, hem_seated, dz, hem, cuffs, dists, depth) = placed
    log("place: scale %.4f, y-scale %.4f (body depth %s / source depth %s), offset (%.4f, %.4f, %.4f), "
        "seated hem %.4f, dz %+.4f, final hem %.4f"
        % (scale, depth["yscale"],
           "-" if depth["body_depth_m"] is None else "%.3f" % depth["body_depth_m"],
           "-" if depth["source_depth_m"] is None else "%.3f" % depth["source_depth_m"],
           off.x, off.y, off.z, hem_seated, dz, hem))
    log("body: shoulder width %.4f m, arm angle %.2f deg, arm length %.4f m"
        % (2 * L["shoulder_half_width"], L["arm_angle_deg"], (L["left_hand"] - L["left_arm"]).length))
    if a.sleeve_stretch != 1.0 and not a.sleeveless:
        # The torso basis that lands the hem on the hip can be smaller than the sleeve-cap basis, which
        # shortens the sleeves below the arm (Hi_Vis M: median 0.842 vs acromion 1.157). Stretching the
        # sleeve axially, faded to zero at the shoulder, lengthens it without touching the torso or the
        # cuff ring's vertex ids. The start axis then follows the stretched cuff.
        for key in ("L", "R"):
            sh = L["left_arm"] if key == "L" else L["right_arm"]
            ctr = sum((pts[i] for i in cuffs[key]), Vector()) / max(1, len(cuffs[key]))
            u = (ctr - sh).normalized()
            moved = 0
            for i, d in enumerate(dists[key]):
                if d > 0.60:
                    continue
                w = 1.0 - smoothstep(0.20, 0.55, d)
                if w <= 0.0:
                    continue
                axial = (pts[i] - sh).dot(u)
                pts[i] = pts[i] + u * (axial * (a.sleeve_stretch - 1.0) * w)
                moved += 1
            log("  sleeve %s axial stretch %.3f: %d vertices, start cuff at t %.3f of the arm"
                % (key, a.sleeve_stretch, moved,
                   (sum((pts[i] for i in cuffs[key]), Vector()) / max(1, len(cuffs[key])) - sh).dot(u)
                   / max((L["left_hand"] - L["left_arm"]).length, 1e-9)))
    fg_place = front_gap(pts, refs, L) if refs else None
    if fg_place:
        log("  front opening at placement (chest z %.3f): %s m"
            % (refs["armpit_z"], "-" if fg_place["gap_x_m"] is None else "%.4f" % fg_place["gap_x_m"]))

    # 2. sim copy of body/rig, seat the sleeve centreline, pose arms down it ------------------------
    sim_rig = rig.copy()
    sim_rig.data = rig.data.copy()
    sim_rig.animation_data_clear()
    bpy.context.scene.collection.objects.link(sim_rig)
    for pb in sim_rig.pose.bones:
        pb.matrix_basis = Matrix.Identity(4)
    sim_body = body.copy()
    sim_body.data = body.data
    bpy.context.scene.collection.objects.link(sim_body)
    sim_body.parent = sim_rig
    for m in sim_body.modifiers:
        if m.type == "ARMATURE":
            m.object = sim_rig
    bpy.context.view_layer.update()

    # The start axis is the jacket's OWN placed sleeve axis (shoulder joint -> cuff centre), measured
    # before the seat correction. Keeping it fixed stops the centring iterations from chasing their own
    # moved cuff and swinging the arms horizontal.
    dirs = {}
    start_cuff = {}
    for key in ("L", "R"):
        sh = L["left_arm"] if key == "L" else L["right_arm"]
        hand = L["left_hand"] if key == "L" else L["right_hand"]
        if a.sleeveless:
            dirs[key] = (hand - sh).normalized()      # arms start on the body's own A-pose axis
            ctr = sh
        else:
            ctr = sum((pts[i] for i in cuffs[key]), Vector()) / len(cuffs[key])
            dirs[key] = (ctr - sh).normalized()
            if a.start_blend > 0.0:
                # A start pose half-way between the authored sleeve axis and the body's own A-pose
                # axis. The radial seat puts the sleeve on that axis, so the arm still starts inside
                # it, but the animation to the A-pose is smaller and the cloth keeps its cuff.
                a_pose = (hand - sh).normalized()
                b = max(0.0, min(1.0, a.start_blend))
                dirs[key] = (dirs[key] * (1.0 - b) + a_pose * b).normalized()
        start_cuff[key] = ctr.copy()
    seat = list(pts)
    arm_r = 0.5 * (fit.measure_arm_radius(body_pts_rest, L["left_arm"], L["left_hand"], 0.14) +
                   fit.measure_arm_radius(body_pts_rest, L["right_arm"], L["right_hand"], 0.14))
    if a.sleeveless:
        log("seat mode: none (sleeveless; armholes are not seated onto the arms)")
    elif a.seat_mode == "radial":
        for it in range(max(1, a.seat_iters)):
            seat = radial_seat(seat, cuffs, dists, L, dirs, arm_r, a.seat_clearance, a.seat_cut,
                               a.seat_blend)
    else:
        for it in range(a.seat_iters):
            seat = centre_sleeve(seat, cuffs, dists, L, dirs, a.seat_gain, a.seat_cut, a.seat_blend)
    if not a.sleeveless:
        log("seat mode %s: arm radius %.4f m, clearance %.4f m, cut %.3f m"
            % (a.seat_mode, arm_r, a.seat_clearance, a.seat_cut))
    pose_fixed(sim_rig, L, dirs)
    bpy.context.view_layer.update()
    # Pre-sim placement check against the POSED body. A Police run started with cloth deep inside the
    # posed arm/chest and the collision solver blew the whole mesh to +-800 m within 10 frames. Pushing
    # only the penetrating vertices out before the cloth is created is a placement fix, not a cloth tune.
    if a.pre_clear > 0.0:
        pbvh, pbp, _ = collision_bvh(sim_body)
        signed = []
        for p in seat:
            loc, nor, idx, dist = pbvh.find_nearest(p, 1.0)
            if loc is not None:
                signed.append((p - loc).dot(nor))
        inside = sum(1 for s in signed if s < -0.002)
        log("pre-sim body check: %d/%d cloth vertices inside the posed body (>2 mm), worst %.4f m"
            % (inside, len(seat), -min(signed) if signed else 0.0))
        before_pre = list(seat)
        seat, pre = fit.clear_penetration(seat, pbvh, a.pre_clear)
        if a.pre_clear_smooth > 0:
            # A single push can move one vertex 8 cm while its neighbour stays, folding a 10-19 cm facet
            # before the solver ever sees it (Denim M: 202 moved, worst 82.7 mm, then a 0.9 m blow-up in
            # the first 10 held frames). Smoothing the displacement and re-clearing removes that fold
            # without changing where the cloth starts relative to the body.
            moved_pre = [i for i, (p0, p1) in enumerate(zip(before_pre, seat))
                         if (p0 - p1).length > 1e-6]
            seat = fp.moved_smooth(seat, tris, moved_pre, a.pre_clear_smooth, 0.20)
            seat, pre = fit.clear_penetration(seat, pbvh, a.pre_clear)
            log("pre-sim clearance smoothed (%d iterations, %d vertices displaced), then re-cleared"
                % (a.pre_clear_smooth, len(moved_pre)))
        log("pre-sim clearance to %.4f m: moved %d (worst %.4f), skipped %d"
            % (a.pre_clear, pre["moved"], pre["worst"], pre.get("skipped", 0)))
    # Placement v2: translate-only re-seat of each sleeve cross-section until the forearm is enclosed.
    fore_start = None
    if a.placement in ("v2", "v3") and a.seat_mode == "radial" and not a.sleeveless:
        for extra in range(4):
            if extra > 0:
                seat = radial_seat(seat, cuffs, dists, L, dirs, arm_r,
                                   max(0.010, a.seat_clearance - 0.003 * extra),
                                   a.seat_cut, a.seat_blend)
            if a.cuff_reach > 0.0:
                seat = cuff_reach_seat(seat, cuffs, dists, L, dirs, arm_len,
                                       target_t=a.cuff_target, blend=a.cuff_reach,
                                       shorten=not a.no_cuff_shorten)
            bpy.context.view_layer.update()
            pbvh2, start_body, _ = collision_bvh(sim_body)
            fore_start = {}
            tot_n = tot_c = 0
            for side in ("Left", "Right"):
                sh, hand = pose_axis(sim_rig, side)
                fore_start[side] = forearm_enclosure(start_body, arm_sets[side], seat, tris,
                                                     sh, hand, t_elbow)
                tot_n += fore_start[side]["n"]
                tot_c += fore_start[side]["combined"]
            pct = 100.0 * tot_c / max(1, tot_n)
            log("start forearm enclosure (elbow->wrist, extra %d): L %.1f%% ray / %.1f%% signed / "
                "%.1f%% combined, R %.1f / %.1f / %.1f -> total %.1f%% (%d/%d)"
                % (extra, fore_start["Left"]["ray_pct"], fore_start["Left"]["signed_pct"],
                   fore_start["Left"]["combined_pct"], fore_start["Right"]["ray_pct"],
                   fore_start["Right"]["signed_pct"], fore_start["Right"]["combined_pct"],
                   pct, tot_c, tot_n))
            if pct >= a.forearm_target:
                break
    if a.sleeveless:
        _pbvh, start_body, _ = collision_bvh(sim_body)
        enc = armhole_clearance(start_body, arm_sets, seat, tris, L)
        log("start armhole clearance (arm vertices t 0.05-0.40 to the garment): min %.1f mm, "
            "p50 %.1f mm, p95 %.1f mm (%d vertices)"
            % (enc["total"]["min_mm"] or 0, enc["total"]["p50_mm"] or 0,
               enc["total"]["p95_mm"] or 0, enc["total"]["n"]))
    else:
        enc, start_body = arm_enclosure(sim_rig, sim_body, seat, tris, cuffs, dists, arm_sets)
        log("start pose arm-in-sleeve: L %.1f%% (%d/%d), R %.1f%% (%d/%d), total %.1f%% (%d/%d); "
            "signed med L %.1f mm / R %.1f mm"
            % (enc["Left"]["pct"], enc["Left"]["enclosed"], enc["Left"]["n"],
               enc["Right"]["pct"], enc["Right"]["enclosed"], enc["Right"]["n"],
               enc["total"]["pct"], enc["total"]["enclosed"], enc["total"]["n"],
               1000 * (enc["Left"]["signed_median_m"] or 0), 1000 * (enc["Right"]["signed_median_m"] or 0)))
        log("  within the sleeve's own span (reach t L %.2f / R %.2f): total %.1f%% (%d/%d), "
            "inside by signed distance %.1f%% (%d/%d)"
            % (enc["Left"]["sleeve_reach_t"], enc["Right"]["sleeve_reach_t"],
               enc["total"]["pct_in_sleeve_span"], enc["total"]["enclosed_in_sleeve_span"],
               enc["total"]["n_in_sleeve_span"],
               enc["total"]["inside_by_signed_pct_in_sleeve_span"],
               enc["total"]["inside_by_signed_n_in_sleeve_span"], enc["total"]["n_in_sleeve_span"]))
        for side in ("Left", "Right"):
            log("  %s enclosure by t: %s" % (side, " ".join(
                "%.2f-%.2f %d/%d" % (row["t0"], row["t1"], row["en"], row["n"])
                for row in enc[side]["t_bins"] if row["n"])))
    if a.seat_only:
        _comps = mesh_components(tris, len(seat))
        log("source islands: %d (largest %s)"
            % (len(_comps), sorted((len(c) for c in _comps), reverse=True)[:8]))
        log("DONE_SEAT_ONLY preset=%s race=%s" % (a.preset, a.race))
        return
    start_hands = {s: pose_axis(sim_rig, s)[1] for s in ("Left", "Right")}
    for s in ("Left", "Right"):
        sh = pose_axis(sim_rig, s)[0]
        v = start_hands[s] - sh
        log("  start %s arm %.4f m, %.2f deg below horizontal" %
            (s, v.length, math.degrees(math.atan2(-v.z, abs(v.x)))))

    # 3. cloth + pin group + collision ---------------------------------------------------------------
    top = max(p.z for p in seat)
    pin_weights = None
    soft_front = set()
    if a.placement in ("v2", "v3"):
        # Hanger = the cloth actually lying on the shoulder/trapezius/upper back, not a height band.
        pbvh, _pbp, _ = collision_bvh(sim_body)
        cx, cy = refs["centre_x"], refs["centre_y"]
        pin_weights = {}
        for i, p in enumerate(seat):
            if p.z < refs["armpit_z"] - 0.02:
                continue
            if p.y < cy - 0.02 and p.z < refs["armpit_z"] + 0.06:
                continue  # front chest panels are not a hanger
            loc, nor, idx, d = pbvh.find_nearest(p, a.pin_distance + 0.001)
            if loc is not None and d <= a.pin_distance:
                pin_weights[i] = 1.0
        pin_ids = set(pin_weights)
        if a.front_pin in ("keep", "release"):
            # The front opening is not a mesh boundary on this source (the panels are one surface), so
            # the edge is the innermost front-facing vertex per 2 cm z bin on each side.
            best = {}
            z_lo = refs["armpit_z"] - max(0.0, a.front_pin_lower)
            z_hi = refs["armpit_z"] + 0.10
            for i, p in enumerate(seat):
                if p.y > cy - 0.05 or not (z_lo <= p.z <= z_hi):
                    continue
                if abs(p.x - cx) > refs["torso_half"] + 0.03:
                    continue
                side = "L" if p.x > cx else "R"
                key = (side, round((p.z - refs["armpit_z"]) / 0.02))
                d = abs(p.x - cx)
                if key not in best or d < best[key][0]:
                    best[key] = (d, i)
            soft_front = {v[1] for v in best.values()}
            # An optional strip behind the innermost column gives the pin fabric to hold instead of a
            # single vertex column, which is what lets the panel keep hanging on the chest.
            if a.front_pin_width > 0.0 and soft_front:
                for i, p in enumerate(seat):
                    if i in soft_front or p.y > cy - 0.05 or not (z_lo <= p.z <= z_hi):
                        continue
                    if abs(p.x - cx) > refs["torso_half"] + 0.03:
                        continue
                    if any(abs(p.z - seat[j].z) <= 0.011 and 0.0 < abs(p.x - cx) - abs(seat[j].x - cx)
                           <= a.front_pin_width for j in soft_front
                           if (seat[j].x > cx) == (p.x > cx)):
                        soft_front.add(i)
            if a.front_pin == "keep":
                for i in soft_front:
                    pin_weights.setdefault(i, a.front_pin_stiffness)
                    pin_ids.add(i)
            if soft_front:
                lf = [seat[i].x - cx for i in soft_front if seat[i].x > cx]
                rf = [seat[i].x - cx for i in soft_front if seat[i].x < cx]
                if lf and rf:
                    log("  front opening at placement: %.4f m (inner edges %.4f / %.4f), %d soft pins"
                        % (min(lf) - max(rf), max(rf), min(lf), len(soft_front)))
        log("pin group (v2 hanger): %d vertices within %.0f mm of the shoulder/trapezius/upper-back "
            "surface (z >= %.3f, front chest excluded); %d soft front-edge vertices %s"
            % (len(pin_ids), a.pin_distance * 1000, refs["armpit_z"] - 0.02,
               len(soft_front), a.front_pin))
    else:
        # Collar + shoulder yoke: the top 14 cm of the torso, with a 6 cm ramp so the pins do not crease.
        cz = L["shoulder_top_z"] - 0.14
        pin_ids = set()
        for i, p in enumerate(seat):
            if abs(p.x - L["centre_x"]) <= 0.30:
                w = smoothstep(cz - 0.06, cz, p.z)
                if w > 0.02:
                    pin_ids.add(i)
        log("pin group: %d vertices (z >= %.3f with a 6 cm ramp), top %.3f" % (len(pin_ids), cz, top))
    # Small detail islands (buttons, badges, a separate collar) are not cloth panels: they are already
    # placed on the surface and simulating a 3-20 vertex island with collision makes it fly. Pin them.
    comps = mesh_components(tris, len(seat))
    tiny = [v for comp in comps if len(comp) <= 20 for v in comp]
    pin_ids |= set(tiny)
    if pin_weights is not None:
        for i in tiny:
            pin_weights[i] = 1.0
    log("  %d island(s); %d vertices in %d island(s) <= 20 verts pinned as details"
        % (len(comps), len(tiny), sum(1 for comp in comps if len(comp) <= 20)))
    # A shredded source (Police_Shirt: 55 disconnected islands) cannot be simulated as cloth: every
    # island collides independently and the small panels fly (measured: +-800 m by frame 10). Keep the
    # largest shell as the simulated garment and pin the detached panels where they were placed.
    if a.preset == "shirt" and len(comps) > 20:
        largest = max(comps, key=len)
        pinned_panels = set(range(len(seat))) - set(largest)
        pin_ids |= pinned_panels
        log("  shredded source: simulating the largest island (%d verts), %d detached panel vertices pinned"
            % (len(largest), len(pinned_panels)))
    else:
        pinned_panels = set()
    if len(pin_ids) < 8:
        raise SystemExit("pin group too small: %d" % len(pin_ids))

    cloth = make_cloth(src, seat, tris, pin_ids, item, pin_weights)
    mod = cloth.modifiers.new("Cloth", "CLOTH")
    s = mod.settings
    s.quality = a.quality
    s.mass = a.mass
    s.tension_stiffness = a.tension
    s.tension_stiffness_max = a.tension
    s.compression_stiffness = a.compression
    s.compression_stiffness_max = a.compression
    s.shear_stiffness = a.shear
    s.shear_stiffness_max = a.shear
    s.bending_stiffness = a.bending
    s.bending_stiffness_max = a.bending
    s.shrink_min = a.shrink
    s.pin_stiffness = 1.0
    s.vertex_group_mass = "PIN"
    s.air_damping = 1.0
    s.use_sewing_springs = False
    cs = mod.collision_settings
    cs.use_collision = True
    cs.distance_min = 0.005
    cs.friction = a.friction
    cs.collision_quality = 4
    cs.use_self_collision = a.self_collision
    cs.self_distance_min = a.self_distance
    cs.self_friction = 0.5
    col = sim_body.modifiers.new("Collision", "COLLISION")
    sim_body.collision.thickness_outer = a.collision_outer
    sim_body.collision.thickness_inner = 0.001
    sim_body.collision.cloth_friction = a.friction
    sim_body.collision.damping = 0.1
    bpy.context.view_layer.update()

    # 4. animate arms from jacket pose to rest, then hold --------------------------------------------
    start_hold = 1 + max(0, a.pre_settle)
    for sname in ("Left", "Right"):
        pb = sim_rig.pose.bones[sname + "Arm"]
        pb.rotation_mode = "QUATERNION"
        pb.keyframe_insert("rotation_quaternion", frame=1)
        pb.keyframe_insert("location", frame=1)
        if start_hold > 1:
            pb.keyframe_insert("rotation_quaternion", frame=start_hold)
            pb.keyframe_insert("location", frame=start_hold)
    bpy.context.scene.frame_set(1)
    end_transition = start_hold + a.transition
    end = end_transition + a.hold
    for pb in sim_rig.pose.bones:
        pb.matrix_basis = Matrix.Identity(4)
    for sname in ("Left", "Right"):
        pb = sim_rig.pose.bones[sname + "Arm"]
        pb.keyframe_insert("rotation_quaternion", frame=end_transition)
        pb.keyframe_insert("location", frame=end_transition)
        pb.keyframe_insert("rotation_quaternion", frame=end)
        pb.keyframe_insert("location", frame=end)
    bpy.context.scene.frame_start = 1
    bpy.context.scene.frame_end = end
    mod.point_cache.frame_start = 1
    mod.point_cache.frame_end = end
    bpy.context.scene.frame_set(1)
    bpy.context.view_layer.update()
    log("sim: frames 1-%d (transition to %d, hold %d), quality %d, self-collision %s"
        % (end, end_transition, a.hold, a.quality, "on" if a.self_collision else "off"))

    import time
    t0 = time.time()
    samples = []
    for f in range(1, end + 1):
        bpy.context.scene.frame_set(f)
        bpy.context.view_layer.update()
        if f == 1 or f % 10 == 0 or f == end:
            dg = bpy.context.evaluated_depsgraph_get()
            ev = cloth.evaluated_get(dg)
            me = ev.to_mesh()
            cp = [ev.matrix_world @ v.co for v in me.vertices]
            ev.to_mesh_clear()
            bvh, bp, _ = collision_bvh(sim_body)
            p50, p95 = distribution(cp, bvh)
            hands = {s: pose_axis(sim_rig, s)[1] for s in ("Left", "Right")}
            moved = max((hands[s] - start_hands[s]).length for s in hands)
            samples.append({"frame": f, "hand_move_m": moved,
                            "gap_p50_mm": p50 * 1000 if p50 is not None else None,
                            "gap_p95_mm": p95 * 1000 if p95 is not None else None})
            log("  f %3d hand_move %.4f m gap p50/p95 %.1f/%.1f mm"
                % (f, moved, (p50 or 0) * 1000, (p95 or 0) * 1000))
    elapsed = time.time() - t0
    log("sim time %.1f s" % elapsed)
    bpy.context.scene.frame_set(end)
    bpy.context.view_layer.update()
    fg_sim = None
    if refs:
        _dg = bpy.context.evaluated_depsgraph_get()
        _ev = cloth.evaluated_get(_dg)
        _me = _ev.to_mesh()
        _cp = [_ev.matrix_world @ v.co for v in _me.vertices]
        _ev.to_mesh_clear()
        fg_sim = front_gap(_cp, refs, L)
        if fg_sim:
            log("  front opening after the sim (chest z %.3f): %s m"
                % (refs["armpit_z"], "-" if fg_sim["gap_x_m"] is None else "%.4f" % fg_sim["gap_x_m"]))

    # 5. snapshot the evaluated cloth with new_from_object (UV / material / smooth survive) --------
    dg = bpy.context.evaluated_depsgraph_get()
    ev = cloth.evaluated_get(dg)
    baked = bpy.data.meshes.new_from_object(ev, preserve_all_data_layers=True, depsgraph=dg)
    baked.name = item + race["suffix"]
    if not baked.materials:
        for m in src.data.materials:
            baked.materials.append(m)
    baked.transform(body.matrix_world.inverted())
    baked.update()
    # Some assembled sources are cut from clothes-base.blend, which already contains the SHIPPED
    # <Item>_M/_F. Creating the fit with the same name would silently become <name>.001 and a renderer
    # that looks up <name> would measure the shipped object instead. Rename the pre-existing one (never
    # delete: this output blend is the only place it is touched).
    existing = bpy.data.objects.get(item + race["suffix"])
    if existing is not None and existing is not src:
        existing.name = existing.name + "_pre_existing"
        log("renamed pre-existing %s%s -> %s (never deleted)"
            % (item, race["suffix"], existing.name))
    final = bpy.data.objects.new(item + race["suffix"], baked)
    # `new_from_object` carries the cloth proxy's PIN group onto the baked mesh; it is not a bone and
    # `verify()` counts it as an unresolved group. Remove it before the body weights are written.
    pin_vg = final.vertex_groups.get("PIN")
    if pin_vg is not None:
        final.vertex_groups.remove(pin_vg)
        log("removed the cloth proxy's PIN vertex group from the deliverable")
    collection = bpy.data.collections.get(race["collection"])
    if collection is None:
        collection = bpy.data.collections.new(race["collection"])
        bpy.context.scene.collection.children.link(collection)
    set_name = fit.garment_set_name(src.name) + race["suffix"]
    set_coll = fit.set_collection(collection, set_name)
    set_coll.objects.link(final)
    final.parent = rig
    final.parent_type = "OBJECT"
    final.matrix_parent_inverse = rig.matrix_world.inverted()
    final.matrix_world = body.matrix_world.copy()
    amod = final.modifiers.new("Armature", "ARMATURE")
    amod.object = rig
    amod.use_vertex_groups = True
    log("snapshot: %d verts, %d polys, UV %s, materials %s, smooth %d/%d"
        % (len(baked.vertices), len(baked.polygons),
           [l.name for l in baked.uv_layers], [m.name for m in baked.materials if m],
           sum(1 for p in baked.polygons if p.use_smooth), len(baked.polygons)))

    # clearance in world space, then weights in the final layout
    pts = [final.matrix_world @ v.co for v in baked.vertices]
    tris2 = [tuple(p.vertices) for p in baked.polygons]
    pts, nan_snapshot = finite_cleanup(pts, tris2, "evaluated snapshot")
    # POST-SIM HEM (opt-in). The first sim IS the probe: the seat is accepted or rejected by where the cloth
    # actually ends up, not only by the seated hem. If the cloth rose more than the tolerance, lower the
    # garment below the armpit by the measured rise once (ramped to zero at the armpit so the shoulder
    # seat and the pins are untouched). At most one correction; nothing iterates.
    post_sim_hem = None
    if a.post_sim_hem:
        hem_now = fit.hem_level(pts, L["centre_x"], 0.6 * L["shoulder_half_width"])
        rise = None if hem_now is None else (hem_now - hem_seated)
        post_sim_hem = {"seated_m": hem_seated, "probe_m": hem_now, "rise_m": rise,
                        "tolerance_m": a.post_sim_hem_tol, "correction_m": 0.0}
        if rise is not None and rise > a.post_sim_hem_tol:
            z0 = (refs["armpit_z"] if refs else L["left_arm"].z)
            fade = max(1e-3, a.post_sim_hem_fade)
            for i, p in enumerate(pts):
                w = 1.0 - smoothstep(z0 - fade, z0 + fade, p.z)
                if w > 0.0:
                    pts[i] = p + Vector((0.0, 0.0, -rise * w))
            corrected = fit.hem_level(pts, L["centre_x"], 0.6 * L["shoulder_half_width"])
            post_sim_hem.update({"correction_m": rise, "hem_after_m": corrected})
            log("post-sim hem probe: seated %.4f, probe %.4f, rose %+.4f m (> %.4f) -> lowered the "
                "lower garment once by %.4f (hem now %.4f, fade %.2f m at the armpit)"
                % (hem_seated, hem_now, rise, a.post_sim_hem_tol, rise, corrected, fade))
        else:
            log("post-sim hem probe: seated %.4f, probe %s, rise %s (<= %.4f) -> no correction"
                % (hem_seated, "-" if hem_now is None else "%.4f" % hem_now,
                   "-" if rise is None else "%+.4f" % rise, a.post_sim_hem_tol))
    pts, c1 = fit.clear_penetration(pts, body_bvh_rest["bvh"], 0.008)
    pts, c2 = fp.chord_clear(pts, tris2, body_bvh_rest["bvh"], 0.008, rounds=3)
    moved = [i for i, (p0, p1) in enumerate(zip([final.matrix_world @ v.co for v in baked.vertices], pts))
             if (p0 - p1).length > 1e-6]
    pts = fp.moved_smooth(pts, tris2, moved, 2, 0.20)
    pts, c3 = fit.clear_penetration(pts, body_bvh_rest["bvh"], 0.008)
    c4 = {"moved": 0, "worst": 0.0}
    c5 = None
    conform_stats = None
    if a.conform:
        # THE ARCHITECT'S STAND-OFF DEFECT. The sim leaves loose panels and long sleeve fabric standing
        # off; the adopted posed fit's own bounded conform pulls only vertices beyond `limit` toward
        # `target`, capped per vertex, with the authored hem/neck/cuff boundaries held to 10 mm.
        # It runs AFTER the clearance/smoothing so the number it prints is the number the gate sees.
        caps, cap_kinds = fp.boundary_caps(pts, tris2, L, a.conform_boundary_max,
                                          a.conform_max)
        protected = {i for i, c in caps.items() if c <= a.conform_boundary_max + 1e-9}
        before = list(pts)
        gap_before = fp.gap_percentiles(pts, body_bvh_rest["bvh"])
        hem_before = fit.hem_level(pts, L["centre_x"], 0.6 * L["shoulder_half_width"])
        pts, conform_stats = fp.conform_toward_body(
            pts, tris2, body_bvh_rest["bvh"], a.conform_limit, a.conform_target,
            a.conform_step, a.conform_max, caps, protected, a.conform_rounds)
        conform_stats["boundary_kinds"] = cap_kinds
        moved_c = [i for i, (p0, p1) in enumerate(zip(before, pts)) if (p0 - p1).length > 1e-6]
        pts = fp.moved_smooth(pts, tris2, moved_c, 1, 0.20)
        pts, c4 = fit.clear_penetration(pts, body_bvh_rest["bvh"], 0.008)
        # THE CLEARANCE ORDERING FIX. The conform is a displacement toward the body and can pull a face
        # centre back inside a facade whose three corners are still outside (the report's finding). The
        # face-centre pass therefore runs LAST, after the conform and its smoothing, so the chords the
        # gate measures are the chords the deliverable carries. Vertex clearance alone cannot see them.
        if a.clearance_last:
            pts, c5 = chord_clear_last(pts, tris2, body_bvh_rest["bvh"], 0.008, rounds=4)
            conform_stats["chord_after_conform"] = c5
            log("clearance last: face-centre pass after the conform moved %d face centres / %d vertices "
                "(worst %.4f m)" % (c5["faces_moved"], c5["vertices_moved"], c5["worst"]))
        gap_after = fp.gap_percentiles(pts, body_bvh_rest["bvh"])
        hem_after = fit.hem_level(pts, L["centre_x"], 0.6 * L["shoulder_half_width"])
        conform_stats.update({"gap_before": gap_before, "gap_after": gap_after,
                              "hem_before": hem_before, "hem_after": hem_after,
                              "smoothed": len(moved_c), "final_clear": c4})
        log("conform: %d vertices moved beyond %.0f mm toward %.0f mm (worst %.4f m), %d boundary "
            "vertices (max %.4f); gap p50/p95 %.1f/%.1f -> %.1f/%.1f mm; hem %.4f -> %.4f; "
            "final clear %d"
            % (conform_stats["moved"], a.conform_limit * 1000, a.conform_target * 1000,
               conform_stats["worst"], conform_stats["boundary_moved"],
               conform_stats["boundary_max"], (gap_before["p50"] or 0) * 1000,
               (gap_before["p95"] or 0) * 1000, (gap_after["p50"] or 0) * 1000,
               (gap_after["p95"] or 0) * 1000, hem_before, hem_after, c4["moved"]))
    pts, nan_clearance = finite_cleanup(pts, tris2, "clearance")
    for i, v in enumerate(baked.vertices):
        v.co = final.matrix_world.inverted() @ pts[i]
    baked.update()
    log("clearance: first %d (worst %.4f), face-centre %d (worst %.4f), final %d; smoothed %d"
        % (c1["moved"], c1["worst"], c2["vertices_moved"], c2["worst"], c3["moved"], len(moved)))

    per_vertex, unmatched = fit.transfer_weights(pts, body_bvh_rest, 4)
    per_vertex = fit.smooth_weights_spatial(per_vertex, pts, 2, 4, radius=0.02)
    # A zero-weight vertex collapses toward UMA's root (the feet) in Unity; fill any from its nearest
    # weighted edge neighbours exactly as the adopted posed fit does, then report the sum range.
    per_vertex, fill_stats = fp.flood_fill_weights(pts, tris2, per_vertex,
                                                   floor=fp.WEIGHT_EPS, max_influences=4)
    wsums = sorted(sum(b.values()) for b in per_vertex)
    bnames = {vg.index: vg.name for vg in body.vertex_groups}
    created = {}
    for i, blend in enumerate(per_vertex):
        for gi, w in blend.items():
            name = bnames.get(gi)
            if not name:
                continue
            vg = created.get(name) or final.vertex_groups.new(name=name)
            created[name] = vg
            vg.add([i], w, "REPLACE")
    bone_names = {b.name for b in rig.data.bones}
    unresolved = sorted(n for n in created if n not in bone_names)
    unweighted = sum(1 for b in per_vertex if not b)
    stats = {"source": src.name, "vertices": len(baked.vertices), "unweighted": unweighted,
             "groups": len(created), "unresolved": len(unresolved), "rig": rig.name,
             "max_influences": 4,
             "weight_sum_min": wsums[0] if wsums else None,
             "weight_sum_max": wsums[-1] if wsums else None,
             "flood_filled": fill_stats["filled"], "flood_unreachable": fill_stats["unreachable"]}
    log("weights: %d unmatched, %d unweighted, %d groups, %d unresolved; flood-filled %d (floor %.0e), "
        "sum min %.6f max %.6f"
        % (unmatched, unweighted, len(created), len(unresolved), fill_stats["filled"], fp.WEIGHT_EPS,
           wsums[0] if wsums else -1, wsums[-1] if wsums else -1))
    flipped, nfaces = fit.fix_winding(final)
    centroid = sum(body_pts_rest, Vector()) / max(1, len(body_pts_rest))
    facing = fit.orient_islands_outward(final, centroid, log)
    log("winding: %d/%d flipped; islands %s" % (flipped, nfaces, facing))

    # 6. measure + verify + gate ---------------------------------------------------------------------
    measures = measure(sim_rig, body, final, body_bvh_rest["bvh"], L, arm_sets,
                       arm_len, cuffs, refs=refs, t_elbow=t_elbow, sleeveless=a.sleeveless)
    measures["start_arm_in_sleeve"] = enc
    measures["start_forearm"] = fore_start
    measures["sim_seconds"] = elapsed
    measures["samples"] = samples
    waist_target = L["lower_back"].z - 0.03
    hem_final = measures.get("front_hem_z_m")
    hem_above = (hem_final - waist_target) if hem_final is not None else None
    log("hem vs waistband: final %s, waist target %.4f, %s"
        % ("%.4f" % hem_final if hem_final is not None else "-", waist_target,
           "n/a" if hem_above is None else "%+.4f m" % hem_above))
    fg_final = measures.get("front_gap_chest") or {}
    log("front opening at chest height: placement %s -> sim %s -> final %s m"
        % ("-" if not fg_place or fg_place.get("gap_x_m") is None else "%.4f" % fg_place["gap_x_m"],
           "-" if not fg_sim or fg_sim.get("gap_x_m") is None else "%.4f" % fg_sim["gap_x_m"],
           "-" if fg_final.get("gap_x_m") is None else "%.4f" % fg_final["gap_x_m"]))
    if hem_above is not None and hem_above > 0.03:
        log("  WARNING: correctly scaled shirt is %.1f cm above the waistband - reported, not stretched"
            % (100.0 * hem_above))
    groups = [(race["tag"], rig, body, [(final, stats)])]
    checks = fit.verify(groups, {body.name: body_bvh_rest})
    passed = sum(1 for v in checks.values() if v)
    failed = sorted(k for k, v in checks.items() if not v)
    report_text = "\n".join(["sources : %s" % src.name,
                             "  %d / %d checks passed" % (passed, len(checks)),
                             "DONE_EQUIP verdict=%s" % ("PASS" if not failed else "FAIL")])
    gate_ok, gate_detail = False, "gates.py not importable"
    try:
        sys.path.insert(0, os.path.join(REPO, "scripts", "complete-asset"))
        import gates
        gate_ok, gate_detail = gates.gate_fit(report_text, [src.name], [race["tag"]])
    except Exception as exc:
        gate_detail = "gate_fit error: %s" % exc
    log("verify: %d/%d checks; failed %s" % (passed, len(checks), failed))
    log("gates.gate_fit: %s - %s" % ("PASS" if gate_ok else "FAIL", gate_detail))

    result = {
        "item": item, "race": a.race, "preset": a.preset, "variant": a.variant,
        "blend_input": bpy.data.filepath,
        "settings": {"transition": a.transition, "hold": a.hold, "quality": a.quality,
                     "mass": a.mass, "tension": a.tension, "compression": a.compression,
                     "bending": a.bending, "shear": a.shear, "shrink_min": a.shrink,
                     "collision_outer_m": a.collision_outer, "self_collision": bool(a.self_collision),
                     "self_distance_m": a.self_distance, "friction": a.friction,
                     "seat_mode": a.seat_mode, "seat_gain": a.seat_gain, "seat_cut_m": a.seat_cut,
                     "seat_iters": a.seat_iters, "seat_blend_m": a.seat_blend,
                     "seat_clearance_m": a.seat_clearance, "hem_target_m": a.hem_target,
                     "pre_clear_m": a.pre_clear, "detail_pinned": len(tiny),
                     "shredded_panels_pinned": len(pinned_panels),
                     "pin_vertices": len(pin_ids), "pin_top_z": top,
                     "placement": a.placement, "back_ease_m": a.back_ease,
                     "yoke_clearance_m": a.yoke_clearance, "pin_distance_m": a.pin_distance,
                     "front_pin": a.front_pin, "front_pin_stiffness": a.front_pin_stiffness,
                     "front_pin_lower_m": a.front_pin_lower, "front_pin_width_m": a.front_pin_width,
                     "soft_front_vertices": len(soft_front), "pre_settle": a.pre_settle,
                     "start_blend": a.start_blend, "cuff_target": a.cuff_target,
                     "no_cuff_shorten": bool(a.no_cuff_shorten),
                     "sleeve_stretch": a.sleeve_stretch,
                     "conform": bool(a.conform), "conform_limit_m": a.conform_limit,
                     "conform_target_m": a.conform_target, "conform_max_m": a.conform_max,
                     "clearance_last": bool(a.clearance_last), "post_sim_hem": bool(a.post_sim_hem),
                     "post_sim_hem_tol_m": a.post_sim_hem_tol,
                     "pre_clear_smooth": a.pre_clear_smooth},
        "placement": {"scale": scale, "offset": list(off), "hem_seated_m": hem_seated, "dz": dz,
                      "hem_m": hem, "seat_gain": a.seat_gain, "depth_fit": bool(a.depth_fit),
                      "yscale": depth["yscale"], "body_depth_m": depth["body_depth_m"],
                      "source_depth_m": depth["source_depth_m"], "refs": refs,
                      "scale_basis": basis_chosen, "scale_bases": bases, "v3_seat": a.v3_seat,
                      "waist_target_m": L["lower_back"].z - 0.03,
                      "v2_yoke_clearances_m": seat_v2[:20]},
        "body": {"arm_angle_deg": L["arm_angle_deg"],
                 "shoulder_half_width_m": L["shoulder_half_width"],
                 "shoulder_top_z_m": L["shoulder_top_z"],
                 "waist_target_m": waist_target,
                 "arm_len_m": (L["left_hand"] - L["left_arm"]).length},
        "hem_vs_waist": {"final_m": hem_final, "waist_target_m": waist_target,
                         "above_m": hem_above,
                         "within_3cm_above": (hem_above is not None and hem_above <= 0.03)},
        "front_opening": {"placement_m": (fg_place or {}).get("gap_x_m"),
                          "after_sim_m": (fg_sim or {}).get("gap_x_m"),
                          "final_m": fg_final.get("gap_x_m"), "z_m": refs["armpit_z"] if refs else None},
        "start_arm_in_sleeve": enc, "measures": measures,
        "clearance": {"vertex": c1, "face": c2, "final": c3, "smoothed": len(moved),
                      "non_finite_snapshot": nan_snapshot, "non_finite_clearance": nan_clearance,
                      "unmatched_weights": unmatched, "unweighted": unweighted,
                      "flood_filled": fill_stats["filled"],
                      "weight_sum_min": wsums[0] if wsums else None,
                      "weight_sum_max": wsums[-1] if wsums else None,
                      "conform": conform_stats, "post_sim_hem": post_sim_hem,
                      "chord_after_conform": c5},
        "winding": {"faces_flipped": flipped, "faces": nfaces, "islands": facing},
        "checks": {k: bool(v) for k, v in checks.items()}, "checks_passed": passed,
        "checks_total": len(checks), "checks_failed": failed,
        "gate_fit": {"ok": bool(gate_ok), "detail": gate_detail}, "stats": stats,
    }
    os.makedirs(os.path.dirname(report_path), exist_ok=True)
    with open(report_path, "w", encoding="utf-8") as fh:
        json.dump(result, fh, indent=1)
    # keep the deliverable clean: the sim rig/body and cloth proxy are not part of the item
    for ob in (cloth, sim_body, sim_rig):
        data = ob.data
        bpy.data.objects.remove(ob, do_unlink=True)
        if data is not None and data.users == 0 and data is not body.data and data is not rig.data:
            if isinstance(data, bpy.types.Mesh):
                bpy.data.meshes.remove(data)
            elif isinstance(data, bpy.types.Armature):
                bpy.data.armatures.remove(data)
    # Final additive step: a second even-density tiling UV set; UV0 is untouched and stays active.
    from tiling_uv import add_tiling_uv
    add_tiling_uv(final)
    # SLEEVE ZIP, opt-in, on the FINISHED object and AFTER the fit's own measure/verify/report so the
    # recorded fit checks stay the numbers build 399 recorded. The object it rewrites is the same
    # object the prototype read: `final` with the drape's positions and weights, evaluated at rest.
    if zip_opts:
        sleeve_zip.sleeve_zip_run(final, item, race["tag"], zip_rings, scale, depth["yscale"],
                                  zip_opts, body=body, rig=rig, log=log)
    bpy.context.view_layer.update()
    bpy.context.preferences.filepaths.save_version = 0
    bpy.ops.wm.save_as_mainfile(filepath=out_blend)
    log("SAVED %s (%.1f MB)" % (out_blend, os.path.getsize(out_blend) / 1024 / 1024))
    log("DONE_DRAPE variant=%s verdict=%s" % (a.variant, "PASS" if gate_ok else "FAIL"))


if __name__ == "__main__":
    main()
