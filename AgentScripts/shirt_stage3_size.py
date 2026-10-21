"""STAGE 3: SIZE -- scale and place a low-poly garment onto the UMA body, then measure the fit.

Fit is solved from LANDMARKS measured off the body, not by eye:

  * `z_neck` -- the narrowest torso cross-section between the chest and the jaw. That is the neck, and
                the collar belongs just below it. (Searching all the way to the crown finds the top of
                the SKULL instead, which is narrower still -- that put z_neck at 1.950 and produced a
                scale of 1.05 where the true one is ~0.83.)
  * `z_hem`  -- a fraction of body height (default 0.50, hip level).

WHY THE SCALE IS NOT UNIFORM. A garment modelled on one figure will not share another's proportions.
This shirt's collar-to-hem span wants a vertical scale of ~0.83, but at that scale its hem radius
(0.218*0.83 = 0.18) is INSIDE the body's 0.21 half-width hip -- a uniform scale cannot satisfy length
and circumference at once. Vertical scale is therefore set by the length constraint and the horizontal
scale by the circumference constraint, solved as the largest ratio (body_half + clearance) / garment_half
over the torso bands, so no band can end up inside the body. Only ever GROWS: shrinking to fit would put
fabric under the skin.

NOTE: this never writes the master. It appends the garment from its own blend and saves to its own
directory with a JSON report, so the fit can be judged before anything is kept.

Usage:
    blender --background --factory-startup --python shirt_stage3_size.py --
        --master <master.blend> --garment <garment.blend> --out <dir>
        [--body UMA_Human_Male] [--obj Shirt_Lo] [--hem-frac 0.50] [--clearance 0.012]
        [--conform] [--offset 0.015] [--skin]
"""
import argparse
import json
import os
import sys

import bmesh
import bpy
from mathutils import Vector

argv = sys.argv
raw = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser(prog="shirt_stage3_size")
p.add_argument("--master", required=True)
p.add_argument("--garment", required=True)
p.add_argument("--out", required=True)
p.add_argument("--body", default="UMA_Human_Male")
p.add_argument("--obj", default="Shirt_Lo")
p.add_argument("--name", default="Shirt_Fit")
p.add_argument("--hem-frac", type=float, default=0.50, dest="hem_frac")
p.add_argument("--clearance", type=float, default=0.012)
p.add_argument("--neck-lo", type=float, default=1.55, dest="neck_lo")
p.add_argument("--neck-hi", type=float, default=1.85, dest="neck_hi")
p.add_argument("--torso-xmax", type=float, default=0.26, dest="torso_xmax")
p.add_argument("--conform", action="store_true")
p.add_argument("--offset", type=float, default=0.015)
p.add_argument("--skin", action="store_true")
opts = p.parse_args(raw)

os.makedirs(opts.out, exist_ok=True)


def say(t):
    print(t, flush=True)


bpy.ops.wm.open_mainfile(filepath=opts.master)
body = bpy.data.objects.get(opts.body)
if body is None:
    raise SystemExit("no body object %r in %s" % (opts.body, opts.master))
bmw = body.matrix_world
bp = [bmw @ v.co for v in body.data.vertices]
z_all = [q.z for q in bp]
z_top, z_bot = max(z_all), min(z_all)
say("S3 body=%s verts=%d height=%.3f (z %.3f..%.3f)" % (body.name, len(bp), z_top - z_bot, z_bot, z_top))


def band(z0, z1, xmax=None):
    """Torso-only cross-section. xmax keeps the A-posed arms and hands out of the measurement."""
    xm = opts.torso_xmax if xmax is None else xmax
    qs = [q for q in bp if z0 <= q.z < z1 and abs(q.x) < xm]
    if not qs:
        return None
    x0, x1 = min(q.x for q in qs), max(q.x for q in qs)
    y0, y1 = min(q.y for q in qs), max(q.y for q in qs)
    return {"n": len(qs), "x0": x0, "x1": x1, "y0": y0, "y1": y1,
            "cx": (x0 + x1) / 2, "cy": (y0 + y1) / 2, "half": (x1 - x0) / 2}


# --- neck ---------------------------------------------------------------------
z_neck, best = None, None
z = opts.neck_lo
while z < opts.neck_hi:
    b = band(z, z + 0.02, xmax=0.15)
    if b and b["n"] >= 6:
        if best is None or (b["x1"] - b["x0"]) < best[1]:
            best = (z + 0.01, b["x1"] - b["x0"])
    z += 0.02
if best is None:
    raise SystemExit("could not locate the neck in [%.2f, %.2f]" % (opts.neck_lo, opts.neck_hi))
z_neck = best[0]
say("S3 z_neck=%.3f (narrowest section width=%.3f, searched %.2f..%.2f)"
    % (z_neck, best[1], opts.neck_lo, opts.neck_hi))

