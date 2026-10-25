"""Give the GIRTH the last word: re-widen each digit on the conformed mesh.

The stage dumps say the registration is what makes a digit cover, and the conform then undoes part of it:
on the female's left hand, digit 03 reads 21.2 % of its skin visible after the register and 39.4 % after the
conform, while her thumbs go the other way (53.6 % -> 0). The conform is a global push, so in the gap between
two fingers it moves cloth OFF one digit and ONTO its neighbour, and whichever side it favours loses.

So this replays the widening on the CONFORMED points, with the lateral shift disabled (`gain=0`) so nothing
that the conform settled is undone - only the radial size is restored, per digit, to the finger's own girth
plus the standoff. It writes the result as a stage JSON so `probe_finger_coverage` can judge it beside the
stage it came from.

    blender --background <blend with body+rig> --python AgentScripts/glove_rewiden_probe.py -- \
        <conform.json> <out.json> --body UMA_Human_Female --rig Hips_Female
"""
import json
import os
import sys

import bpy
from mathutils import Vector

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "scripts", "blender"))
import glove_register   # noqa: E402

argv = sys.argv[sys.argv.index("--") + 1:]
BODY, RIG = "UMA_Human_Male", "Hips"
GAIN, STANDOFF = 0.0, 0.006
paths = []
for i, a in enumerate(argv):
    if a == "--body":
        BODY = argv[i + 1]
    elif a == "--rig":
        RIG = argv[i + 1]
    elif a == "--gain":
        GAIN = float(argv[i + 1])
    elif a == "--standoff":
        STANDOFF = float(argv[i + 1])
    elif not (a.startswith("--") or (i > 0 and argv[i - 1] in ("--body", "--rig", "--gain", "--standoff"))):
        paths.append(a)
SOURCE, OUT = paths[0], paths[1]

rig = bpy.data.objects[RIG]
body = bpy.data.objects[BODY]
rig_register = glove_register

# the same per-digit skin the fit builds, so the girth is measured the same way
groups = {g.index: g.name for g in body.vertex_groups}
per = {}
for v in body.data.vertices:
    best, weight = None, -1.0
    for g in v.groups:
        if g.weight > weight:
            best, weight = groups.get(g.group), g.weight
    if not best:
        continue
    for side in ("Left", "Right"):
        for chain in ("01", "02", "03", "04", "05"):
            if best.startswith("%sHandFinger%s" % (side, chain)):
                per.setdefault((side, chain), []).append(body.matrix_world @ v.co)

with open(SOURCE, "r", encoding="utf-8") as handle:
    payload = json.load(handle)
points = [Vector(tuple(p)) for p in payload["points"]]
tris = [tuple(t) for t in payload["tris"]]

placed, stats = rig_register.register_glove(
    points, rig, gain=GAIN, body_digits=per, standoff=STANDOFF, widen_cap=2.8,
    include_thumb=True, tris=tris, say=lambda *a: print(*a))

payload["points"] = [[round(c, 6) for c in p] for p in placed]
with open(OUT, "w", encoding="utf-8") as handle:
    json.dump(payload, handle)
print("REWIDEN %d moved, worst %.2f mm -> %s" % (stats["moved"], stats["max_move_mm"], OUT))
