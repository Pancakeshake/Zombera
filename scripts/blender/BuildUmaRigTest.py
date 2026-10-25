"""Author a motion-range test animation directly on the UMA master rigs.

WHY THIS REPLACES THE RETARGET FOR NOW. The Unity clips are bound to a true T-pose while the master's
rigs are bound in an A-pose (arm span 1.241 m against 1.624 m). Bridging that is a bind-pose change,
not a maths fix - every retarget variant either tore the shoulders or left the arms 42 degrees low.
A range test needs none of it: every pose here is a LOCAL rotation on the master's own bones, so the
rest pose is irrelevant and the deformation is exactly what the rig and weights produce.

WHAT IT DOES. Walks bone by bone, axis by axis, out to a limit and back to rest. That exercises every
joint the rig has without assuming which local axis does what - on this rig the bone roll varies, so
X/Y/Z are all swept rather than labelled "bend"/"twist". Each section gets a pose marker naming it, so
the deformation at any limit is one click away.

Usage:
    blender -b <master.blend> --python BuildUmaRigTest.py -- --out <output.blend> [--report <txt>]

--out is REQUIRED. Defaulting it to the master the script was opened on meant a run made "just to look
at the motion" rewrote the authored master; there is no flag that declines the write.
"""
import json
import os
import shutil
import sys

import bpy
from mathutils import Quaternion, Vector

# (bone, peak amplitude in degrees). Amplitude is the range the joint is pushed to, not a target pose.
BONES = [
    ("LowerBack", 20.0), ("Spine", 20.0), ("Spine1", 20.0),
    ("Neck", 25.0), ("Head", 25.0), ("Mandible", 18.0),
    ("LeftShoulder", 20.0), ("LeftArm", 45.0), ("LeftForeArm", 60.0), ("LeftHand", 30.0),
    ("RightShoulder", 20.0), ("RightArm", 45.0), ("RightForeArm", 60.0), ("RightHand", 30.0),
    ("LeftUpLeg", 45.0), ("LeftLeg", 60.0), ("LeftFoot", 25.0),
    ("RightUpLeg", 45.0), ("RightLeg", 60.0), ("RightFoot", 25.0),
]

AXES = (("X", Vector((1.0, 0.0, 0.0))),
        ("Y", Vector((0.0, 1.0, 0.0))),
        ("Z", Vector((0.0, 0.0, 1.0))))

REST_HEAD = 30          # frames of rest before the sweep
SECTION = 18            # frames per joint-axis sweep (out, hold, back)
COMBINED = 60           # frames for the full-body pose
REST_TAIL = 30
FPS = 30


def parse_args():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    return {
        "out": args[args.index("--out") + 1] if "--out" in args else None,
        "report": args[args.index("--report") + 1] if "--report" in args else None,
    }


def log(m):
    print("[rigtest] %s" % m, flush=True)


def reset_pose(rig):
    for pb in rig.pose.bones:
        pb.rotation_mode = "QUATERNION"
        pb.rotation_quaternion = (1.0, 0.0, 0.0, 0.0)
        pb.location = (0.0, 0.0, 0.0)
        pb.scale = (1.0, 1.0, 1.0)


def key_bone(pb, frame):
    pb.keyframe_insert("rotation_quaternion", frame=frame)


