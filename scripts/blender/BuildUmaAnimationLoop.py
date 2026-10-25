"""Rebuild Unity-sampled Humanoid clips as one looping animation on the UMA master rigs.

WHY THE DATA ARRIVES AS WORLD TRANSFORMS. The clips in `Assets/02_Shared/Animations/Players` are
Humanoid MUSCLE curves; only Unity can decode them, and `Assets/Editor/Anim/UmaClipSampler.cs` records
the decoded WORLD rotation of every bone that moves (plus the Hips position).

ABSOLUTE ROTATION, NOT A REST DELTA - THIS IS THE LOAD-BEARING DECISION.
The obvious retarget is `pose = (source_pose * source_rest^-1) * target_rest`. It is wrong here, and
measured wrong twice: the master's rigs are in an A-ARMS pose (arm span 1.241 m) while the Unity avatar's
T-pose is 1.624 m. A delta retarget preserves the *difference* from each rig's own rest, so every clip
came out rotated by that 45-degree rest gap, and the per-bone world positions forced the source's limb
lengths onto the target - the basis translations reached 73 m (male) and 279 m (female).
So each bone's ORIENTATION is taken absolutely from the source, and its POSITION is left to the target's
own hierarchy. The pose is reproduced; the proportions stay the master's.

THE FRAME IS SOLVED, NOT ASSUMED. Unity is Y-up; the master is Z-up and its rigs carry an FBX import
rotation at object scale 0.01. The script enumerates the 24 proper signed-permutation rotations (det +1 -
a reflection scores just as well on a near-symmetric body, and the first solve here DID pick one) and
picks the one that best fits the rest joints. Arms are excluded from the fit: they differ between A and
T poses by design, and letting them vote is what produced the reflected frame.

Usage:
    blender -b <master.blend> --python BuildUmaAnimationLoop.py -- ^
        --data artifacts/anim/uma-loop --out <master.blend> --report <report.txt> [--clips a,b,c]

--out is REQUIRED unless --no-save is passed: it is never defaulted to the master the script was opened
on, because a run made "just to look at the motion" would then rewrite the authored master.
"""
import itertools
import json
import math
import os
import shutil
import sys

import bpy
from mathutils import Matrix, Quaternion, Vector

# Joints that sit at the SAME place in an A-pose and a T-pose. Arms and hands are deliberately absent:
# their rest difference is the thing this retarget must not mistake for a frame error.
SOLVE_JOINTS = ("Hips", "LowerBack", "Spine", "Spine1", "Neck", "Head",
                "LeftUpLeg", "RightUpLeg", "LeftLeg", "RightLeg", "LeftFoot", "RightFoot")

# What the deformation check measures against. The master's rigs stand with their feet at z = 0, but a
# crouch or a death clip legitimately takes the lowest vertex below it - the recorded full loop measures
# -0.150 m (male) and -0.199 m (female) - so the band cannot be zero. This is a through-the-floor test,
# not a precision one: a body driven under the ground is out by metres, not centimetres.
FLOOR_Z = 0.0
FLOOR_BAND = 0.30
# How far the body must travel across the sampled loop, or the retarget did not animate it.
MIN_DISPLACEMENT = 0.02


def parse_args():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []

    def opt(name, default=None):
        return args[args.index(name) + 1] if name in args else default

    return {
        "data": opt("--data", r"A:\Zombera\artifacts\anim\uma-loop"),
        "out": opt("--out", None),
        "report": opt("--report", None),
        "clips": [c for c in (opt("--clips", "") or "").split(",") if c],
        "frame_offset": float(opt("--frame-offset", "1")),
        "in_place": "--keep-travel" not in args,
        "no_save": "--no-save" in args,
        "debug": "--debug" in args,
        "render": opt("--render", None),
    }


def log(message):
    print("[umaloop] %s" % message, flush=True)


# Everything that makes this run something other than what was asked for. Logged the moment it is found
# and raised together at the end, BEFORE the save: the master is written to disk and shipped, so a build
# that lost a clip or drove the body through the floor must leave the previous master alone instead of
# replacing it.
PROBLEMS = []


