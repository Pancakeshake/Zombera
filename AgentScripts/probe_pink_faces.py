"""Find which faces of a garment render PINK and where their texels live.

A magenta/pink triangle on a boot that looks otherwise correct is not a fit problem: the fit moves
vertices, never UVs or images. This walks every face, samples the material's base-colour image at
the face's UV centroid, and reports the faces whose texel is pink - with the image name, the UV and
the face centre - so the defect can be named (a UV island baked onto a placeholder patch, a stray
face mapped outside its island, or a source image that simply has pink in it).

  blender --background <file.blend> --python AgentScripts/probe_pink_faces.py -- --object "Swat Boots_M"

Read-only.
"""

import argparse
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--object", default="Swat Boots_M")
p.add_argument("--limit", type=int, default=12)
opts = p.parse_args(args)

obj = bpy.data.objects[opts.object]
me = obj.data
mw = obj.matrix_world
uv = me.uv_layers.active
print("PINK %s  verts=%d faces=%d uv_layers=%s materials=%s"
      % (opts.object, len(me.vertices), len(me.polygons),
         [l.name for l in me.uv_layers], [m.name if m else None for m in me.materials]))


def base_image(mat):
    if mat is None or not mat.use_nodes:
        return None
    for node in mat.node_tree.nodes:
        if node.type == "BSDF_PRINCIPLED":
            for link in node.inputs["Base Color"].links:
                src = link.from_node
                if src.type == "TEX_IMAGE" and src.image:
                    return src.image
    for node in mat.node_tree.nodes:
        if node.type == "TEX_IMAGE" and node.image:
            return node.image
    return None


for slot, mat in enumerate(me.materials):
    img = base_image(mat)
    if img is None:
        print("  slot %d %s: no image texture" % (slot, mat.name if mat else None))
        continue
    w, h = img.size
    px = list(img.pixels)
    print("  slot %d %-24s image '%s' %dx%d" % (slot, mat.name, img.name, w, h))
    pink = []
    for poly in me.polygons:
        if poly.material_index != slot:
            continue
        us = [uv.data[li].uv for li in poly.loop_indices]
        u = sum(v.x for v in us) / len(us)
        v = sum(v.y for v in us) / len(us)
        x = min(w - 1, max(0, int(u * w)))
        y = min(h - 1, max(0, int(v * h)))
        i = (y * w + x) * 4
        r, g, b = px[i], px[i + 1], px[i + 2]
        if r > 0.45 and b > 0.30 and g < 0.55 * min(r, b):
            q = mw @ poly.center
            pink.append((poly.index, u, v, r, g, b, q, poly.area))
    print("     pink texel faces: %d of %d" % (len(pink), len(me.polygons)))
    for (fi, u, v, r, g, b, q, area) in pink[:opts.limit]:
        print("     face %4d uv (%.4f, %.4f) rgb (%.2f, %.2f, %.2f) centre (%.3f, %.3f, %.3f) area %.6f"
              % (fi, u, v, r, g, b, q.x, q.y, q.z, area))
    if pink:
        us = [t[1] for t in pink]
        vs = [t[2] for t in pink]
        print("     pink uv range u %.4f..%.4f  v %.4f..%.4f" % (min(us), max(us), min(vs), max(vs)))
        print("     pink world range x %.3f..%.3f y %.3f..%.3f z %.3f..%.3f"
              % (min(t[6].x for t in pink), max(t[6].x for t in pink),
                 min(t[6].y for t in pink), max(t[6].y for t in pink),
                 min(t[6].z for t in pink), max(t[6].z for t in pink)))
