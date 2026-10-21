"""Put the male UMA rig's animation onto the female rig.

WHY THIS IS MORE THAN `female.animation_data.action = male.animation_data.action`
----------------------------------------------------------------------------------
Trap: `HipsAction` keys **`pose.bones[...].rotation_euler`**. An euler fcurve is only evaluated when
that pose bone's `rotation_mode` is an Euler mode. A pose bone left in `QUATERNION` (which is what a
freshly imported rig usually is) silently ignores every rotation curve in the action: the action is
assigned, the F-curves exist, the timeline plays, and the rig does not move. So the rotation modes are
copied bone-by-bone from the source rig before the action is bound, and the run verifies the pose
actually changed.

Both UMA rigs carry the same **153 bone names** (measured), so one action binds to either without any
retargeting. The animation is FK local rotations, so the two bodies can share it even though her arm
span is 9.3 cm narrower - each bone's rotation is expressed in its own space.

Default is a COPY of the action, so the female's clip can be edited without silently changing the
male's. `--share` binds the one datablock instead.

Run:
  blender --background <master.blend> --python scripts/blender/AttachAnimationToBody.py -- \
      --output A:\Zombera\master-uma-export\Master_with_UMA_animated.blend \
      --report A:\Zombera\clothes-fit\animate-report.txt
"""

import argparse
import os
import sys

import bpy
from mathutils import Matrix, Vector

argv = sys.argv
_sep = argv.index("--") if "--" in argv else len(argv)
_p = argparse.ArgumentParser(prog="AttachAnimationToBody")
_p.add_argument("--source-rig", default="Hips")
_p.add_argument("--target-rig", default="Hips_Female")
_p.add_argument("--output", default=None)
_p.add_argument("--report", default=r"A:\Zombera\clothes-fit\animate-report.txt")
_p.add_argument("--render", default=None)
_p.add_argument("--share", action="store_true",
               help="bind the SAME action datablock instead of copying it")
_p.add_argument("--dry-run", action="store_true")
opts = _p.parse_args(argv[_sep + 1:] if _sep < len(argv) else [])

REPORT = os.path.abspath(opts.report)
_lines = []


def log(msg=""):
    print(msg, flush=True)
    _lines.append(msg)
    try:
        os.makedirs(os.path.dirname(REPORT), exist_ok=True)
        with open(REPORT, "w", encoding="utf-8") as handle:
            handle.write("\n".join(_lines) + "\n")
    except OSError:
        pass


def fcurves_of(action):
    """Every fcurve, across the legacy and the slotted/layered API (Blender 5.1 uses slots)."""
    try:
        legacy = action.fcurves
    except AttributeError:
        legacy = None
    if legacy is not None:
        try:
            if len(legacy):
                return list(legacy)
        except TypeError:
            return list(legacy)
    out = []
    for layer in getattr(action, "layers", []):
        for strip in getattr(layer, "strips", []):
            for bag in getattr(strip, "channelbags", []):
                out.extend(bag.fcurves)
    return out


def preserve_orphans():
    """Give every user-less datablock a fake user, so a plain save cannot quietly delete it.

    Measured the hard way: an earlier save dropped 5 orphan materials and thereby orphaned the 15 packed
    images they referenced, which the next save then dropped - a 289 MB master became 260 MB and nothing
    in the task asked for it. `MergeFemaleUmaBody.py` marks the same file's orphans for the same reason.
    """
    kept = []
    for coll_name in ("materials", "images", "meshes", "armatures", "actions",
                      "node_groups", "worlds", "textures", "curves"):
        coll = getattr(bpy.data, coll_name, None)
        if coll is None:
            continue
        for block in coll:
            if block.users == 0 and not block.use_fake_user:
                block.use_fake_user = True
                kept.append("%s:%s" % (coll_name, block.name))
    return kept


def bone_of(data_path):
    """Bone name from `pose.bones["Name"].rotation_euler`, or None."""
    if 'pose.bones["' not in data_path:
        return None
    return data_path.split('pose.bones["', 1)[1].split('"]', 1)[0]


