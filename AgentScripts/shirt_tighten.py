"""Craft a TIGHT, realistic fit without wrecking the openings.

The fitted shirt still balloons: the conform pass used `wrap_mode='OUTSIDE'`, which only pushes vertices
that are INSIDE the body back out, so every vertex that was already outside -- the whole baggy belly and
the flared sleeve tips -- was left exactly where it was. 'ON_SURFACE' is the mode that actually pulls the
fabric IN: every vertex lands at exactly `offset` from the body.

That is right for the torso and sleeves and WRONG for the openings. Pulling the collar band onto the neck
flattens the neckband into a crease, and pulling the hem tight onto the hips removes the hem's flare. So
the shrinkwrap is modulated by a vertex group that fades to zero over the top of the garment, which is
what a shrinkwrap modifier's `vertex_group` is for. The apertures keep their own shape; everything below
is pulled onto the body.

Usage:
    blender --background --factory-startup --python shirt_tighten.py --
        --src <blend> --out <dir> [--body UMA_Human_Male] [--garment Shirt_Final]
        [--offset 0.012] [--protect-top 0.07] [--ramp 0.05] [--bands 12]
"""
import argparse
import json
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
raw = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser(prog="shirt_tighten")
p.add_argument("--src", required=True)
p.add_argument("--out", required=True)
p.add_argument("--body", default="UMA_Human_Male")
p.add_argument("--garment", default="Shirt_Final")
p.add_argument("--name", default=None)
p.add_argument("--offset", type=float, default=0.012)
p.add_argument("--strength", type=float, default=0.55,
               help="how far toward the body to pull, 0..1. A shrinkwrap modifier's vertex_group "
                    "modulates INFLUENCE, so a weight below 1 blends part-way instead of projecting "
                    "onto the surface -- full strength collapses the garment into body paint")
p.add_argument("--protect-top", type=float, default=0.07, dest="protect_top",
               help="metres at the top of the garment kept at full freedom (the collar band)")
p.add_argument("--ramp", type=float, default=0.05, help="metres over which the protection fades out")
p.add_argument("--min-clearance", type=float, default=0.0, dest="min_clearance",
               help="deprecated no-op; OUTSIDE mode cannot set a floor (see --floor-target)")
p.add_argument("--floor-target", type=float, default=0.010, dest="floor_target",
               help="guaranteed minimum signed clearance in metres, applied only where it is violated")
p.add_argument("--floor-ramp", type=float, default=0.004, dest="floor_ramp",
               help="how far under target a vertex must be before the floor pulls it fully")
p.add_argument("--bands", type=int, default=12)
opts = p.parse_args(raw)

os.makedirs(opts.out, exist_ok=True)


def say(t):
    print(t, flush=True)


bpy.ops.wm.open_mainfile(filepath=opts.src)
body = bpy.data.objects.get(opts.body)
g = bpy.data.objects.get(opts.garment)
if body is None or g is None:
    raise SystemExit("need body %r and garment %r" % (opts.body, opts.garment))
if opts.name:
    g.name = opts.name
    g.data.name = opts.name

mw = g.matrix_world
pts = [mw @ v.co for v in g.data.vertices]
z_hi, z_lo = max(q.z for q in pts), min(q.z for q in pts)
say("TGT garment=%s verts=%d z %.4f..%.4f" % (g.name, len(pts), z_lo, z_hi))

bmw = body.matrix_world
bp = [bmw @ v.co for v in body.data.vertices]


def band_half(z0, z1, xmax=0.26):
    qs = [q for q in bp if z0 <= q.z < z1 and abs(q.x) < xmax]
    if not qs:
        return None
    return (max(q.x for q in qs) - min(q.x for q in qs)) / 2.0


