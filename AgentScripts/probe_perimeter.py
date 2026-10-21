"""Does the garment carry more CIRCUMFERENCE than the body needs?

Folding needs surplus cloth. Width was measured in round 16 and matched (0.968 / 0.998), but width is not the
quantity that bunches — perimeter is. A male T-shirt cross-section is a flattish box; a female torso is rounder,
so a garment can be the right width and still have too much cloth going around, and the surplus has to fold.

For a set of z heights this takes each mesh's horizontal slice and reports the 2D convex-hull perimeter, which
is a lower bound on the true loop length and enough to compare the two.

Read-only.

Run:
  blender --background <blend> --python AgentScripts/probe_perimeter.py -- White_Shirt_M White_Shirt_F
"""

import sys

import bpy

argv = sys.argv
names = argv[argv.index("--") + 1:] if "--" in argv else ["White_Shirt_M", "White_Shirt_F"]


def evaluated(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    pts = [mw @ v.co for v in me.vertices]
    ev.to_mesh_clear()
    return pts


def hull_perimeter(points_2d):
    """Convex hull perimeter, in the XZ plane (x across, y front-back)."""
    pts = sorted(set((round(p[0], 5), round(p[1], 5)) for p in points_2d))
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
        total += ((b[0] - a[0]) ** 2 + (b[1] - a[1]) ** 2) ** 0.5
    return total


for name in names:
    obj = bpy.data.objects.get(name)
    if obj is None:
        print("%s MISSING" % name)
        continue
    rig = next((m.object for m in obj.modifiers if m.type == "ARMATURE" and m.object), None)
    body = next(o for o in bpy.data.objects
                if o.type == "MESH" and o.parent is rig and o.name.startswith("UMA_Human"))
    g = evaluated(obj)
    b = evaluated(body)
    gz = [p.z for p in g]
    lo, hi = min(gz), max(gz)

    print("=" * 92)
    print("%s on %s   garment z %.3f..%.3f" % (name, body.name, lo, hi))
    print("=" * 92)
    print("  %-8s %10s %10s %8s" % ("z", "garment", "body", "ratio"))
    for frac in (0.20, 0.35, 0.50, 0.65, 0.80):
        z = lo + (hi - lo) * frac
        gs = [(p.x, p.y) for p in g if abs(p.z - z) <= 0.012]
        bs = [(p.x, p.y) for p in b if abs(p.z - z) <= 0.012]
        if len(gs) < 3 or len(bs) < 3:
            continue
        gp, bp = hull_perimeter(gs), hull_perimeter(bs)
        # the body slice at torso height also contains the arms; report a torso-only variant too
        print("  %-8.3f %10.4f %10.4f %8.3f   (%d garment pts, %d body pts)"
              % (z, gp, bp, gp / bp if bp > 1e-6 else 0.0, len(gs), len(bs)))
    print()
print("PROBE_DONE")