z_hem = z_bot + opts.hem_frac * (z_top - z_bot)
say("S3 z_hem=%.3f (hem-frac %.2f of height)" % (z_hem, opts.hem_frac))

# --- append the garment -------------------------------------------------------
with bpy.data.libraries.load(opts.garment, link=False) as (src, dst):
    dst.objects = [opts.obj]
new = [o for o in dst.objects if o is not None]
for o in new:
    bpy.context.scene.collection.objects.link(o)
if not new:
    raise SystemExit("could not append %r from %s" % (opts.obj, opts.garment))
g = new[0]
g.name = opts.name
g.data.name = opts.name
g.parent = None
say("S3 garment=%s verts=%d faces=%d" % (g.name, len(g.data.vertices), len(g.data.polygons)))

# --- garment landmarks --------------------------------------------------------
bm = bmesh.new()
bm.from_mesh(g.data)
bm.verts.ensure_lookup_table()
boundary = [e for e in bm.edges if len(e.link_faces) == 1]
adj = {}
for e in boundary:
    for v in e.verts:
        adj.setdefault(v.index, []).append(e)
loops, used = [], set()
for e in boundary:
    if e.index in used:
        continue
    comp, stack = [], [e]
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


def loop_info(comp):
    vs = sorted({v.index for e in comp for v in e.verts})
    ps = [g.matrix_world @ bm.verts[j].co for j in vs]
    c = sum(ps, Vector()) / len(ps)
    return {"edges": len(comp), "centre": c,
            "radius": sum((q - c).length for q in ps) / len(ps)}


infos = [loop_info(c) for c in loops if len(c) >= 20]
collar = max(infos, key=lambda i: i["centre"].z)
others = [i for i in infos if i is not collar]
hem = min(others, key=lambda i: i["centre"].z)
bm.free()
say("S3 garment collar edges=%d z=%.3f r=%.3f | hem edges=%d z=%.3f r=%.3f"
    % (collar["edges"], collar["centre"].z, collar["radius"], hem["edges"], hem["centre"].z,
       hem["radius"]))

span_garment = collar["centre"].z - hem["centre"].z
span_body = z_neck - z_hem
sz = span_body / span_garment
say("S3 span garment=%.4f body=%.4f -> vertical scale sz=%.4f" % (span_garment, span_body, sz))

# --- vertical scale + place, then solve the horizontal scale ------------------
tb = band(z_hem + 0.30 * span_body - 0.05, z_hem + 0.30 * span_body + 0.05) or {"cx": 0.0, "cy": 0.0}
z_armpit = z_neck - 0.32
target_collar_z = z_neck - 0.02


def place(sx, sy, s_z):
    g.scale = (sx, sy, s_z)
    bpy.context.view_layer.update()
    g.location = (0.0, 0.0, 0.0)
    bpy.context.view_layer.update()
    dz = target_collar_z - collar["centre"].z * s_z
    g.location = (tb["cx"], tb["cy"], dz)
    bpy.context.view_layer.update()
    return [(g.matrix_world @ v.co) for v in g.data.vertices]


gl = place(1.0, 1.0, sz)
worst, worst_z = 0.0, None
for i in range(24):
    z0 = z_hem + i * (z_armpit - z_hem) / 24.0
    z1 = z0 + (z_armpit - z_hem) / 24.0
    bb = band(z0, z1)
    gq = [q for q in gl if z0 <= q.z < z1]
    if not bb or len(gq) < 4:
        continue
    gh = (max(q.x for q in gq) - min(q.x for q in gq)) / 2.0
    if gh <= 1e-6:
        continue
    need = (bb["half"] + opts.clearance) / gh
    if need > worst:
        worst, worst_z = need, z0
say("S3 torso fit solve: worst ratio (body_half+clearance)/garment_half = %.4f at z=%.3f"
    % (worst, worst_z if worst_z else -1))

sxy = max(1.0, worst)                 # only ever grow -- shrinking puts fabric under the skin
say("S3 horizontal scale sxy=%.4f (vertical sz=%.4f)" % (sxy, sz))
gl = place(sxy, sxy, sz)
gl_all = [(g.matrix_world @ v.co) for v in g.data.vertices]
say("S3 placed location=(%.4f, %.4f, %.4f) ratio sx/sz=%.3f  garment z %.3f..%.3f"
    % (g.location.x, g.location.y, g.location.z, sxy / sz,
       min(q.z for q in gl_all), max(q.z for q in gl_all)))


