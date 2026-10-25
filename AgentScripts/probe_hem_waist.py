"""WHY THE SWAT PANTS READ AS "BENEATH THE SKIN" AND "NOT IN LINE WITH THE SHIRT HEM".

Two separate claims, so two separate numbers:

  BENEATH SKIN  - for every trouser vertex, the SIGNED distance to the body surface, computed from the
                  nearest body FACE's normal (not the nearest vertex, and not a direction to the body
                  centre). Negative = the vertex is inside the body, i.e. the skin is in front of the
                  cloth. A vertex-inside count that is zero while the render shows skin means the
                  measurement is talking about a different pose or a different body than the render.

  HEM LINE      - the shirt's lowest vertex, the trouser's highest vertex, and their Z interval.
                  Overlap > 0 means the shirt covers the waistband; a gap means bare skin between them,
                  which is what "not in line with the shirt hem" looks like.

Rest pose and evaluated (posed) pose are BOTH measured, because a garment can pass in one and fail in
the other and the render shows the evaluated one.

    blender --background <fitted.blend> --python AgentScripts\\probe_hem_waist.py -- \
        --body UMA_Human_Male --shirt "Swat Armour_M" --pants "Swat Pants_M"
"""
import sys

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree


def argv():
    args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    out = {"body": "UMA_Human_Male", "shirt": "Swat Armour_M", "pants": "Swat Pants_M"}
    key = None
    for token in args:
        if token.startswith("--"):
            key = token[2:]
            continue
        if key:
            out[key] = token
        key = None
    return out


def world_object(name):
    obj = bpy.data.objects.get(name)
    if obj is None:
        raise SystemExit("missing object %r" % name)
    return obj


def mesh_world(obj, evaluated=False):
    """(points, polygons) in world space, from the evaluated depsgraph when asked."""
    if evaluated:
        depsgraph = bpy.context.evaluated_depsgraph_get()
        obj = obj.evaluated_get(depsgraph)
    data = obj.data
    matrix = obj.matrix_world
    points = [matrix @ v.co for v in data.vertices]
    polys = [tuple(p.vertices) for p in data.polygons]
    return points, polys


def body_tree(points, polys):
    return BVHTree.FromPolygons(points, polys, all_triangles=False, epsilon=0.0)


def signed_to_body(points, tree):
    """Signed distance per point: + outside, - inside, using the hit face's own normal."""
    out = []
    for point in points:
        location, normal, _index, distance = tree.find_nearest(point, 1.0)
        if location is None:
            out.append(None)
            continue
        sign = 1.0 if normal.dot(point - location) >= 0.0 else -1.0
        out.append(sign * distance)
    return out


def describe(label, values):
    real = sorted(v for v in values if v is not None)
    if not real:
        print("  %-26s no samples" % label)
        return
    inside = sum(1 for v in real if v < 0.0)
    at = lambda p: real[min(len(real) - 1, int(len(real) * p))]
    print("  %-26s n=%4d  inside=%5.1f%%  median=%+7.1f mm  p05=%+7.1f  p95=%+7.1f  "
          "worst=%+7.1f  max=%+7.1f"
          % (label, len(real), 100.0 * inside / len(real), at(0.5) * 1000.0, at(0.05) * 1000.0,
             at(0.95) * 1000.0, real[0] * 1000.0, real[-1] * 1000.0))


def z_stats(label, points):
    zs = sorted(p.z for p in points)
    print("  %-26s min=%.4f  p05=%.4f  median=%.4f  p95=%.4f  max=%.4f"
          % (label, zs[0], zs[int(len(zs) * 0.05)], zs[int(len(zs) * 0.5)],
             zs[int(len(zs) * 0.95)], zs[-1]))


def band_radius(points, z0, z1, label):
    band = [p for p in points if z0 <= p.z <= z1]
    if not band:
        print("  %-26s EMPTY in z %.3f..%.3f" % (label, z0, z1))
        return
    centre = sum(band, Vector((0.0, 0.0, 0.0))) / float(len(band))
    radii = sorted((Vector((p.x - centre.x, p.y - centre.y, 0.0))).length for p in band)
    print("  %-26s n=%3d  centre=(%.4f, %.4f)  radius p05=%.4f  median=%.4f  p95=%.4f"
          % (label, len(band), centre.x, centre.y, radii[int(len(radii) * 0.05)],
             radii[int(len(radii) * 0.5)], radii[int(len(radii) * 0.95)]))


