"""Every mesh object in the file, biggest first, with the things that say whether it was edited by hand.

Written because a hand-sculpted garment has no marker in the file: the tell is a vertex count that differs from
what the pipeline last wrote, or an object the pipeline never made. Run it on a blend the artist saved and compare
the counts against the build that produced it.

    blender --background <file.blend> --python AgentScripts\\probe_mesh_objects.py -- [--min 150] [--like glove]
"""
import argparse
import sys

import bpy

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
parser = argparse.ArgumentParser()
parser.add_argument("--min", type=int, default=150, help="smallest vertex count to print")
parser.add_argument("--like", default="", help="only names containing this (case-insensitive)")
opt = parser.parse_args(argv)

print("MESHES")
count = 0
for ob in sorted((o for o in bpy.data.objects if o.type == "MESH"), key=lambda o: -len(o.data.vertices)):
    verts = len(ob.data.vertices)
    if verts < opt.min:
        continue
    if opt.like and opt.like.lower() not in ob.name.lower():
        continue
    count += 1
    islands = 0
    try:
        import bmesh
        bm = bmesh.new()
        bm.from_mesh(ob.data)
        seen = set()
        for v in bm.verts:
            if v.index in seen:
                continue
            islands += 1
            stack = [v]
            seen.add(v.index)
            while stack:
                current = stack.pop()
                for edge in current.link_edges:
                    other = edge.other_vert(current)
                    if other.index not in seen:
                        seen.add(other.index)
                        stack.append(other)
        bm.free()
    except Exception as exc:                       # a probe must report, not fail
        islands = -1
        print("  (island count failed: %s)" % exc)
    print("  %-30s %6d v %6d f %2d island(s)  mods=%s  colls=%s"
          % (ob.name, verts, len(ob.data.polygons), islands,
             [m.type for m in ob.modifiers] or "-", [c.name for c in ob.users_collection]))
print("  %d object(s) over %d vertices" % (count, opt.min))
