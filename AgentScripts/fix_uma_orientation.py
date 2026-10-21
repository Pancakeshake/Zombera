"""Stand the UMA rig up: correct its world orientation, scale and ground placement.

THE PROBLEM, MEASURED. In Master_with_UMA.blend the UMA set ('Hips' + its skinned meshes) is lying on its
back and 100x too large, against a file whose every other humanoid is a 1.70 m character standing at the
origin with an identity object transform:

                        UMA 'Hips'                          'Nurse_RetopoRig' (the file's convention)
    object euler        (-0.02, -6.36, 90.00)               (0, 0, 0)
    skeleton up-axis    span (151.7, 184.9, 23.7) -> Y      span (1.23, 0.17, 1.67) -> Z
    world height        ~199 units                          1.70 units
    object scale        1.0000                              1.0000
    ankle->toe          (+6.9, -9.4, +14.2) - vertical      (0.0, -0.10, -0.09) - horizontal, facing -Y

WHY 0.01 IS THE SCALE. The data is in centimetres (199.28 units tall) and the file is in metres, so 0.01
converts it -- and it reproduces the merge's own verified result exactly: 199.3 cm x 0.01 = 1.993 m, the
figure `docs/uma-master-merge.md` records as "human-sized and on the floor (1.993 m, z_min = 0.014)".
The object scale is 1.0 now, so that factor has simply been lost since; this restores it rather than
inventing a new one.

HOW THE ROTATION IS DERIVED. Not by guessing an axis fix. The skeleton's OWN basis is measured in armature
space -- up from the feet to the head, facing from the ankle to the toe -- and the rotation is built to map
that basis onto the file's convention (up = world +Z, facing = world -Y). Because both bases are
right-handed and orthonormal the result is a proper rotation, and the third axis follows from the
cross product instead of being assumed.

WHY THE OBJECT TRANSFORM AND NOT THE DATA. The meshes are parented to the rig and their armature modifiers
reference it, so correcting the RIG's world matrix carries the skeleton and both meshes together and stays
consistent by construction. Baking the same correction into bone and vertex data instead would mean
rewriting `matrix_local` on 153 bones, the mesh vertices, and the bind, where a mismatch silently produces
a 100x blow-up -- and it would be irreversible. This is one assignable matrix.

Usage:
    blender --background --factory-startup --python fix_uma_orientation.py -- <file.blend> --rig Hips
        --meshes UMA_Human_Male,Shirt_Fix [--scale 0.01] [--ground] [--report <txt>]
"""
import argparse
import os
import sys

import bpy
from mathutils import Matrix, Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="fix_uma_orientation")
p.add_argument("file")
p.add_argument("--rig", default="Hips")
p.add_argument("--meshes", default="")
p.add_argument("--scale", type=float, default=0.01,
               help="world scale for the rig; 0.01 converts the rig's centimetre data to the file's metres")
p.add_argument("--ground", action="store_true",
               help="place the character at X=Y=0 with its lowest point on z=0")
p.add_argument("--report", default=None)
p.add_argument("--dry-run", action="store_true")
opts = p.parse_args(args)

lines = []


def log(text):
    # Written through to the report on every line, so an uncaught exception still leaves the measurements
    # readable - a report assembled only at the end is missing exactly when it is needed.
    print(text, flush=True)
    lines.append(text)
    if opts.report:
        try:
            with open(opts.report, "w") as fh:
                fh.write("\n".join(lines) + "\n")
        except OSError as exc:
            print("FIX could not write report: %s" % exc, flush=True)


bpy.ops.wm.open_mainfile(filepath=opts.file)
log("FIX file=%s" % opts.file)

rig = bpy.data.objects.get(opts.rig)
if rig is None or rig.type != "ARMATURE":
    raise SystemExit("no armature named %r" % opts.rig)

MESHES = [n.strip() for n in opts.meshes.split(",") if n.strip()]


def measure(tag):
    """Report the rig's world orientation the way a skin actually evaluates it."""
    pts = [rig.matrix_world @ b.head_local for b in rig.data.bones]
    lo = Vector((min(q.x for q in pts), min(q.y for q in pts), min(q.z for q in pts)))
    hi = Vector((max(q.x for q in pts), max(q.y for q in pts), max(q.z for q in pts)))
    span = hi - lo
    up = max(("X", "Y", "Z"), key=lambda a: getattr(span, a.lower()))
    log("FIX %s rig euler_deg=(%.2f, %.2f, %.2f) scale=(%.4f, %.4f, %.4f)"
        % (tag, *(round(v * 57.2957795, 2) for v in rig.matrix_world.decompose()[1].to_euler()),
           *rig.matrix_world.decompose()[2]))
    log("FIX %s bone span=(%.3f, %.3f, %.3f) longest axis=%s" % (tag, span.x, span.y, span.z, up))
    for name in MESHES:
        obj = bpy.data.objects.get(name)
        if obj is None:
            continue
        cs = [obj.matrix_world @ v.co for v in obj.data.vertices]
        clo = Vector((min(c.x for c in cs), min(c.y for c in cs), min(c.z for c in cs)))
        chi = Vector((max(c.x for c in cs), max(c.y for c in cs), max(c.z for c in cs)))
        s = chi - clo
        log("FIX %s mesh %-16s size=(%.3f, %.3f, %.3f) longest=%s z %.3f..%.3f"
            % (tag, name, s.x, s.y, s.z,
               max(("X", "Y", "Z"), key=lambda a: getattr(s, a.lower())), clo.z, chi.z))
    return up


def bone(name):
    b = rig.data.bones.get(name)
    return None if b is None else b.head_local


