"""Cuff-ring census: how round is each sleeve opening, and how big is the arm it has to clear?

For each body, the shirt's four boundary loops are sorted by height (collar, two cuffs, hem). For each cuff
this prints the ring's radius about the arm axis (mean / min / max, and the spread that IS the collapse), the
ring's depth along the axis, and the ARM's own cross-section radius at that point so a target can be derived
from the body instead of from the ring itself.

Read-only.

  blender --background <file.blend> --python AgentScripts/probe_cuff_rings.py -- \
      --shirt White_Shirt_F --body UMA_Human_Female
"""

import argparse
import sys

import bpy
from mathutils import Vector

sys.path.insert(0, r"A:\Zombera\scripts\blender")
import EquipClothesOnUmaBody as eq                     # noqa: E402

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--shirt", default="White_Shirt_F")
p.add_argument("--body", default="UMA_Human_Female")
p.add_argument("--arm-clear", type=float, default=0.010)
opts = p.parse_args(args)


def world_points(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    out = [mw @ v.co for v in me.vertices]
    polys = [tuple(ply.vertices) for ply in me.polygons]
    ev.to_mesh_clear()
    return out, polys


shirt = bpy.data.objects[opts.shirt]
body = bpy.data.objects[opts.body]
rig = body.parent if (body.parent and body.parent.type == "ARMATURE") else None
L = eq.measure_body(body, rig)

# a BVH of the body: a slab of VERTICES is useless on a 3,328-vertex mesh (a 24 mm band caught four of them,
# which is how an arm "measured" 0.040 m). Rays from the axis outward give the arm's real section.
body_bvh = eq.body_bvh(body)["bvh"]
import math


def arm_section(centre, axis, rays=48):
    hits = []
    for k in range(rays):
        ang = 2.0 * math.pi * k / rays
        # an orthonormal frame perpendicular to the arm axis
        helper = Vector((0.0, 0.0, 1.0)) if abs(axis.z) < 0.9 else Vector((1.0, 0.0, 0.0))
        e1 = axis.cross(helper).normalized()
        e2 = axis.cross(e1).normalized()
        d = (e1 * math.cos(ang) + e2 * math.sin(ang)).normalized()
        loc, nor, _i, dist = body_bvh.ray_cast(centre, d, 0.25)
        if loc is not None:
            hits.append(dist)
    hits.sort()
    if not hits:
        return 0.0, 0.0, 0
    return hits[len(hits) // 2], hits[-1], len(hits)

pts, tris = world_points(shirt)
rings = eq.boundary_rings(tris)
print("CUFF %s: %d boundary rings, sizes %s"
      % (opts.shirt, len(rings), sorted((len(r) for r in rings), reverse=True)))
if len(rings) < 4:
    raise SystemExit("need 4 boundary rings")

entries = []
for ring in rings:
    c = sum((pts[i] for i in ring), Vector()) / len(ring)
    entries.append((c.z, ring, c))
entries.sort(key=lambda e: -e[0])
print("CUFF ring heights: %s" % ", ".join("%.4f" % e[0] for e in entries))

body_pts = [body.matrix_world @ v.co for v in body.data.vertices]

for tag, (z, ring, centre) in zip(("upper", "lower"), (entries[1], entries[2])):
    best = None
    for a, b in ((L["left_arm"], L["left_hand"]), (L["right_arm"], L["right_hand"])):
        ab = b - a
        t = max(0.0, min(1.4, (centre - a).dot(ab) / max(1e-9, ab.dot(ab))))
        closest = a + ab * t
        d = (centre - closest).length
        if best is None or d < best[0]:
            best = (d, ab.normalized(), closest, a, b)
    _d, axis, axis_point, a, b = best
    along = (centre - axis_point).dot(axis)
    circle_centre = axis_point + axis * along
    rel = [pts[i] - circle_centre for i in ring]
    perp = [(r - axis * r.dot(axis)) for r in rel]
    radii = [v.length for v in perp]
    depths = [r.dot(axis) for r in rel]
    mean = sum(radii) / len(radii)

    # the loop's OWN OPENNESS: project the ring into the plane perpendicular to the arm and take its area.
    # A round opening gives ~pi r^2; a loop that has folded shut gives a fraction of it, which is what
    # "collapsing" looks like as a number.
    helper = Vector((0.0, 0.0, 1.0)) if abs(axis.z) < 0.9 else Vector((1.0, 0.0, 0.0))
    e1 = axis.cross(helper).normalized()
    # axis x (axis x e1) is -e1, not an independent axis: the first version of this projected every ring onto
    # a LINE and reported an area of zero for rings that were perfect circles. Build the second basis vector
    # across the axis, not through it.
    e2 = e1.cross(axis).normalized()
    proj = []
    for p in pts:
        r = p - circle_centre
        proj.append((r.dot(e1), r.dot(e2)))
    # order the ring by walking its own boundary so the shoelace is meaningful
    n_ring = len(ring)
    idx = list(range(n_ring))
    ang = [math.atan2(proj[k][1], proj[k][0]) for k in idx]
    order = [idx[k] for k in sorted(range(n_ring), key=lambda k: ang[k])]
    area = 0.0
    for k in range(n_ring):
        x1, y1 = proj[order[k]]
        x2, y2 = proj[order[(k + 1) % n_ring]]
        area += x1 * y2 - x2 * y1
    area = abs(area) * 0.5
    ideal = math.pi * mean * mean
    print("CUFF   loop area %.5f m2 against pi r^2 %.5f -> openness %.2f"
          % (area, ideal, (area / ideal) if ideal else 0.0))
    # the ARM's real section at the cuff's own station: rays outward from a point on the arm axis
    arm_med, arm_max, nhit = arm_section(circle_centre, axis)
    print("CUFF %s ring z %.4f  n=%d  mean %.4f  min %.4f  max %.4f  spread %.4f  depth %.4f"
          % (tag, z, len(ring), mean, min(radii), max(radii), max(radii) - min(radii),
             max(depths) - min(depths)))
    print("CUFF   arm section by rays: median %.4f  max %.4f  (%d of 48 rays hit)"
          % (arm_med, arm_max, nhit))
    print("CUFF   ring mean %.4fx arm max, clearance %+.4f m; ring min is %+.4f m"
          % ((mean / arm_max) if arm_max else 0.0, mean - arm_max, min(radii) - arm_max))
    print("CUFF   arm_radius landmark %.4f; ring mean is %.3fx it"
          % (L.get("arm_radius", 0.0), (mean / L["arm_radius"]) if L.get("arm_radius") else 0.0))
print("CUFF arm_radius landmark %.4f  (used by --sleeve-trim)" % L.get("arm_radius", 0.0))
