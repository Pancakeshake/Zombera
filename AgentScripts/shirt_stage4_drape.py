"""STAGE 4: DRAPE -- hang the fitted shirt on the body with a cloth simulation, then freeze it.

WHY NOT JUST SHRINKWRAP IT TIGHTER. Tried, measured, rejected: `wrap_mode='ON_SURFACE'` really does pull
every vertex in, and the result is body paint -- the collar band flattens into a crease, the hem loses its
flare, and the sleeves collapse into shoulder pads. A shrinkwrap is a projection onto a surface; a shirt is
not a projection, it is fabric hanging off the shoulders with slack in it. `wrap_mode='OUTSIDE'` is the
right fit mode because it only pushes vertices OUT of the body and leaves the garment's own silhouette
alone -- which is why the baggy belly survives it, correctly.

Realism therefore has to come from SIMULATION, which is the one method that solves the actual constraint:
fabric is inextensible, gravity pulls it down, and the body is in the way. Folds are what that produces.

HOW IT IS DRIVEN (each of these was learned from a failure, not chosen):
  * The body gets a Collision modifier, so fabric is pushed out of it instead of through it.
  * The shirt is PINNED across the collar and shoulders via a vertex group -- that is what a shirt hangs
    from. Unpinned, gravity takes the whole thing to the floor.
  * Self-collision is ON, or fabric passes through itself at the armpits and the inside of a sleeve ends
    up outside the torso.
  * The solver is stepped frame by frame and stops on a MEASURED motion threshold, not a frame count, then
    the modifier is APPLIED. Applying preserves vertex order, so weights transferred afterwards still land
    on the right vertices.

This writes to its own file. It never saves over its input.

Usage:
    blender --background --factory-startup --python shirt_stage4_drape.py --
        --src <blend> --out <dir> [--body UMA_Human_Male] [--garment Shirt_Final] [--name Shirt_Draped]
        [--frames 150] [--settle 0.0004] [--pin-top 0.20] [--quality 6] [--no-self-collision]
        [--clearance 0.006]
"""
import argparse
import json
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
raw = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser(prog="shirt_stage4_drape")
p.add_argument("--src", required=True)
p.add_argument("--out", required=True)
p.add_argument("--body", default="UMA_Human_Male")
p.add_argument("--garment", default="Shirt_Final")
p.add_argument("--name", default="Shirt_Draped")
p.add_argument("--frames", type=int, default=150)
p.add_argument("--settle", type=float, default=0.0004)
p.add_argument("--pin-top", type=float, default=0.20, dest="pin_top")
p.add_argument("--quality", type=int, default=6)
p.add_argument("--no-self-collision", action="store_true", dest="no_self")
p.add_argument("--clearance", type=float, default=0.006)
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

scene = bpy.context.scene


def evaluated(ob):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = ob.evaluated_get(dg)
    me = ev.to_mesh()
    pts = [ob.matrix_world @ v.co for v in me.vertices]
    ev.to_mesh_clear()
    return pts


start = evaluated(g)
bp = evaluated(body)
z_hi, z_lo = max(q.z for q in start), min(q.z for q in start)
say("DRAPE garment=%s verts=%d z %.4f..%.4f  body=%s verts=%d"
    % (g.name, len(start), z_lo, z_hi, body.name, len(bp)))


def band_half(points, z0, z1, xmax=0.26):
    qs = [q for q in points if z0 <= q.z < z1 and abs(q.x) < xmax]
    if not qs:
        return None
    return (max(q.x for q in qs) - min(q.x for q in qs)) / 2.0


BODY_Z = (min(q.z for q in bp), max(q.z for q in bp))


def fit_rows(points):
    rows = []
    z0, z1 = BODY_Z[0] + 0.50 * (BODY_Z[1] - BODY_Z[0]), 1.78
    for i in range(10):
        a = z0 + i * (z1 - z0) / 10.0
        b = a + (z1 - z0) / 10.0
        bh = band_half(bp, a, b)
        gq = [q for q in points if a <= q.z < b]
        if bh is None or len(gq) < 3:
            continue
        gh = (max(q.x for q in gq) - min(q.x for q in gq)) / 2.0
        rows.append({"z0": round(a, 3), "z1": round(b, 3), "body_half": round(bh, 4),
                     "garment_half": round(gh, 4), "margin": round(gh - bh, 4)})
    return rows


say("DRAPE --- fit BEFORE ---")
for r in fit_rows(start):
    say("DRAPE   z %.3f..%.3f body=%.4f garment=%.4f margin=%+.4f %s"
        % (r["z0"], r["z1"], r["body_half"], r["garment_half"], r["margin"],
           "OK" if r["margin"] > 0 else "INTERSECTS"))

# --- pin the collar and shoulders --------------------------------------------
pin = "ClothPin"
vg = g.vertex_groups.get(pin) or g.vertex_groups.new(name=pin)
cut = z_hi - opts.pin_top * (z_hi - z_lo)
vg.remove(range(len(start)))
idx = [i for i, q in enumerate(start) if q.z >= cut]
vg.add(idx, 1.0, "REPLACE")
say("DRAPE pinned %d/%d verts (z >= %.4f, top %.0f%%) as %r"
    % (len(idx), len(start), cut, 100 * opts.pin_top, pin))