def evaluated_points(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    pts = [mw @ v.co for v in me.vertices]
    ev.to_mesh_clear()
    return pts


def max_move(a, b):
    if not a or not b or len(a) != len(b):
        return None
    return max((x - y).length for x, y in zip(a, b))


log("=" * 96)
log("ATTACH ANIMATION TO THE FEMALE RIG")
log("=" * 96)
log("file  : %s" % bpy.data.filepath)
log("source: %s  ->  target: %s" % (opts.source_rig, opts.target_rig))

src = bpy.data.objects.get(opts.source_rig)
dst = bpy.data.objects.get(opts.target_rig)
if src is None or dst is None:
    raise SystemExit("rig missing: %s / %s" % (opts.source_rig, opts.target_rig))

src_ad = src.animation_data
if src_ad is None or src_ad.action is None:
    raise SystemExit("%r has no action to copy" % opts.source_rig)
action = src_ad.action
curves = fcurves_of(action)
log()
log("source action : %r  %d fcurves, frames %s"
    % (action.name, len(curves), tuple(round(v, 2) for v in action.frame_range)))

# ---------------------------------------------------------------- every curve must have a home
src_bones = {b.name for b in src.data.bones}
dst_bones = {b.name for b in dst.data.bones}
named = {bone_of(fc.data_path) for fc in curves}
named.discard(None)
missing = sorted(n for n in named if n not in dst_bones)
log("bones keyed   : %d, all present on the target: %s%s"
    % (len(named), not missing, ("" if not missing else " MISSING " + ", ".join(missing[:8]))))

properties = sorted({fc.data_path.rsplit(".", 1)[-1] for fc in curves})
log("keyed properties: %s" % properties)

# ---------------------------------------------------------------- rotation modes
mode_changes = {}
for pb in dst.pose.bones:
    other = src.pose.bones.get(pb.name)
    if other is None:
        continue
    if pb.rotation_mode != other.rotation_mode:
        mode_changes.setdefault((pb.rotation_mode, other.rotation_mode), []).append(pb.name)
log()
log("rotation_mode mismatches (target -> source):")
if not mode_changes:
    log("  none - every pose bone already matches")
for (old, new), names in sorted(mode_changes.items()):
    log("  %-12s -> %-12s  %d bones  %s" % (old, new, len(names), names[:6]))
if "rotation_euler" in properties and mode_changes:
    log("  NOTE: the action keys rotation_euler, so any bone left in QUATERNION would ignore it")
    log("        entirely - these modes are being copied before the action is bound.")

# ---------------------------------------------------------------- bind
if not opts.dry_run:
    for pb in dst.pose.bones:
        other = src.pose.bones.get(pb.name)
        if other is not None and pb.rotation_mode != other.rotation_mode:
            pb.rotation_mode = other.rotation_mode

    if dst.animation_data is None:
        dst.animation_data_create()
    dst_ad = dst.animation_data
    if dst_ad.action is not None and dst_ad.action is not action:
        log()
        log("replacing the target's existing action %r" % dst_ad.action.name)

    if opts.share:
        bound = action
        log()
        log("binding the SAME datablock %r (edits affect both rigs)" % action.name)
    else:
        bound = action.copy()
        bound.name = "%s_%s" % (action.name, opts.target_rig)
        bound.use_fake_user = True
        log()
        log("bound a COPY %r so the two clips can be edited independently" % bound.name)

    dst_ad.action = bound
    # Slotted actions (4.4+): bind the target's slot explicitly, or the action drives nothing.
    slot = getattr(dst_ad, "action_slot", None)
    if slot is None and getattr(bound, "slots", None):
        dst_ad.action_slot = bound.slots[0]
        slot = dst_ad.action_slot
    log("action=%r  slot=%s" % (bound.name, (slot.name_display or slot.name) if slot else "(none)"))

# ---------------------------------------------------------------- verify
log()
log("=" * 96)
log("VERIFICATION")
log("=" * 96)
checks = {}


def check(name, ok, detail):
    checks[name] = bool(ok)
    log("  %-50s %-4s  %s" % (name, "OK" if ok else "FAIL", detail))


dst_ad = dst.animation_data
check("target has animation data", dst_ad is not None, "%s" % (dst_ad is not None))
check("target has an action", dst_ad is not None and dst_ad.action is not None,
      "%s" % (dst_ad.action.name if dst_ad and dst_ad.action else "NONE"))
check("target action is the source clip (or its copy)",
      dst_ad is not None and dst_ad.action is not None
      and (dst_ad.action is action or dst_ad.action.name.startswith(action.name)),
      "%s" % (dst_ad.action.name if dst_ad and dst_ad.action else "-"))

scene = bpy.context.scene
frames = [int(round(action.frame_range[0])), int(round(action.frame_range[1]))]
span = frames[1] - frames[0]
sample = sorted({frames[0], frames[0] + span // 4, frames[0] + span // 2,
                 frames[0] + (3 * span) // 4, frames[1]})

# 1. do the two rigs hold the SAME local pose, frame by frame?
worst_basis = 0.0
worst_bone = None
for frame in sample:
    scene.frame_set(frame)
    for pb in dst.pose.bones:
        other = src.pose.bones.get(pb.name)
        if other is None:
            continue
        d = max(abs(a - b) for row_a, row_b in zip(pb.matrix_basis, other.matrix_basis)
                for a, b in zip(row_a, row_b))
        if d > worst_basis:
            worst_basis, worst_bone = d, pb.name
log("  sampled frames %s" % sample)
check("pose matches the male rig frame by frame", worst_basis < 1e-5,
      "worst matrix_basis difference %.3e%s"
      % (worst_basis, (" at %s" % worst_bone) if worst_bone else ""))

# 2. does the BODY actually deform? (an action driving nothing passes check 1 only if it drives nothing)
body = bpy.data.objects.get("UMA_Human_Female")
moves = {}
if body is not None:
    scene.frame_set(sample[0])
    rest = evaluated_points(body)
    biggest = 0.0
    for frame in sample[1:]:
        scene.frame_set(frame)
        move = max_move(rest, evaluated_points(body))
        if move:
            biggest = max(biggest, move)
    check("the female BODY deforms across the clip", biggest > 0.02,
          "largest vertex displacement %.4f m" % biggest)

# 3. the equipped garments follow it - the whole point of skinning them
for name in ("White_Shirt_F", "Camo_Pants_F", "Camo_Hat_F", "Camo_boots_F", "Backpack_F"):
    obj = bpy.data.objects.get(name)
    if obj is None:
        check("%s present" % name, False, "MISSING")
        continue
    scene.frame_set(sample[0])
    rest = evaluated_points(obj)
    biggest = 0.0
    for frame in sample[1:]:
        scene.frame_set(frame)
        move = max_move(rest, evaluated_points(obj))
        if move:
            biggest = max(biggest, move)
    check("%s animates with the rig" % name, biggest > 0.01,
          "largest vertex displacement %.4f m" % biggest)

# 4. the male rig is untouched
male_now = src.animation_data.action if src.animation_data else None
check("male rig still owns its action", male_now is not None, "%s" % (male_now.name if male_now else "-"))
check("male and female bindings are distinct objects",
      dst_ad is not src.animation_data,
      "separate animation_data%s" % ("" if not opts.share else " (shared action datablock)"))

# ---------------------------------------------------------------- save
scene.frame_set(sample[0])
if not opts.dry_run and opts.output:
    kept = preserve_orphans()
    if kept:
        log()
        log("  preserved %d user-less datablock(s) a plain save would have dropped: %s"
            % (len(kept), ", ".join(kept[:8]) + (" ..." if len(kept) > 8 else "")))
    out = os.path.abspath(opts.output)
    os.makedirs(os.path.dirname(out), exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=out)
    log()
    log("SAVED %s (%.1f MB)" % (out, os.path.getsize(out) / 1024 / 1024))

if opts.render and not opts.dry_run:
    outdir = os.path.abspath(opts.render)
    os.makedirs(outdir, exist_ok=True)
    avail = [i.identifier for i in bpy.types.RenderSettings.bl_rna.properties["engine"].enum_items]
    scene.render.engine = next((c for c in ("BLENDER_EEVEE_NEXT", "BLENDER_EEVEE", "CYCLES")
                                if c in avail), scene.render.engine)
    world = bpy.data.worlds.get("an") or bpy.data.worlds.new("an")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.16, 0.17, 0.19, 1.0)
    scene.world = world
    for n, rot, e in (("ak", (0.95, 0.15, 0.6), 4.0), ("af", (1.2, -0.9, -2.4), 1.6)):
        ld = bpy.data.lights.new(n, type="SUN")
        ld.energy = e
        ob = bpy.data.objects.new(n, ld)
        ob.rotation_euler = rot
        scene.collection.objects.link(ob)
    cd = bpy.data.cameras.new("ac")
    cd.lens = 55
    cam = bpy.data.objects.new("ac", cd)
    scene.collection.objects.link(cam)
    scene.camera = cam
    scene.render.resolution_x, scene.render.resolution_y = 560, 780

    keep = {"UMA_Human_Male", "UMA_Human_Female"} | {
        n for n in ("White_Shirt_M", "Camo_Pants_M", "Camo_Hat_M", "Camo_boots_M", "Backpack_M",
                    "White_Shirt_F", "Camo_Pants_F", "Camo_Hat_F", "Camo_boots_F", "Backpack_F")
        if bpy.data.objects.get(n)}
    hidden = []
    for o in bpy.data.objects:
        if o.type == "MESH" and o.name not in keep and not o.hide_render:
            o.hide_render = True
            hidden.append(o)
    for frame in sample:
        scene.frame_set(frame)
        pts = []
        for n in keep:
            pts.extend(evaluated_points(bpy.data.objects[n]))
        xs = [p.x for p in pts]
        ys = [p.y for p in pts]
        zs = [p.z for p in pts]
        centre = Vector(((min(xs) + max(xs)) / 2, (min(ys) + max(ys)) / 2,
                         (min(zs) + max(zs)) / 2))
        reach = max(max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs))
        direction = Vector((-0.6, -1.0, 0.18)).normalized()
        cam.location = centre + direction * reach * 1.3
        cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
        scene.render.filepath = os.path.join(outdir, "frame-%03d.png" % frame)
        bpy.ops.render.render(write_still=True)
        log("  rendered %s" % scene.render.filepath)
    for o in hidden:
        o.hide_render = False

log()
passed = sum(1 for v in checks.values() if v)
failed = sorted(k for k, v in checks.items() if not v)
log("  %d / %d checks passed" % (passed, len(checks)))
if failed:
    log("  FAILED: %s" % ", ".join(failed))
log()
log("DONE_ANIMATE verdict=%s" % ("PASS" if not failed else "FAIL"))
if failed:
    raise SystemExit("animation attach verification failed")
