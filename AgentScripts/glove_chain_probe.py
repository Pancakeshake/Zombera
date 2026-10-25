"""Run the glove chain OFFLINE from a dumped stage, so a change can be judged in one minute instead of a fit.

The fit's later passes are all importable and the stage dumps are world-space points, so from the SLIDE
stage this replays exactly what the fit does afterwards: register (lateral + per-digit girth) then conform,
optionally the post-conform regirth. The output is written as a stage JSON that `probe_finger_coverage`
judges beside the build it came from - same body, same rig, same metrics.

    blender --background <blend with body+rig> --python AgentScripts/glove_chain_probe.py -- \
        <slide.json> <out.json> --body UMA_Human_Female --rig Hips_Female \
        [--gain 1.0] [--standoff 0.006] [--no-conform] [--regirth]
"""
import json
import os
import sys

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "scripts", "blender"))
import glove_conform    # noqa: E402
import glove_register   # noqa: E402

argv = sys.argv[sys.argv.index("--") + 1:]
BODY, RIG = "UMA_Human_Male", "Hips"
GAIN, STANDOFF, MAX_MOVE = 0.5, 0.006, 0.028
FLESH, FLESH_GAIN = True, 1.0
CONFORM, REGIRTH = True, False
PROJECT = False
RADIAL = False
OVERHANG = None
paths = []
i = 0
while i < len(argv):
    a = argv[i]
    if a == "--body":
        BODY = argv[i + 1]; i += 2; continue
    if a == "--rig":
        RIG = argv[i + 1]; i += 2; continue
    if a == "--gain":
        GAIN = float(argv[i + 1]); i += 2; continue
    if a == "--standoff":
        STANDOFF = float(argv[i + 1]); i += 2; continue
    if a == "--no-conform":
        CONFORM = False; i += 1; continue
    if a == "--flesh-gain":
        FLESH_GAIN = float(argv[i + 1]); i += 2; continue
    if a == "--no-flesh":
        FLESH = False; i += 1; continue
    if a == "--overhang":
        OVERHANG = float(argv[i + 1]); i += 2; continue
    if a == "--radial":
        RADIAL = True; i += 1; continue
    if a == "--project":
        PROJECT = True; i += 1; continue
    if a == "--regirth":
        REGIRTH = True; i += 1; continue
    paths.append(a); i += 1
SOURCE, OUT = paths[0], paths[1]

rig = bpy.data.objects[RIG]
body = bpy.data.objects[BODY]

# per-digit skin, built the same way the fit builds it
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

depsgraph = bpy.context.evaluated_depsgraph_get()
evaluated = body.evaluated_get(depsgraph)
mesh = evaluated.to_mesh()
verts = [body.matrix_world @ v.co for v in mesh.vertices]
polys = [tuple(p.vertices) for p in mesh.polygons]
evaluated.to_mesh_clear()
bvh_data = {"bvh": BVHTree.FromPolygons(verts, polys, all_triangles=False)}

with open(SOURCE, "r", encoding="utf-8") as handle:
    payload = json.load(handle)
points = [Vector(tuple(p)) for p in payload["points"]]
tris = [tuple(t) for t in payload["tris"]]

placed, stats = [Vector(p) for p in points], {"moved": 0}
if OVERHANG is not None:
    placed, _sstats = glove_register.slide_fingers(
        placed, rig, overhang=OVERHANG, tris=tris, say=lambda *a: print(*a))
# TWO PASSES, as the fit runs it: the digit assignment is "nearest bone segment", which depends on where the
# tube already sits, so a second pass re-assigns after the first shift. Running it once did not reproduce the
# build (thumbs read 64 % here against 0 % in build 200), which would have made every A/B meaningless.
for _pass in range(2):
    placed, stats = glove_register.register_glove(
        placed, rig, gain=GAIN, body_digits=per, standoff=STANDOFF, widen_cap=2.8,
        include_thumb=True, flesh_centre=FLESH, flesh_gain=FLESH_GAIN, radial_fit=RADIAL,
        tris=tris, say=lambda *a: print(*a))
if PROJECT:
    placed, _pstats = glove_register.project_digits(
        placed, rig, tris, bvh_data["bvh"], standoff=STANDOFF, include_thumb=True,
        say=lambda *a: print(*a))
if CONFORM:
    placed, tris, _uvs, cstats = glove_conform.conform_glove(
        placed, tris, body, bvh_data, None, rig, standoff=STANDOFF, max_move=MAX_MOVE,
        say=lambda *a: print(*a))
if REGIRTH:
    placed, _r = glove_register.register_glove(
        placed, rig, gain=0.0, body_digits=per, standoff=STANDOFF, widen_cap=2.8,
        include_thumb=True, flesh_centre=FLESH, flesh_gain=FLESH_GAIN, radial_fit=RADIAL,
        tris=tris, say=lambda *a: print(*a))

payload["points"] = [[round(c, 6) for c in p] for p in placed]
with open(OUT, "w", encoding="utf-8") as handle:
    json.dump(payload, handle)
print("CHAIN overhang=%s gain=%.2f flesh=%s conform=%s regirth=%s -> %s"
      % (OVERHANG, GAIN, FLESH, CONFORM, REGIRTH, OUT))
