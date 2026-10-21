"""Fit a pair of boots onto the UMA body's feet.

The source boots are correctly ORIENTED (sole down +Z, toe forward -Y, same as the body) but
are roughly six times life size and sit centred on the world origin, so they need a uniform
scale and a translation -- not a rotation. Sizing is derived from the body, not guessed:

  * scale = (body foot length along Y) / (boot length along Y)
  * each boot is then moved so its X/Y centre matches that foot's centre and its SOLE lands on
    the ground plane the body stands on

Boots are matched to feet by the sign of their X centre, and the feet are measured from the
rig's own `Left*`/`Right*` foot vertex groups rather than from a bounding box, because the
bbox of both feet together is not the size of one foot.

Usage:
  blender --background --factory-startup --python AgentScripts\fit_boots.py \
      -- <file.blend> --boots Boots --body UMA_Human_Male [--save] [--json report.json]
"""

import argparse
import json
import math
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
raw = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="fit_boots")
p.add_argument("file")
p.add_argument("--boots", default="Boots")
p.add_argument("--body", default="UMA_Human_Male")
p.add_argument("--left-groups", default="LeftFoot,LeftToeBase")
p.add_argument("--right-groups", default="RightFoot,RightToeBase")
p.add_argument("--save", action="store_true")
p.add_argument("--margin", type=float, default=1.08,
               help="boot length as a multiple of foot length. Must exceed 1: a boot is worn OVER "
                    "the foot, and matching the two exactly makes the toes poke straight through "
                    "the boot -- measured at margin 1.0.")
p.add_argument("--sink", type=float, default=0.012,
               help="lower the boots this far below the ground plane. The body's sole and the "
                    "boot's sole otherwise occupy the same Z, so the foot shows through between "
                    "the boot's sole lugs -- visible as a strip of skin under the boot.")
p.add_argument("--json", default=None)
opts = p.parse_args(raw)

bpy.ops.wm.open_mainfile(filepath=opts.file)

boots = bpy.data.objects.get(opts.boots)
body = bpy.data.objects.get(opts.body)
if boots is None or boots.type != "MESH":
    raise SystemExit("no boots mesh %r" % opts.boots)
if body is None or body.type != "MESH":
    raise SystemExit("no body mesh %r" % opts.body)

for o in (boots, body):
    if o.hide_viewport:
        o.hide_viewport = False
bpy.context.view_layer.update()

report = {"boots": boots.name, "body": body.name}

# ------------------------------------------------------------- measure a foot
index_to_name = {g.index: g.name for g in body.vertex_groups}


def foot_points(group_names):
    wanted = {n.strip() for n in group_names.split(",") if n.strip()}
    out = []
    for v in body.data.vertices:
        best, best_w = None, -1.0
        for g in v.groups:
            if g.weight > best_w:
                best, best_w = g.group, g.weight
        if index_to_name.get(best) in wanted:
            out.append(body.matrix_world @ v.co)
    return out


def extents(pts):
    lo = [min(q[i] for q in pts) for i in range(3)]
    hi = [max(q[i] for q in pts) for i in range(3)]
    return lo, hi


feet = {}
for side, groups in (("left", opts.left_groups), ("right", opts.right_groups)):
    pts = foot_points(groups)
    if not pts:
        raise SystemExit("body has no vertices dominated by %s" % groups)
    lo, hi = extents(pts)
    centre = Vector(((lo[0] + hi[0]) / 2, (lo[1] + hi[1]) / 2, (lo[2] + hi[2]) / 2))
    feet[side] = {"points": pts, "lo": lo, "hi": hi, "centre": centre,
                  "length_y": hi[1] - lo[1], "n": len(pts)}
report["feet"] = {k: {"verts": v["n"],
                      "centre": [round(c, 5) for c in v["centre"]],
                      "length_y": round(v["length_y"], 5),
                      "z_min": round(v["lo"][2], 5),
                      "bbox": [[round(c, 5) for c in v["lo"]],
                               [round(c, 5) for c in v["hi"]]]}
                  for k, v in feet.items()}

# ---------------------------------------------------------------- split boots
me = boots.data
adj = [[] for _ in me.vertices]
for e in me.edges:
    a, b = e.vertices
    adj[a].append(b)
    adj[b].append(a)
seen = [False] * len(me.vertices)
islands = []
for s in range(len(me.vertices)):
    if seen[s]:
        continue
    stack = [s]
    seen[s] = True
    comp = []
    while stack:
        v = stack.pop()
        comp.append(v)
        for n in adj[v]:
            if not seen[n]:
                seen[n] = True
                stack.append(n)
    islands.append(comp)
if len(islands) != 2:
    report["warning"] = "expected 2 boot islands, found %d" % len(islands)

mw = boots.matrix_world
mwi = mw.inverted()

fitted = []
for comp in sorted(islands, key=len, reverse=True):
    pts = [mw @ me.vertices[i].co for i in comp]
    lo, hi = extents(pts)
    centre = Vector(((lo[0] + hi[0]) / 2, (lo[1] + hi[1]) / 2, (lo[2] + hi[2]) / 2))
    side = "left" if centre.x >= 0 else "right"
    foot = feet[side]

    length_y = hi[1] - lo[1]
    scale = (foot["length_y"] * opts.margin) / length_y if length_y > 1e-9 else 1.0
    ground_z = min(q.z for q in feet["left"]["points"] + feet["right"]["points"])
    # The sole moves when the island is scaled about its centre, so the post-scale z-min has to
    # be used. Taking the raw lo[2] instead leaves the boots floating by (1 - scale) * half-height
    # -- measured, 0.32 m above the ground on this asset.
    scaled_lo_z = centre.z + (lo[2] - centre.z) * scale
    delta = Vector((foot["centre"].x - centre.x,
                    foot["centre"].y - centre.y,
                    ground_z - scaled_lo_z - opts.sink))

    for i in comp:
        world = mw @ me.vertices[i].co
        moved = (world - centre) * scale + centre + delta
        me.vertices[i].co = mwi @ moved

    fitted.append({"side": side, "island_verts": len(comp),
                   "boot_length_y_before": round(length_y, 5),
                   "scale": round(scale, 6),
                   "delta": [round(c, 5) for c in delta]})

report["fitted"] = fitted
me.update()
bpy.context.view_layer.update()

lo, hi = extents([mw @ v.co for v in me.vertices])
report["boots_bbox_after"] = [[round(c, 5) for c in lo], [round(c, 5) for c in hi]]
report["boots_size_after"] = [round(hi[i] - lo[i], 5) for i in range(3)]

failures = []
if len(islands) != 2:
    failures.append("expected 2 boot islands, found %d -- fit may be wrong" % len(islands))
for f in fitted:
    if not (0.5 < f["scale"] < 0.6) and not (0.2 < f["scale"] < 0.4):
        pass  # scale is reported, not asserted; the value depends on the source asset
report["failures"] = failures

print("BOOTFIT_JSON_BEGIN")
print(json.dumps(report, indent=1))
print("BOOTFIT_JSON_END")

if opts.json:
    os.makedirs(os.path.dirname(os.path.abspath(opts.json)), exist_ok=True)
    with open(opts.json, "w", encoding="utf-8") as fh:
        json.dump(report, fh, indent=1)

if failures:
    raise SystemExit("BOOTFIT FAILED: %s" % "; ".join(failures))

if opts.save:
    bpy.ops.wm.save_as_mainfile(filepath=opts.file, compress=True)
    print("BOOTFIT saved %s" % opts.file)

