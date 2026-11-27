"""Test-only deterministic FBX fixture generator for the recipe smoke.

NOT run by the worker. Run only inside a real Blender booking, later:

    "C:\\Program Files\\Blender Foundation\\Blender 5.1\\blender.exe" \
      --background --factory-startup --disable-autoexec \
      --python scripts\\orch\\tests\\fixtures\\New-OrchRecipeFbxFixture.py -- \
      --out A:\\ZomberaTemp\\orch-lab-cli-recipes-20261108\\test-state\\real-fbx

Creates fixture_Retopo.fbx with a UV-mapped quad mesh, one-bone armature, every vertex
weighted 1.0, a bound armature modifier, and a packed 4x4 base-color image. No scene is saved.
"""
import argparse
import os
import sys

import bpy


def parse_args():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    parser = argparse.ArgumentParser()
    parser.add_argument("--out", required=True)
    return parser.parse_args(args)


def clear_scene():
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete(use_global=False)


def make_mesh():
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, 0.0, 0.5))
    mesh = bpy.context.active_object
    mesh.name = "FixtureMesh"
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.smart_project(angle_limit=1.1519, island_margin=0.02)
    bpy.ops.object.mode_set(mode="OBJECT")
    return mesh


def make_material(mesh):
    image = bpy.data.images.new("fixture_basecolor", width=4, height=4, alpha=True)
    image.pixels = [0.8, 0.4, 0.2, 1.0] * 16
    image.pack()
    material = bpy.data.materials.new("FixtureMaterial")
    material.use_nodes = True
    nodes = material.node_tree.nodes
    links = material.node_tree.links
    bsdf = nodes.get("Principled BSDF")
    texture = nodes.new("ShaderNodeTexImage")
    texture.image = image
    links.new(texture.outputs["Color"], bsdf.inputs["Base Color"])
    mesh.data.materials.append(material)


def make_armature(mesh):
    bpy.ops.object.armature_add(enter_editmode=True, location=(0.0, 0.0, 0.0))
    armature = bpy.context.active_object
    armature.name = "FixtureArmature"
    bone = armature.data.edit_bones[0]
    bone.name = "FixtureBone"
    bone.head = (0.0, 0.0, 0.0)
    bone.tail = (0.0, 0.0, 1.0)
    bpy.ops.object.mode_set(mode="OBJECT")
    group = mesh.vertex_groups.new(name="FixtureBone")
    group.add(list(range(len(mesh.data.vertices))), 1.0, "REPLACE")
    modifier = mesh.modifiers.new(name="Armature", type="ARMATURE")
    modifier.object = armature
    mesh.parent = armature
    return armature


def export(out_dir, mesh, armature):
    if not os.path.isdir(out_dir):
        os.makedirs(out_dir)
    bpy.ops.object.select_all(action="DESELECT")
    mesh.select_set(True)
    armature.select_set(True)
    bpy.context.view_layer.objects.active = armature
    path = os.path.join(out_dir, "fixture_Retopo.fbx")
    bpy.ops.export_scene.fbx(filepath=path, use_selection=True, add_leaf_bones=False)
    sys.stdout.write("fixture=%s\n" % path)


def main():
    opts = parse_args()
    if not os.path.isabs(opts.out):
        sys.stderr.write("fixture: --out must be absolute\n")
        return 2
    clear_scene()
    mesh = make_mesh()
    make_material(mesh)
    armature = make_armature(mesh)
    export(opts.out, mesh, armature)
    return 0


if __name__ == "__main__":
    sys.exit(main())