def problem(message):
    """Record a reason this run must not report success."""
    PROBLEMS.append(message)
    log("PROBLEM %s" % message)


# ---------------------------------------------------------------------------- frame solve

def proper_rotations():
    """The 24 signed permutation matrices with determinant +1."""
    for perm in itertools.permutations(range(3)):
        for signs in itertools.product((1.0, -1.0), repeat=3):
            m = [[0.0, 0.0, 0.0] for _ in range(3)]
            for j in range(3):
                m[perm[j]][j] = signs[j]
            mat = Matrix(m)
            if abs(mat.determinant() - 1.0) < 1e-9:
                yield mat


def solve_frame(unity_pts, blender_pts):
    """Pick the proper rotation + translation that best maps Unity rest joints onto the master's."""
    n = len(unity_pts)
    cu = sum(unity_pts, Vector()) / float(n)
    cb = sum(blender_pts, Vector()) / float(n)

    scored = []
    for rot in proper_rotations():
        err = sum((((rot @ (u - cu)) + cb) - b).length_squared
                  for u, b in zip(unity_pts, blender_pts)) / float(n)
        scored.append((math.sqrt(err), rot))
    scored.sort(key=lambda s: s[0])
    best_err, best = scored[0]
    second_err, second = scored[1]
    return best, best_err, second_err


# ---------------------------------------------------------------------------- json

def load_json(path):
    with open(path, "r", encoding="utf-8") as fh:
        return json.load(fh)


def find_rigs():
    male = bpy.data.objects.get("Hips")
    female = bpy.data.objects.get("Hips_Female")
    if male is None:
        raise SystemExit("no object named 'Hips' - is this the UMA master?")
    if female is not None and female.type != "ARMATURE":
        raise SystemExit("'Hips_Female' is %s, expected ARMATURE" % female.type)
    if male.type != "ARMATURE":
        raise SystemExit("'Hips' is %s, expected ARMATURE" % male.type)
    return male, female


def matched_bones(rig, avatar):
    """Unity bone name -> ('object'|'bone', target)."""
    out = {}
    for entry in avatar["bones"]:
        name = entry["name"]
        if name == "Hips":
            out[name] = ("object", rig)
        elif name in rig.pose.bones:
            out[name] = ("bone", rig.pose.bones[name])
    return out


def rest_world(rig, kind, target):
    if kind == "object":
        return rig.matrix_world.copy()
    return rig.matrix_world @ target.bone.matrix_local


def horiz(vec):
    return Vector((vec.x, vec.y, 0.0))


def quat_of(entry):
    q = entry
    return Quaternion((q[3], q[0], q[1], q[2]))


def delta_matrix(rest_p, rest_q, pos, rot):
    m = rot.to_matrix().to_4x4()
    m.translation = pos
    r = rest_q.to_matrix().to_4x4()
    r.translation = rest_p
    return m @ r.inverted()


def conjuged(delta, frame):
    """Express a rigid delta in the master's axes: R * delta * R^T, translation R * t."""
    m = (frame @ delta.to_3x3() @ frame.transposed()).to_4x4()
    m.translation = frame @ delta.translation
    return m


