# Why did a remesh come out bigger/shifted than its source? Measure islands and real surface distance.
# The bake guard compares world BOUNDING BOXES, which a single stray island inflates. This reports what
# the boxes cannot: connected components with their own extents, and nearest-surface distance both ways.
# Usage: blender --background --factory-startup <blend> --python AgentScripts/probe_remesh_fit.py -- <target> <source>
import sys

import bmesh
import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
TARGET, SOURCE = argv[0], argv[1]

bpy.context.view_layer.update()


def world_bm(obj):
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bm.transform(obj.matrix_world)
    bm.verts.ensure_lookup_table()
    return bm


def islands(bm):
    seen = set()
    out = []
    for v in bm.verts:
        if v.index in seen:
            continue
        stack = [v]
        group = []
        seen.add(v.index)
        while stack:
            cur = stack.pop()
            group.append(cur)
            for e in cur.link_edges:
                other = e.other_vert(cur)
                if other.index not in seen:
                    seen.add(other.index)
                    stack.append(other)
        out.append(group)
    return out


def report(name, obj):
    bm = world_bm(obj)
    pts = [v.co for v in bm.verts]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    print("%s|verts=%d|faces=%d|world_size=%s|world_min=%s|world_max=%s"
          % (name, len(bm.verts), len(bm.faces),
             tuple(round(v, 4) for v in (hi - lo)),
             tuple(round(v, 4) for v in lo), tuple(round(v, 4) for v in hi)))
    groups = islands(bm)
    print("  ISLANDS|%d" % len(groups))
    groups.sort(key=len, reverse=True)
    for i, grp in enumerate(groups[:8]):
        gp = [v.co for v in grp]
        g_lo = Vector((min(p.x for p in gp), min(p.y for p in gp), min(p.z for p in gp)))
        g_hi = Vector((max(p.x for p in gp), max(p.y for p in gp), max(p.z for p in gp)))
        print("    island[%d] verts=%d size=%s centre=%s"
              % (i, len(grp), tuple(round(v, 4) for v in (g_hi - g_lo)),
                 tuple(round(v, 4) for v in ((g_lo + g_hi) * 0.5))))
    if len(groups) > 8:
        print("    ... %d more islands" % (len(groups) - 8))
    return bm


t = bpy.data.objects.get(TARGET)
s = bpy.data.objects.get(SOURCE)
if t is None or s is None:
    raise SystemExit("need both %r and %r" % (TARGET, SOURCE))

bm_t = report("TARGET %s" % TARGET, t)
bm_s = report("SOURCE %s" % SOURCE, s)

tree_t = BVHTree.FromBMesh(bm_t)
tree_s = BVHTree.FromBMesh(bm_s)


def distances(bm, tree, label):
    ds = []
    for v in bm.verts:
        hit = tree.find_nearest(v.co)
        if hit and hit[0] is not None:
            ds.append((v.co - hit[0]).length)
    if not ds:
        print("  %s no hits" % label)
        return
    ds.sort()
    n = len(ds)
    print("  %s n=%d median=%.5f p90=%.5f p99=%.5f max=%.5f"
          % (label, n, ds[n // 2], ds[int(n * 0.9)], ds[int(n * 0.99)], ds[-1]))


distances(bm_t, tree_s, "DIST target->source")
distances(bm_s, tree_t, "DIST source->target")
print("PROBE_DONE")
