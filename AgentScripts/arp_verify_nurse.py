"""Verify the ARP rig on the nurse: inspect structure, pose bones, and render proof.

Three checks, because a bone count alone does not prove a usable rig:
  1. structure - bone count, deform bones, naming, and the full group list
  2. WEIGHTS  - per-vertex group coverage and the max influences per vertex
  3. DEFORMATION - rotate real limb controls and render, so the skin is shown actually moving.

If the pose renders show a bent arm and leg, the weights are bound to the right bones; a rig that is
merely "present" but mis-bound would render unchanged or shredded.

Reads artifacts/arp-rig/nurse-rigged.blend. Writes renders + nurse-verify.json. Never saves the blend.
"""
import bpy
import json
import math
import os
import sys
import traceback
from mathutils import Vector

OUT_DIR = r"A:\Zombera\artifacts\arp-rig"
SRC = os.path.join(OUT_DIR, "nurse-rigged.blend")
REPORT = os.path.join(OUT_DIR, "nurse-verify.json")

report = {}


def say(text):
    print(text, flush=True)
    sys.stdout.flush()


def setup_render(centre, radius):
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
        lo = bpy.data.objects.new(name, ld)
        lo.location = Vector(loc) + centre
        bpy.context.scene.collection.objects.link(lo)

    scene = bpy.context.scene
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 640
    scene.render.resolution_y = 900

    cam_data = bpy.data.cameras.new("cam")
    cam_data.type = "ORTHO"
    cam_data.ortho_scale = radius * 2.4
    cam = bpy.data.objects.new("cam", cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam
    return cam


def render(cam, body, centre, radius, filename, view="front"):
    """Place the camera using the BODY's own axes and aim it at the centre."""
    forward = front_axis(body)
    if view == "front":
        cam.location = centre + forward * (radius * 4.0)
    else:
        # Side view: perpendicular to forward, still horizontal-ish in the body's frame.
        side = forward.cross(up_axis(body)).normalized()
        cam.location = centre + side * (radius * 4.0)
    looks_at(cam, centre)
    bpy.context.scene.render.filepath = os.path.join(OUT_DIR, filename)
    bpy.ops.render.render(write_still=True)
    say("RENDERED %s cam=%s" % (filename, tuple(round(v, 2) for v in cam.location)))


def body_bounds(body):
    pts = [body.matrix_world @ v.co for v in body.data.vertices]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    return lo, hi


def looks_at(cam, target):
    """Point the camera at target.

    The ARP rig leaves the body under a 90-degree X rotation, so the object's local Y is its height
    and Blender world Z is merely its depth. Building the camera rotation from a look direction is
    what keeps the framing correct regardless of that; a hard-coded euler pitched the camera down
    the model's height axis and rendered it flat.
    """
    direction = (cam.location - target).normalized()
    cam.rotation_euler = direction.to_track_quat("Z", "Y").to_euler()


def front_axis(body):
    """World-space direction the character faces, derived from the body's own local axes.

    The face is the -Z side in the mesh's local space (measured: the chin/hand markers sit on the
    local -Z side), so the camera belongs on that side, offset along local -Z.
    """
    return (body.matrix_world.to_3x3() @ Vector((0.0, 0.0, -1.0))).normalized()


def up_axis(body):
    return (body.matrix_world.to_3x3() @ Vector((0.0, 1.0, 0.0))).normalized()


def run():
    bpy.ops.wm.open_mainfile(filepath=SRC)

    body = bpy.data.objects.get("Nurse")
    rig = next((o for o in bpy.data.objects if o.type == "ARMATURE"), None)
    if body is None or rig is None:
        report["fatal"] = "missing body or rig: body=%r rig=%r" % (body, rig)
        return

    report["body"] = body.name
    report["rig"] = rig.name
    report["total_bones"] = len(rig.data.bones)
    deform = [b.name for b in rig.data.bones if b.use_deform]
    report["deform_bones"] = len(deform)
    report["bone_names_sample"] = [b.name for b in rig.data.bones][:60]

    # Armature modifier must actually point at the rig.
    mods = [(m.type, getattr(m, "object", None).name if getattr(m, "object", None) else None)
            for m in body.modifiers]
    report["modifiers"] = mods
    report["parent"] = body.parent.name if body.parent else None
    say("rig=%r bones=%d deform=%d body=%r mods=%s parent=%r"
        % (rig.name, report["total_bones"], report["deform_bones"], body.name, mods, report["parent"]))

    # ---- weight coverage and influence counts
    groups = [g.name for g in body.vertex_groups]
    report["vertex_groups"] = len(groups)
    influences = []
    unweighted = 0
    for v in body.data.vertices:
        w = [g for g in v.groups if g.weight > 1e-6]
        influences.append(len(w))
        if not w:
            unweighted += 1
    influences.sort()
    report["unweighted_verts"] = unweighted
    report["max_influences"] = influences[-1] if influences else 0
    report["median_influences"] = influences[len(influences) // 2] if influences else 0
    report["over4_influences"] = sum(1 for i in influences if i > 4)
    say("groups=%d unweighted=%d maxInfluences=%d median=%d over4=%d"
        % (report["vertex_groups"], unweighted, report["max_influences"],
           report["median_influences"], report["over4_influences"]))

    # Which bones actually carry weight - proves the limb bones are the ones skinned.
    used = set()
    for v in body.data.vertices:
        for g in v.groups:
            if g.weight > 1e-4:
                used.add(body.vertex_groups[g.group].name)
    report["bones_with_weight"] = len(used)
    report["weighted_bone_sample"] = sorted(used)[:50]
    say("bones carrying weight: %d" % len(used))

    lo, hi = body_bounds(body)
    centre = (lo + hi) * 0.5
    radius = max((hi - lo)) * 0.5
    cam = setup_render(centre, radius)

    # ---- baseline (rest pose)
    render(cam, body, centre, radius, "nurse-after-rest.png")

    # ---- posed: find real control bones and rotate them
    posed = []
    for pattern, angle, axis in (
        (("upper_arm.l", "arm.l", "upperarm.l", "shoulder.l"), 45.0, 1),
        (("thigh.l", "upper_leg.l", "upleg.l"), 35.0, 1),
        (("forearm.l", "lower_arm.l", "forearm.l"), 40.0, 1),
    ):
        for name in pattern:
            pb = rig.pose.bones.get(name)
            if pb is None:
                continue
            # Rotate about the bone's local X to swing the limb forward.
            pb.rotation_mode = "XYZ"
            pb.rotation_euler[axis] += math.radians(angle)
            posed.append(name)
            break

    report["posed_bones"] = posed
    say("posed bones: %s" % posed)
    bpy.context.view_layer.update()
    if posed:
        render(cam, body, centre, radius, "nurse-after-posed.png", view="left")

    report["ok"] = bool(posed)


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
