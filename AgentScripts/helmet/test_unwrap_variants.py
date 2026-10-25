"""Try UV layouts for the cut helmet and report island count + texel-density uniformity. No bake.

    blender -b clothes-fit\build28\steps\02-cut\cut-helmet.blend \
        --python AgentScripts/helmet/test_unwrap_variants.py -- --target "Swat Helmet"

The first clean attempt (seams only >60 deg, angle-based unwrap) gave 28 islands but a 370x density
spread: the big smooth crown/mask islands unwrap into distorted disks. This measures the alternatives
before committing to a 2048 bake.
"""

import math
import sys

import bpy
import numpy
from mathutils import Matrix, Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
name = args[args.index("--target") + 1] if "--target" in args else "Swat Helmet"
source_name = args[args.index("--source") + 1] if "--source" in args else "Swat Helmet_decision"
target = bpy.data.objects[name]
source = bpy.data.objects.get(source_name)


def centre(obj):
    pts = [obj.matrix_world @ Vector(corner) for corner in obj.bound_box]
    return sum(pts, Vector()) / len(pts)


if source is not None:
    target.matrix_world = Matrix.Translation(-(centre(target) - centre(source))) @ target.matrix_world
    bpy.context.view_layer.update()

mesh = target.data
mw = target.matrix_world
pts = [mw @ v.co for v in mesh.vertices]


def stats():
    uv = mesh.uv_layers.active
    total_uv = 0.0
    rows = []
    for poly in mesh.polygons:
        loops = list(poly.loop_indices)
        u = [uv.data[i].uv for i in loops]
        v = [pts[mesh.loops[i].vertex_index] for i in loops]
        au = 0.0
        a3 = 0.0
        for k in range(len(u)):
            a, b = u[k], u[(k + 1) % len(u)]
            au += a.x * b.y - b.x * a.y
            a, b = v[k], v[(k + 1) % len(v)]
            a3 += a.x * b.y - b.x * a.y
        au = abs(au) * 0.5
        a3 = abs(a3) * 0.5
        total_uv += au
        if a3 > 1e-12:
            rows.append((au * 2048 * 2048 / a3, poly.index))
    # Islands by UV-continuous shared edges.
    edge_faces = {}
    for poly in mesh.polygons:
        for key in poly.edge_keys:
            edge_faces.setdefault(tuple(sorted(key)), []).append(poly.index)
    uv_seam = set()
    for key, faces in edge_faces.items():
        if len(faces) != 2:
            continue
        u0 = [uv.data[i].uv for i in mesh.polygons[faces[0]].loop_indices]
        u1 = [uv.data[i].uv for i in mesh.polygons[faces[1]].loop_indices]
        same = 0
        for a in u0:
            for b in u1:
                if (a - b).length < 1e-6:
                    same += 1
        if same < 2:
            uv_seam.add(key)
    parent = list(range(len(mesh.polygons)))

    def find(x):
        while parent[x] != x:
            parent[x] = parent[parent[x]]
            x = parent[x]
        return x

    for key, faces in edge_faces.items():
        if len(faces) == 2 and key not in uv_seam:
            ra, rb = find(faces[0]), find(faces[1])
            if ra != rb:
                parent[rb] = ra
    islands = len({find(i) for i in range(len(mesh.polygons))})
    d = sorted(v for v, _ in rows)
    p5, p50, p95 = (float(numpy.percentile(d, q)) for q in (5, 50, 95))
    return islands, total_uv, p5, p50, p95, (p95 / max(p5, 1.0))


variants = [
    ("smart66", "smart", 66.0),
    ("smart75", "smart", 75.0),
    ("smart82", "smart", 82.0),
    ("smart88", "smart", 88.0),
    ("unwrap60", "seams", 60.0),
]
for label, kind, angle in variants:
    while mesh.uv_layers:
        mesh.uv_layers.remove(mesh.uv_layers[0])
    mesh.uv_layers.new(name="UVMap_test")
    bpy.ops.object.select_all(action="DESELECT")
    target.select_set(True)
    bpy.context.view_layer.objects.active = target
    if kind == "smart":
        bpy.ops.object.mode_set(mode="EDIT")
        bpy.ops.mesh.select_all(action="SELECT")
        bpy.ops.uv.smart_project(angle_limit=math.radians(angle), island_margin=0.002)
        bpy.ops.uv.select_all(action="SELECT")
        bpy.ops.uv.average_islands_scale()
        bpy.ops.uv.pack_islands(margin=0.010)
        bpy.ops.object.mode_set(mode="OBJECT")
    else:
        # hard-edge seams
        edge_faces = {}
        for poly in mesh.polygons:
            for key in poly.edge_keys:
                edge_faces.setdefault(tuple(sorted(key)), []).append(poly.index)
        edge_of_key = {tuple(sorted(e.vertices)): e.index for e in mesh.edges}
        for key, faces in edge_faces.items():
            ei = edge_of_key.get(key)
            if ei is None:
                continue
            if len(faces) != 2:
                mesh.edges[ei].use_seam = True
            else:
                a = mesh.polygons[faces[0]].normal
                b = mesh.polygons[faces[1]].normal
                mesh.edges[ei].use_seam = (a.length > 0 and b.length > 0
                                           and math.degrees(a.angle(b)) > angle)
        bpy.ops.object.mode_set(mode="EDIT")
        bpy.ops.mesh.select_all(action="SELECT")
        bpy.ops.uv.unwrap(method="ANGLE_BASED", margin=0.001)
        bpy.ops.uv.select_all(action="SELECT")
        bpy.ops.uv.average_islands_scale()
        bpy.ops.uv.pack_islands(margin=0.010)
        bpy.ops.object.mode_set(mode="OBJECT")
    try:
        islands, total, p5, p50, p95, ratio = stats()
        print("VARIANT %-9s islands %3d  uv_area %.3f  density p5 %8.0f p50 %9.0f p95 %10.0f  ratio %6.1f"
              % (label, islands, total, p5, p50, p95, ratio))
    except Exception as exc:  # noqa: BLE001
        print("VARIANT %-9s FAILED %s" % (label, exc))
