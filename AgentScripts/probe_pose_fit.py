"""Does the fit survive the animation?

Everything fitted so far was measured at the rest pose. A garment that looks right standing still and
interpenetrates the body as the rig moves is not a finished asset, and no earlier round tested this.

For each garment, samples the rig's action at N frames and reports, per frame:
  inside   - garment vertices more than 2 mm inside the body
  worst    - deepest penetration
  stretch  - worst edge length against its rest length

Read-only.

Run:
  blender --background <blend> --python AgentScripts/probe_pose_fit.py -- 5
"""

import sys

import bpy
from mathutils.bvhtree import BVHTree

argv = sys.argv
frames_n = int(argv[argv.index("--") + 1]) if "--" in argv else 5

dg_ctx = bpy.context.evaluated_depsgraph_get()


def evaluated(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    verts = [mw @ v.co for v in me.vertices]
    tris = [tuple(p.vertices) for p in me.polygons]
    ev.to_mesh_clear()
    return verts, tris


def body_of(obj):
    rig = next((m.object for m in obj.modifiers if m.type == "ARMATURE" and m.object), None)
    if rig is None:
        return None, None
    body = next((o for o in bpy.data.objects
                 if o.type == "MESH" and o.parent is rig and o.name.startswith("UMA_Human")), None)
    return rig, body


# group garments by the rig they belong to
pairs = []
for obj in bpy.data.objects:
    if obj.type != "MESH" or not any(c.name.startswith("Weighted_Optimised_Clothes") for c in obj.users_collection):
        continue
    rig, body = body_of(obj)
    if rig is not None and body is not None:
        pairs.append((obj, rig, body))

print("garments found: %d" % len(pairs))
by_rig = {}
for obj, rig, body in pairs:
    by_rig.setdefault(rig.name, (rig, body))[0]
    by_rig[rig.name] = (rig, body)

for rig_name, (rig, body) in sorted(by_rig.items()):
    action = rig.animation_data.action if rig.animation_data else None
    start, end = (int(action.frame_range[0]), int(action.frame_range[1])) if action else (1, 1)
    print("=" * 100)
    print("%s  body %s  action %s  frames %d..%d" % (rig_name, body.name,
          action.name if action else "NONE", start, end))
    print("=" * 100)

    # rest lengths of every garment, at the current (rest) pose
    rest = {}
    for obj, r, b in pairs:
        if r is not rig:
            continue
        verts, tris = evaluated(obj)
        rest[obj.name] = (verts, [((e.vertices[0], e.vertices[1]),
                                   (verts[e.vertices[0]] - verts[e.vertices[1]]).length)
                                  for e in obj.data.edges])

    count = max(1, frames_n)
    for i in range(count):
        frame = start + int(round((end - start) * (i / max(1, count - 1)))) if count > 1 else start
        bpy.context.scene.frame_set(frame)
        bpy.context.view_layer.update()
        bverts, btris = evaluated(body)
        bvh = BVHTree.FromPolygons(bverts, btris, all_triangles=False)
        print("  frame %4d" % frame)
        for obj, r, b in pairs:
            if r is not rig:
                continue
            verts, tris = evaluated(obj)
            inside = 0
            worst = 0.0
            for p in verts:
                loc, nor, _idx, dist = bvh.find_nearest(p, 1.0)
                if loc is None:
                    continue
                s = (p - loc).dot(nor)
                if s < -0.002:
                    inside += 1
                    worst = max(worst, -s)
            rverts, rest_edges = rest[obj.name]
            # Judge stretch on edges long enough to carry shape. A 2 mm rest edge reaching 18 mm is a x9
            # ratio and a 16 mm absolute move - the same trap that made the trousers look like x2094 in
            # round 10. Report both the floored worst and how many edges are actually stretched.
            worst_stretch = 0.0
            stretched = 0
            for (a, c), len0 in rest_edges:
                if len0 < 0.005:
                    continue
                ratio = (verts[a] - verts[c]).length / len0
                if ratio > 2.0:
                    stretched += 1
                worst_stretch = max(worst_stretch, ratio)
            print("    %-16s inside %4d/%4d  worst %.4f m  stretch x%.2f (%d edges over x2)"
                  % (obj.name, inside, len(verts), worst, worst_stretch, stretched))
print("PROBE_DONE")
