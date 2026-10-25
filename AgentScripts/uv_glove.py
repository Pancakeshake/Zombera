r"""Give the retopo'd glove its own UV layout, with seams that follow the surface instead of an angle guess.

  blender -b clothes-fit\gloves\dev\retopo.blend --python AgentScripts\uv_glove.py -- \
      --out clothes-fit/gloves/dev/retopo-uv.blend [--method seams|smart] [--angle 55]

`smart` is kept as a comparison because the previous deliverable used it (96 islands, 61 % atlas coverage).
`seams` marks the sharp edges and the open cuff rims, which for a hand means one island per finger tube plus a
palm/back pair - the layout a painter expects - and then unwraps with those seams honoured.
"""
import math
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []


def opt(name, default):
    return args[args.index(name) + 1] if name in args else default


OBJECTS = [n.strip() for n in opt("--objects", "Swat Gloves_M,Swat Gloves_F").split(",") if n.strip()]
OUT = opt("--out", "clothes-fit/gloves/dev/retopo-uv.blend")
METHOD = opt("--method", "seams")
ANGLE = float(opt("--angle", "55"))
MARGIN = float(opt("--margin", "0.006"))


def say(t):
    print(t, flush=True)


def uv_stats(obj):
    """Island count and atlas coverage, computed from the loops the same way a texture sampler sees them."""
    uv_layer = obj.data.uv_layers.active
    loops = obj.data.loops
    parent = list(range(len(loops)))

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a

    def union(a, b):
        ra, rb = find(a), find(b)
        if ra != rb:
            parent[rb] = ra

    for poly in obj.data.polygons:
        idx = list(poly.loop_indices)
        for i in idx[1:]:
            union(idx[0], i)
    by_key = {}
    for i, loop in enumerate(loops):
        uv = uv_layer.data[i].uv
        by_key.setdefault((loop.vertex_index, round(uv[0], 6), round(uv[1], 6)), []).append(i)
    for group in by_key.values():
        for i in group[1:]:
            union(group[0], i)
    roots = {find(i) for i in range(len(loops))}
    covered = 0.0
    lo = [1e9, 1e9]
    hi = [-1e9, -1e9]
    for poly in obj.data.polygons:
        uvs = [uv_layer.data[i].uv for i in poly.loop_indices]
        for u in uvs:
            lo[0] = min(lo[0], u.x)
            lo[1] = min(lo[1], u.y)
            hi[0] = max(hi[0], u.x)
            hi[1] = max(hi[1], u.y)
        for k in range(1, len(uvs) - 1):
            covered += abs((uvs[k].x - uvs[0].x) * (uvs[k + 1].y - uvs[0].y)
                           - (uvs[k + 1].x - uvs[0].x) * (uvs[k].y - uvs[0].y)) * 0.5
    return len(roots), covered, lo, hi


def unwrap(obj):
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    while obj.data.uv_layers:
        obj.data.uv_layers.remove(obj.data.uv_layers[0])
    obj.data.uv_layers.new(name="UVMap")

    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="DESELECT")
    seams = 0
    if METHOD == "smart":
        bpy.ops.mesh.select_all(action="SELECT")
        bpy.ops.uv.smart_project(angle_limit=math.radians(66.0), island_margin=MARGIN,
                                 correct_aspect=True)
    else:
        # sharp edges carry the finger/palm boundary; the open cuff rim must be a seam or the unwrap
        # tries to close a surface that is a tube
        bpy.ops.mesh.select_all(action="DESELECT")
        bpy.ops.mesh.edges_select_sharp(sharpness=math.radians(ANGLE))
        seams = len([e for e in obj.data.edges if e.select])
        bpy.ops.mesh.mark_seam(clear=False)
        bpy.ops.mesh.select_all(action="DESELECT")
        bpy.ops.mesh.select_non_manifold(extend=True)
        bpy.ops.mesh.mark_seam(clear=False)
        bpy.ops.mesh.select_all(action="SELECT")
        bpy.ops.uv.unwrap(method="ANGLE_BASED", margin=MARGIN)
    bpy.ops.uv.select_all(action="SELECT")
    bpy.ops.uv.average_islands_scale()
    bpy.ops.uv.pack_islands(rotate=True, margin=MARGIN)
    bpy.ops.object.mode_set(mode="OBJECT")
    return seams


for name in OBJECTS:
    obj = bpy.data.objects.get(name)
    if obj is None or obj.type != "MESH":
        say("UV|MISSING|%s" % name)
        continue
    before = (len(obj.data.vertices), len(obj.data.polygons))
    seams = unwrap(obj)
    islands, covered, lo, hi = uv_stats(obj)
    say("UV|%s|method=%s|seams=%d|verts=%d|faces=%d|islands=%d|coverage=%.1f%%|bounds=x[%.2f..%.2f] y[%.2f..%.2f]"
        % (name, METHOD, seams, before[0], before[1], islands, 100.0 * covered, lo[0], hi[0], lo[1], hi[1]))

bpy.ops.wm.save_as_mainfile(filepath=bpy.path.abspath(OUT))
say("UV|saved|%s" % OUT)
say("UV_END")
