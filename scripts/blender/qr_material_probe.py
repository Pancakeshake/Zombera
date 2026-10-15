"""Probe a .blend for the material/UV state a re-projection would need.

Reports, for the named objects: UV layers and their coordinate range, material slots, every image
texture on those materials (size, packed state, colour space), and the node links - so it is clear
what a UV map has to serve and whether the textures are still available after a remesh.

Usage: blender -b --factory-startup --python qr_material_probe.py -- <file.blend> [obj1 obj2 ...]
"""
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if not args:
    raise SystemExit("usage: ... -- <file.blend> [objects...]")
path = args[0]
wanted = args[1:] or None

bpy.ops.wm.open_mainfile(filepath=path)
print("FILE %s" % path)

targets = [bpy.data.objects.get(n) for n in wanted] if wanted else \
    [o for o in bpy.data.objects if o.type == "MESH"]
targets = [t for t in targets if t is not None]

for o in targets:
    print("=" * 70)
    print("OBJECT %r verts=%d polys=%d" % (o.name, len(o.data.vertices), len(o.data.polygons)))
    print("  hide_render=%s  materials=%s" % (o.hide_render, [m.name if m else None for m in o.data.materials]))

    if o.data.uv_layers:
        for uv in o.data.uv_layers:
            us = [d.uv[0] for d in uv.data]
            vs = [d.uv[1] for d in uv.data]
            span = (max(us) - min(us)) + (max(vs) - min(vs))
            print("  UV %-10r loops=%d u=[%.4f..%.4f] v=[%.4f..%.4f] %s"
                  % (uv.name, len(uv.data), min(us), max(us), min(vs), max(vs),
                     "MEANINGFUL" if span > 0.01 else "DEGENERATE"))
    else:
        print("  UV <none>")

    for m in o.data.materials:
        if not m:
            continue
        print("  MATERIAL %r use_nodes=%s users=%d" % (m.name, m.use_nodes, m.users))
        if not m.use_nodes:
            continue
        for n in m.node_tree.nodes:
            if n.type == "TEX_IMAGE" and n.image:
                img = n.image
                print("    TEX node=%-20r image=%-16r size=%s packed=%s colorspace=%s"
                      % (n.name, img.name, tuple(img.size), bool(img.packed_file),
                         img.colorspace_settings.name))
        for l in m.node_tree.links:
            print("    LINK %s.%s -> %s.%s"
                  % (l.from_node.name, l.from_socket.name, l.to_node.name, l.to_socket.name))

print("DONE_PROBE")