def build(rig, action, sections, log=log):
    """Write the whole sweep into `action`. All poses are local rotations from rest."""
    rig.animation_data_create()
    rig.animation_data.action = action
    slot = getattr(rig.animation_data, "action_slot", None)
    if slot is None and getattr(action, "slots", None):
        rig.animation_data.action_slot = action.slots[0]

    reset_pose(rig)
    rig.rotation_mode = "QUATERNION"
    rest_rot = rig.rotation_quaternion.copy()
    rest_loc = rig.location.copy()

    keyed = 0
    for sec in sections:
        f0, frames = sec["start"], sec["frames"]
        mid = f0 + frames // 2
        end = f0 + frames

        for name, quat in sec["bones"]:
            pb = rig.pose.bones.get(name)
            if pb is None:
                log("missing bone %r - section %r skipped" % (name, sec["name"]))
                continue
            pb.rotation_quaternion = (1.0, 0.0, 0.0, 0.0)
            key_bone(pb, f0)
            pb.rotation_quaternion = quat
            key_bone(pb, mid)
            if sec.get("hold"):
                key_bone(pb, mid + sec["hold"])
            pb.rotation_quaternion = (1.0, 0.0, 0.0, 0.0)
            key_bone(pb, end)
            keyed += 3

        if sec.get("hip_yaw") is not None:
            rig.rotation_quaternion = rest_rot
            rig.keyframe_insert("rotation_quaternion", frame=f0)
            rig.rotation_quaternion = rest_rot @ Quaternion((0.0, 0.0, 1.0), sec["hip_yaw"])
            rig.keyframe_insert("rotation_quaternion", frame=mid)
            rig.rotation_quaternion = rest_rot
            rig.keyframe_insert("rotation_quaternion", frame=end)
            keyed += 3

        try:
            action.pose_markers.new(sec["name"]).frame = f0
        except Exception as exc:  # noqa: BLE001
            log("pose markers unavailable: %s" % exc)
            break

    rig.location = rest_loc
    return keyed