def fit_rows(points, n=12, z0=None, z1=None, tag=""):
    a = z_hem if z0 is None else z0
    b = z_neck if z1 is None else z1
    rows = []
    say("S3 --- fit by height band %s---" % tag)
    for i in range(n):
        lo = a + i * (b - a) / n
        hi = lo + (b - a) / n
        bb = band(lo, hi)
        gq = [q for q in points if lo <= q.z < hi]
        if not bb or len(gq) < 3:
            continue
        gh = (max(q.x for q in gq) - min(q.x for q in gq)) / 2.0
        m = gh - bb["half"]
        rows.append({"z0": round(lo, 3), "z1": round(hi, 3), "body_half": round(bb["half"], 4),
                     "garment_half": round(gh, 4), "margin": round(m, 4)})
        say("S3   z %.3f..%.3f  body_half=%.4f garment_half=%.4f  margin=%+.4f %s"
            % (lo, hi, bb["half"], gh, m, "OK" if m > 0 else "INTERSECTS (arm zone)"))
    return rows


rows = fit_rows(gl)

# --- optional conform ---------------------------------------------------------
conform_info = None
if opts.conform:
    bpy.ops.object.select_all(action="DESELECT")
    g.select_set(True)
    bpy.context.view_layer.objects.active = g
    m = g.modifiers.new("conform", "SHRINKWRAP")
    m.target = body
    m.wrap_method = "NEAREST_SURFACEPOINT"
    m.wrap_mode = "OUTSIDE"          # never pull a vertex through the body
    m.offset = opts.offset
    bpy.ops.object.modifier_apply(modifier=m.name)
    gl2 = [(g.matrix_world @ v.co) for v in g.data.vertices]
    moved = sum(1 for a, b in zip(gl_all, gl2) if (a - b).length > 1e-5)
    dmax = max(((a - b).length for a, b in zip(gl_all, gl2)), default=0.0)
    say("S3 conform(%s/%s offset=%.3f): moved=%d/%d max_move=%.4f"
        % (m.wrap_method, m.wrap_mode, opts.offset, moved, len(gl_all), dmax))
    conform_info = {"moved": moved, "total": len(gl_all), "max_move": round(dmax, 5),
                    "method": m.wrap_method, "mode": m.wrap_mode, "offset": opts.offset}
    gl_all = gl2
    rows = fit_rows(gl_all, tag="(after conform) ")

# --- optional skin ------------------------------------------------------------
skin_info = None
if opts.skin:
    try:
        bpy.ops.object.select_all(action="DESELECT")
        g.select_set(True)
        body.select_set(True)
        bpy.context.view_layer.objects.active = body      # data_transfer runs FROM the active object
        if not g.vertex_groups:
            bpy.ops.object.data_transfer(data_type="VGROUP_WEIGHTS", use_create=True,
                                         vert_mapping="POLYINTERP_NEAREST", layers_select_src="ALL",
                                         layers_select_dst="NAME")
        counts = [len(v.groups) for v in g.data.vertices]
        skin_info = {"groups": len(g.vertex_groups),
                     "unweighted": sum(1 for c in counts if c == 0),
                     "max_influences": max(counts) if counts else 0}
        say("S3 skinned groups=%d unweighted=%d/%d max_influences=%d"
            % (skin_info["groups"], skin_info["unweighted"], len(counts),
               skin_info["max_influences"]))
    except Exception as exc:  # noqa: BLE001
        say("S3 skin failed: %s: %s" % (type(exc).__name__, exc))

report = {"master": opts.master, "garment": opts.garment, "body": body.name,
          "z_neck": round(z_neck, 4), "z_hem": round(z_hem, 4),
          "scale": [round(sxy, 5), round(sxy, 5), round(sz, 5)],
          "location": [round(float(v), 5) for v in g.location],
          "bands": rows, "conform": conform_info, "skin": skin_info,
          "garment_faces": len(g.data.polygons), "garment_verts": len(g.data.vertices)}

# Apply the transform. Leaving a non-1.0 object scale on a garment means a later "apply scale", a
# re-parent, or a Unity import setting can silently move it off the body it was fitted to.
bpy.ops.object.select_all(action="DESELECT")
g.select_set(True)
bpy.context.view_layer.objects.active = g
bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)
say("S3 transform applied -> scale=%s loc=%s"
    % (tuple(round(v, 4) for v in g.matrix_world.to_scale()),
       tuple(round(v, 4) for v in g.matrix_world.to_translation())))
report["scale_applied"] = True

out_blend = os.path.join(opts.out, "%s.blend" % opts.name)
bpy.ops.wm.save_as_mainfile(filepath=out_blend)
report["out"] = out_blend
with open(os.path.join(opts.out, "stage3-size.json"), "w", encoding="utf-8") as fh:
    json.dump(report, fh, indent=2)

neg = [r for r in rows if r["margin"] <= 0]
say("S3 SUMMARY scale=(%.4f, %.4f, %.4f) loc=(%.4f, %.4f, %.4f) bands=%d intersecting=%d -> %s"
    % (sxy, sxy, sz, g.location.x, g.location.y, g.location.z, len(rows), len(neg), out_blend))
print("DONE_STAGE3")
