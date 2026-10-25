"""Find an object by name in whatever blend is opened, and say where it sits next to each BODY.

Written for the glove question: an authored glove is either already on a hand (then the fit must not place it)
or somewhere else entirely (then it must be), and the number that decides is the distance from the object's
own centre to each body's hand.

    blender --background <file.blend> --python AgentScripts\\probe_object_lookup.py -- --name Swat_Gloves_H_Poly
"""
import sys

import bpy
from mathutils import Vector

name_filter = ""
args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
for i, token in enumerate(args):
    if token == "--name" and i + 1 < len(args):
        name_filter = args[i + 1]

print("FILE %s" % bpy.data.filepath)
hits = [ob for ob in bpy.data.objects if name_filter.lower() in ob.name.lower()]
print("MATCHES %d for %r" % (len(hits), name_filter))
for ob in hits:
    print("  %s  type=%s  verts=%s polys=%s  parent=%s  modifiers=%s  users_collection=%s"
          % (ob.name, ob.type,
             len(ob.data.vertices) if ob.type == "MESH" else "-",
             len(ob.data.polygons) if ob.type == "MESH" else "-",
             ob.parent.name if ob.parent else None,
             [m.type for m in ob.modifiers],
             [c.name for c in ob.users_collection]))
    print("     hide_viewport=%s hide_render=%s  loc=%s  scale=%s"
          % (ob.hide_viewport, ob.hide_render,
             tuple(round(v, 4) for v in ob.location), tuple(round(v, 4) for v in ob.scale)))
    if ob.type == "MESH":
        matrix = ob.matrix_world
        pts = [matrix @ v.co for v in ob.data.vertices]
        if pts:
            lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
            hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
            centre = (lo + hi) * 0.5
            print("     world bbox  x %.4f..%.4f  y %.4f..%.4f  z %.4f..%.4f" %
                  (lo.x, hi.x, lo.y, hi.y, lo.z, hi.z))
            print("     centre %.4f %.4f %.4f   size %.4f x %.4f x %.4f" %
                  (centre.x, centre.y, centre.z, hi.x - lo.x, hi.y - lo.y, hi.z - lo.z))
            # ISLANDS: a glove is normally 2 (one per hand)
            parent = list(range(len(pts)))
            def find(a):
                while parent[a] != a:
                    parent[a] = parent[parent[a]]
                    a = parent[a]
                return a
            for poly in ob.data.polygons:
                vs = list(poly.vertices)
                for k in range(len(vs) - 1):
                    ra, rb = find(vs[k]), find(vs[k + 1])
                    if ra != rb:
                        parent[rb] = ra
            groups = {}
            for i in range(len(pts)):
                groups.setdefault(find(i), []).append(i)
            print("     %d island(s)" % len(groups))
            for idx, group in enumerate(sorted(groups.values(), key=len, reverse=True)[:4]):
                c = sum((pts[i] for i in group), Vector()) / len(group)
                print("        island %d  %4d verts  centroid %.4f %.4f %.4f" %
                      (idx, len(group), c.x, c.y, c.z))
            print("     uv layers: %s" % [l.name for l in ob.data.uv_layers])

# WHERE THE HANDS ARE, for each body in the file
for body in bpy.data.objects:
    if body.type != "MESH" or "UMA_Human" not in body.name:
        continue
    rig = body.parent
    print("BODY %s  parent=%s" % (body.name, rig.name if rig else None))
    if rig is None or rig.type != "ARMATURE":
        continue
    mw = rig.matrix_world
    for bone in ("LeftHand", "RightHand", "LeftArm", "RightArm"):
        for b in rig.data.bones:
            if b.name == bone:
                head = mw @ b.head
                print("   %-10s head %.4f %.4f %.4f" % (bone, head.x, head.y, head.z))
