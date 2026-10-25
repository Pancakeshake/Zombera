"""Sample the basecolor under specific helmet faces, to separate a flat TEXTURE from a flat UV island.

    blender -b clothes-fit/helmet/case-tex-build62.blend --python AgentScripts/helmet/probe_face_texture.py -- --tag M
"""

import sys

import bpy
import numpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
tag = "M"
if "--tag" in args:
    tag = args[args.index("--tag") + 1]
obj = bpy.data.objects["Swat Helmet_%s" % tag]
mesh = obj.data
uv = mesh.uv_layers.active
image = None
for mat in mesh.materials:
    if mat and mat.use_nodes:
        for node in mat.node_tree.nodes:
            if node.type == "TEX_IMAGE" and node.image and node.image.name.endswith("basecolor_1024.png"):
                image = node.image
if image is None:
    raise SystemExit("basecolor image not found")
w, h = image.size
pixels = numpy.array(image.pixels[:], dtype=numpy.float32).reshape((h, w, 4))

for face_index in (422, 140, 423, 420, 279, 412):
    if face_index >= len(mesh.polygons):
        continue
    poly = mesh.polygons[face_index]
    uvs = [uv.data[i].uv for i in poly.loop_indices]
    u0, u1 = min(q.x for q in uvs), max(q.x for q in uvs)
    v0, v1 = min(q.y for q in uvs), max(q.y for q in uvs)
    samples = []
    for a in range(21):
        for b in range(21):
            u = u0 + (u1 - u0) * a / 20.0
            v = v0 + (v1 - v0) * b / 20.0
            x = min(w - 1, max(0, int(u * w)))
            y = min(h - 1, max(0, int(v * h)))
            samples.append(float(pixels[y, x, :3].mean()))
    arr = numpy.asarray(samples)
    print("FACE %3d uv %.4f..%.4f x %.4f..%.4f  lum min %.3f mean %.3f max %.3f std %.4f"
          % (face_index, u0, u1, v0, v1, float(arr.min()), float(arr.mean()),
             float(arr.max()), float(arr.std())))
