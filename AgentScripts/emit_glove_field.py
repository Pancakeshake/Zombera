"""CAPTURE a sculpted glove correction into a field document the pipeline can apply without the reference blend.

This is the one part that needs Blender and the artist's file. Everything downstream reads the JSON: no 310 MB
append inside a fit, no reference object, no runtime matching.

WHAT IT MEASURES. `deltas = reference - placed`, per vertex, after a rigid ICP that puts the two in one frame, and
only when the re-indexed face lists prove the two meshes are the same shell. If that proof fails, this script
refuses to write anything: a field written across mismatched topology is the shredded-glove bug stored as data,
and it would then be applied by every future build.

ORDER MATTERS AND IS SHARED WITH THE FIT. The island's vertices are taken in the MESH'S OWN INDEX ORDER
(`sorted(island)`) and the faces are re-indexed into that order. The fit applies the field to exactly that list,
so the signature computed here matches there and the deltas land on the vertices they were measured on.

    blender --background <placed.blend> --python AgentScripts\\emit_glove_field.py -- \
        --object Swat_Gloves_M --reference clothes-fit/glove-position.blend \
        --reference-object Swat_Gloves_M.002 --item "Swat_Gloves" --race male \
        --out scripts/complete-asset/glove-fields/swat-gloves.male.json
"""
import argparse
import collections
import json
import os
import sys

import bpy
import numpy as np
from mathutils import Vector

sys.path.insert(0, os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)),
                                                "..", "scripts", "blender")))
import glove_field   # noqa: E402

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
parser = argparse.ArgumentParser()
parser.add_argument("--object", default="Swat_Gloves_M")
parser.add_argument("--reference", required=True)
parser.add_argument("--reference-object", required=True)
parser.add_argument("--item", required=True)
parser.add_argument("--race", default="Human")
parser.add_argument("--out", required=True)
parser.add_argument("--rounds", type=int, default=10)
opt = parser.parse_args(argv)


def geometry(ob):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = ob.evaluated_get(dg)
    me = ev.to_mesh()
    mw = ob.matrix_world
    pts = [mw @ v.co for v in me.vertices]
    polys = [tuple(p.vertices) for p in me.polygons]
    ev.to_mesh_clear()
    return pts, polys


def kabsch(src, dst):
    cs, cd = src.mean(axis=0), dst.mean(axis=0)
    u, _s, vt = np.linalg.svd((src - cs).T @ (dst - cd))
    d = np.sign(np.linalg.det(vt.T @ u.T))
    r = vt.T @ np.diag([1.0, 1.0, d]) @ u.T
    return r, cd - r @ cs


def islands_of(tris):
    adj = collections.defaultdict(set)
    for face in tris:
        for k in range(len(face)):
            a, b = face[k], face[(k + 1) % len(face)]
            adj[a].add(b)
            adj[b].add(a)
    seen, out = set(), []
    for start in adj:
        if start in seen:
            continue
        stack, comp = [start], []
        seen.add(start)
        while stack:
            v = stack.pop()
            comp.append(v)
            for u in adj[v]:
                if u not in seen:
                    seen.add(u)
                    stack.append(u)
        out.append(comp)
    return out


src_ob = bpy.data.objects.get(opt.object)
if src_ob is None:
    raise SystemExit("no object %r in this file" % opt.object)
pts, tris = geometry(src_ob)

path = os.path.abspath(opt.reference)
bpy.ops.wm.append(filepath=os.path.join(path, "Object", opt.reference_object),
                  directory=os.path.join(path, "Object") + os.sep, filename=opt.reference_object)
bpy.context.view_layer.update()
ref_ob = bpy.data.objects.get(opt.reference_object)
if ref_ob is None:
    raise SystemExit("append produced no object %r" % opt.reference_object)
rpts, rpolys = geometry(ref_ob)

ref_ctr = Vector((float(np.mean([p.x for p in rpts])), float(np.mean([p.y for p in rpts])),
                  float(np.mean([p.z for p in rpts]))))
islands = islands_of(tris)
use = min(islands, key=lambda c: ((sum((pts[i] for i in c), Vector()) / len(c)) - ref_ctr).length)
order = sorted(use)                                   # the mesh's own order, shared with the fit
rank_of = {g: r for r, g in enumerate(order)}
mine = [pts[i] for i in order]
mine_tris = sorted(tuple(sorted(rank_of[i] for i in face)) for face in tris if all(i in rank_of for i in face))
their_tris = sorted(tuple(sorted(face)) for face in rpolys)
if mine_tris != their_tris:
    raise SystemExit("REFUSING to write a field: topology differs (%d faces against %d, %d verts against %d). "
                     "A field written across mismatched topology would be applied to the wrong vertices."
                     % (len(mine_tris), len(their_tris), len(order), len(rpts)))

src = np.array([[p.x, p.y, p.z] for p in mine])
ref = np.array([[p.x, p.y, p.z] for p in rpts])
r_tot, t_tot = np.eye(3), ref.mean(axis=0) - src.mean(axis=0)
for _round in range(opt.rounds):
    moved = src @ r_tot.T + t_tot
    near = np.empty_like(moved)
    for i, p in enumerate(moved):
        near[i] = ref[np.argmin(((ref - p) ** 2).sum(axis=1))]
    r_inc, t_inc = kabsch(moved, near)
    r_tot = r_inc @ r_tot
    t_tot = r_inc @ t_tot + t_inc
aligned = src @ r_tot.T + t_tot
deltas = ref[:len(aligned)] - aligned
resid = float(np.sqrt((deltas ** 2).sum(axis=1).mean()))

doc = glove_field.make_field(
    opt.item, opt.race, [tuple(p) for p in mine],
    [tuple(int(i) for i in face) for face in mine_tris],
    [tuple(float(c) for c in d) for d in deltas],
    provenance={"object": opt.object, "reference": os.path.basename(opt.reference),
                "reference_object": opt.reference_object, "placed_blend": bpy.data.filepath,
                "topology": "identical", "icp_rms_m": round(resid, 6),
                "captured": __import__("datetime").date.today().isoformat()})
glove_field.save_field(opt.out, doc)
worst = float(np.sqrt((deltas ** 2).sum(axis=1)).max())
print("CAPTURED %s  signature %s  %d vertex/vertices  icp rms %.3f mm  worst %.1f mm"
      % (opt.out, doc["signature"], doc["count"], resid * 1000.0, worst * 1000.0))
print("WROTE %s (%d bytes)" % (opt.out, os.path.getsize(opt.out)))
