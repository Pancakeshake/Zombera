"""List a .blend's collection tree and, optionally, the meshes inside matching collections.

Stage 1 and 2 of the retopo pipeline both take objects BY NAME, so the first thing any run needs is the
exact set of names under the section being worked on -- plus enough per-mesh numbers (density, UV layers,
materials, textures) to know whether the source can be retopologised and baked at all.

Usage:
    blender --background --factory-startup --python blend-outline.py -- <file.blend> [--tree] [--match SUBSTR] [--max N]
"""
import os
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if not args:
    raise SystemExit("usage: ... -- <file.blend> [--tree] [--match SUBSTR] [--max N]")

PATH = args[0]
TREE = "--tree" in args
ALL = "--all" in args
MATCH = None
MAX = 400
if "--match" in args:
    MATCH = args[args.index("--match") + 1].lower()
if "--max" in args:
    MAX = int(args[args.index("--max") + 1])

bpy.ops.wm.open_mainfile(filepath=PATH)

print("OUTLINE file=%s" % PATH)
print("OUTLINE objects=%d meshes=%d materials=%d images=%d collections=%d"
      % (len(bpy.data.objects), len(bpy.data.meshes), len(bpy.data.materials),
         len(bpy.data.images), len(bpy.data.collections)))


def walk(coll, depth):
    objs = list(coll.objects)
    kids = sorted(coll.children, key=lambda c: c.name)
    if TREE:
        print("OUTLINE %s%s  objs=%d  children=%d" % ("  " * depth, coll.name, len(objs), len(kids)))
    for k in kids:
        walk(k, depth + 1)


print("OUTLINE --- collection tree ---")
for c in sorted(bpy.data.collections, key=lambda c: c.name):
    if not any(c.name in p.children for p in bpy.data.collections):
        walk(c, 0)

# Scene-root objects that belong to no collection at all.
orphans = [o for o in bpy.context.scene.objects if not o.users_collection]
if orphans:
    print("OUTLINE --- scene-root objects with no collection (%d) ---" % len(orphans))
    for o in sorted(orphans, key=lambda o: o.name)[:MAX]:
        print("OUTLINE   %-40s type=%s" % (o.name, o.type))


def mesh_line(o):
    me = o.data
    tris = sum(len(p.vertices) - 2 for p in me.polygons)
    quads = sum(1 for p in me.polygons if len(p.vertices) == 4)
    uvs = [uv.name for uv in me.uv_layers]
    dims = o.dimensions
    return ("%-40s type=%-8s verts=%-7d polys=%-7d tris=%-7d quads=%-6d(%.0f%%) "
            "uv=%s dims=(%.3f, %.3f, %.3f) mats=%d"
            % (o.name, o.type, len(me.vertices), len(me.polygons), tris, quads,
               100.0 * quads / max(1, len(me.polygons)), uvs or "NONE",
               dims.x, dims.y, dims.z, len(o.material_slots)))


if ALL:
    print("OUTLINE --- every object ---")
    for o in sorted(bpy.data.objects, key=lambda o: o.name):
        colls = ",".join(c.name for c in o.users_collection) or "<none>"
        if o.type != "MESH":
            print("OUTLINE   %-38s type=%-9s colls=%s" % (o.name, o.type, colls))
            continue
        me = o.data
        tris = sum(len(p.vertices) - 2 for p in me.polygons)
        quads = sum(1 for p in me.polygons if len(p.vertices) == 4)
        uvs = [uv.name for uv in me.uv_layers]
        dims = o.dimensions
        mats = [s.material.name if s.material else None for s in o.material_slots]
        print("OUTLINE   %-38s type=MESH verts=%-6d polys=%-6d tris=%-6d quads=%-5d(%.0f%%) "
              "uv=%s dims=(%.3f, %.3f, %.3f)"
              % (o.name, len(me.vertices), len(me.polygons), tris, quads,
                 100.0 * quads / max(1, len(me.polygons)), uvs or "NONE",
                 dims.x, dims.y, dims.z))
        print("OUTLINE   %-38s   colls=%s  parent=%s  mods=%s  mats=%s"
              % ("", colls, o.parent.name if o.parent else None,
                 [m.type for m in o.modifiers], mats))

if MATCH:
    print("OUTLINE --- objects in collections matching %r ---" % MATCH)
    seen = []
    for c in sorted(bpy.data.collections, key=lambda c: c.name):
        if MATCH not in c.name.lower():
            continue
        print("OUTLINE collection %r (%d objects)" % (c.name, len(c.objects)))
        for o in sorted(c.objects, key=lambda o: o.name):
            if o.type != "MESH":
                print("OUTLINE   %-40s type=%s" % (o.name, o.type))
                continue
            print("OUTLINE   " + mesh_line(o))
            seen.append(o)
    print("OUTLINE matched mesh count=%d" % len(seen))

print("DONE_OUTLINE")
