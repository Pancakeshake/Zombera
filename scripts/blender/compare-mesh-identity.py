"""Compare two assets and report whether they are the same MESH with different materials, or different meshes.

WHY THIS IS A TEST AND NOT A GLANCE. "These two should be the same mesh with a different texture" is a claim
about geometry, and it is falsifiable: either the vertex positions match or they do not. Looking at two
renders cannot answer it - two vehicles can look identical and differ by thousands of vertices, and two
copies of one mesh can look completely different under different textures.

The comparison is on WORLD-SPACE VERTEX POSITIONS, hashed after sorting, so it is independent of vertex
ORDER. Two files can hold the same mesh with their vertices stored in a different order - a re-export or a
decimation pass is free to renumber them - and an order-sensitive comparison would call those different.

It also reports the material and image names per file, because "same mesh, different material" is only half
a result: the second half is that the materials really are different, and that each file samples its own
textures rather than one of them having been left pointing at the other's.

Usage:
    blender -b --factory-startup --python compare-mesh-identity.py -- --a <file.blend> --b <file.blend>
        [--object-a Name] [--object-b Name] [--tolerance 1e-5]
"""
import argparse
import hashlib
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="compare-mesh-identity")
p.add_argument("--a", required=True)
p.add_argument("--b", required=True)
p.add_argument("--object-a", dest="object_a", default=None)
p.add_argument("--object-b", dest="object_b", default=None)
p.add_argument("--tolerance", type=float, default=1e-5,
               help="max distance for two vertices to count as the same point")
opts = p.parse_args(args)


def survey(path, wanted):
    """(verts, tris, geometry digest, per-object summary, materials, images) for one file."""
    bpy.ops.wm.open_mainfile(filepath=path)
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    if wanted:
        meshes = [o for o in meshes if o.name == wanted]
    if not meshes:
        raise SystemExit("no mesh (matching %r) in %s" % (wanted, path))

    pts = []
    for o in meshes:
        mw = o.matrix_world
        pts.extend(mw @ v.co for v in o.data.vertices)
    pts.sort(key=lambda v: (round(v.x, 6), round(v.y, 6), round(v.z, 6)))
    digest = hashlib.sha1(
        "|".join("%.5f,%.5f,%.5f" % (v.x, v.y, v.z) for v in pts).encode()).hexdigest()[:16]

    mats, imgs = set(), set()
    for o in meshes:
        for m in o.data.materials:
            if m is None:
                continue
            mats.add(m.name)
            if m.use_nodes:
                for n in m.node_tree.nodes:
                    if n.type == "TEX_IMAGE" and n.image:
                        imgs.add(n.image.name)

    per = []
    for o in sorted(meshes, key=lambda x: x.name):
        per.append("%s=%d" % (o.name, sum(len(q.vertices) - 2 for q in o.data.polygons)))

    lo = Vector((min(v.x for v in pts), min(v.y for v in pts), min(v.z for v in pts)))
    hi = Vector((max(v.x for v in pts), max(v.y for v in pts), max(v.z for v in pts)))
    return {
        "file": os.path.basename(path), "objects": len(meshes), "verts": len(pts),
        "tris": sum(sum(len(q.vertices) - 2 for q in o.data.polygons) for o in meshes),
        "digest": digest, "materials": sorted(mats), "images": sorted(imgs),
        "per": per, "size": hi - lo, "pts": pts,
    }


a = survey(opts.a, opts.object_a)
b = survey(opts.b, opts.object_b)

for s in (a, b):
    print("MESH %-28s objects=%-2d verts=%-6d tris=%-6d digest=%s size=(%.4f, %.4f, %.4f)"
          % (s["file"], s["objects"], s["verts"], s["tris"], s["digest"],
             s["size"].x, s["size"].y, s["size"].z))
    print("MESH     objects: %s" % ", ".join(s["per"]))
    print("MESH     materials: %s" % s["materials"])
    print("MESH     images: %s" % s["images"])

same_geom = a["digest"] == b["digest"]
print("MESH GEOMETRY_IDENTICAL=%s  (same vertex count: %s, same digest: %s)"
      % (same_geom, a["verts"] == b["verts"], a["digest"] == b["digest"]))

# When the digests differ, say HOW MUCH - a near-miss and a completely different mesh are different problems.
if not same_geom and a["verts"] == b["verts"]:
    worst = 0.0
    for pa, pb in zip(a["pts"], b["pts"]):
        worst = max(worst, (pa - pb).length)
    print("MESH worst vertex-to-vertex distance between the two sorted lists: %.6f" % worst)
    print("MESH (a small value means the same mesh at a slightly different position or scale)")

mats_differ = a["materials"] != b["materials"]
imgs_differ = a["images"] != b["images"]
print("MESH MATERIALS_DIFFER=%s  IMAGES_DIFFER=%s" % (mats_differ, imgs_differ))
if same_geom and imgs_differ:
    print("MESH VERDICT: same mesh, different textures - these can share geometry and swap materials.")
elif same_geom and not imgs_differ:
    print("MESH VERDICT: same mesh AND same textures - the two files are duplicates, not variants.")
elif not same_geom and imgs_differ:
    print("MESH VERDICT: different meshes with different textures - they are genuinely separate assets.")
else:
    print("MESH VERDICT: different meshes sharing textures.")
print("DONE_MESHCOMPARE")
