"""SOLVE the rigid transform that turns the pipeline's glove placement into the artist's, and verify it.

The artist's placement is not a tuning exercise: it is one rigid transform of the same authored tube. Measured
against the pipeline's own output it fits to well under a millimetre, which is why freezing it works - and why
checking it works is possible at all.

WHAT IS SOLVED. The rigid transform (R, t) minimising the sum of squared distances between the pipeline's placed
glove and the reference glove, by iterated nearest-point Kabsch. Rotation is reported about the reference's own
centroid, because a transform about a centroid composes with a translation without the two fighting each other:

    p -> c + R (p - c) + t

and that (axis, degrees, t) triple is exactly what `--glove-place` takes, so the solved numbers go straight into
the item row with nothing to re-derive.

VERIFYING is the same run against a NEW pipeline output: the residual must stay at the solve's residual. If it
grows, the placement drifted - which is what happens when the mesh is re-remeshed under a frozen transform, since
the placer seats on the cuff rim and a new remesh has a different rim.

    blender --background <fitted.blend> --python AgentScripts\\solve_glove_place.py -- \
        --object Swat_Gloves_M --reference clothes-fit/glove-position.blend \
        --reference-object Swat_Gloves_M.002 [--write clothes-fit/glove-place.txt]
"""
import argparse
import os
import sys

import bpy
import numpy as np
from mathutils import Matrix, Vector

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
parser = argparse.ArgumentParser()
parser.add_argument("--object", default="Swat_Gloves_M")
parser.add_argument("--reference", required=True)
parser.add_argument("--reference-object", required=True)
parser.add_argument("--write", default="", help="append the solved --glove-place value to this file")
parser.add_argument("--rounds", type=int, default=12)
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


def island_near(pts, polys, target):
    """The connected shell of `pts` nearest `target`: the fit puts BOTH gloves in one object."""
    adj = {}
    for poly in polys:
        for k in range(len(poly)):
            a, b = poly[k], poly[(k + 1) % len(poly)]
            adj.setdefault(a, set()).add(b)
            adj.setdefault(b, set()).add(a)
    seen, best = set(), None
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
        c = sum((pts[i] for i in comp), Vector()) / len(comp)
        d = (c - target).length
        if best is None or d < best[0]:
            best = (d, comp)
    return best[1]


def kabsch(src, dst):
    """Least-squares rotation + translation taking src onto dst (both Nx3)."""
    cs, cd = src.mean(axis=0), dst.mean(axis=0)
    h = (src - cs).T @ (dst - cd)
    u, _s, vt = np.linalg.svd(h)
    d = np.sign(np.linalg.det(vt.T @ u.T))
    r = vt.T @ np.diag([1.0, 1.0, d]) @ u.T
    return r, cd - r @ cs


ob = bpy.data.objects.get(opt.object)
if ob is None:
    raise SystemExit("no object %r in this file" % opt.object)
spts, spolys = geometry(ob)

path = os.path.abspath(opt.reference)
bpy.ops.wm.append(filepath=os.path.join(path, "Object", opt.reference_object),
                  directory=os.path.join(path, "Object") + os.sep, filename=opt.reference_object)
bpy.context.view_layer.update()
rob = bpy.data.objects.get(opt.reference_object)
if rob is None:
    raise SystemExit("append produced no object %r" % opt.reference_object)
rpts, rpolys = geometry(rob)

rna = np.array([[p.x, p.y, p.z] for p in rpts])
rc = Vector(rna.mean(axis=0))
idx = island_near(spts, spolys, rc)
sna = np.array([[spts[i].x, spts[i].y, spts[i].z] for i in idx])
print("SOURCE    %-22s island %d verts" % (opt.object, len(sna)))
print("REFERENCE %-22s %d verts, centroid (%.3f, %.3f, %.3f)" % (opt.reference_object, len(rna), rc.x, rc.y, rc.z))

# ICP: pair each moved source point with its nearest reference point, fit, and accumulate. The meshes are the same
# glove, so this converges in a handful of rounds; it is iterated because a sculpt moves the surface the pairing
# looks at, and a single pass would fold that deformation into the rotation.
r_tot, t_tot = np.eye(3), np.zeros(3)
resid = None
for _round in range(opt.rounds):
    moved = sna @ r_tot.T + t_tot
    near = np.empty_like(moved)
    for i, p in enumerate(moved):
        near[i] = rna[np.argmin(((rna - p) ** 2).sum(axis=1))]
    r_inc, t_inc = kabsch(moved, near)
    r_tot = r_inc @ r_tot
    t_tot = r_inc @ t_tot + t_inc
    resid = np.sqrt((((sna @ r_tot.T + t_tot) - near) ** 2).sum(axis=1).mean())

c0 = sna.mean(axis=0)                                   # the placed glove's own centroid, world
t_about_c = r_tot @ c0 + t_tot - c0                     # same rotation, expressed about that centroid
angle = np.degrees(np.arccos(max(-1.0, min(1.0, (np.trace(r_tot) - 1.0) / 2.0))))
axis = np.array([r_tot[2, 1] - r_tot[1, 2], r_tot[0, 2] - r_tot[2, 0], r_tot[1, 0] - r_tot[0, 1]])
if np.linalg.norm(axis) < 1e-9:
    axis = np.array([0.0, 0.0, 1.0])
else:
    axis = axis / np.linalg.norm(axis)

print("SOLVED    %.2f deg about (%.4f, %.4f, %.4f), then (%.2f, %.2f, %.2f) mm"
      % (angle, axis[0], axis[1], axis[2], t_about_c[0] * 1000, t_about_c[1] * 1000, t_about_c[2] * 1000))
print("RESIDUAL  %.3f mm rms over %d vertices, axis about the placed glove's own centroid (%.3f, %.3f, %.3f)"
      % (resid * 1000.0, len(sna), c0[0], c0[1], c0[2]))
value = "%.4f,%.4f,%.4f,%.3f,%.5f,%.5f,%.5f" % (axis[0], axis[1], axis[2], angle,
                                               t_about_c[0], t_about_c[1], t_about_c[2])
print("GLOVE_PLACE %s" % value)
if opt.write:
    with open(opt.write, "a") as out:
        out.write("%s  residual %.3f mm\n" % (value, resid * 1000.0))
    print("WROTE %s" % opt.write)
