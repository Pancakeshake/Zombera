"""Boot anatomy + foot frame, for building a boot placement that actually encloses the foot.

Dumps, for one boot island of a source garment: horizontal centroid and extents per z band (so the
shaft can be told from the sole), and the body's own foot frame - ankle position, toe direction and the
foot's extents along and across that direction.

Read-only.

  blender --background <file.blend> --python AgentScripts/probe_boot_anatomy.py -- \
      --boots Camo_boots --body UMA_Human_Male --bands 12
"""

import argparse
import json
import math
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--boots", default="Camo_boots")
p.add_argument("--body", default="UMA_Human_Male")
p.add_argument("--bands", type=int, default=12)
p.add_argument("--json", default=None)
opts = p.parse_args(args)


def world_points(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    out = [mw @ v.co for v in me.vertices]
    ev.to_mesh_clear()
    return out


def islands(me):
    adj = [[] for _ in me.vertices]
    for e in me.edges:
        a, b = e.vertices
        adj[a].append(b)
        adj[b].append(a)
    seen = [False] * len(me.vertices)
    comps = []
    for s in range(len(me.vertices)):
        if seen[s]:
            continue
        stack = [s]
        seen[s] = True
        comp = []
        while stack:
            v = stack.pop()
            comp.append(v)
            for n in adj[v]:
                if not seen[n]:
                    seen[n] = True
                    stack.append(n)
        comps.append(comp)
    return comps


boots = bpy.data.objects[opts.boots]
body = bpy.data.objects[opts.body]
rig = body.parent if (body.parent and body.parent.type == "ARMATURE") else None
if rig is None:
    rig = next((o for o in bpy.data.objects if o.type == "ARMATURE"), None)


def bone_head(name):
    b = rig.data.bones.get(name)
    return rig.matrix_world @ b.head_local if b else None


pts = world_points(boots)
comps = sorted(islands(boots.data), key=len, reverse=True)
report = {"boots": boots.name, "body": body.name,
          "bones": {n: [round(c, 5) for c in bone_head(n)] if bone_head(n) else None
                    for n in ("LeftFoot", "LeftToeBase", "RightFoot", "RightToeBase",
                              "LeftLeg", "RightLeg")},
          "islands": []}

for gi, comp in enumerate(comps):
    if len(comp) < 50:
        continue
    bpts = [pts[i] for i in comp]
    zlo = min(q.z for q in bpts)
    zhi = max(q.z for q in bpts)
    bands = []
    n = opts.bands
    for b in range(n):
        a0 = zlo + (zhi - zlo) * b / n
        a1 = zlo + (zhi - zlo) * (b + 1) / n
        band = [q for q in bpts if a0 - 1e-9 <= q.z <= a1 + 1e-9]
        if not band:
            continue
        cx = sum(q.x for q in band) / len(band)
        cy = sum(q.y for q in band) / len(band)
        bands.append({"z0": round(a0, 4), "z1": round(a1, 4), "n": len(band),
                      "cx": round(cx, 4), "cy": round(cy, 4),
                      "x": [round(min(q.x for q in band), 4), round(max(q.x for q in band), 4)],
                      "y": [round(min(q.y for q in band), 4), round(max(q.y for q in band), 4)]})
    report["islands"].append({"verts": len(comp), "z": [round(zlo, 4), round(zhi, 4)], "bands": bands})

# --- the body's foot frame -------------------------------------------------------------------------
idx_to_name = {g.index: g.name for g in body.vertex_groups}


def dominant(v):
    best, best_w = None, -1.0
    for g in v.groups:
        if g.weight > best_w:
            best, best_w = g.group, g.weight
    return idx_to_name.get(best)


mw = body.matrix_world
report["feet"] = {}
for side, foot_bone, toe_bone, groups in (
        ("L", "LeftFoot", "LeftToeBase", {"LeftFoot", "LeftToeBase"}),
        ("R", "RightFoot", "RightToeBase", {"RightFoot", "RightToeBase"})):
    fp = [mw @ v.co for v in body.data.vertices if dominant(v) in groups]
    if not fp:
        continue
    ankle = bone_head(foot_bone)
    toe = bone_head(toe_bone)
    direction = (toe - ankle)
    direction.z = 0.0
    direction.normalize()
    across = Vector((-direction.y, direction.x, 0.0))
    along = [(q - ankle).dot(direction) for q in fp]
    side_v = [(q - ankle).dot(across) for q in fp]
    report["feet"][side] = {
        "verts": len(fp),
        "ankle": [round(c, 5) for c in ankle],
        "toe": [round(c, 5) for c in toe],
        "dir": [round(c, 4) for c in direction],
        "yaw_deg": round(math.degrees(math.atan2(direction.x, -direction.y)), 2),
        "length_along": round(max(along) - min(along), 4),
        "along_range": [round(min(along), 4), round(max(along), 4)],
        "width_across": round(max(side_v) - min(side_v), 4),
        "across_range": [round(min(side_v), 4), round(max(side_v), 4)],
        "z": [round(min(q.z for q in fp), 4), round(max(q.z for q in fp), 4)],
        "centroid": [round(sum(q[i] for q in fp) / len(fp), 5) for i in range(3)],
    }

print("ANATOMY_JSON_BEGIN")
print(json.dumps(report, indent=1))
print("ANATOMY_JSON_END")
if opts.json:
    with open(opts.json, "w", encoding="utf-8") as fh:
        json.dump(report, fh, indent=1)