def compute_source_frame(avatar, frame_rot, master_dirs):
    """Source rest ROTATIONS and rest bone DIRECTIONS, both already in the master's frame.

    The direction of a bone comes from its CONTINUATION, and picking that continuation is the whole
    problem on this rig: "first child" lands on helper bones (LowerBack's first child is LeftGluteus)
    and "tallest subtree" lands on an EYE for the head, which measured a 45-degree error. The reliable
    rule is the one used here - take the child whose direction from this bone best matches the MASTER's
    own bone axis, since both rigs are the same skeleton and only the rest posture differs.
    """
    children = {}
    for b in avatar["bones"]:
        if b["parent"]:
            children.setdefault(b["parent"], []).append(b["name"])

    depth_of = {b["name"]: b.get("depth", 0) for b in avatar["bones"]}

    rots, dirs = {}, {}
    for name in sorted(depth_of, key=lambda n: depth_of.get(n, 0)):
        if name not in avatar["rest"]:
            continue
        q = avatar["rest"][name]["q"]
        rots[name] = (frame_rot @ Quaternion((q[3], q[0], q[1], q[2])).to_matrix()
                      @ frame_rot.transposed())

        hint = master_dirs.get(name)
        best, best_angle = None, None
        for kid in children.get(name, []):
            if kid not in avatar["rest"]:
                continue
            d = frame_rot @ (Vector(avatar["rest"][kid]["p"]) - Vector(avatar["rest"][name]["p"]))
            if d.length < 1e-6:
                continue
            d.normalize()
            if hint is None:
                angle = 0.0
            else:
                angle = math.degrees(d.angle(hint))
            if best_angle is None or angle < best_angle:
                best, best_angle = d, angle
        # A continuation that disagrees with the master's own axis by more than 60 degrees is not a
        # continuation - it is a helper or a face bone. No direction is better than a wrong one.
        if best is not None and (hint is None or best_angle <= 60.0):
            dirs[name] = best
    return rots, dirs


def _depth(pb):
    d = 0
    while pb.parent is not None:
        d += 1
        pb = pb.parent
    return d


# ---------------------------------------------------------------------------- build

