"""Isolate where the nurse's bind is good and where it is not.

Renders the rest pose plus one single-bone rotation at a time. A bone whose rotation leaves the rest
of the body untouched is correctly weighted; one that drags unrelated geometry with it is not. This
separates "the bind is broken" from "the A-pose simply reveals the dress", which a multi-bone pose
cannot distinguish.

Reads artifacts/arp-rig/nurse-rigged.blend, writes renders + nurse-isolate.json. Never saves the blend.
"""
import bpy
import json
import math
import os
import traceback
from mathutils import Vector

OUT_DIR = r"A:\Zombera\artifacts\arp-rig"
SRC = os.path.join(OUT_DIR, "nurse-rigged.blend")
REPORT = os.path.join(OUT_DIR, "nurse-isolate.json")

report = {"tests": []}


def say(text):
    print(text, flush=True)


def looks_at(cam, target):
    direction = (cam.location - target).normalized()
    cam.rotation_euler = direction.to_track_quat("Z", "Y").to_euler()


def run():
    bpy.ops.wm.open_mainfile(filepath=SRC)
    body = bpy.data.objects["Nurse"]
    rig = next(o for o in bpy.data.objects if o.type == "ARMATURE")

    pts = [body.matrix_world @ v.co for v in body.data.vertices]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    centre = (lo + hi) * 0.5
    radius = max(hi - lo) * 0.5

    forward = (body.matrix_world.to_3x3() @ Vector((0.0, 0.0, -1.0))).normalized()
    up = (body.matrix_world.to_3x3() @ Vector((0.0, 1.0, 0.0))).normalized()

    world = bpy.data.worlds.new("W")
    bpy.context.scene.world = world
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.05, 0.05, 0.06, 1)
    for name, loc, energy in (("key", (2.0, -3.0, 2.5), 900.0),
                              ("fill", (-2.5, -1.5, 1.2), 400.0),
                              ("rim", (0.0, 3.0, 2.0), 600.0)):
        ld = bpy.data.lights.new(name, type="AREA")
        ld.energy = energy
        ld.size = 3.0
        o = bpy.data.objects.new(name, ld)
        o.location = Vector(loc) + centre
        bpy.context.scene.collection.objects.link(o)

    scene = bpy.context.scene
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 560
    scene.render.resolution_y = 800
    cam_data = bpy.data.cameras.new("cam")
    cam_data.type = "ORTHO"
    cam_data.ortho_scale = radius * 2.6
    cam = bpy.data.objects.new("cam", cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam

    def shoot(name, view="front"):
        if view == "front":
            cam.location = centre + forward * (radius * 4.0)
        else:
            side = forward.cross(up).normalized()
            cam.location = centre + side * (radius * 4.0)
        looks_at(cam, centre)
        scene.render.filepath = os.path.join(OUT_DIR, name)
        bpy.ops.render.render(write_still=True)
        say("RENDERED %s" % name)

    def reset_pose():
        for pb in rig.pose.bones:
            pb.rotation_mode = "XYZ"
            pb.rotation_euler = (0.0, 0.0, 0.0)
            pb.location = (0.0, 0.0, 0.0)
            pb.scale = (1.0, 1.0, 1.0)
        bpy.context.view_layer.update()

    # Rest pose, both axes.
    reset_pose()
    shoot("iso-00-rest-front.png")
    shoot("iso-00-rest-side.png", view="side")

    # One bone at a time. Each entry is (label, preferred bone names, degrees, local axis).
    tests = [
        ("leg", ("thigh.l", "upper_leg.l", "upleg.l"), 45.0, 2),
        ("arm", ("arm.l", "upper_arm.l"), 45.0, 2),
        ("spine", ("spine.001", "spine.002", "spine"), 25.0, 2),
        ("head", ("head.x", "head", "neck.x"), 25.0, 2),
    ]

    for label, names, angle, axis in tests:
        reset_pose()
        used = None
        for n in names:
            pb = rig.pose.bones.get(n)
            if pb is not None:
                pb.rotation_mode = "XYZ"
                pb.rotation_euler[axis] += math.radians(angle)
                used = n
                break
        say("TEST %s bone=%s angle=%.0f deg" % (label, used, angle))
        report["tests"].append({"label": label, "bone": used, "angle": angle})
        if used is None:
            say("  no bone matched %s" % (names,))
            continue
        bpy.context.view_layer.update()
        shoot("iso-%s-front.png" % label)
        shoot("iso-%s-side.png" % label, view="side")

    # Which bones own the torso vertices? Report the groups carrying the most weight mass, which
    # says whether the skirt is bound to spine/hips (correct) or to something else (a mis-bind).
    mass = {}
    for v in body.data.vertices:
        for g in v.groups:
            if g.weight > 1e-6:
                name = body.vertex_groups[g.group].name
                mass[name] = mass.get(name, 0.0) + g.weight
    top = sorted(mass.items(), key=lambda kv: kv[1], reverse=True)[:25]
    report["weight_mass_top"] = [(n, round(w, 1)) for n, w in top]
    say("TOP WEIGHT MASS:")
    for n, w in top:
        say("   %-22s %.1f" % (n, w))

    report["ok"] = True


def run_and_report():
    try:
        run()
    except Exception:  # noqa: BLE001
        report["fatal"] = traceback.format_exc()
        say("FATAL\n" + report["fatal"])
    with open(REPORT, "w", encoding="utf-8") as handle:
        json.dump(report, handle, indent=2)
    say("-> %s" % REPORT)


def _deferred():
    try:
        run_and_report()
    finally:
        bpy.ops.wm.quit_blender()
    return None


if bpy.app.background:
    run_and_report()
else:
    bpy.app.timers.register(_deferred, first_interval=0.5)