def azimuth_table(shirt_points, pants_points, centre, bins=12):
    """Hem Z and waist Z per compass sector - the test for 'in line' rather than 'overlapping somewhere'."""
    print("  %-9s %9s %9s %9s %6s" % ("sector", "hem z", "waist z", "gap m", "skin?"))
    import math
    worst = None
    for b in range(bins):
        lo = -math.pi + 2.0 * math.pi * b / bins
        hi = -math.pi + 2.0 * math.pi * (b + 1) / bins
        label = "%.0f-%.0f" % (math.degrees(lo), math.degrees(hi))

        def pick(points, want_high):
            vals = []
            for p in points:
                if abs(p.x - centre.x) > 0.32:      # exclude sleeves / cuffs
                    continue
                a = math.atan2(p.y - centre.y, p.x - centre.x)
                if lo <= a < hi:
                    vals.append(p.z)
            if not vals:
                return None
            return max(vals) if want_high else min(vals)

        hem = pick(shirt_points, False)
        waist = pick(pants_points, True)
        if hem is None or waist is None:
            print("  %-9s %9s %9s %9s" % (label, "-", "-", "-"))
            continue
        gap = hem - waist
        if worst is None or gap > worst[0]:
            worst = (gap, label)
        print("  %-9s %9.4f %9.4f %+9.4f %6s" % (label, hem, waist, gap, "SKIN" if gap > 0 else ""))
    if worst:
        print("  worst sector %s: hem is %+.1f mm above the trouser waist" % (worst[1], worst[0] * 1000.0))


def main():
    opt = argv()
    body_obj = world_object(opt["body"])
    pants_obj = world_object(opt["pants"])
    shirt_obj = bpy.data.objects.get(opt["shirt"])
    if shirt_obj is None:
        print("NOTE: no shirt object %r in this file - hem line not measurable here" % opt["shirt"])

    print("=" * 100)
    print("BODY  %s  verts=%d  matrix=%s" % (body_obj.name, len(body_obj.data.vertices),
                                             ["%.4f" % v for row in body_obj.matrix_world for v in row]))
    if shirt_obj is None:
        print("SHIRT <absent>")
    else:
        print("SHIRT %s  verts=%d  parent=%s  modifiers=%s"
              % (shirt_obj.name, len(shirt_obj.data.vertices),
                 shirt_obj.parent.name if shirt_obj.parent else None,
                 [m.type for m in shirt_obj.modifiers]))
    print("PANTS %s  verts=%d  parent=%s  modifiers=%s"
          % (pants_obj.name, len(pants_obj.data.vertices), pants_obj.parent.name if pants_obj.parent else None,
             [m.type for m in pants_obj.modifiers]))

    for evaluated in (False, True):
        tag = "EVALUATED (posed)" if evaluated else "REST"
        print("-" * 100)
        print("POSE: %s" % tag)
        body_points, body_polys = mesh_world(body_obj, evaluated)
        pants_points, pants_polys = mesh_world(pants_obj, evaluated)
        tree = body_tree(body_points, body_polys)

        if shirt_obj is not None:
            shirt_points, _ = mesh_world(shirt_obj, evaluated)
            z_stats("shirt z", shirt_points)
            shirt_low = min(p.z for p in shirt_points)
            band_radius(shirt_points, shirt_low, shirt_low + 0.02, "shirt hem ring")
            band_radius(body_points, shirt_low - 0.01, shirt_low + 0.01, "body @ shirt hem")
        else:
            shirt_low = None
        z_stats("pants z", pants_points)
        trouser = max(p.z for p in pants_points)
        if shirt_low is not None:
            print("  %-26s shirt_hem=%.4f  pants_top=%.4f  overlap(gap if <0)=%+.4f m"
                  % ("HEM/Waist", shirt_low, trouser, shirt_low - trouser))
            waist_band = [p for p in pants_points if trouser - 0.05 <= p.z <= trouser] or pants_points
            azimuth_table(shirt_points, pants_points, sum(waist_band, Vector()) / float(len(waist_band)))
        band_radius(pants_points, trouser - 0.02, trouser, "pants waist ring")
        band_radius(body_points, trouser - 0.01, trouser + 0.01, "body @ pants waist")

        describe("pants vs body", signed_to_body(pants_points, tree))
        hip = [d for p, d in zip(pants_points, signed_to_body(pants_points, tree))
               if 0.90 <= p.z <= 1.12 and d is not None]
        describe("pants hip band 0.90-1.12", hip)

        # Face centres matter more than vertices: the skin shows through a FACE, and a face whose three
        # vertices are outside can still be sunk in its middle.
        centres = []
        for poly in pants_polys:
            centre = sum((pants_points[i] for i in poly), Vector((0.0, 0.0, 0.0))) / float(len(poly))
            if 0.90 <= centre.z <= 1.12:
                centres.append(centre)
        describe("pants hip face centres", signed_to_body(centres, tree))

    print("=" * 100)


main()