def report_fit(tag):
    rows = []
    say("TGT --- %s ---" % tag)
    for i in range(opts.bands):
        z0 = z_lo + i * (z_hi - z_lo) / opts.bands
        z1 = z0 + (z_hi - z_lo) / opts.bands
        bh = band_half(z0, z1)
        gq = [q for q in pts if z0 <= q.z < z1]
        if bh is None or len(gq) < 3:
            continue
        gh = (max(q.x for q in gq) - min(q.x for q in gq)) / 2.0
        rows.append({"z0": round(z0, 3), "z1": round(z1, 3), "body_half": round(bh, 4),
                     "garment_half": round(gh, 4), "margin": round(gh - bh, 4)})
        say("TGT   z %.3f..%.3f body_half=%.4f garment_half=%.4f margin=%+.4f %s"
            % (z0, z1, bh, gh, gh - bh, "OK" if gh - bh > 0 else "INTERSECTS"))
    tot = sum(r["margin"] for r in rows) / max(1, len(rows))
    say("TGT   mean margin=%+.4f over %d bands" % (tot, len(rows)))
    return rows


before = report_fit("BEFORE")

# --- conform group: 1 everywhere, fading to 0 across the collar band -----------
GRP = "ConformWeight"
vg = g.vertex_groups.get(GRP) or g.vertex_groups.new(name=GRP)
vg.remove(range(len(pts)))
cut_full = z_hi - opts.protect_top
cut_zero = cut_full - opts.ramp
weights = []
for i, q in enumerate(pts):
    if q.z >= cut_full:
        w = 0.0
    elif q.z <= cut_zero:
        w = 1.0
    else:
        t = (cut_full - q.z) / max(1e-6, opts.ramp)
        w = t * t * (3.0 - 2.0 * t)
    weights.append((i, w * opts.strength))
protect = [w for _, w in weights]        # kept for the clearance floor, which must not move the collar
for i, w in weights:
    if w > 0.0:
        vg.add([i], w, "REPLACE")
nz = sum(1 for _, w in weights if w > 0)
say("TGT %r: %d/%d verts weighted, max influence %.2f (full below z=%.3f, zero above z=%.3f)"
    % (GRP, nz, len(pts), opts.strength, cut_zero, cut_full))

# --- shrinkwrap ON_SURFACE ----------------------------------------------------
bpy.ops.object.select_all(action="DESELECT")
g.select_set(True)
bpy.context.view_layer.objects.active = g
for m in list(g.modifiers):
    if m.type == "SHRINKWRAP":
        g.modifiers.remove(m)
sm = g.modifiers.new("Tighten", "SHRINKWRAP")
sm.target = body
sm.wrap_method = "NEAREST_SURFACEPOINT"
sm.wrap_mode = "ON_SURFACE"
sm.offset = opts.offset
sm.vertex_group = GRP
try:
    sm.use_project_x = sm.use_project_y = sm.use_project_z = False
except AttributeError:
    pass
bpy.ops.object.modifier_apply(modifier=sm.name)