def build_action(rig, action, avatar, clip, mapping, frame_rot, start_frame, in_place,
                 source_rot, source_dir, rest_obj):
    """Write one clip's frames into the rig's SHARED loop action; returns per-clip stats.

    The action is created once per rig and every clip appends to it. Creating one action per clip
    instead leaves only the LAST one bound, so every earlier frame resolves to that clip's constant
    extrapolation - measured here as frames 124 and 270 rendering byte-identical.
    """
    frames = clip["frames"]
    rest = avatar["rest"]
    tracks = clip["tracks"]

    hq = quat_of(rest["Hips"]["q"])
    hp = Vector(rest["Hips"]["p"])
    # `rest_obj` is captured ONCE, before any clip is built. Reading rig.matrix_world here instead made
    # every clip after the first use the previous clip's last posed frame as "rest", which showed up as
    # a posture gap that grew clip by clip (Hips 90 -> 125 degrees) and would have distorted the loop.
    hips_rest_world = rest_obj.copy()

    bone_rest = {pb.name: pb.bone.matrix_local.to_3x3() for pb in rig.pose.bones}
    bone_parent = {pb.name: (pb.parent.name if pb.parent else None) for pb in rig.pose.bones}
    rest_world_rot = {name: (rest_obj if kind == "object"
                             else rest_obj @ target.bone.matrix_local).to_quaternion().to_matrix()
                      for name, (kind, target) in mapping.items() if name in rest}

    # AIM, NOT FRAME TRANSFER. Measured on this pair: the source's bone local +Y points UP in world
    # while the master's +Y points ALONG the bone (LeftLeg: source (0.24,0.97,-0.06) against master
    # (0.14,0.08,-0.99)) - a ~100-130 degree per-bone convention difference - and the master's rest is
    # an A-pose against the source's true T (arm span 1.241 m against 1.624 m). Copying world rotations
    # folds the skeleton; a plain rest delta drags the A/T gap into every clip. So each bone gets ONE
    # constant posture alignment (master rest direction -> source rest direction) and the clip's own
    # world DELTA rides on top. The deformation stays rigid (delta * align), which is what keeps the
    # mesh from shearing, and the posture comes out as the clip's.
    b0_dir = {name: rot @ Vector((0.0, 1.0, 0.0)) for name, rot in rest_world_rot.items()}

    # LIMB-ROOT POSTURE, SHARED DOWN THE CHAIN. Per-bone alignment was tried and measured WORSE: it
    # sets every bone's direction exactly (0.0 deg) but introduces a slightly different ROLL per bone,
    # and the shirt shoulders tore open at the idle pose. A single world rotation per limb keeps the
    # chain rigid, which is what the skinning expects.
    #
    # The set is pinned to the shoulder roots on purpose. Derived automatically it is wrong in a way
    # that is easy to miss: Hips measures a 90-degree "gap" because it is the armature OBJECT (its
    # local +Y is world -X), and correcting it lay the whole character on its back.
    gap = {}
    for name in rest_world_rot:
        d = source_dir.get(name)
        gap[name] = (math.degrees(b0_dir[name].angle(d)) if d is not None else 0.0)

    POSTURE_BONES = ("LeftArm", "RightArm")
    marked = {n for n in POSTURE_BONES if n in gap and gap[n] > 15.0}

    align = {}
    for name in rest_world_rot:
        chain, node = [], name
        while node is not None:
            chain.append(node)
            node = next((b.get("parent") for b in avatar["bones"] if b["name"] == node), None)
        root = next((n for n in chain if n in marked), None)
        if root is None:
            align[name] = Matrix.Identity(3)
        else:
            align[name] = b0_dir[root].rotation_difference(source_dir[root]).to_matrix()
    log("align       : %d limb root(s) corrected (%s)"
        % (len(marked), ", ".join("%s %.0f deg" % (n, gap[n]) for n in sorted(marked)) or "none"))

    rig.animation_data_create()
    ad = rig.animation_data
    ad.action = action
    slot = getattr(ad, "action_slot", None)
    if slot is None and getattr(action, "slots", None):
        ad.action_slot = action.slots[0]

    for pb in rig.pose.bones:
        pb.rotation_mode = "QUATERNION"
    rig.rotation_mode = "QUATERNION"

    ordered = sorted(rig.pose.bones, key=_depth)
    prev_q, prev_obj_q = {}, None
    keyed = 0
    h_ref = None

    for f in range(frames):
        frame = start_frame + f

        # ---- the hips (the armature OBJECT on this rig): a rigid motion from the source's hips
        hips_track = tracks.get("Hips")
        if hips_track is not None:
            d = delta_matrix(hp, hq, Vector(hips_track["p"][f]), quat_of(hips_track["q"][f]))
            obj_world = conjuged(d, frame_rot) @ hips_rest_world
        else:
            obj_world = hips_rest_world.copy()

        if in_place:
            if h_ref is None:
                h_ref = obj_world.translation.copy()
            obj_world.translation -= horiz(obj_world.translation - h_ref)

        rig.matrix_world = obj_world
        rig.keyframe_insert("location", frame=frame)
        q_obj = rig.rotation_quaternion.copy()
        if prev_obj_q is not None and prev_obj_q.dot(q_obj) < 0.0:
            q_obj.negate()
            rig.rotation_quaternion = q_obj
        prev_obj_q = q_obj.copy()
        rig.keyframe_insert("rotation_quaternion", frame=frame)
        rig.keyframe_insert("scale", frame=frame)

        obj_rot = obj_world.to_quaternion().to_matrix()
        obj_rot_inv = obj_rot.transposed()

        # ---- every bone: the clip's world DELTA, riding on the chain's posture correction
        pose_arm_of = {}
        for pb in ordered:
            name = pb.name
            track = tracks.get(name)
            if track is not None and name in source_rot:
                src = frame_rot @ quat_of(track["q"][f]).to_matrix() @ frame_rot.transposed()
                delta = src @ source_rot[name].transposed()
                world_rot = delta @ align[name] @ rest_world_rot[name]
            elif name in rest_world_rot:
                world_rot = align[name] @ rest_world_rot[name]
            else:
                world_rot = obj_rot @ bone_rest[name]

            pose_arm_rot = obj_rot_inv @ world_rot
            parent = bone_parent[name]
            rest_rel = (bone_rest[parent].transposed() @ bone_rest[name]
                        if parent else bone_rest[name])
            chain = (pose_arm_of[parent] @ rest_rel) if parent else rest_rel
            basis = chain.transposed() @ pose_arm_rot

            pb.rotation_quaternion = basis.to_quaternion()
            pose_arm_of[name] = pose_arm_rot

            if track is None:
                continue
            q = pb.rotation_quaternion.copy()
            pq = prev_q.get(name)
            if pq is not None and pq.dot(q) < 0.0:
                q.negate()
                pb.rotation_quaternion = q
            prev_q[name] = q.copy()
            pb.keyframe_insert("rotation_quaternion", frame=frame)
            keyed += 1

    try:
        action.pose_markers.new(clip["clip"]).frame = start_frame
    except Exception as exc:  # noqa: BLE001
        log("pose markers unavailable on this build: %s" % exc)

    return {"action": action.name, "frames": frames, "keyed": keyed,
            "start": start_frame, "end": start_frame + frames - 1}


