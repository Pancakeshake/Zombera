"""Render sample frames of the saved UMA animation loop, to verify what actually landed on disk.

Read-only towards the .blend. Workbench, so it is fast and headless.

Usage:
    blender -b <master.blend> --python render_uma_loop.py -- <out-dir> <frame,frame,...>
"""
import mathutils
import os
import sys

import bpy


def args():
    argv = sys.argv
    return argv[argv.index("--") + 1:] if "--" in argv else []


def main():
    argv = args()
    out_dir = argv[0] if argv else r"A:\Zombera\artifacts\anim\uma-loop\verify"
    frames = [int(f) for f in (argv[1] if len(argv) > 1 else "1").split(",")]
    os.makedirs(out_dir, exist_ok=True)

    scene = bpy.context.scene
    male = bpy.data.objects.get("Hips")
    print("[render] file=%s  range=%d..%d  male action=%r"
          % (bpy.data.filepath, scene.frame_start, scene.frame_end,
             male.animation_data.action.name if male and male.animation_data else None))

    keep = set()
    for rig in (bpy.data.objects.get("Hips"), bpy.data.objects.get("Hips_Female")):
        if rig is None:
            continue
        keep.add(rig.name)
        for o in bpy.data.objects:
            if o.parent == rig:
                keep.add(o.name)
    for o in bpy.data.objects:
        o.hide_render = o.name not in keep

    cam_data = bpy.data.cameras.new("LoopCam")
    cam = bpy.data.objects.new("LoopCam", cam_data)
    scene.collection.objects.link(cam)
    cam.location = (0.9, -5.2, 1.15)
    cam.rotation_euler = (mathutils.Vector((0.9, 0.0, 1.0)) - cam.location).to_track_quat(
        "-Z", "Y").to_euler()
    cam_data.lens = 45
    scene.camera = cam

    try:
        scene.render.engine = "BLENDER_WORKBENCH"
    except Exception as exc:  # noqa: BLE001
        print("[render] workbench unavailable: %s" % exc)
    scene.render.resolution_x = 520
    scene.render.resolution_y = 720
    scene.render.image_settings.file_format = "PNG"

    for f in frames:
        scene.frame_set(f)
        bpy.context.view_layer.update()
        scene.render.filepath = os.path.join(out_dir, "f%04d.png" % f)
        bpy.ops.render.render(write_still=True)
        print("[render] wrote %s" % scene.render.filepath, flush=True)
    print("[render] DONE")


main()
