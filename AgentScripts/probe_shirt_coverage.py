"""Where does a garment actually fail to cover the body?

Two questions, because measuring build95 raised both:

1. MeasureGarmentFit.body_of() chose a body 1.8 m from the female garment (parent-pointer match, and the
   female rig is parked away in X), so every signed() missed and the report read median 0.000 / 0 inside /
   coverage 0 tested. That is an all-zero block that looks like a perfect garment. The body is chosen by
   DISTANCE here instead.

2. Asking for the object named "Swat Armour_F" returned evaluated bounds of 144 m, so a SECOND datablock of
   that name exists in the shipped file. A name lookup therefore does not identify the shipped garment, and
   anything that measures "the garment by name" can silently measure the wrong one. So candidates are
   inventoried, filtered to garment-sized bounds, and the nearest to a body is measured.

Output is a z-profile of exposed body points, because "33.9% of the torso is exposed" is not actionable
until it says WHERE on the torso.

Run:
  blender --background <fitted.blend> --python AgentScripts/probe_shirt_coverage.py -- --stem "Swat Armour"
"""

import argparse
import os
import sys

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

_HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(_HERE, "scripts", "blender"))
import garment_metrics  # noqa: E402


class _Body:
    def __init__(self, verts, tris, bvh):
        self.verts, self.tris, self.bvh = verts, tris, bvh

    def signed(self, p, radius=1.0):
        loc, nor, index, dist = self.bvh.find_nearest(p, radius)
        if loc is None:
            return None
        return (p - loc).dot(nor), loc, nor


argv = sys.argv
_sep = argv.index("--") if "--" in argv else len(argv)
_p = argparse.ArgumentParser()
_p.add_argument("--stem", default="Swat Armour")
_p.add_argument("--coverage-radius", type=float, default=0.15)
opts = _p.parse_args(argv[_sep + 1:] if _sep < len(argv) else [])


def evaluated(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    verts = [mw @ v.co for v in me.vertices]
    tris = [tuple(ply.vertices) for ply in me.polygons]
    ev.to_mesh_clear()
    return verts, tris


def bounds(pts):
    return (min(p.x for p in pts), max(p.x for p in pts),
            min(p.y for p in pts), max(p.y for p in pts),
            min(p.z for p in pts), max(p.z for p in pts))


def body_near(pts):
    centre = sum(pts, Vector()) / len(pts)
    best = None
    for cand in bpy.data.objects:
        if cand.type != "MESH" or not cand.name.startswith("UMA_Human"):
            continue
        verts, tris = evaluated(cand)
        if not verts:
            continue
        d = (sum(verts, Vector()) / len(verts) - centre).length
        if best is None or d < best[0]:
            best = (d, cand, verts, tris)
    if best is None:
        return None, None, None
    return best[1], _Body(best[2], best[3], BVHTree.FromPolygons(best[2], best[3], all_triangles=False)), best[0]


print("=" * 96)
print("GARMENT INVENTORY  -- name is not identity")
print("=" * 96)
cands = []
for obj in bpy.data.objects:
    if obj.type != "MESH" or opts.stem.lower() not in obj.name.lower():
        continue
    verts, tris = evaluated(obj)
    if not verts:
        continue
    b = bounds(verts)
    cols = ",".join(c.name for c in obj.users_collection)
    size = (b[1] - b[0], b[3] - b[2], b[5] - b[4])
    print("  %-22s cols[%s] verts=%5d scale=%s size=(%.2f, %.2f, %.2f)"
          % (obj.name, cols, len(verts), tuple(round(s, 3) for s in obj.matrix_world.to_scale()),
             size[0], size[1], size[2]))
    # Garment-sized: fits inside a body envelope. Anything 10 m across is a source/leftover at 0.01 import
    # scale that was never baked, and must not be measured as if it were worn.
    if 0.25 < size[2] < 1.20 and size[0] < 1.60 and size[1] < 1.60:
        cands.append((obj, verts, tris, b))

print()
print("=" * 96)
print("COVERAGE OF THE SHIPPED GARMENT  (a miss = a body point whose outward ray hits no cloth)")
print("=" * 96)
for obj, verts, tris, b in cands:
    gbvh = BVHTree.FromPolygons(verts, tris, all_triangles=False)
    body, surface, dbody = body_near(verts)
    if surface is None:
        print("  %s: no body found" % obj.name)
        continue
    m = garment_metrics.analyse(verts, tris, surface, garment_bvh=gbvh,
                                coverage_radius=opts.coverage_radius)
    zmin, zmax = b[4], b[5]
    print()
    print("  %s on %s (body centre %.2f m away)  %d verts, %d tris  score %.2f"
          % (obj.name, body.name, dbody, len(verts), len(tris), garment_metrics.score(m)))
    print("    garment span z %.3f..%.3f" % (zmin, zmax))
    print("    stand-off  median %.4f  p05 %.4f  p95 %.4f  max %.4f  spread %.4f"
          % (m["median"], m["p05"], m["p95"], m["max"], m["spread"]))
    print("    vertices inside body        %d of %d" % (m["inside"], len(verts)))
    print("    chords (centre inside body) %d of %d tris (%.2f%%), deepest %.4f m"
          % (m["chords"], len(tris), m["chord_pct"], m["deepest_chord"]))
    print("    bunching                    %.1f%% (peak %d in one 2 cm cell)"
          % (m["bunched_pct"], m["peak_cell"]))

    # Torso only: the garment's own vertical span, and inside 0.55 of its half-width so the arms and the
    # hands are not counted as "torso the jacket should cover".
    half = max(abs(p.x) for p in verts) * 0.55
    tested = miss = 0
    buckets = {}
    for p in surface.verts:
        if not (zmin <= p.z <= zmax) or abs(p.x) > half:
            continue
        if gbvh.find_nearest(p, opts.coverage_radius)[0] is None:
            continue
        s = surface.signed(p, 0.30)
        if s is None:
            continue
        tested += 1
        z0 = int((p.z - zmin) / 0.05)
        cell = buckets.setdefault(z0, [0, 0])
        cell[1] += 1
        if gbvh.ray_cast(p + s[2] * 0.001, s[2], opts.coverage_radius)[0] is None:
            miss += 1
            cell[0] += 1
    print("    TORSO (|x| <= %.3f, z %.2f..%.2f): %d of %d body points exposed = %.1f%%"
          % (half, zmin, zmax, miss, tested, 100.0 * miss / max(1, tested)))
    print("    exposed by height (5 cm bands, worst first):")
    for z0 in sorted(buckets, key=lambda k: -buckets[k][0])[:8]:
        mc, tc = buckets[z0]
        if mc == 0:
            continue
        print("      z %.2f..%.2f   %4d miss of %4d tested   %5.1f%%"
              % (zmin + z0 * 0.05, zmin + (z0 + 1) * 0.05, mc, tc, 100.0 * mc / tc))
print()
print("PROBE_DONE")
