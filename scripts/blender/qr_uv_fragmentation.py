"""Measure how fragmented a mesh's UV layout is, and optionally render it textured.

A projection can only be as clean as the source UV atlas. If the source is unwrapped into hundreds of
tiny islands, then any remeshed face - which is far larger than one island - will necessarily span
several charts, and no amount of projection bookkeeping can prevent that. This script establishes that
number so the projection's quality can be judged against the right baseline.

Usage: blender -b --factory-startup --python qr_uv_fragmentation.py -- <file.blend> <object> [outdir]
"""
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if len(args) < 2:
    raise SystemExit("usage: ... -- <file.blend> <object> [outdir]")
SRC, OBJ_NAME = args[0], args[1]
OUT_DIR = args[2] if len(args) > 2 else None

bpy.ops.wm.open_mainfile(filepath=SRC)
obj = bpy.data.objects.get(OBJ_NAME)
if obj is None:
    raise SystemExit("object %r not found" % OBJ_NAME)

mesh = obj.data
print("OBJECT %r verts=%d polys=%d" % (obj.name, len(mesh.vertices), len(mesh.polygons)))

uv = mesh.uv_layers.active or (mesh.uv_layers[0] if mesh.uv_layers else None)
if uv is None:
    raise SystemExit("no UV layer")

# Count UV islands: connected components of polygons that share UV coordinates at shared vertices.
# Two polygons belong to the same island when they share an EDGE whose UVs agree at both ends.
edge_faces = {}
for poly in mesh.polygons:
    loops = list(poly.loop_indices)
    verts = list(poly.vertices)
    n = len(verts)
    for i in range(n):
        j = (i + 1) % n
        a, b = verts[i], verts[j]
        key = (min(a, b), max(a, b))
        ua = uv.data[loops[i]].uv
        ub = uv.data[loops[j]].uv
        edge_faces.setdefault(key, []).append((poly.index, (round(ua.x, 5), round(ua.y, 5)),
                                                          (round(ub.x, 5), round(ub.y, 5))))

# Union-find over polygons, joined only where an edge's UVs match on both sides.
parent = list(range(len(mesh.polygons)))


def find(x):
    while parent[x] != x:
        parent[x] = parent[parent[x]]
        x = parent[x]
    return x


def union(a, b):
    ra, rb = find(a), find(b)
    if ra != rb:
        parent[rb] = ra


seam_edges = 0
for key, entries in edge_faces.items():
    if len(entries) < 2:
        continue
    first = entries[0]
    for other in entries[1:]:
        uvs_match = (first[1] == other[1] and first[2] == other[2]) or \
                    (first[1] == other[2] and first[2] == other[1])
        if uvs_match:
            union(first[0], other[0])
        else:
            seam_edges += 1

islands = {}
for poly in mesh.polygons:
    islands.setdefault(find(poly.index), []).append(poly.index)

sizes = sorted((len(v) for v in islands.values()), reverse=True)
print("UV_ISLANDS %d" % len(islands))
print("UV_SEAM_EDGES %d" % seam_edges)
print("ISLAND_SIZES top10 %s" % sizes[:10])
if sizes:
    total = sum(sizes)
    print("LARGEST_ISLAND %.1f%% of %d faces" % (100.0 * sizes[0] / total, total))
    # How many islands hold 90% of the faces? A high number means a heavily fragmented atlas.
    acc = 0
    for i, s in enumerate(sizes):
        acc += s
        if acc >= 0.9 * total:
            print("ISLANDS_FOR_90PCT %d" % (i + 1))
            break

if OUT_DIR:
    os.makedirs(OUT_DIR, exist_ok=True)
    for o in bpy.data.objects:
        if o.type == "MESH":
            o.hide_render = (o is not obj)
    obj.hide_viewport = False

    pts = [obj.matrix_world @ v.co for v in mesh.vertices]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    centre = (lo + hi) * 0.5
    size = hi - lo
    radius = max(size) * 0.5

    world = bpy.data.worlds.new("W")
    bpy.context.scene.world = world
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.08, 0.08, 0.09, 1)
    world.node_tree.nodes["Background"].inputs[1].default_value = 0.6
    for name, offset, energy in (("key", (1.8, -2.4, 2.0), 900.0),
                                 ("fill", (-2.4, -1.4, 0.6), 350.0),
                                 ("rim", (0.4, 2.6, 1.6), 600.0)):
        ld = bpy.data.lights.new(name, type="AREA")
        ld.energy = energy
        ld.size = 2.5
        o = bpy.data.objects.new(name, ld)
        o.location = centre + Vector(offset)
        bpy.context.scene.collection.objects.link(o)

    scene = bpy.context.scene
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 700
    scene.render.resolution_y = 950
    cam_data = bpy.data.cameras.new("cam")
    cam_data.type = "ORTHO"
    cam_data.ortho_scale = radius * 2.4
    cam = bpy.data.objects.new("cam", cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam

    for view, direction, scale in (("head", Vector((-0.42, -0.88, 0.1)), 0.5),
                                   ("front", Vector((0.0, -1.0, 0.0)), 2.4)):
        target = Vector((centre.x, centre.y, lo.z + size.z * 0.86)) if view == "head" else centre
        cam_data.ortho_scale = radius * scale
        cam.location = target + direction.normalized() * (radius * 3.0)
        look = (cam.location - target).normalized()
        cam.rotation_euler = look.to_track_quat("Z", "Y").to_euler()
        scene.render.filepath = os.path.join(OUT_DIR, "source-%s.png" % view)
        bpy.ops.render.render(write_still=True)
        print("RENDERED %s" % scene.render.filepath, flush=True)

print("DONE_FRAG")