# --- body as collider ---------------------------------------------------------
for m in list(body.modifiers):
    if m.type == "COLLISION":
        body.modifiers.remove(m)
col = body.modifiers.new("ClothCollider", "COLLISION")
for attr, value in (("thickness_outer", 0.004), ("thickness_inner", 0.004),
                    ("cloth_friction", 40.0), ("damping_factor", 0.1)):
    if hasattr(col.settings, attr):
        setattr(col.settings, attr, value)

# --- cloth --------------------------------------------------------------------
for m in list(g.modifiers):
    if m.type == "CLOTH":
        g.modifiers.remove(m)
cl = g.modifiers.new("ClothDrape", "CLOTH")
st = cl.settings
for attr, value in (("quality", opts.quality), ("mass", 0.30), ("air_damping", 1.0),
                    ("tension_stiffness", 15.0), ("compression_stiffness", 15.0),
                    ("shear_stiffness", 10.0), ("bending_stiffness", 0.60),
                    ("pin_stiffness", 1.0), ("vertex_group_mass", pin),
                    ("collider_friction", 8.0), ("internal_friction", 5.0)):
    if hasattr(st, attr):
        setattr(st, attr, value)
cs = cl.collision_settings
for attr, value in (("use_collision", True), ("collision_quality", 3),
                    ("distance_min", opts.clearance), ("friction", 8.0),
                    ("use_self_collision", not opts.no_self),
                    ("self_distance_min", opts.clearance), ("self_friction", 5.0)):
    if hasattr(cs, attr):
        setattr(cs, attr, value)
say("DRAPE cloth quality=%d self_collision=%s distance_min=%.4f pin=%r"
    % (opts.quality, cs.use_self_collision, cs.distance_min, pin))

try:
    bpy.ops.object.select_all(action="DESELECT")
    g.select_set(True)
    bpy.context.view_layer.objects.active = g
    bpy.ops.object.modifier_move_to_index(modifier=cl.name, index=0)
except RuntimeError as exc:
    say("DRAPE note: could not reorder modifiers (%s)" % exc)

# --- step the solver ----------------------------------------------------------
scene.frame_start = 1
scene.frame_end = opts.frames
prev = evaluated(g)
settled = None
for f in range(2, opts.frames + 1):
    scene.frame_set(f)
    cur = evaluated(g)
    motion = max(((a - b).length for a, b in zip(cur, prev)), default=0.0)
    prev = cur
    if f % 10 == 0 or motion <= opts.settle:
        say("DRAPE frame %3d  max motion %.5f m" % (f, motion))
    if motion <= opts.settle and f > 20:
        settled = f
        say("DRAPE settled at frame %d (%.6f <= %.6f)" % (f, motion, opts.settle))
        break
if settled is None:
    say("DRAPE did NOT settle in %d frames; taking the last state" % opts.frames)

# --- freeze -------------------------------------------------------------------
bpy.ops.object.select_all(action="DESELECT")
g.select_set(True)
bpy.context.view_layer.objects.active = g
bpy.ops.object.modifier_apply(modifier=cl.name)
body.modifiers.remove(col)
vg_now = g.vertex_groups.get(pin)
if vg_now is not None:
    g.vertex_groups.remove(vg_now)
say("DRAPE applied cloth, removed collider and pin group")

after = [g.matrix_world @ v.co for v in g.data.vertices]
moved = sum(1 for a, b in zip(after, start) if (a - b).length > 0.001)
worst = max(((a - b).length for a, b in zip(after, start)), default=0.0)
say("DRAPE moved %d/%d verts, worst %.4f m" % (moved, len(after), worst))

rows = fit_rows(after)
say("DRAPE --- fit AFTER ---")
for r in rows:
    say("DRAPE   z %.3f..%.3f body=%.4f garment=%.4f margin=%+.4f %s"
        % (r["z0"], r["z1"], r["body_half"], r["garment_half"], r["margin"],
           "OK" if r["margin"] > 0 else "INTERSECTS"))

out_blend = os.path.join(opts.out, "%s.blend" % g.name)
bpy.ops.wm.save_as_mainfile(filepath=out_blend)
with open(os.path.join(opts.out, "drape.json"), "w", encoding="utf-8") as fh:
    json.dump({"src": opts.src, "out": out_blend, "settled_frame": settled, "frames": opts.frames,
               "moved": moved, "worst_move": round(worst, 5), "pin_top": opts.pin_top,
               "self_collision": cs.use_self_collision, "rows": rows}, fh, indent=2)
neg = sum(1 for r in rows if r["margin"] <= 0)
say("DRAPE SUMMARY settled=%s moved=%d/%d worst=%.4f intersecting=%d/%d -> %s"
    % (settled, moved, len(after), worst, neg, len(rows), out_blend))
print("DONE_DRAPE")