def plan_sections(top_bone_count):
    """Frame plan for the whole sweep."""
    sections = []
    frame = 1
    sections.append({"name": "rest (A-pose)", "start": frame, "frames": REST_HEAD, "bones": []})
    frame += REST_HEAD

    for bone, amp in BONES:
        for axis_name, axis in AXES:
            quat = Quaternion(axis, amp * 3.141592653589793 / 180.0)
            sections.append({"name": "%s %s %+.0f" % (bone, axis_name, amp),
                             "start": frame, "frames": SECTION,
                             "bones": [(bone, quat)]})
            frame += SECTION

    # A single full-body pose, to see the joints working together. Signs are MIRRORED on the right so
    # both arms lift; the axis sweep showed X is the lateral raise on this rig, and Z swung the arms
    # behind the back (measured at frame 778 with Z +-55).
    def q(axis, deg):
        return Quaternion(axis, deg * 3.141592653589793 / 180.0)

    combined = [
        ("LowerBack", q(Vector((1, 0, 0)), 10.0)),
        ("Spine1", q(Vector((0, 0, 1)), 15.0)),
        ("Head", q(Vector((0, 0, 1)), 25.0)),
        ("LeftArm", q(Vector((1, 0, 0)), 65.0)),
        ("RightArm", q(Vector((1, 0, 0)), -65.0)),
        ("LeftForeArm", q(Vector((1, 0, 0)), 55.0)),
        ("RightForeArm", q(Vector((1, 0, 0)), -55.0)),
        ("LeftUpLeg", q(Vector((1, 0, 0)), -30.0)),
        ("RightUpLeg", q(Vector((1, 0, 0)), -30.0)),
        ("LeftLeg", q(Vector((1, 0, 0)), 50.0)),
        ("RightLeg", q(Vector((1, 0, 0)), 50.0)),
        ("LeftFoot", q(Vector((1, 0, 0)), -20.0)),
        ("RightFoot", q(Vector((1, 0, 0)), -20.0)),
    ]
    sections.append({"name": "full body pose", "start": frame, "frames": COMBINED,
                     "bones": combined, "hold": COMBINED // 3})
    frame += COMBINED

    sections.append({"name": "rest (loop)", "start": frame, "frames": REST_TAIL, "bones": []})
    frame += REST_TAIL
    return sections, frame - 1


def finger_sections(start_frame):
    """Curl every finger segment on both hands, as one section per hand."""
    out = []
    for side in ("Left", "Right"):
        bones = []
        for pb in bpy.data.objects["Hips"].pose.bones:
            if pb.name.startswith(side + "HandFinger"):
                bones.append((pb.name, Quaternion((1.0, 0.0, 0.0), 0.9)))
        if bones:
            out.append({"name": "%s fingers curl" % side, "start": start_frame,
                        "frames": SECTION * 2, "bones": bones})
            start_frame += SECTION * 2
    return out, start_frame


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


def preserve_orphans():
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


def main():
    opts = parse_args()
    out = opts["out"]
    if not out:
        raise SystemExit(
            "--out is required: this script is opened on the authored master and must not default its "
            "output to that file. Pass --out <master.blend> deliberately to replace it (a .pre-rigtest "
            "copy is written first), or --out <some-other.blend> to leave the master untouched.")
    male = bpy.data.objects.get("Hips")
    female = bpy.data.objects.get("Hips_Female")
    if male is None:
        raise SystemExit("no 'Hips' object - is this the UMA master?")

    for rig in (male, female):
        if rig is None:
            continue
        if rig.animation_data:
            rig.animation_data.action = None
        reset_pose(rig)
    bpy.context.view_layer.update()

    for old in list(bpy.data.actions):
        if old.name.startswith("RigTest_"):
            old.use_fake_user = False
            bpy.data.actions.remove(old)

    sections, last = plan_sections(len(BONES))
    fingers, last = finger_sections(last + 1)
    sections.extend(fingers)
    total = last

    log("plan        : %d sections, %d frames (%.1f s at %d fps)"
        % (len(sections), total, total / float(FPS), FPS))

    scene = bpy.context.scene
    scene.render.fps = FPS

    done = {}
    for rig, label in ((male, "male"), (female, "female")):
        if rig is None:
            continue
        action = bpy.data.actions.new("RigTest_%s" % label)
        action.use_fake_user = True
        keyed = build(rig, action, sections)
        done[label] = action.name
        log("%-6s %-16s keys=%d  range=%s" % (label, action.name, keyed,
                                              tuple(round(v, 1) for v in action.frame_range)))

    scene.frame_start = 1
    scene.frame_end = total
    scene.frame_set(1)
    log("scene       : 1..%d at %d fps" % (total, FPS))

    # Verification: sample each section's PEAK, not its boundaries - every section starts and ends at
    # rest, so boundary sampling measured 0.036 m and said nothing. Per-section peaks also expose a
    # joint that does not move at all (a wrong bone name, or a rotation the rig ignores).
    report = {"sections": len(sections), "frames": total, "rigs": {}}
    for rig, label in ((male, "male"), (female, "female")):
        if rig is None:
            continue
        body = next((o for o in bpy.data.objects
                     if o.type == "MESH" and o.parent == rig and "UMA_Human" in o.name), None)
        if body is None:
            continue
        base = eval_verts(body, 1)
        rows = []
        for sec in sections:
            if not sec["bones"]:
                continue
            peak = sec["start"] + sec["frames"] // 2
            pts = eval_verts(body, peak)
            rows.append((max((p - b).length for p, b in zip(pts, base)), sec["name"]))
        rows.sort()
        dead = [n for m, n in rows if m < 0.005]
        report["rigs"][label] = {"body": body.name,
                                 "sections": [{"name": n, "moveMax": m} for m, n in rows],
                                 "deadSections": dead}
        log("%-6s body=%r sections=%d  max=%.3f m  min=%.3f m  dead=%d %s"
            % (label, body.name, len(rows), rows[-1][0] if rows else 0.0,
               rows[0][0] if rows else 0.0, len(dead), dead[:6]))
        log("%-6s strongest: %s" % (label, ", ".join("%s=%.2f" % (n, m) for m, n in rows[-5:])))

    report_path = opts["report"] or os.path.join(os.path.dirname(out), "uma-rigtest-report.json")
    with open(report_path, "w", encoding="utf-8") as fh:
        json.dump(report, fh, indent=1)
    log("report      : %s" % report_path)
    log("orphans kept: %d" % len(preserve_orphans()))

    # A COPY BEFORE THE WRITE, and taken from DISK: the in-memory master has already been changed by this
    # run, so only the on-disk file is the authored state that this save is about to replace.
    if bpy.data.filepath and os.path.abspath(out) == os.path.abspath(bpy.data.filepath):
        backup = out[:-len(".blend")] + ".pre-rigtest.blend"
        if not os.path.exists(backup):
            shutil.copy2(out, backup)
            log("backup      : %s" % backup)
        else:
            log("backup already exists, left alone: %s" % backup)

    bpy.ops.wm.save_as_mainfile(filepath=out)
    log("SAVED %s" % out)
    log("DONE_RIGTEST")


main()