def toe(name):
    b = rig.data.bones.get(name)
    return None if b is None else b.tail_local


log("FIX --- BEFORE ---")
before_up = measure("before")
before_pose = sum(1 for b in rig.data.bones
                  if rig.pose.bones.get(b.name) is not None
                  and (rig.pose.bones[b.name].head - b.head_local).length > 1e-4)
log("FIX before posed bones: %d / %d" % (before_pose, len(rig.data.bones)))

# --- the skeleton's own basis, in ARMATURE space (bone.head_local lives there).
head = bone("Head")
feet = [v for v in (bone("LeftFoot"), bone("RightFoot")) if v is not None]
if head is None or not feet:
    raise SystemExit("cannot derive up: need a 'Head' bone and at least one foot bone")
foot_mid = sum(feet, Vector((0, 0, 0))) / len(feet)
up_local = (head - foot_mid).normalized()

# Facing from the ankle->toe offset, which is forward of the foot whatever the arms are doing, then made
# perpendicular to up so the basis is orthonormal by construction.
facing_local = None
for side in ("Left", "Right"):
    ankle, tip = bone("%sFoot" % side), toe("%sToeBase" % side)
    if ankle is None or tip is None:
        continue
    d = tip - ankle
    d = d - up_local * d.dot(up_local)
    if d.length > 1e-6:
        facing_local = d.normalized()
        break
if facing_local is None:
    raise SystemExit("cannot derive facing: no usable ankle->toe offset")

right_local = up_local.cross(facing_local)
# Local frame columns: X = facing, Y = up x facing, Z = up.
L = Matrix((
    (facing_local.x, right_local.x, up_local.x),
    (facing_local.y, right_local.y, up_local.y),
    (facing_local.z, right_local.z, up_local.z),
)).to_4x4()

# Target frame: X = world facing (-Y), Y = world right (+X), Z = world up (+Z). Right-handed, so the third
# follows rather than being chosen: Z x X = (0,0,1) x (0,-1,0) = (1,0,0).
W = Matrix((
    (0.0, 1.0, 0.0),
    (-1.0, 0.0, 0.0),
    (0.0, 0.0, 1.0),
)).to_4x4()

rotation = W @ L.transposed()
log("FIX local up=(%.4f, %.4f, %.4f) facing=(%.4f, %.4f, %.4f)"
    % (*up_local, *facing_local))
log("FIX derived rotation (deg) = (%.2f, %.2f, %.2f)"
    % tuple(round(v * 57.2957795, 2) for v in rotation.to_euler()))

# --- place it. Rotation and scale first, then solve the translation against the ACTUAL mesh so the
# character lands on the floor at the origin rather than wherever its old offset happened to be.
base = Matrix.Translation(Vector((0, 0, 0))) @ rotation @ Matrix.Diagonal(
    Vector((opts.scale, opts.scale, opts.scale, 1.0)))
rig.matrix_world = base
bpy.context.view_layer.update()

lo = None
for name in MESHES:
    obj = bpy.data.objects.get(name)
    if obj is None:
        continue
    for v in obj.data.vertices:
        w = obj.matrix_world @ v.co
        lo = w.copy() if lo is None else Vector((min(lo.x, w.x), min(lo.y, w.y), min(lo.z, w.z)))
if lo is None:
    raise SystemExit("no mesh vertices to ground against; pass --meshes")

offset = Vector((0.0, 0.0, 0.0))
if opts.ground:
    # Centre on X/Y, then lift/lower so the lowest vertex sits on z=0.
    hi = None
    for name in MESHES:
        obj = bpy.data.objects.get(name)
        if obj is None:
            continue
        for v in obj.data.vertices:
            w = obj.matrix_world @ v.co
            hi = w.copy() if hi is None else Vector((max(hi.x, w.x), max(hi.y, w.y), max(hi.z, w.z)))
    offset = Vector((-(lo.x + hi.x) / 2.0, -(lo.y + hi.y) / 2.0, -lo.z))
rig.matrix_world = Matrix.Translation(offset) @ base
bpy.context.view_layer.update()
log("FIX applied translation=(%.4f, %.4f, %.4f)" % (*offset,))

log("FIX --- AFTER ---")
after_up = measure("after")

# Facing is re-derived from the corrected world positions, so "it faces -Y" is a measurement and not a
# restatement of the intent.
def wbone(name, tail=False):
    b = rig.data.bones.get(name)
    if b is None:
        return None
    return rig.matrix_world @ (b.tail_local if tail else b.head_local)


d = None
for side in ("Left", "Right"):
    a, t = wbone("%sFoot" % side), wbone("%sToeBase" % side, tail=True)
    if a is not None and t is not None:
        d = t - a
        break
if d is not None:
    flat = max(abs(d.x), abs(d.y))
    log("FIX after ankle->toe=(%+.4f, %+.4f, %+.4f) horizontal=%s dominant=%s"
        % (d.x, d.y, d.z, abs(d.z) < flat,
           max(("+X", "-X", "+Y", "-Y"), key=lambda s: (d.x if s == "+X" else -d.x) if s.endswith("X")
               else (d.y if s == "+Y" else -d.y))))

ok = after_up == "Z"
log("FIX VERDICT up-axis %s (want Z) -> %s" % (after_up, "OK" if ok else "FAILED"))

if opts.dry_run:
    log("FIX dry-run: nothing saved")
else:
    bpy.ops.wm.save_mainfile()
    log("FIX SAVED %s (%.1f MB)" % (opts.file, os.path.getsize(opts.file) / 1024 / 1024))
log("DONE_FIX")