# --- clearance floor ----------------------------------------------------------
# MEASURED PROBLEM: after the pass above, 809 of 3086 vertices sit within 2 mm of the skin and the closest
# is 0.1 mm away. Nothing is INSIDE, so `wrap_mode='OUTSIDE'` cannot help -- that mode only pushes vertices
# that are already through the surface, which is why an OUTSIDE floor pass changed this measurement by
# exactly nothing. `ON_SURFACE` is the mode that can set a floor, but applied everywhere it collapses the
# garment into body paint.
#
# So it is applied ONLY where the clearance is already too small: the signed distance to the skin is
# measured per vertex with a BVH, a group is built from how far under target each vertex is, and the
# ON_SURFACE pass is driven by that group. Vertices that already have room are not in the group and keep
# the silhouette the previous pass produced.
if opts.floor_target > 0.0:
    from mathutils.bvhtree import BVHTree

    _dg = bpy.context.evaluated_depsgraph_get()
    _ev = body.evaluated_get(_dg)
    _bm = _ev.to_mesh()
    _bv = [body.matrix_world @ v.co for v in _bm.vertices]
    _bp = [list(pp.vertices) for pp in _bm.polygons]
    _tree = BVHTree.FromPolygons(_bv, _bp, all_triangles=False, epsilon=0.0)
    _ev.to_mesh_clear()

    _pts = [g.matrix_world @ v.co for v in g.data.vertices]
    signed = []
    for q in _pts:
        loc, nrm, idx, dist = _tree.find_nearest(q)
        if loc is None:
            signed.append(1.0)
        else:
            signed.append(dist if (q - loc).dot(nrm) >= 0.0 else -dist)
    signed_sorted = sorted(signed)
    under = [i for i, d in enumerate(signed) if d < opts.floor_target]
    say("TGT clearance: min=%+.5f p05=%+.5f median=%+.5f | under %.4f = %d/%d"
        % (signed_sorted[0], signed_sorted[int(len(signed) * 0.05)],
           signed_sorted[len(signed) // 2], opts.floor_target, len(under), len(signed)))

    if under:
        # Push each grazing vertex along the body's own surface normal, in Python, rather than asking a
        # second shrinkwrap to do it. MEASURED: an ON_SURFACE floor pass reported moving 1318 vertices by
        # up to 5.9 mm and left the minimum clearance at 0.00010 m and the median at 0.01356 m -- i.e. it
        # displaced vertices without making any of them further from the skin, which is useless. Doing the
        # move explicitly is deterministic and can be verified in the same run.
        inv = g.matrix_world.inverted()
        moved_total = 0
        for _pass in range(3):
            _now = [g.matrix_world @ v.co for v in g.data.vertices]
            fixed = 0
            for i in under:
                q = _now[i]
                loc, nrm, idx, dist = _tree.find_nearest(q)
                if loc is None or nrm is None:
                    continue
                s = dist if (q - loc).dot(nrm) >= 0.0 else -dist
                if s >= opts.floor_target:
                    continue
                frac = (opts.floor_target - s) / max(1e-6, opts.floor_ramp)
                frac = 1.0 if frac > 1.0 else (0.0 if frac < 0.0 else frac)
                frac *= protect[i]          # never move the protected collar band
                if frac <= 0.0:
                    continue
                goal = loc + nrm * opts.floor_target
                g.data.vertices[i].co = inv @ (q + (goal - q) * frac)
                fixed += 1
            moved_total += fixed
            say("TGT   floor pass %d: adjusted %d verts" % (_pass + 1, fixed))
            if fixed == 0:
                break
        g.data.update()
        say("TGT clearance floor: explicit normal push on %d candidate verts (%d adjustments)"
            % (len(under), moved_total))
    else:
        say("TGT clearance floor: nothing under %.4f, skipped" % opts.floor_target)

pts_after = [g.matrix_world @ v.co for v in g.data.vertices]
moved = sum(1 for a, b in zip(pts, pts_after) if (a - b).length > 1e-5)
dmax = max(((a - b).length for a, b in zip(pts, pts_after)), default=0.0)
say("TGT shrinkwrap ON_SURFACE offset=%.4f: moved=%d/%d worst=%.4f m"
    % (opts.offset, moved, len(pts), dmax))

pts = pts_after
after = report_fit("AFTER")

# Re-fetch by NAME: applying the modifier rebuilds the object's data and the earlier reference is stale,
# so `vertex_groups.remove(vg)` raises "DeformGroup not in object" after all the work has been done.
vg_stale = g.vertex_groups.get(GRP)
if vg_stale is not None:
    g.vertex_groups.remove(vg_stale)
    say("TGT removed the temporary %r group" % GRP)
else:
    say("TGT note: %r was already gone" % GRP)

out_blend = os.path.join(opts.out, "%s.blend" % g.name)
bpy.ops.wm.save_as_mainfile(filepath=out_blend)
with open(os.path.join(opts.out, "tighten.json"), "w", encoding="utf-8") as fh:
    json.dump({"src": opts.src, "out": out_blend, "offset": opts.offset,
               "protect_top": opts.protect_top, "ramp": opts.ramp,
               "moved": moved, "worst_move": round(dmax, 5),
               "before": before, "after": after}, fh, indent=2)

b = [r["margin"] for r in before]
a = [r["margin"] for r in after]
say("TGT SUMMARY mean margin %.4f -> %.4f | min %.4f -> %.4f | intersecting %d -> %d -> %s"
    % (sum(b) / max(1, len(b)), sum(a) / max(1, len(a)), min(b) if b else 0,
       min(a) if a else 0, sum(1 for x in b if x <= 0), sum(1 for x in a if x <= 0), out_blend))
print("DONE_TIGHTEN")
