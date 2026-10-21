"""Measure a garment's sleeve axis and aperture state, in world space.

The pipeline's first fork is "does this source need posing before it can be cut?". That is decided
by the sleeve axis: a T-posed shirt runs its sleeves along +/-X, an A-posed one runs them ~44 deg
below horizontal (the UMA bind pose). This reports the axis per side by PCA on the sleeve verts, so
the answer is a number rather than an impression, plus bbox / density / boundary-loop count.

Usage:
    blender --background --factory-startup --python probe_garment_pose.py -- <file.blend>
        [--objs Name1,Name2] [--all] [--sleeve-frac 0.45]
"""
import sys

import bmesh
import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if not args:
    raise SystemExit("usage: ... -- <file.blend> [--objs A,B] [--all]")


def opt(name, default=None):
    return args[args.index(name) + 1] if name in args else default


PATH = args[0]
WANT = opt("--objs")
ALL = "--all" in args
SLEEVE_FRAC = float(opt("--sleeve-frac", "0.45"))

bpy.ops.wm.open_mainfile(filepath=PATH)

if WANT:
    names = [n.strip() for n in WANT.split(",") if n.strip()]
    obs = [bpy.data.objects[n] for n in names if n in bpy.data.objects]
    missing = [n for n in names if n not in bpy.data.objects]
    if missing:
        print("POSE WARNING missing objects: %s" % missing)
elif ALL:
    obs = [o for o in bpy.data.objects if o.type == "MESH"]
else:
    obs = [o for o in bpy.data.objects if o.type == "MESH"]

print("POSE file=%s  objects=%d" % (PATH, len(obs)))

# UMA bind-pose arm direction, measured from the rig (see probe_rest_arm_pose.py).
APOSE_DEG = 43.73

for ob in obs:
    me = ob.data
    mw = ob.matrix_world
    tris = sum(len(p.vertices) - 2 for p in me.polygons)
    quads = sum(1 for p in me.polygons if len(p.vertices) == 4)
    wco = [mw @ v.co for v in me.vertices]
    mn = Vector((min(c.x for c in wco), min(c.y for c in wco), min(c.z for c in wco)))
    mx = Vector((max(c.x for c in wco), max(c.y for c in wco), max(c.z for c in wco)))

    print("POSE --- %s ---" % ob.name)
    print("POSE   verts=%d tris=%d quads=%.0f%% uv=%s mats=%d vgroups=%d mods=%s parent=%s"
          % (len(me.vertices), tris, 100.0 * quads / max(1, len(me.polygons)),
             [uv.name for uv in me.uv_layers], len(ob.material_slots),
             len(ob.vertex_groups), [m.type for m in ob.modifiers],
             ob.parent.name if ob.parent else None))
    print("POSE   world bbox min=(%.3f, %.3f, %.3f) max=(%.3f, %.3f, %.3f) size=(%.3f, %.3f, %.3f)"
          % (mn.x, mn.y, mn.z, mx.x, mx.y, mx.z, mx.x - mn.x, mx.y - mn.y, mx.z - mn.z))

    # boundary loops
    bm = bmesh.new()
    bm.from_mesh(me)
    boundary = [e for e in bm.edges if len(e.link_faces) == 1]
    # trace boundary loops
    adj = {}
    for e in boundary:
        for v in e.verts:
            adj.setdefault(v.index, []).append(e)
    loops = []
    used = set()
    for e in boundary:
        if e.index in used:
            continue
        comp = []
        stack = [e]
        used.add(e.index)
        while stack:
            cur = stack.pop()
            comp.append(cur)
            for v in cur.verts:
                for ne in adj.get(v.index, []):
                    if ne.index not in used:
                        used.add(ne.index)
                        stack.append(ne)
        loops.append(comp)
    loops.sort(key=len, reverse=True)
    print("POSE   boundary_edges=%d boundary_loops=%d sizes=%s"
          % (len(boundary), len(loops), [len(l) for l in loops[:8]]))
    for i, comp in enumerate(loops[:8]):
        vs = {v for e in comp for v in e.verts}
        ps = [mw @ v.co for v in vs]
        zs = [p.z for p in ps]
        xs = [p.x for p in ps]
        print("POSE     loop[%d] edges=%-4d nverts=%-4d z=[%.3f..%.3f] x=[%+.3f..%+.3f]"
              % (i, len(comp), len(vs), min(zs), max(zs), min(xs), max(xs)))
    bm.free()

    # ---- sleeve axis by PCA on the outermost verts of each side -------------
    max_abs_x = max(abs(c.x) for c in wco)
    if max_abs_x <= 1e-6:
        continue
    for side, sign in (("LEFT(+x)", 1.0), ("RIGHT(-x)", -1.0)):
        pts = [c for c in wco if sign * c.x > SLEEVE_FRAC * max_abs_x]
        if len(pts) < 12:
            print("POSE   %s sleeve: only %d verts past %.2f*max -- no sleeve on this side"
                  % (side, len(pts), SLEEVE_FRAC))
            continue
        n = float(len(pts))
        c0 = Vector((sum(p.x for p in pts) / n, sum(p.y for p in pts) / n, sum(p.z for p in pts) / n))
        # covariance
        sxx = sxy = sxz = syy = syz = szz = 0.0
        for p in pts:
            d = p - c0
            sxx += d.x * d.x; sxy += d.x * d.y; sxz += d.x * d.z
            syy += d.y * d.y; syz += d.y * d.z; szz += d.z * d.z
        # power iteration for the dominant eigenvector
        v = Vector((sign, 0.0, 0.0))
        for _ in range(64):
            nv = Vector((sxx * v.x + sxy * v.y + sxz * v.z,
                         sxy * v.x + syy * v.y + syz * v.z,
                         sxz * v.x + syz * v.y + szz * v.z))
            if nv.length < 1e-12:
                break
            v = nv.normalized()
        axis = v if v.x * sign > 0 else -v
        ang = abs(__import__("math").degrees(__import__("math").asin(max(-1.0, min(1.0, axis.z)))))
        # extent along the axis, and the cuff centre (the far end)
        ts = [ (p - c0).dot(axis) for p in pts ]
        cuff = [p for p, t in zip(pts, ts) if t > 0.75 * max(ts)]
        cn = float(len(cuff))
        cc = Vector((sum(p.x for p in cuff) / cn, sum(p.y for p in cuff) / cn, sum(p.z for p in cuff) / cn))
        print("POSE   %s sleeve verts=%d axis=(%+.3f, %+.3f, %+.3f)  %.2f deg below horizontal"
              % (side, len(pts), axis.x, axis.y, axis.z, ang))
        print("POSE   %s cuff centre=(%+.3f, %+.3f, %+.3f)  (UMA A-pose arm = %.2f deg)"
              % (side, cc.x, cc.y, cc.z, APOSE_DEG))

print("DONE_POSE")
