"""Measure how far the built loop is from the Unity source, per bone.

Read-only. Compares each bone's ACHIEVED world direction in the master against the direction the source
data asks for.

WHY DIRECTION AND NOT ROTATION. The source bone frames are world-aligned (their local +Y points up, not
along the bone), so "same world rotation" is meaningless between the two rigs - a 178-degree rotation
error on a face bone means nothing while the head points the right way. The bone's DIRECTION is the
quantity both rigs share: it comes from the rest joint positions and is rotated by the clip.

The expected direction is `delta @ rest_direction`, where delta is the source's own world rotation delta.
Only bones with a measurable continuation (a child chain) can be scored; leaves are skipped rather than
given a made-up axis.

Usage:
    blender -b <master.blend> --python probe_loop_accuracy.py -- <data-dir> <report.json> [frames]
"""
import json
import math
import os
import sys

import bpy
from mathutils import Quaternion, Vector

Y = Vector((0.0, 1.0, 0.0))


def args():
    argv = sys.argv
    return argv[argv.index("--") + 1:] if "--" in argv else []


def quat_of(q):
    return Quaternion((q[3], q[0], q[1], q[2]))


def source_directions(avatar, frame_rot, rig, rig_name):
    """Bone name -> rest direction in the master's frame, chosen the same way the builder chooses it.

    The continuation is the child whose direction best matches the MASTER's own bone axis. Using the
    tallest subtree instead picks an eye for the head, which produced a fabricated 45-degree error.
    """
    children = {}
    for b in avatar["bones"]:
        if b["parent"]:
            children.setdefault(b["parent"], []).append(b["name"])

    out = {}
    for b in avatar["bones"]:
        name = b["name"]
        pb = rig.pose.bones.get(name)
        if pb is None or name not in avatar["rest"]:
            continue
        hint = ((rig.matrix_world @ pb.bone.matrix_local).to_3x3() @ Y)
        best, best_angle = None, None
        for kid in children.get(name, []):
            if kid not in avatar["rest"]:
                continue
            d = frame_rot @ (Vector(avatar["rest"][kid]["p"]) - Vector(avatar["rest"][name]["p"]))
            if d.length < 1e-6:
                continue
            d.normalize()
            angle = math.degrees(d.angle(hint))
            if best_angle is None or angle < best_angle:
                best, best_angle = d, angle
        if best is not None and best_angle <= 60.0:
            out[name] = best
    return out


def main():
    argv = args()
    data = argv[0] if argv else r"A:\Zombera\artifacts\anim\uma-loop"
    report_path = argv[1] if len(argv) > 1 else os.path.join(data, "build-report.json")
    frames = [int(f) for f in (argv[2] if len(argv) > 2 else "1,124,200,330,470").split(",")]

    avatar = json.load(open(os.path.join(data, "avatar.json"), encoding="utf-8"))
    report = json.load(open(report_path, encoding="utf-8"))
    from mathutils import Matrix
    frame_rot = Matrix(report["frameMatrix"])
    rig = bpy.data.objects["Hips"]

    # Read the SAME correspondence the build used; re-deriving it makes the measurement disagree with
    # the thing it is measuring.
    dirs = {}
    dirs_path = os.path.join(data, "source-dirs.json")
    if os.path.exists(dirs_path):
        raw = json.load(open(dirs_path, encoding="utf-8"))
        frame_rot = Matrix(raw["frameMatrix"])
        dirs = {k: Vector(v) for k, v in raw["dirs"].items()}
    else:
        dirs = source_directions(avatar, frame_rot, rig, "Hips")
    print("[acc] measurable bones: %d" % len(dirs))

    rig = bpy.data.objects["Hips"]
    clip_entries = [c for c in report["clips"] if c.get("rig") == "male"]

    def clip_for(frame):
        for c in clip_entries:
            if c["start"] <= frame <= c["end"]:
                return c
        return None

    for frame in frames:
        entry = clip_for(frame)
        if entry is None:
            continue
        sample = json.load(open(os.path.join(data, "samples", entry["clip"] + ".json"), encoding="utf-8"))
        tracks = sample["tracks"]
        local = frame - entry["start"]

        bpy.context.scene.frame_set(frame)
        bpy.context.view_layer.update()
        obj_rot = rig.matrix_world.to_quaternion().to_matrix()

        rows = []
        for name, d0 in dirs.items():
            track = tracks.get(name)
            pb = rig.pose.bones.get(name)
            if pb is None or track is None or name not in avatar["rest"]:
                continue
            rq = avatar["rest"][name]["q"]
            s0 = frame_rot @ quat_of(rq).to_matrix() @ frame_rot.transposed()
            st = frame_rot @ quat_of(track["q"][local]).to_matrix() @ frame_rot.transposed()
            want = (st @ s0.transposed()) @ d0
            got = obj_rot @ (pb.matrix.to_3x3() @ Y)
            rows.append((math.degrees(got.angle(want)), name))

        rows.sort(reverse=True)
        if not rows:
            continue
        errs = [e for e, _ in rows]
        print("[acc] f%5d %-24s n=%2d mean=%5.1f  median=%5.1f  max=%5.1f (%s)"
              % (frame, entry["clip"], len(errs), sum(errs) / len(errs),
                 sorted(errs)[len(errs) // 2], rows[0][0], rows[0][1]))
        print("[acc]     %s" % ", ".join("%s=%.0f" % (n, e) for e, n in rows[:6]))

    print("[acc] DONE")


main()
