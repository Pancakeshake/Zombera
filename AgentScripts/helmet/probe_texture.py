"""Inspect the fitted helmet's materials, image bindings and UV layout. READ-ONLY.

    blender -b clothes-fit/build62/steps/04-fit/fitted.blend --python AgentScripts/helmet/probe_texture.py -- --tag M
"""

import sys

import bpy
import numpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
tag = "M"
if "--tag" in args:
    tag = args[args.index("--tag") + 1]
name = args[args.index("--object") + 1] if "--object" in args else ("Swat Helmet_%s" % tag)
obj = bpy.data.objects[name]
mesh = obj.data
print("OBJECT %s verts %d polys %d uv_layers %s"
      % (name, len(mesh.vertices), len(mesh.polygons), [uv.name for uv in mesh.uv_layers]))

for slot_index, mat in enumerate(mesh.materials):
    print("MATSLOT %d %r use_nodes=%s" % (slot_index, mat.name if mat else None,
                                          getattr(mat, "use_nodes", None)))
    if mat is None:
        continue
    images = []
    if mat.use_nodes:
        for node in mat.node_tree.nodes:
            if node.type == "TEX_IMAGE" and node.image:
                img = node.image
                images.append((node.name, img))
                print("  TEX node %-18s image %-42r size %s filepath %r packed %s"
                      % (node.name, img.name, tuple(img.size), img.filepath,
                         bool(img.packed_file)))
        for link in mat.node_tree.links:
            if link.to_node.type == "BSDF_PRINCIPLED":
                src = link.from_node
                label = src.image.name if getattr(src, "image", None) else src.name
                print("  LINK %-24s <- %s" % (link.to_socket.name, label))
    for node_name, img in images:
        if img.size[0] == 0:
            continue
        try:
            pixels = numpy.array(img.pixels[:], dtype=numpy.float32)
            pixels = pixels.reshape((-1, 4))
            rgb = pixels[:, :3]
            alpha = pixels[:, 3]
            lum = rgb.mean(axis=1)
            print("  IMGPIX %-40s alpha>0 %.1f%%  lum<0.02 %.1f%%  lum p05 %.3f p50 %.3f"
                  % (img.name, 100.0 * float((alpha > 0.0).mean()),
                     100.0 * float((lum < 0.02).mean()),
                     float(numpy.percentile(lum, 5)), float(numpy.percentile(lum, 50))))
        except Exception as exc:  # noqa: BLE001 - diagnostic only
            print("  IMGPIX %s failed: %s" % (img.name, exc))

# UV layout: area, bbox, degenerate faces, coarse tile occupancy.
uv = mesh.uv_layers.active
if uv is None:
    print("UV none")
    raise SystemExit(0)
uvs = [loop.uv.copy() for loop in uv.data]
xs = [q.x for q in uvs]
ys = [q.y for q in uvs]
total = 0.0
degenerate = 0
grid = set()
for poly in mesh.polygons:
    loops = [uv.data[i].uv for i in poly.loop_indices]
    area = 0.0
    for k in range(len(loops)):
        a, b = loops[k], loops[(k + 1) % len(loops)]
        area += a.x * b.y - b.x * a.y
    area = abs(area) * 0.5
    if area < 1e-12:
        degenerate += 1
    total += area
    cx = sum(q.x for q in loops) / len(loops)
    cy = sum(q.y for q in loops) / len(loops)
    grid.add((int(cx * 32), int(cy * 32)))
print("UV bounds x %.4f..%.4f y %.4f..%.4f  total_area %.4f  faces %d  degenerate %d  "
      "tiles32 %d / %d"
      % (min(xs), max(xs), min(ys), max(ys), total, len(mesh.polygons), degenerate,
         len(grid), 32 * 32))
