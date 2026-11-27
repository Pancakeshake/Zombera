"""Build metre-scale Blender/FBX assets from a verified WorldBuilder kit manifest.

blender --background --factory-startup --python-exit-code 1 --python
    scripts/blender/export_worldbuilder_road_kit.py -- <kit-manifest.json> <new-output-dir>
"""

import argparse
import hashlib
import json
from pathlib import Path
import sys

import bpy
from mathutils import Vector


def texture_node(tree, stage, record, *, data=False):
    path = (stage / record["path"]).resolve(strict=True)
    if not path.is_relative_to(stage) or hashlib.sha256(path.read_bytes()).hexdigest() != record["sha256"]:
        raise ValueError(f"Texture does not match staged manifest: {path}")
    node = tree.nodes.new("ShaderNodeTexImage")
    node.image = bpy.data.images.load(str(path), check_existing=True)
    if data:
        node.image.colorspace_settings.name = "Non-Color"
    return node


def make_material(piece, stage):
    material = bpy.data.materials.new(piece["material"])
    material.use_nodes = True
    material["SurfaceSlot"] = piece["surfaceSlot"]
    tree = material.node_tree
    shader = tree.nodes.get("Principled BSDF")
    textures = piece["textures"]
    albedo = texture_node(tree, stage, textures["albedo"])
    normal = texture_node(tree, stage, textures["normal"], data=True)
    mask = texture_node(tree, stage, textures["mask"], data=True)
    tree.links.new(albedo.outputs["Color"], shader.inputs["Base Color"])
    normal_map = tree.nodes.new("ShaderNodeNormalMap")
    tree.links.new(normal.outputs["Color"], normal_map.inputs["Color"])
    tree.links.new(normal_map.outputs["Normal"], shader.inputs["Normal"])
    channels = tree.nodes.new("ShaderNodeSeparateColor")
    tree.links.new(mask.outputs["Color"], channels.inputs["Color"])
    tree.links.new(channels.outputs["Red"], shader.inputs["Metallic"])
    roughness = tree.nodes.new("ShaderNodeMath")
    roughness.operation = "SUBTRACT"
    roughness.inputs[0].default_value = 1
    tree.links.new(mask.outputs["Alpha"], roughness.inputs[1])
    tree.links.new(roughness.outputs["Value"], shader.inputs["Roughness"])
    return material


def make_piece(piece, stage):
    name = piece["name"]
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata(piece["vertices"], [], piece["faces"])
    if mesh.validate():
        raise ValueError(f"Blender had to repair {name}")
    mesh.update()
    assign_uv(mesh, "UVMap", piece["uv0"])
    if piece["uv1"]:
        assign_uv(mesh, "RoadUV1", piece["uv1"])
        width = mesh.attributes.new(name="RoadUV1_Z", type="FLOAT", domain="POINT")
        for value, source in zip(width.data, piece["uv1"], strict=True):
            value.value = source[2]
    mesh.materials.append(make_material(piece, stage))
    obj = bpy.data.objects.new(name, mesh)
    obj["SurfaceSlot"] = piece["surfaceSlot"]
    bpy.context.collection.objects.link(obj)
    sockets = []
    for record in piece["sockets"]:
        empty = bpy.data.objects.new(record["name"], None)
        empty.empty_display_type = "ARROWS"
        empty.empty_display_size = 0.5
        empty.parent = obj
        empty.location = record["position"]
        empty.rotation_euler = Vector(record["tangent"]).to_track_quat("Y", "Z").to_euler()
        bpy.context.collection.objects.link(empty)
        sockets.append(empty)
    return obj, sockets


def assign_uv(mesh, name, values):
    uv = mesh.uv_layers.new(name=name)
    for loop in mesh.loops:
        uv.data[loop.index].uv = values[loop.vertex_index][:2]


def export_fbx(obj, sockets, path):
    bpy.ops.object.select_all(action="DESELECT")
    for selected in (obj, *sockets):
        selected.select_set(True)
    bpy.context.view_layer.objects.active = obj
    result = bpy.ops.export_scene.fbx(
        filepath=str(path), use_selection=True, apply_unit_scale=True, global_scale=1,
        axis_forward="-Z", axis_up="Y", object_types={"MESH", "EMPTY"},
        mesh_smooth_type="FACE", bake_space_transform=False, use_custom_props=True,
    )
    if result != {"FINISHED"} or not path.is_file():
        raise RuntimeError(f"FBX export failed: {path}")


def verify_fbx(path, piece):
    before = set(bpy.data.objects)
    result = bpy.ops.import_scene.fbx(filepath=str(path))
    imported = set(bpy.data.objects) - before
    meshes = [obj for obj in imported if obj.type == "MESH"]
    if result != {"FINISHED"} or len(meshes) != 1:
        raise RuntimeError(f"Expected one mesh after FBX import: {path}")
    obj = meshes[0]
    mesh = obj.data
    if len(mesh.vertices) != len(piece["vertices"]) or len(mesh.polygons) != len(piece["faces"]):
        raise RuntimeError(f"Mesh size changed in FBX round trip: {path}")
    if not mesh.uv_layers or len(mesh.uv_layers[0].data) != len(mesh.loops):
        raise RuntimeError(f"Missing UVs after FBX import: {path}")
    if piece["uv1"] and (len(mesh.uv_layers) != 2 or mesh.uv_layers[1].name != "RoadUV1"):
        raise RuntimeError(f"Missing road UV1 XY after FBX import: {path}")
    for record in piece["sockets"]:
        verify_socket(obj, record, path)
    for added in imported:
        bpy.data.objects.remove(added, do_unlink=True)


def verify_socket(obj, record, path):
    # Blender suffixes the imported names when the authored objects are still in this scene.
    matches = [child for child in obj.children if child.name.split(".")[0] == record["name"]]
    if len(matches) != 1:
        raise RuntimeError(f"Missing {record['name']} after FBX import: {path}")
    socket = matches[0]
    position = socket.matrix_world.translation
    direction = socket.matrix_world.to_quaternion() @ Vector((0, 1, 0))
    if (position - Vector(record["position"])).length > 1e-4 or (direction - Vector(record["tangent"])).length > 1e-4:
        raise RuntimeError(f"Socket transform changed in FBX round trip: {path}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("manifest", type=Path)
    parser.add_argument("out", type=Path)
    args = parser.parse_args(sys.argv[sys.argv.index("--") + 1:])
    manifest = json.loads(args.manifest.read_bytes())
    if manifest["version"] != 1 or manifest["units"] != "metres" or manifest["up"] != "Z":
        raise ValueError("Unsupported road kit manifest")
    if manifest["unityParityVerified"] is not True:
        raise ValueError("The road-kit FBX export requires matched Unity and offline fixture captures")
    pieces = manifest["pieces"]
    if [piece["name"] for piece in pieces] != ["Road_Straight", "Kerb_Straight"]:
        raise ValueError("Expected one straight road and one straight kerb")
    args.out.mkdir()
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.context.scene.unit_settings.system = "METRIC"
    stage = args.manifest.resolve().parent
    for piece in pieces:
        obj, sockets = make_piece(piece, stage)
        path = args.out / (piece["name"] + ".fbx")
        export_fbx(obj, sockets, path)
        verify_fbx(path, piece)
        print(f"FBX_OK {path} vertices={len(piece['vertices'])} triangles={len(piece['faces'])} sockets={len(sockets)}")
    bpy.ops.file.pack_all()
    bpy.ops.wm.save_as_mainfile(filepath=str(args.out / "WorldBuilder_RoadKit.blend"))


if __name__ == "__main__":
    main()
