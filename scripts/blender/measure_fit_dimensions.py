"""MEASURE BOTH SIDES OF A FIT: the garment's own dimensions and the body's, side by side.

WHY THIS EXISTS.  Every fault in the sleeve fit so far came from a HEURISTIC rather than a measurement: the
walk stops when a ring's radius passes 2.8x an arm radius, the destination path is rebuilt from ring
centroids, and the weight is a smoothstep whose width was tuned by eye against the tear.  Those are proxies.
The real question is concrete - how long is this arm, how wide is this neck, how big is the opening the
sleeve has to go over - and it has a number for an answer.

This prints the numbers, for the garment and for the body it is being fitted to, in the same frame:

  1. BODY LANDMARKS      the bones the match will be anchored on, in world space.
  2. ARM SECTIONS        the body's own circumference along each arm, at 0/25/50/75/100% of the bone chain,
                         measured with the same `arm_section` the fit uses - so these are the numbers the
                         `wrap` target is trying to approximate.
  3. GARMENT LOOPS       every boundary loop with its perimeter, in-plane ellipse axes and plane normal.  A
                         cuff, a collar and a hem are all "a loop"; the perimeter is what identifies which.
  4. CROSS-SECTIONS      garment against the body's torso at the same heights, using the convex-hull
                         perimeter so a garment loop and a torso slice can be compared directly.
  5. A MATCH TABLE       each garment loop against the body feature whose dimensions it is closest to, with
                         the implied scale.  This is the "which piece is which" question answered numerically
                         instead of by a walk.

Read-only; writes a text report.  Usage:

  blender --background <assembled.blend> --python measure_fit_dimensions.py -- \
      --garment "Swat Armour" --body UMA_Human_Male --armature Hips --report <path>.txt
"""

import argparse
import math
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import bpy  # noqa: E402
from mathutils import Vector  # noqa: E402
from mathutils.bvhtree import BVHTree  # noqa: E402

import sleeve_landmark as SL  # noqa: E402

LANDMARK_BONES = ["Hips", "Spine", "Spine1", "Spine2", "Chest", "Neck", "Head",
                  "LeftShoulder", "LeftArm", "LeftForeArm", "LeftHand",
                  "RightShoulder", "RightArm", "RightForeArm", "RightHand"]
# Names used by the rest of the pipeline, so the report speaks the same language the fit does. A bone the fit
# has no name for keeps its own name, because a wrong alias quotes a height for a bone that was not measured:
# `Spine` is NOT the fit's `lower_back` (that is the `LowerBack` bone, which sits below it - 1.0732 m against
# this bone's 1.2657 m on the male rig), and `Hips` has no `hips` landmark to point at, while the fallback
# already prints it as `hips`.
ALIASES = {"LeftArm": "left_arm", "RightArm": "right_arm",
           "LeftForeArm": "left_elbow", "RightForeArm": "right_elbow",
           "LeftHand": "left_hand", "RightHand": "right_hand",
           "Neck": "neck"}


def parse_args():
    argv = sys.argv
    argv = argv[argv.index("--") + 1:] if "--" in argv else []
    ap = argparse.ArgumentParser()
    ap.add_argument("--garment", required=True)
    ap.add_argument("--body", default="UMA_Human_Male")
    ap.add_argument("--armature", default="Hips")
    ap.add_argument("--report", default="clothes-fit/sleeve-probe/dimensions.txt")
    ap.add_argument("--levels", type=int, default=9, help="cross-sections between the garment's own z range")
    ap.add_argument("--section-rays", type=int, default=48)
    return ap.parse_args(argv)


def world_points(obj):
    matrix = obj.matrix_world
    return [matrix @ v.co for v in obj.data.vertices]


def hull_perimeter(points2d):
    """Convex hull perimeter of a 2-D point set, by monotone chain. Used so a garment LOOP and a body SLICE
    can be compared like for like - both are 'how much rim is there at this height'."""
    pts = sorted(set((round(p[0], 7), round(p[1], 7)) for p in points2d))
    if len(pts) < 3:
        return 0.0

    def cross(o, a, b):
        return (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0])

    lower = []
    for p in pts:
        while len(lower) >= 2 and cross(lower[-2], lower[-1], p) <= 0:
            lower.pop()
        lower.append(p)
    upper = []
    for p in reversed(pts):
        while len(upper) >= 2 and cross(upper[-2], upper[-1], p) <= 0:
            upper.pop()
        upper.append(p)
    hull = lower[:-1] + upper[:-1]
    total = 0.0
    for i in range(len(hull)):
        a, b = hull[i], hull[(i + 1) % len(hull)]
        total += math.hypot(b[0] - a[0], b[1] - a[1])
    return total