# ---------------------------------------------------------------------------- verify

def eval_verts(obj, frame):
    bpy.context.scene.frame_set(frame)
    bpy.context.view_layer.update()
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = ev.matrix_world
    pts = [mw @ v.co for v in me.vertices]
    ev.to_mesh_clear()
    return pts


def render_frames(scene, frames, out_dir):
    """Workbench renders of the posed characters - fast, headless, and enough to judge a pose."""
    import mathutils

    os.makedirs(out_dir, exist_ok=True)
    keep = set()
    for rig in (bpy.data.objects.get("Hips"), bpy.data.objects.get("Hips_Female")):
        if rig is None:
            continue
        keep.add(rig.name)
        for o in bpy.data.objects:
            if o.parent == rig:
                keep.add(o.name)
    for o in bpy.data.objects:
        o.hide_render = not (o.name in keep)

    cam_data = bpy.data.cameras.new("UmaLoopCam")
    cam = bpy.data.objects.new("UmaLoopCam", cam_data)
    scene.collection.objects.link(cam)
    cam.location = (0.9, -5.2, 1.15)
    direction = mathutils.Vector((0.9, 0.0, 1.0)) - cam.location
    cam.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()
    cam_data.lens = 45
    scene.camera = cam

    try:
        scene.render.engine = "BLENDER_WORKBENCH"
    except Exception as exc:  # noqa: BLE001
        log("workbench unavailable: %s" % exc)
    scene.render.resolution_x = 560
    scene.render.resolution_y = 760
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"

    for f in frames:
        scene.frame_set(f)
        bpy.context.view_layer.update()
        scene.render.filepath = os.path.join(out_dir, "pose-%04d.png" % f)
        bpy.ops.render.render(write_still=True)
        log("rendered %s" % scene.render.filepath)


def preserve_orphans():
    """Give every user-less datablock a fake user - a plain save of this master drops them silently."""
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


# ---------------------------------------------------------------------------- main

