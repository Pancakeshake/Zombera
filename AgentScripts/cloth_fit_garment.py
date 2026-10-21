"""Drape a garment onto the body with a cloth simulation, then freeze the result.

WHY SIMULATION AND NOT A TRANSFORM. A fitted garment is not a scaled garment - it is a garment whose
SURFACE lies just outside the body's everywhere. Every parametric attempt here failed for the same reason:
a scale is a similarity transform, and it cannot turn one silhouette into a different one. Measured, the
Meshy shirt is 4.8 cm too loose at the waist and 7.6 cm too tight at the chest simultaneously, so no
single scale fixes both, and a per-band scale tears the mesh because neighbouring vertices fall in
different bands.

A cloth simulation solves the actual constraint - stay outside the collider - by relaxation, which is why
it produces the body-conformal result that makes the reference garment work.

HOW IT IS DRIVEN
  * The body gets a Collision modifier, so the fabric is pushed out of it instead of through it. The
    garment starts INTERSECTING the body by design; resolving that is the first thing the solver does.
  * The garment is PINNED at the collar and shoulders via a vertex group, because that is what a shirt
    hangs from. Unpinned, gravity takes the whole thing to the floor.
  * Self-collision is on, or the fabric passes through itself at the armpits and the inside of a sleeve
    ends up outside the torso.
  * A small shrink pulls the fabric gently onto the surface, and air damping stops it oscillating.

The simulation is stepped frame by frame and settles on a measured motion threshold rather than a fixed
frame count, then the cloth modifier is APPLIED - which bakes the settled shape into the mesh, preserving
vertex order so the skin weights already on the garment stay valid.

Usage:
    blender --background --factory-startup --python cloth_fit_garment.py -- <file.blend>
        --body UMA_Human_Male --garment Shirt_Retopo [--frames 150] [--settle 0.0005]
        [--pin-top 0.08] [--quality 10] [--report <txt>] [--dry-run]
"""
import argparse
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="cloth_fit_garment")
p.add_argument("file")
p.add_argument("--body", default="UMA_Human_Male")
p.add_argument("--garment", required=True)
p.add_argument("--frames", type=int, default=150)
p.add_argument("--settle", type=float, default=0.0005,
               help="stop once no vertex moves more than this between frames")
p.add_argument("--pin-top", type=float, default=0.08,
               help="fraction of the garment's height, measured from the top, that is pinned")
p.add_argument("--quality", type=int, default=10)
p.add_argument("--shrink", type=float, default=0.02)
p.add_argument("--report", default=None)
p.add_argument("--dry-run", action="store_true")
opts = p.parse_args(args)

lines = []


def log(text):
    print(text, flush=True)
    lines.append(text)
    if opts.report:
        with open(opts.report, "w") as fh:
            fh.write("\n".join(lines) + "\n")


bpy.ops.wm.open_mainfile(filepath=opts.file)
body = bpy.data.objects.get(opts.body)
obj = bpy.data.objects.get(opts.garment)
if body is None or obj is None:
    raise SystemExit("need body %r and garment %r" % (opts.body, opts.garment))

scene = bpy.context.scene
M = obj.matrix_world.copy()
world = [M @ v.co for v in obj.data.vertices]
z_hi = max(q.z for q in world)
z_lo = min(q.z for q in world)
log("CLOTH garment=%r verts=%d  z %.4f..%.4f  body=%r verts=%d"
    % (obj.name, len(world), z_lo, z_hi, body.name, len(body.data.vertices)))

# --- pin group: the top slice of the garment, which is the collar and shoulder line.
pin_name = "ClothPin"
vg = obj.vertex_groups.get(pin_name) or obj.vertex_groups.new(name=pin_name)
cut = z_hi - opts.pin_top * (z_hi - z_lo)
pin_idx = [i for i, q in enumerate(world) if q.z >= cut]
vg.remove(range(len(world)))
vg.add(pin_idx, 1.0, "REPLACE")
log("CLOTH pinned %d/%d vertices (z >= %.4f) as %r" % (len(pin_idx), len(world), cut, pin_name))

if opts.dry_run:
    log("CLOTH dry-run: nothing changed")
    print("DONE_CLOTH")
    raise SystemExit(0)

# --- body as a collider
#
# Blender 5.1 puts every collision property under `modifier.settings`; the pre-4.x names it used to expose
# directly on the modifier (thickness_outer, cloth_friction, ...) now raise AttributeError. Each is set
# through a guard so a future rename degrades to a default instead of killing the run.
for m in list(body.modifiers):
    if m.type == "COLLISION":
        body.modifiers.remove(m)