def loop_plane_fit(points, loop):
    """Centroid, normal and in-plane axes of a boundary loop, from its own covariance.

    For n points spread evenly round a circle of radius r the per-axis variance is r^2/2, so sqrt(2*v) recovers
    the radius from each principal axis - which is how the ellipse axes below are estimated.
    """
    centre = sum((points[i] for i in loop), Vector()) / len(loop)
    cov = [[0.0] * 3 for _ in range(3)]
    for i in loop:
        d = points[i] - centre
        for a in range(3):
            for b in range(3):
                cov[a][b] += d[a] * d[b] / len(loop)
    # the normal is the eigenvector of the SMALLEST eigenvalue; recovered by power-iterating the inverse
    # instead of importing a linear-algebra dependency for three numbers
    # (Blender's mathutils has no eigensolver, and this is only ever a 3x3 symmetric matrix)
    axes, normal = _eigen3(cov)
    semi = [math.sqrt(max(0.0, 2.0 * value)) for value in axes]
    perimeter = 0.0
    for i in range(len(loop)):
        a, b = loop[i], loop[(i + 1) % len(loop)]
        perimeter += (points[a] - points[b]).length
    return centre, normal, semi, perimeter


def _eigen3(cov):
    """Eigen-decomposition of a symmetric 3x3 by cyclic Jacobi rotations."""
    a = [row[:] for row in cov]
    v = [[1.0 if i == j else 0.0 for j in range(3)] for i in range(3)]
    for _sweep in range(16):
        off = sum(a[i][j] * a[i][j] for i in range(3) for j in range(3) if i != j)
        if off < 1e-18:
            break
        for p in range(2):
            for q in range(p + 1, 3):
                if abs(a[p][q]) < 1e-18:
                    continue
                theta = (a[q][q] - a[p][p]) / (2.0 * a[p][q])
                t = (1.0 if theta >= 0 else -1.0) / (abs(theta) + math.sqrt(theta * theta + 1.0))
                c = 1.0 / math.sqrt(t * t + 1.0)
                s = t * c
                for k in range(3):
                    akp, akq = a[k][p], a[k][q]
                    a[k][p], a[k][q] = c * akp - s * akq, s * akp + c * akq
                for k in range(3):
                    apk, aqk = a[p][k], a[q][k]
                    a[p][k], a[q][k] = c * apk - s * aqk, s * apk + c * aqk
                for k in range(3):
                    vkp, vkq = v[k][p], v[k][q]
                    v[k][p], v[k][q] = c * vkp - s * vkq, s * vkp + c * vkq
    order = sorted(range(3), key=lambda i: a[i][i])
    axes = [a[i][i] for i in order]
    normal = Vector((v[0][order[0]], v[1][order[0]], v[2][order[0]])).normalized()
    return axes, normal


def slice_stats(points, level, half, limit_x=None, centre_x=0.0):
    """Hull perimeter, extent and count of the points within a z band, optionally restricted in |x - centre_x|."""
    members = []
    for p in points:
        if abs(p.z - level) > half:
            continue
        if limit_x is not None and abs(p.x - centre_x) > limit_x:
            continue
        members.append(p)
    if len(members) < 3:
        return None
    centre = sum(members, Vector()) / len(members)
    perimeter = hull_perimeter([(p.x - centre.x, p.y - centre.y) for p in members])
    return {"n": len(members), "perimeter": perimeter,
            "w": max(p.x for p in members) - min(p.x for p in members),
            "d": max(p.y for p in members) - min(p.y for p in members),
            "centre": centre}


