"""Measure the body's region extents and each garment's dimensions, so the scale mismatch is a number.

Read-only.

Run:
  blender --background <master.blend> --python AgentScripts/probe_body_regions.py -- --body UMA_Human_Male
"""

import argparse
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--body", default="UMA_Human_Male")
opts = p.parse_args(args)


def evaluated_points(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    data = ev.to_mesh()
    mw = obj.matrix_world
    pts = [mw @ v.co for v in data.vertices]
    ev.to_mesh_clear()
    return pts


def extents(points):
    xs = [q.x for q in points]
    ys = [q.y for q in points]
    zs = [q.z for q in points]
    return (min(xs), max(xs), min(ys), max(ys), min(zs), max(zs))


def band(points, z0, z1, label, axis_x=True):
    sel = [q for q in points if z0 <= q.z <= z1]
    if not sel:
        print("    %-16s (empty)" % label)
        return None
    e = extents(sel)
    print("    %-16s n=%-5d  x %+.3f..%+.3f (w %.4f)  y %+.3f..%+.3f (d %.4f)  z %+.3f..%+.3f"
          % (label, len(sel), e[0], e[1], e[1] - e[0], e[2], e[3], e[3] - e[2], e[4], e[5]))
    return e


body = bpy.data.objects.get(opts.body)
if body is None:
    raise SystemExit("body %r missing" % opts.body)
bp = evaluated_points(body)
be = extents(bp)

print("=" * 104)
print("BODY %s  world x %+.3f..%+.3f  y %+.3f..%+.3f  z %+.3f..%+.3f  height=%.4f"
      % (body.name, be[0], be[1], be[2], be[3], be[4], be[5], be[5] - be[4]))
print("=" * 104)

# Height bands computed from the body's own bounds, so this works for any body.
h0, h1 = be[4], be[5]
H = h1 - h0
print()
print("BODY BANDS (fractions of height %.4f m):" % H)
bands = {
    "head        ": (h0 + 0.86 * H, h0 + 1.00 * H),
    "neck        ": (h0 + 0.82 * H, h0 + 0.88 * H),
    "shoulders   ": (h0 + 0.76 * H, h0 + 0.84 * H),
    "chest       ": (h0 + 0.62 * H, h0 + 0.76 * H),
    "waist       ": (h0 + 0.52 * H, h0 + 0.62 * H),
    "hips        ": (h0 + 0.44 * H, h0 + 0.52 * H),
    "thigh       ": (h0 + 0.30 * H, h0 + 0.44 * H),
    "knee        ": (h0 + 0.20 * H, h0 + 0.30 * H),
    "calf        ": (h0 + 0.09 * H, h0 + 0.20 * H),
    "foot        ": (h0 + 0.00 * H, h0 + 0.05 * H),
}
for label, (z0, z1) in bands.items():
    band(bp, z0, z1, label)

# Torso-only extents (exclude the arms) by dropping x beyond a shoulder half-width.
chest = band(bp, h0 + 0.62 * H, h0 + 0.76 * H, "chest(all)  ")
print()
print("  NOTE: bands include the arms. A tighter torso measurement is below.")
for label, (z0, z1) in (("shoulders", bands["shoulders   "]), ("chest", bands["chest       "]),
                        ("waist", bands["waist       "]), ("hips", bands["hips        "])):
    sel = [q for q in bp if z0 <= q.z <= z1]
    if not sel:
        continue
    # the torso is the cluster nearest x=0; take the middle 60% of the x range as torso
    xs = sorted(q.x for q in sel)
    xmid_lo, xmid_hi = xs[int(0.20 * len(xs))], xs[int(0.80 * len(xs))]
    torso = [q for q in sel if xmid_lo <= q.x <= xmid_hi]
    e = extents(torso)
    print("    %-16s x %+.3f..%+.3f (w %.4f)  y %+.3f..%+.3f (d %.4f)"
          % (label + "(torso)", e[0], e[1], e[1] - e[0], e[2], e[3], e[3] - e[2]))

# foot length: the lowest band, front-to-back
foot = [q for q in bp if q.z <= h0 + 0.05 * H]
if foot:
    fe = extents(foot)
    print()
    print("  FOOT band: length along y = %.4f m, width x = %.4f m, height z = %.4f m"
          % (fe[3] - fe[2], fe[1] - fe[0], fe[5] - fe[4]))
head = [q for q in bp if q.z >= h0 + 0.86 * H]
if head:
    he = extents(head)
    print("  HEAD band: width x = %.4f m, depth y = %.4f m, height z = %.4f m"
          % (he[1] - he[0], he[3] - he[2], he[5] - he[4]))

# ------------------------------------------------------------------ garments + islands
print()
print("=" * 104)
print("GARMENTS - dimensions and connected islands")
print("=" * 104)


def islands_of(mesh):
    """Union-find over edges - independent of vertex order and of bmesh availability."""
    parent = list(range(len(mesh.vertices)))

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a

    for edge in mesh.edges:
        a, b = find(edge.vertices[0]), find(edge.vertices[1])
        if a != b:
            parent[a] = b
    groups = {}
    for i in range(len(mesh.vertices)):
        groups.setdefault(find(i), []).append(i)
    return sorted(groups.values(), key=len, reverse=True)


for name in ("Backpack", "Camo_boots", "Camo_Hat", "Camo_Pants", "White_Shirt"):
    obj = bpy.data.objects.get(name)
    if obj is None:
        print("  %s MISSING" % name)
        continue
    pts = evaluated_points(obj)
    e = extents(pts)
    print()
    print("  %-12s size=%.4f x %.4f x %.4f   z-range %.3f..%.3f"
          % (name, e[1] - e[0], e[3] - e[2], e[5] - e[4], e[4], e[5]))
    groups = islands_of(obj.data)
    print("    islands: %d" % len(groups))
    for gi, grp in enumerate(groups[:8]):
        ip = [pts[i] for i in grp]
        ie = extents(ip)
        print("      [%d] verts=%-5d size=%.3f x %.3f x %.3f  centre=(%+.3f, %+.3f, %+.3f)"
              % (gi, len(grp), ie[1] - ie[0], ie[3] - ie[2], ie[5] - ie[4],
                 (ie[0] + ie[1]) / 2, (ie[2] + ie[3]) / 2, (ie[4] + ie[5]) / 2))
    if len(groups) > 8:
        print("      ... %d more islands" % (len(groups) - 8))

print()
print("PROBE_DONE")
