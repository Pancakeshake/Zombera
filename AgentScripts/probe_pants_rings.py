"""Where are the trousers' waist and ankle rings, against the bones they should sit on?

The user asked for the bottom of the trousers at LeftFoot / RightFoot and the top at Hips:LowerBack. This measures
the gap rather than assuming place_pants already lands there: it finds the three boundary rings (waist plus two
ankles), reports each ring's centre, and compares it with the landmark it is supposed to line up with.

Read-only.

Run:
  blender --background <blend> --python AgentScripts/probe_pants_rings.py -- Camo_Pants_M Camo_Pants_F
"""

import os
import sys

import bpy
from mathutils import Vector

_HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, r"A:\Zombera\scripts\blender")

argv = sys.argv
names = argv[argv.index("--") + 1:] if "--" in argv else ["Camo_Pants_M"]


def evaluated(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    verts = [mw @ v.co for v in me.vertices]
    tris = [tuple(p.vertices) for p in me.polygons]
    ev.to_mesh_clear()
    return verts, tris


for name in names:
    obj = bpy.data.objects.get(name)
    if obj is None:
        print("%s MISSING" % name)
        continue
    rig = next((m.object for m in obj.modifiers if m.type == "ARMATURE" and m.object), None)
    body = next(o for o in bpy.data.objects
                if o.type == "MESH" and o.parent is rig and o.name.startswith("UMA_Human"))
    mw = rig.matrix_world
    bones = rig.data.bones
    landmarks = {}
    for key, bone in (("LowerBack", "LowerBack"), ("LeftFoot", "LeftFoot"), ("RightFoot", "RightFoot")):
        b = bones.get(bone)
        if b is not None:
            landmarks[key] = mw @ b.head_local

    verts, tris = evaluated(obj)
    use = {}
    for tri in tris:
        k = len(tri)
        for a in range(k):
            i, j = tri[a], tri[(a + 1) % k]
            key = (i, j) if i < j else (j, i)
            use[key] = use.get(key, 0) + 1
    adjacency = {}
    for tri in tris:
        k = len(tri)
        for a in range(k):
            i, j = tri[a], tri[(a + 1) % k]
            adjacency.setdefault(i, set()).add(j)
            adjacency.setdefault(j, set()).add(i)
    boundary = set()
    for (i, j), count in use.items():
        if count == 1:
            boundary.add(i)
            boundary.add(j)
    seen = set()
    rings = []
    for start in sorted(boundary):
        if start in seen:
            continue
        stack = [start]
        seen.add(start)
        comp = []
        while stack:
            v = stack.pop()
            comp.append(v)
            for nb in adjacency[v]:
                if nb in boundary and nb not in seen:
                    seen.add(nb)
                    stack.append(nb)
        rings.append(sorted(comp))

    print("=" * 96)
    print("%s   %d verts, %d boundary rings" % (name, len(verts), len(rings)))
    print("=" * 96)
    stats = []
    for ring in rings:
        pts = [verts[i] for i in ring]
        centre = sum(pts, Vector((0.0, 0.0, 0.0))) / len(pts)
        radius = sum((p - centre).length for p in pts) / len(pts)
        stats.append((centre, radius, ring))
    stats.sort(key=lambda s: -s[0].z)
    for tag, (centre, radius, ring) in zip(["top / waist", "mid", "mid", "bottom"], stats):
        print("  %-12s %3d verts  centre (%+.4f, %+.4f, %+.4f)  radius %.4f"
              % (tag, len(ring), centre.x, centre.y, centre.z, radius))
    for key in ("LowerBack", "LeftFoot", "RightFoot"):
        if key in landmarks:
            p = landmarks[key]
            print("  bone %-10s (%+.4f, %+.4f, %+.4f)" % (key, p.x, p.y, p.z))
    if stats:
        top = stats[0][0]
        if "LowerBack" in landmarks:
            lb = landmarks["LowerBack"]
            print("  waist vs LowerBack: dz %+.4f, dxy (%.4f, %.4f)"
                  % (top.z - lb.z, top.x - lb.x, top.y - lb.y))
        bottom = stats[-1][0]
        for key in ("LeftFoot", "RightFoot"):
            if key in landmarks:
                f = landmarks[key]
                print("  lowest ring vs %-9s: dz %+.4f, dxy (%.4f, %.4f)"
                      % (key, bottom.z - f.z, bottom.x - f.x, bottom.y - f.y))
    print()
print("PROBE_DONE")