def main():
    opts = parse_args()
    out = opts["out"]
    if not out and not opts["no_save"]:
        raise SystemExit(
            "--out is required unless --no-save: this script is opened on the authored master and must "
            "not default its save to that file. Pass --out <master.blend> deliberately to replace it (a "
            ".pre-umaloop copy is written first), or --no-save to write nothing.")
    data_dir = opts["data"]
    avatar = load_json(os.path.join(data_dir, "avatar.json"))
    sample_dir = os.path.join(data_dir, "samples")

    wanted = opts["clips"] or [os.path.splitext(f)[0] for f in sorted(os.listdir(sample_dir))
                               if f.endswith(".json")]
    clips = []
    missing = []
    for name in wanted:
        path = os.path.join(sample_dir, name + ".json")
        if os.path.exists(path):
            clips.append(load_json(path))
        else:
            log("MISSING sample %r" % name)
            missing.append(name)
    if not clips:
        raise SystemExit("no clips found under %s" % sample_dir)
    if missing:
        # A requested clip with no sample used to be one log line and a skip, and the run still ended in
        # DONE_UMALOOP - so nine of ten clips was indistinguishable from a complete loop. The sample
        # directory is exactly what the upstream Unity sampler leaves short when it fails part-way.
        problem("%d of %d requested clip(s) have no sample: %s"
                % (len(missing), len(wanted), ", ".join(missing)))

    male, female = find_rigs()
    log("master      : %s" % bpy.data.filepath)
    log("male rig    : %r bones=%d" % (male.name, len(male.data.bones)))
    if female:
        log("female rig  : %r bones=%d" % (female.name, len(female.data.bones)))

    # Clear any bound action before anything is measured: the master opens at frame 101 with HipsAction
    # bound, and a posed object matrix silently offsets every rest joint.
    for rig in (male, female):
        if rig is not None and rig.animation_data:
            rig.animation_data.action = None
    bpy.context.view_layer.update()

    # Captured ONCE: every clip on every rig must be built against the same rest object matrix.
    rest_objects = {rig.name: rig.matrix_world.copy() for rig in (male, female) if rig is not None}

    map_male = matched_bones(male, avatar)
    map_female = matched_bones(female, avatar) if female else {}
    log("bone map    : male %d/%d  female %d"
        % (len(map_male), len(avatar["bones"]), len(map_female)))

    unity_pts, blender_pts = [], []
    for name in SOLVE_JOINTS:
        if name not in map_male or name not in avatar["rest"]:
            continue
        kind, target = map_male[name]
        unity_pts.append(Vector(avatar["rest"][name]["p"]))
        blender_pts.append(rest_world(male, kind, target).translation.copy())
    frame_rot, rms, runner = solve_frame(unity_pts, blender_pts)
    # The master's own rest bone directions act as the correspondence hint for the source's
    # continuation choice (see compute_source_frame).
    master_dirs = {}
    for name, (kind, target) in map_male.items():
        if kind == "bone":
            master_dirs[name] = ((rest_objects[male.name] @ target.bone.matrix_local).to_3x3()
                                 @ Vector((0.0, 1.0, 0.0)))
    source_rot, source_dir = compute_source_frame(avatar, frame_rot, master_dirs)
    log("source frame: %d rest rotation(s), %d direction(s)" % (len(source_rot), len(source_dir)))
    # Persisted so the accuracy probe scores against the SAME correspondence this build used, rather
    # than re-deriving it (which is how a measurement ends up disagreeing with the thing it measures).
    with open(os.path.join(data_dir, "source-dirs.json"), "w", encoding="utf-8") as fh:
        json.dump({"frameMatrix": [[frame_rot[i][j] for j in range(3)] for i in range(3)],
                   "dirs": {k: list(v) for k, v in source_dir.items()}}, fh, indent=1)
    log("frame solve : rms=%.4f m over %d torso/leg joints (runner-up %.4f m) %s"
        % (rms, len(unity_pts), runner, "AMBIGUOUS" if runner < rms * 2.0 + 0.002 else "distinct"))
    log("frame matrix: %s" % [[round(frame_rot[i][j], 0) for j in range(3)] for i in range(3)])

    # Arms are reported separately: A-pose vs T-pose legitimately differs here, so a large number is
    # expected and must not be read as a frame error.
    arm_err = []
    for name in ("LeftArm", "RightArm", "LeftForeArm", "LeftHand", "RightHand"):
        if name not in map_male or name not in avatar["rest"]:
            continue
        kind, target = map_male[name]
        u = Vector(avatar["rest"][name]["p"])
        b = rest_world(male, kind, target).translation
        arm_err.append(((frame_rot @ u) - b).length)
    if arm_err:
        log("arm rest gap: mean=%.3f m (A-pose vs T-pose - expected, not used in the fit)"
            % (sum(arm_err) / len(arm_err)))

    scene = bpy.context.scene
    scene.render.fps = 30
    report = {"frameRms": rms, "frameRunnerUp": runner, "solveJoints": len(unity_pts),
              "frameMatrix": [[frame_rot[i][j] for j in range(3)] for i in range(3)],
              "armRestGapMean": (sum(arm_err) / len(arm_err)) if arm_err else None,
              "clips": [], "rigs": {}, "missing": missing}

    for old in list(bpy.data.actions):
        if old.name.startswith("UmaLoop_"):
            old.use_fake_user = False
            bpy.data.actions.remove(old)

    for rig, mapping, label in ((male, map_male, "male"), (female, map_female, "female")):
        if rig is None or not mapping:
            continue
        rig.animation_data_create()
        rig.animation_data.action = None
        action = bpy.data.actions.new("UmaLoop_%s" % label)
        action.use_fake_user = True

        start = int(opts["frame_offset"])
        for clip in clips:
            stats = build_action(rig, action, avatar, clip, mapping, frame_rot, start,
                                 opts["in_place"], source_rot, source_dir,
                                 rest_objects[rig.name])
            stats["clip"] = clip["clip"]
            report["clips"].append(dict(stats, rig=label))
            log("%-6s %-26s frames %4d..%-4d keys=%6d"
                % (label, clip["clip"], stats["start"], stats["end"], stats["keyed"]))
            start += clip["frames"]
        report["rigs"][label] = {"start": int(opts["frame_offset"]), "end": start - 1,
                                 "frames": start - int(opts["frame_offset"])}

    total_end = max(r["end"] for r in report["rigs"].values())
    scene.frame_start = int(opts["frame_offset"])
    scene.frame_end = total_end
    scene.frame_set(int(opts["frame_offset"]))
    log("scene range : %d..%d at %d fps" % (scene.frame_start, scene.frame_end, scene.render.fps))

    if opts.get("debug"):
        for rig, label in ((male, "male"), (female, "female")):
            if rig is None:
                continue
            ad = rig.animation_data
            act = ad.action if ad else None
            slots = list(getattr(act, "slots", []) or []) if act else []
            log("%s action=%r slot=%r slots=%d"
                % (label, act.name if act else None,
                   getattr(ad, "action_slot", None) if ad else None,
                   len(slots)))
            if act is not None:
                curves = []
                legacy = getattr(act, "fcurves", None)
                if legacy is not None:
                    curves = list(legacy)
                if not curves:
                    for layer in getattr(act, "layers", []):
                        for strip in getattr(layer, "strips", []):
                            for bag in getattr(strip, "channelbags", []):
                                curves.extend(bag.fcurves)
                log("%s curves=%d" % (label, len(curves)))

        for f in (int(opts["frame_offset"]), (int(opts["frame_offset"]) + total_end) // 2):
            scene.frame_set(f)
            bpy.context.view_layer.update()
            parts = ["obj=(%.3f,%.3f,%.3f)" % tuple(male.matrix_world.translation)]
            for name in ("Hips", "Head", "LeftHand", "LeftFoot", "RightFoot"):
                pb = male.pose.bones.get(name)
                if pb is None:
                    continue
                w = male.matrix_world @ pb.head
                parts.append("%s=(%.3f,%.3f,%.3f)" % (name, w.x, w.y, w.z))
            log("pose f%d: %s" % (f, " ".join(parts)))

        # Achieved bone direction, for the chain that decides whether the body stands up.
        clip0 = clips[0]
        local_f = min(5, clip0["frames"] - 1)
        scene.frame_set(int(opts["frame_offset"]) + local_f)
        bpy.context.view_layer.update()
        obj_rot = male.matrix_world.to_quaternion().to_matrix()
        for name in ("LowerBack", "Spine", "Spine1", "Neck", "Head",
                     "LeftUpLeg", "LeftLeg", "LeftFoot", "LeftArm", "LeftForeArm"):
            pb = male.pose.bones.get(name)
            track = clip0["tracks"].get(name)
            if pb is None or track is None or name not in source_rot:
                continue
            src = (frame_rot @ quat_of(track["q"][local_f]).to_matrix()
                   @ frame_rot.transposed())
            want = (src @ source_rot[name].transposed() @ source_dir.get(
                name, Vector((0.0, 1.0, 0.0)))).normalized()
            got = obj_rot @ (pb.matrix.to_3x3() @ Vector((0.0, 1.0, 0.0)))
            log("aim %-12s want=(%.2f,%.2f,%.2f) got=(%.2f,%.2f,%.2f)"
                % (name, want.x, want.y, want.z, got.x, got.y, got.z))
        for name in ("Hips", "Head", "LeftHand", "LeftFoot"):
            if name in avatar["rest"]:
                u = Vector(avatar["rest"][name]["p"])
                c = frame_rot @ u
                log("source %-10s converted=(%.3f,%.3f,%.3f)" % (name, c.x, c.y, c.z))

    # Verification: the body must actually move, and must not sink through the floor. Both numbers are
    # COMPARED, not only recorded - `lowZ` against the master's own floor, `moveMax` against the minimum
    # displacement - and both verdicts go into the report so the check is readable after the run, not just
    # in the log.
    for rig, label in ((male, "male"), (female, "female")):
        if rig is None or not report["rigs"].get(label):
            continue
        body = next((o for o in bpy.data.objects
                     if o.type == "MESH" and o.parent == rig and "UMA_Human" in o.name), None)
        if body is None:
            log("%s: no UMA body mesh bound - deformation NOT verified" % label)
            continue
        r = report["rigs"][label]
        samples = [r["start"], (r["start"] + r["end"]) // 2, r["end"]]
        pts = [eval_verts(body, f) for f in samples]
        moved = max(max((p[i] - pts[0][i]).length for i in range(len(p))) for p in pts[1:])
        low_z = min(min(v.z for v in p) for p in pts)
        static = moved <= MIN_DISPLACEMENT
        floor_ok = low_z >= FLOOR_Z - FLOOR_BAND
        r.update({"body": body.name, "moveMax": moved, "lowZ": low_z, "static": static,
                  "floorZ": FLOOR_Z, "floorBand": FLOOR_BAND, "floorOk": floor_ok})
        log("%-6s body=%r displace=%.4f m (min %.3f)  lowestZ=%.4f m (floor %.3f, band %.2f)  %s"
            % (label, body.name, moved, MIN_DISPLACEMENT, low_z, FLOOR_Z, FLOOR_BAND,
               "THROUGH FLOOR" if not floor_ok else ("STATIC?" if static else "OK")))
        if not floor_ok:
            problem("%s body reaches z=%.3f m, %.3f m below the floor (band %.3f m)"
                    % (label, low_z, FLOOR_Z - low_z, FLOOR_BAND))
        elif static and len(clips) > 1:
            # One clip may legitimately be an idle (a recorded idle-only build moves 0.009 m); several
            # clips that barely move means the retarget did not animate the body at all.
            problem("%s body moves only %.4f m across %d clips - the retarget did not animate it"
                    % (label, moved, len(clips)))

    report_path = opts["report"] or os.path.join(data_dir, "build-report.json")
    with open(report_path, "w", encoding="utf-8") as fh:
        json.dump(report, fh, indent=1)
    log("report      : %s" % report_path)

    if PROBLEMS:
        # The report above is already on disk so the failure can be diagnosed, but the master is NOT
        # written: replacing the last good loop with a partial one is worse than leaving it alone. The
        # exit is non-zero and names what was wrong, so the run cannot read as DONE.
        raise SystemExit("FAILED_UMALOOP: " + "; ".join(PROBLEMS))

    if opts["render"]:
        r = report["rigs"].get("male") or next(iter(report["rigs"].values()))
        span = max(1, (r["end"] - r["start"]) // 6)
        frames = [r["start"] + i * span for i in range(4) if r["start"] + i * span <= r["end"]]
        render_frames(scene, frames, opts["render"])

    if opts["no_save"]:
        log("SKIPPED SAVE (--no-save)")
    else:
        # A COPY BEFORE THE WRITE, and taken from DISK: the in-memory master has already been changed by
        # this run, so only the on-disk file is the authored state that this save is about to replace.
        if bpy.data.filepath and os.path.abspath(out) == os.path.abspath(bpy.data.filepath):
            backup = out[:-len(".blend")] + ".pre-umaloop.blend"
            if not os.path.exists(backup):
                shutil.copy2(out, backup)
                log("backup      : %s" % backup)
            else:
                log("backup already exists, left alone: %s" % backup)

        log("orphans kept: %d" % len(preserve_orphans()))
        bpy.ops.wm.save_as_mainfile(filepath=out)
        log("SAVED %s" % out)
    log("DONE_UMALOOP")


main()
