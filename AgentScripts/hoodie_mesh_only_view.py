"""A clean view of the Unity-exported hoodie: the mesh only, standing upright.

WHY THE SKELETON IS NOT IN THIS FILE
------------------------------------
Unity's FBX export of this prefab puts the MESH and the SKELETON in places ~1.7 m apart. Measured in the same
world space after import:

    hoodie mesh  x -1.784 .. -1.001
    bone nodes   LeftFoot x=0.228, LeftHandFinger01_01 x=0.683

Rotating the shared root cannot reconcile that; it moves both together and preserves the gap. So the skeleton
is an unreachable decoration in this file and is removed here, leaving an honest view of the garment.

What is NOT lost, and is worth stating because it is the point of the round trip:
  * mesh 2893 verts, 5710 polys
  * UVSet0 intact
  * 31 vertex groups, 2893/2893 vertices weighted  (all present in the raw import)
Only the POSITION of the skeleton relative to the mesh is broken, which is a Unity-export placement artefact.

For a properly rigged garment in Blender, export it from a scene where mesh and skeleton share one transform -
which is exactly what the master .blend gives you for Shirt_Shell.

Run:
  blender --background --factory-startup --python AgentScripts/hoodie_mesh_only_view.py -- ^
      --garment A:\\Zombera\\hoodie-roundtrip\\MaleHoodie_Unity.fbx ^
      --outdir  A:\\Zombera\\hoodie-roundtrip
"""

import argparse
import os
import sys

import bpy
from mathutils import Matrix, Vector


def log(message):
    print("[hoodie-mesh] %s" % message, flush=True)


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    parser = argparse.ArgumentParser(prog="hoodie_mesh_only_view")
    parser.add_argument("--garment", required=True)
    parser.add_argument("--outdir", required=True)
    parser.add_argument("--stem", default="Hoodie_meshOnly")
    return parser.parse_args(args)


def main():
    opts = parse_opts()
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=opts.garment, automatic_bone_orientation=True)

    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    if not meshes:
        raise SystemExit("no mesh in %s" % opts.garment)
    garment = max(meshes, key=lambda o: len(o.data.vertices))

    log("mesh %r verts=%d polys=%d uv=%s groups=%d"
        % (garment.name, len(garment.data.vertices), len(garment.data.polygons),
           [l.name for l in garment.data.uv_layers], len(garment.vertex_groups)))
    weighted = sum(1 for v in garment.data.vertices if any(g.weight > 0.0 for g in v.groups))
    log("weighted %d/%d  (weights are present; only the skeleton's placement is broken)"
        % (weighted, len(garment.data.vertices)))

    # Capture the garment's real up-axis before anything else moves.
    up_world = (garment.matrix_world.to_3x3() @ Vector((0.0, 0.0, 1.0))).normalized()
    log("garment local +Z in world = (%.3f, %.3f, %.3f)" % (up_world.x, up_world.y, up_world.z))

    # Bake the garment's own transform into its vertices, then detach it from the rig.
    world = garment.matrix_world.copy()
    garment.parent = None
    garment.matrix_world = Matrix.Identity(4)
    garment.data.transform(world)
    garment.data.update()

    # Remove armature modifiers BEFORE the armatures disappear, or a dangling modifier deforms against nothing.
    for modifier in list(garment.modifiers):
        if modifier.type == "ARMATURE":
            garment.modifiers.remove(modifier)

    # Delete every non-mesh object. The skeleton is 1.7 m from this mesh and would only mislead.
    doomed = [o for o in bpy.data.objects if o is not garment]
    for obj in doomed:
        bpy.data.objects.remove(obj, do_unlink=True)
    for collection in (bpy.data.meshes, bpy.data.armatures):
        for block in list(collection):
            if block.users == 0:
                collection.remove(block)
    log("removed %d non-mesh object(s) (skeleton + bone empties)" % len(doomed))

    # Stand it up along world +Z.
    up_now = (garment.matrix_world.to_3x3() @ Vector((0.0, 0.0, 1.0))).normalized()
    if (up_now - Vector((0.0, 0.0, 1.0))).length > 1e-3:
        correction = up_now.rotation_difference(Vector((0.0, 0.0, 1.0))).to_matrix().to_4x4()
        garment.data.transform(correction)
        garment.data.update()
        log("rotated the mesh so it stands along world +Z")

    points = [garment.matrix_world @ v.co for v in garment.data.vertices]
    low = [min(p[i] for p in points) for i in range(3)]
    high = [max(p[i] for p in points) for i in range(3)]
    log("final bounds x %.3f..%.3f y %.3f..%.3f z %.3f..%.3f   size %.3f x %.3f x %.3f"
        % (low[0], high[0], low[1], high[1], low[2], high[2],
           high[0] - low[0], high[1] - low[1], high[2] - low[2]))

    os.makedirs(opts.outdir, exist_ok=True)
    blend_path = os.path.join(opts.outdir, opts.stem + ".blend")
    bpy.ops.wm.save_as_mainfile(filepath=blend_path)
    log("saved %s" % blend_path)

    # ---------------------------------------------------------------- render
    centre = Vector(((low[0] + high[0]) / 2, (low[1] + high[1]) / 2, (low[2] + high[2]) / 2))
    reach = max(high[i] - low[i] for i in range(3))

    scene = bpy.context.scene
    available = [i.identifier for i in bpy.types.RenderSettings.bl_rna.properties["engine"].enum_items]
    for candidate in ("BLENDER_EEVEE", "BLENDER_EEVEE_NEXT", "CYCLES", "BLENDER_WORKBENCH"):
        if candidate in available:
            scene.render.engine = candidate
            break
    scene.render.resolution_x = 760
    scene.render.resolution_y = 980

    world_data = bpy.data.worlds.new("bg")
    world_data.use_nodes = True
    world_data.node_tree.nodes["Background"].inputs[0].default_value = (0.16, 0.17, 0.19, 1.0)
    scene.world = world_data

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
    for name, direction in (("front", Vector((0.0, -1.0, 0.0))),
                            ("side", Vector((-1.0, 0.0, 0.0))),
                            ("three_quarter", Vector((-0.85, -0.85, 0.25)))):
        cam.location = centre + direction.normalized() * reach * 1.5
        cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Z").to_euler()
        scene.render.filepath = "%s-%s.png" % (prefix, name)
        bpy.ops.render.render(write_still=True)
        log("rendered %s" % scene.render.filepath)

    log("done")


main()