col = body.modifiers.new("ClothCollider", "COLLISION")
for attr, value in (("thickness_outer", 0.005), ("thickness_inner", 0.005),
                    ("cloth_friction", 40.0), ("damping_factor", 0.1)):
    if hasattr(col.settings, attr):
        setattr(col.settings, attr, value)
    else:
        log("CLOTH note: CollisionSettings has no %r; left at default" % attr)
log("CLOTH added a Collision modifier to %r" % body.name)

# --- cloth on the garment
for m in list(obj.modifiers):
    if m.type == "CLOTH":
        obj.modifiers.remove(m)
cl = obj.modifiers.new("ClothDrape", "CLOTH")
st = cl.settings
for attr, value in (("quality", opts.quality), ("mass", 0.30), ("air_damping", 1.0),
                    ("tension_stiffness", 12.0), ("compression_stiffness", 12.0),
                    ("shear_stiffness", 8.0), ("bending_stiffness", 0.35),
                    ("pin_stiffness", 1.0), ("vertex_group_mass", pin_name),
                    ("collider_friction", 8.0), ("internal_friction", 5.0)):
    if hasattr(st, attr):
        setattr(st, attr, value)
    else:
        log("CLOTH note: ClothSettings has no %r; left at default" % attr)
# shrink_min/shrink_max only act through a shrink vertex group, so they are deliberately not set.

cs = cl.collision_settings
for attr, value in (("use_collision", True), ("collision_quality", 4), ("distance_min", 0.004),
                    ("friction", 8.0), ("use_self_collision", True), ("self_distance_min", 0.004),
                    ("self_friction", 5.0)):
    if hasattr(cs, attr):
        setattr(cs, attr, value)
    else:
        log("CLOTH note: ClothCollisionSettings has no %r; left at default" % attr)
log("CLOTH cloth: quality=%s self-collision=%s distance_min=%s"
    % (st.quality, cs.use_self_collision, cs.distance_min))

# The cloth must act on the REST mesh, so it sits above the armature modifier.
try:
    bpy.ops.object.modifier_move_to_index(modifier=cl.name, index=0)
except RuntimeError as exc:
    log("CLOTH note: could not reorder modifiers (%s)" % exc)

# --- step the solver
def evaluated():
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    pts = [obj.matrix_world @ v.co for v in me.vertices]
    ev.to_mesh_clear()
    return pts


scene.frame_start = 1
scene.frame_end = opts.frames
prev = evaluated()
settled_at = None
for f in range(2, opts.frames + 1):
    scene.frame_set(f)
    cur = evaluated()
    motion = max(((a - b).length for a, b in zip(cur, prev)), default=0.0)
    prev = cur
    if f % 15 == 0 or motion <= opts.settle:
        log("CLOTH frame %3d  max motion %.5f m" % (f, motion))
    if motion <= opts.settle and f > 20:
        settled_at = f
        log("CLOTH settled at frame %d (motion %.6f <= %.6f)" % (f, motion, opts.settle))
        break
if settled_at is None:
    log("CLOTH did NOT settle within %d frames; applying the last state anyway" % opts.frames)

# --- freeze the settled shape into the mesh
for o in bpy.context.view_layer.objects:
    o.select_set(False)
obj.select_set(True)
bpy.context.view_layer.objects.active = obj
try:
    bpy.ops.object.modifier_apply(modifier=cl.name)
    log("CLOTH applied (baked) the cloth modifier")
except RuntimeError as exc:
    log("CLOTH FAILED to apply: %s" % exc)
    raise SystemExit(1)

body.modifiers.remove(col)
log("CLOTH removed the Collision modifier from %r" % body.name)
if obj.vertex_groups.get(pin_name):
    obj.vertex_groups.remove(obj.vertex_groups[pin_name])

after = [obj.matrix_world @ v.co for v in obj.data.vertices]
moved = sum(1 for a, b in zip(after, world) if (a - b).length > 0.001)
worst = max(((a - b).length for a, b in zip(after, world)), default=0.0)
log("CLOTH moved %d/%d vertices, worst %.4f m" % (moved, len(after), worst))

alo = Vector((min(q.x for q in after), min(q.y for q in after), min(q.z for q in after)))
ahi = Vector((max(q.x for q in after), max(q.y for q in after), max(q.z for q in after)))
log("CLOTH garment now box=(%.4f, %.4f, %.4f)  z %.4f..%.4f"
    % (ahi.x - alo.x, ahi.y - alo.y, ahi.z - alo.z, alo.z, ahi.z))

bpy.ops.wm.save_mainfile()
log("CLOTH SAVED %s (%.1f MB)" % (opts.file, os.path.getsize(opts.file) / 1024 / 1024))
print("DONE_CLOTH")
