"""What the cuff re-cut's face selectors actually select, per candidate station.

`recut_cuffs` decides which cloth it may cut by four guards: forward of the shoulder along the arm axis, nearer
this arm than the other, within a radius of that axis, and within a trim distance of the rim. Every one of those
was added because dropping it cut something it should not have, and the sizes they produce are not obvious from
the mesh. This prints the counts for a grid of candidate stations so the bounds can be CHOSEN rather than tuned
by re-running the pipeline.

Read-only.

  blender --background A:\\Zombera\\clothes-fit\\build16.blend --python AgentScripts\\probe_recut_sets.py -- \
      --shirt White_Shirt_F --body UMA_Human_Female
"""

import argparse
import math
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
p.add_argument("--step", type=float, default=0.010)
p.add_argument("--span", type=float, default=0.05)
p.add_argument("--radii", default="0.12,0.16,0.20")
p.add_argument("--trims", default="0.06,0.10,0.20")
opts = p.parse_args(args)

radii = [float(v) for v in opts.radii.split(",")]
trims = [float(v) for v in opts.trims.split(",")]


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
pts, tris = world_points(shirt)
rings = eq.boundary_rings(tris)
entries = []
for ring in rings:
    c = sum((pts[i] for i in ring), Vector()) / len(ring)
    entries.append((c.z, ring, c))
entries.sort(key=lambda e: -e[0])
print("SETS %s: %d faces, rings %s" % (opts.shirt, len(tris), [len(e[1]) for e in entries]))

for tag, e in zip(("upper", "lower"), (entries[1], entries[2])):
    centre = e[2]
    best = None
    for a, b in ((L["left_arm"], L["left_hand"]), (L["right_arm"], L["right_hand"])):
        ab = b - a
        t = max(0.0, min(1.4, (centre - a).dot(ab) / max(1e-9, ab.dot(ab))))
        d = (centre - (a + ab * t)).length
        if best is None or d < best[0]:
            best = (d, ab.normalized(), a, b)
    _d, axis, arm_head, arm_tail = best
    left = (L["left_arm"] - arm_head).length < 1e-6
    t_rim = (centre - arm_head).dot(axis)
    aim = arm_head + axis * t_rim
    print("SETS %s rim t %.4f  centre (%+.3f, %+.3f, %+.3f)" % (tag, t_rim, centre.x, centre.y, centre.z))

    # every face, described in the arm frame: along-axis, radial distance, distance to the rim centre
    rows = []
    for f in tris:
        c = sum((pts[i] for i in f), Vector()) / len(f)
        rel = c - arm_head
        along = rel.dot(axis)
        radial = (rel - axis * along).length
        dl = eq.distance_to_segment(c, L["left_arm"], L["left_hand"])
        dr = eq.distance_to_segment(c, L["right_arm"], L["right_hand"])
        mine = dl < dr if left else dr < dl
        rows.append((f, along, radial, (c - aim).length, mine,
                     min((pts[i] - arm_head).dot(axis) for i in f),
                     max((pts[i] - arm_head).dot(axis) for i in f)))

    k = 0
    while opts.step * k <= opts.span + 1e-9:
        t = t_rim - opts.step * k
        k += 1
        line = []
        for r in radii:
            for tr in trims:
                sel = [row for row in rows
                       if row[4] and row[1] > 0.0 and row[2] <= r and row[3] <= tr]
                crossed = [row for row in sel if row[5] < t < row[6]]
                distal = [row for row in sel if row[5] >= t]
                line.append("r%.2f/t%.2f n%3d x%2d d%2d" % (r, tr, len(sel), len(crossed), len(distal)))
        print("SETS   t %.4f | %s" % (t, "  ".join(line)))
print("SETS done")