def main():
    args = parse_args()
    lines = []
    say = lines.append
    garment = bpy.data.objects.get(args.garment)
    body = bpy.data.objects.get(args.body)
    armature = bpy.data.objects.get(args.armature)
    if garment is None or body is None or armature is None:
        raise SystemExit("need --garment %r, --body %r and --armature %r; this file has %s"
                         % (args.garment, args.body, args.armature,
                            ", ".join(sorted(o.name for o in bpy.data.objects if o.type in {"MESH", "ARMATURE"}))))
    g_points = world_points(garment)
    b_points = world_points(body)
    g_faces = [list(p.vertices) for p in garment.data.polygons]
    say("garment %s: %d verts, %d faces" % (garment.name, len(g_points), len(g_faces)))
    say("body    %s: %d verts" % (body.name, len(b_points)))
    say("")

    # ---- 1. landmarks -------------------------------------------------------------------------------
    say("1. BODY LANDMARKS (world space, rest pose)")
    bones = {}
    for name in LANDMARK_BONES:
        bone = armature.data.bones.get(name)
        if bone is None:
            continue
        head = armature.matrix_world @ bone.head_local
        tail = armature.matrix_world @ bone.tail_local
        bones[name] = (head, tail)
        label = ALIASES.get(name, name.lower())
        say("   %-14s %-12s head (%7.4f, %7.4f, %7.4f)  tail (%7.4f, %7.4f, %7.4f)  len %.4f m"
            % (label, name, head.x, head.y, head.z, tail.x, tail.y, tail.z, (tail - head).length))
    say("")

    # ---- 2. the body's own arm sections ---------------------------------------------------------------
    say("2. BODY ARM SECTIONS - what `wrap` is trying to measure (mean / min / max of %d rays)"
        % args.section_rays)
    depsgraph = bpy.context.evaluated_depsgraph_get()
    evaluated = body.evaluated_get(depsgraph)
    mesh = evaluated.to_mesh()
    matrix = body.matrix_world
    ev_verts = [matrix @ v.co for v in mesh.vertices]
    ev_polys = [tuple(p.vertices) for p in mesh.polygons]
    evaluated.to_mesh_clear()
    bvh = BVHTree.FromPolygons(ev_verts, ev_polys, all_triangles=False)
    for side in ("Left", "Right"):
        start = bones.get(side + "Arm")
        elbow = bones.get(side + "ForeArm")
        wrist = bones.get(side + "Hand")
        if not (start and elbow and wrist):
            continue
        chain = [start[0], elbow[0], wrist[0]]
        total = (chain[1] - chain[0]).length + (chain[2] - chain[1]).length
        say("   %s arm: shoulder->elbow %.4f m, elbow->wrist %.4f m, total %.4f m"
            % (side.lower(), (chain[1] - chain[0]).length, (chain[2] - chain[1]).length, total))
        for step in range(5):
            f = step / 4.0
            if f <= 0.5:
                origin = chain[0].lerp(chain[1], f / 0.5 if 0.5 else 0.0)
                axis = (chain[1] - chain[0]).normalized()
            else:
                origin = chain[1].lerp(chain[2], (f - 0.5) / 0.5)
                axis = (chain[2] - chain[1]).normalized()
            mean, high, info = SL.arm_section(bvh, origin, axis, rays=args.section_rays, detail=True)
            if mean is None:
                say("     %3.0f%% at %.3f m along the arm: no surface hit" % (100 * f, f * total))
                continue
            say("     %3.0f%% at %.3f m along the arm: circumference %.4f m (mean r %.4f, min %.4f, "
                "max %.4f, %d/%d rays)"
                % (100 * f, f * total, 2.0 * math.pi * mean, mean,
                   info["min"], info["max"], info["hits"], info["rays"]))
    say("")

    # ---- 3. garment boundary loops -------------------------------------------------------------------
    adjacency, edge_use = SL.graph(g_faces, len(g_points))
    loops = SL.boundary_loops(edge_use)
    say("3. GARMENT BOUNDARY LOOPS - every opening the piece has, %d found" % len(loops))
    say("   #  verts  perimeter  centre (x, y, z)              mean r  ellipse a x b   normal")
    measured = []
    for index, loop in enumerate(loops):
        centre, normal, semi, perimeter = loop_plane_fit(g_points, loop)
        mean_r = sum((g_points[i] - centre).length for i in loop) / len(loop)
        measured.append((index, loop, centre, normal, semi, perimeter, mean_r))
        say("   %-2d %5d  %9.4f  (%7.4f, %7.4f, %7.4f)  %6.4f  %6.4f x %6.4f  (%+.2f, %+.2f, %+.2f)"
            % (index, len(loop), perimeter, centre.x, centre.y, centre.z, mean_r,
               semi[1], semi[2] if len(semi) > 2 else semi[0], normal.x, normal.y, normal.z))
    # a loop of 3 or 4 vertices is a mesh tear, not an opening
    real = [row for row in measured if len(row[1]) >= 8]
    say("   %d of them have >= 8 vertices and are treated as real openings" % len(real))
    say("")

    # ---- 4. cross sections, garment against body ------------------------------------------------------
    g_low = min(p.z for p in g_points)
    g_high = max(p.z for p in g_points)
    half = (g_high - g_low) / max(1, args.levels * 4)
    # THE BODY SLICE IS A TORSO SLICE, not the whole silhouette. At every level between the shoulders and
    # the wrists a slice of the whole body also cuts both arms, so the hull is torso-plus-arms and a
    # sleeveless garment is compared against a body measured across its arms - undersized for a reason that
    # is not the garment. The window is the fit's own (0.85 x the shoulder half-width, what its chest band
    # uses), taken about the shoulder line so a body standing off the origin is filtered on its own axis.
    shoulders = (bones.get("LeftArm"), bones.get("RightArm"))
    torso_x, torso_half = 0.0, None
    if all(shoulders):
        torso_x = (shoulders[0][0].x + shoulders[1][0].x) / 2.0
        torso_half = abs(shoulders[0][0].x - shoulders[1][0].x) / 2.0 * 0.85
    say("4. CROSS-SECTIONS at %d levels across the garment's own height %.3f..%.3f m (band +/- %.4f m)"
        % (args.levels, g_low, g_high, half))
    if torso_half is None:
        say("   body slice: WHOLE BODY - LeftArm/RightArm missing, so both arms are in its hull")
    else:
        say("   body slice: torso only, |x - %.4f| <= %.4f m (0.85 x shoulder half-width)"
            % (torso_x, torso_half))
    say("   level   z        garment: n   w       d       hull     body torso: n   w       d       hull    "
        "  g/b hull")
    for step in range(args.levels):
        level = g_low + (g_high - g_low) * (step + 0.5) / args.levels
        g = slice_stats(g_points, level, half)
        b = slice_stats(b_points, level, half, limit_x=torso_half, centre_x=torso_x)
        if g is None or b is None:
            continue
        ratio = (g["perimeter"] / b["perimeter"]) if b["perimeter"] > 1e-6 else float("nan")
        say("   %5.2f  %7.4f  %9d %7.4f %7.4f %8.4f   %11d %7.4f %7.4f %8.4f   x%.2f"
            % ((step + 0.5) / args.levels, level, g["n"], g["w"], g["d"], g["perimeter"],
               b["n"], b["w"], b["d"], b["perimeter"], ratio))
    say("")

    # ---- 5. the match --------------------------------------------------------------------------------
    # MATCHED IN SPACE FIRST, then compared by perimeter. Matching on perimeter alone is meaningless: it
    # paired a waist loop with the head in the first version of this table, because the perimeter is a
    # scalar and every body feature has one. Where the loop SITS says which feature it belongs to; the
    # ratio then says whether the piece is the right size for it.
    say("5. MATCH - each real garment opening against the nearest body feature IN SPACE, then compared")
    body_features = []
    for side in ("Left", "Right"):
        start = bones.get(side + "Arm")
        elbow = bones.get(side + "ForeArm")
        wrist = bones.get(side + "Hand")
        if not (start and elbow and wrist):
            continue
        chain = [start[0], elbow[0], wrist[0]]
        for step in range(5):
            f = step / 4.0
            if f <= 0.5:
                origin = chain[0].lerp(chain[1], f / 0.5)
                axis = (chain[1] - chain[0]).normalized()
            else:
                origin = chain[1].lerp(chain[2], (f - 0.5) / 0.5)
                axis = (chain[2] - chain[1]).normalized()
            mean, _high, info = SL.arm_section(bvh, origin, axis, rays=args.section_rays, detail=True)
            if mean is None or info["hits"] < info["rays"]:
                continue
            body_features.append(("%s arm %3.0f%%" % (side.lower(), 100 * f), 2.0 * math.pi * mean, origin))
    neck_bone = bones.get("Neck")
    if neck_bone:
        axis = (neck_bone[1] - neck_bone[0]).normalized()
        mean, _high, info = SL.arm_section(bvh, neck_bone[0], axis, rays=args.section_rays, detail=True)
        if mean is not None:
            body_features.append(("neck", 2.0 * math.pi * mean, neck_bone[0]))
    for step in range(args.levels):
        level = g_low + (g_high - g_low) * (step + 0.5) / args.levels
        b = slice_stats(b_points, level, half, limit_x=torso_half, centre_x=torso_x)
        if b is None:
            continue
        body_features.append(("torso at z=%.3f" % level, b["perimeter"], b["centre"]))
    say("   %-4s %8s %8s  %-22s %10s %8s  %s"
        % ("loop", "perim", "z", "nearest body feature", "its perim", "ratio", "distance from the loop"))
    for index, loop, centre, _normal, _semi, perimeter, _mean_r in real:
        best = min(body_features, key=lambda row: (row[2] - centre).length)
        distance = (best[2] - centre).length
        ratio = (perimeter / best[1]) if best[1] > 1e-6 else float("nan")
        say("   %-4d %8.4f %8.4f  %-22s %10.4f %7.2fx  %.4f m"
            % (index, perimeter, centre.z, best[0], best[1], ratio, distance))

    text = "\n".join(lines)
    print(text)
    out = os.path.abspath(args.report)
    os.makedirs(os.path.dirname(out), exist_ok=True)
    with open(out, "w", encoding="utf-8") as handle:
        handle.write(text + "\n")
    print("\nREPORT %s" % out)


main()
