"""Render the Unity-exported hoodie EXACTLY as Blender imports it - no joining, no rebinding.

WHY. The joined/rebound version rendered as a mangled diagonal mass, but the join and the rebind are both
operations I introduced, and joining armatures re-parents their bones, which can change the rest space a
skinned mesh was bound in. This renders the untouched import so the two can be compared: if it looks like a
hoodie here, the damage is mine and the fix is to not do those operations for viewing.

Run:
  blender --background --factory-startup --python AgentScripts/hoodie_as_is.py -- ^
      --garment A:\\Zombera\\hoodie-roundtrip\\MaleHoodie_Unity.fbx ^
      --outdir  A:\\Zombera\\hoodie-roundtrip
"""

import argparse
import os
import sys

import bpy
from mathutils import Vector


def log(message):
    print("[hoodie-asis] %s" % message, flush=True)


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    parser = argparse.ArgumentParser(prog="hoodie_as_is")
    parser.add_argument("--garment", required=True)
    parser.add_argument("--outdir", required=True)
    parser.add_argument("--stem", default="Hoodie_asImported")
    return parser.parse_args(args)


def main():
    opts = parse_opts()
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=opts.garment, automatic_bone_orientation=True)

    for obj in bpy.data.objects:
        loc, rot, scale = obj.matrix_world.decompose()
        log("%-16s %-9s parent=%-12s loc=(%.3f, %.3f, %.3f) rot_euler=(%.2f, %.2f, %.2f) scale=(%.4f, %.4f, %.4f)"
            % (obj.name, obj.type, obj.parent.name if obj.parent else "-",
               loc.x, loc.y, loc.z,
               rot.to_euler().x, rot.to_euler().y, rot.to_euler().z,
               scale.x, scale.y, scale.z))

    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    points = []
    for mesh_obj in meshes:
        local = [v.co for v in mesh_obj.data.vertices]
        if local:
            log("mesh %r verts=%d modifiers=%s" % (mesh_obj.name, len(local),
                                                   [(m.type, getattr(m.object, "name", None)) for m in mesh_obj.modifiers]))
            log("  LOCAL bounds x %.3f..%.3f y %.3f..%.3f z %.3f..%.3f"
                % (min(v.x for v in local), max(v.x for v in local),
                   min(v.y for v in local), max(v.y for v in local),
                   min(v.z for v in local), max(v.z for v in local)))
        points.extend([mesh_obj.matrix_world @ v.co for v in mesh_obj.data.vertices])

    if not points:
        raise SystemExit("nothing to render")

    # ------------------------------------------------------------------ STAND IT UP, WITHOUT JOINING
    # DO NOT join the three armatures: each carries its own object transform, and the mesh has one armature
    # modifier per armature. Joining collapses them into one transform and the mesh comes apart - measured,
    # it rendered as a mangled blob detached from the skeleton. So the three armatures stay exactly as they
    # import, and only the shared parent root is rotated, which moves mesh and all three armatures together
    # and cannot change their relationship.
    garment = max(meshes, key=lambda o: len(o.data.vertices))
    up_world = (garment.matrix_world.to_3x3() @ Vector((0.0, 0.0, 1.0))).normalized()
    log("garment local +Z in world = (%.3f, %.3f, %.3f)" % (up_world.x, up_world.y, up_world.z))
    if (up_world - Vector((0.0, 0.0, 1.0))).length > 1e-3:
        upright = up_world.rotation_difference(Vector((0.0, 0.0, 1.0))).to_matrix().to_4x4()
        for obj in list(bpy.data.objects):
            if obj.parent is None:
                obj.matrix_world = upright @ obj.matrix_world
        bpy.context.view_layer.update()
        log("rotated all parentless roots so the garment stands along world +Z")

    points = []
    for mesh_obj in meshes:
        points.extend([mesh_obj.matrix_world @ v.co for v in mesh_obj.data.vertices])

    low = [min(p[i] for p in points) for i in range(3)]
    high = [max(p[i] for p in points) for i in range(3)]
    centre = Vector(((low[0] + high[0]) / 2, (low[1] + high[1]) / 2, (low[2] + high[2]) / 2))
    reach = max(high[i] - low[i] for i in range(3))
    log("world bounds x %.3f..%.3f y %.3f..%.3f z %.3f..%.3f"
        % (low[0], high[0], low[1], high[1], low[2], high[2]))

    scene = bpy.context.scene
    available = [i.identifier for i in bpy.types.RenderSettings.bl_rna.properties["engine"].enum_items]
    for candidate in ("BLENDER_EEVEE", "BLENDER_EEVEE_NEXT", "CYCLES", "BLENDER_WORKBENCH"):
        if candidate in available:
            scene.render.engine = candidate
            break
    scene.render.resolution_x = 760
    scene.render.resolution_y = 980

    world = bpy.data.worlds.new("bg")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.16, 0.17, 0.19, 1.0)
    scene.world = world

    for name, rotation, energy in (("key", (0.95, 0.15, 0.6), 4.0), ("fill", (1.2, -0.9, -2.4), 1.6)):
        data = bpy.data.lights.new(name, type="SUN")
        data.energy = energy
        light = bpy.data.objects.new(name, data)
        light.rotation_euler = rotation
        bpy.context.collection.objects.link(light)

    cam_data = bpy.data.cameras.new("cam")
    cam_data.lens = 55
    cam = bpy.data.objects.new("cam", cam_data)
    bpy.context.collection.objects.link(cam)
    scene.camera = cam

    prefix = os.path.join(opts.outdir, "renders", opts.stem)
    os.makedirs(os.path.dirname(prefix), exist_ok=True)
    for name, direction in (("front", Vector((0.0, -1.0, 0.0))),
                            ("top", Vector((0.0, 0.0, 1.0))),
                            ("three_quarter", Vector((-0.85, -0.85, 0.22)))):
        cam.location = centre + direction.normalized() * reach * 1.8
        # UP IS WORLD Z: Blender is Z-up, and passing "Y" here made the image's up axis world Y, which
        # presented a correctly standing garment lying on its side.
        cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Z").to_euler()
        scene.render.filepath = "%s-%s.png" % (prefix, name)
        bpy.ops.render.render(write_still=True)
        log("rendered %s" % scene.render.filepath)

    blend_path = os.path.join(opts.outdir, opts.stem + ".blend")
    bpy.ops.wm.save_as_mainfile(filepath=blend_path)
    log("saved %s" % blend_path)


main()
