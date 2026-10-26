"""Read-only inventory of a .blend for the clothes/props/zombies split.

Usage:
    blender --background <file.blend> --python scripts/blender/base_inventory.py -- \
        [--out artifacts/base-split/inventory.json] [--label build261]

Prints one JSON document between INVENTORY_JSON_BEGIN / INVENTORY_JSON_END, and optionally writes it.
It never saves the file. Per object: name, collection path(s), type, vertex/poly counts, local-space
vertex SHA1, transform, parent, modifier object targets, constraint targets, driver targets, material
and image names, and custom properties. Also records collections, view-layer states, scene-root
objects, world and all image packed states.
"""

import argparse
import hashlib
import json
import os
import sys

import bpy


def json_safe(value):
    """Convert Blender ID-property values to something json.dumps can carry."""
    if value is None or isinstance(value, (bool, int, float, str)):
        return value
    if isinstance(value, bytes):
        return value.hex()
    try:
        return [json_safe(v) for v in value]
    except TypeError:
        pass
    try:
        return {str(k): json_safe(value[k]) for k in value.keys()}
    except Exception:
        return repr(value)


def props_of(idblock):
    if idblock is None:
        return {}
    try:
        return {key: json_safe(idblock[key]) for key in idblock.keys()}
    except Exception:
        return {}


def collection_paths(scene):
    """Map each collection found under the scene to its slash-separated path, and record hierarchy."""
    collections = {}

    def walk(collection, parent_path):
        name = collection.name
        path = name if not parent_path else parent_path + "/" + name
        collections[name] = {
            "name": name,
            "path": path,
            "hide_viewport": bool(collection.hide_viewport),
            "hide_render": bool(collection.hide_render),
            "library": library_path(collection),
            "props": props_of(collection),
            "objects": sorted(o.name for o in collection.objects),
            "children": sorted(c.name for c in collection.children),
        }
        for child in collection.children:
            walk(child, path)

    for child in scene.collection.children:
        walk(child, "")
    return collections


def library_path(idblock):
    lib = getattr(idblock, "library", None)
    if lib is None:
        return None
    return lib.filepath


def object_paths(scene):
    """Object name -> sorted collection paths. Objects directly in the scene root get ''."""
    result = {}

    def walk(collection, parent_path):
        path = collection.name if not parent_path else parent_path + "/" + collection.name
        for obj in collection.objects:
            result.setdefault(obj.name, set()).add(path)
        for child in collection.children:
            walk(child, path)

    direct = set()
    for obj in scene.collection.objects:
        direct.add(obj.name)
    for obj in direct:
        result.setdefault(obj, set()).add("")
    for child in scene.collection.children:
        walk(child, "")
    return {name: sorted(paths) for name, paths in result.items()}


def view_layer_states(scene):
    """Every layer-collection's exclude/hide state, keyed by its collection path."""
    states = {}

    def walk(layer_collection, parent_path):
        collection = layer_collection.collection
        path = collection.name if not parent_path else parent_path + "/" + collection.name
        states[path] = {
            "exclude": bool(layer_collection.exclude),
            "hide_viewport": bool(layer_collection.hide_viewport),
            "collection_hide_viewport": bool(collection.hide_viewport),
        }
        for child in layer_collection.children:
            walk(child, path)

    walk(bpy.context.view_layer.layer_collection, "")
    return states


def images_in_node_tree(tree, found, seen_groups):
    if tree is None or tree.name in seen_groups:
        return
    seen_groups.add(tree.name)
    for node in tree.nodes:
        image = getattr(node, "image", None)
        if image is not None:
            found.add(image.name)
        group_tree = getattr(node, "node_tree", None)
        if group_tree is not None:
            images_in_node_tree(group_tree, found, seen_groups)


def material_images(material):
    if material is None or not material.use_nodes:
        return []
    found = set()
    images_in_node_tree(material.node_tree, found, set())
    return sorted(found)


def modifier_targets(modifier):
    targets = {}
    for attr in dir(modifier):
        if attr.startswith("_"):
            continue
        try:
            value = getattr(modifier, attr)
        except Exception:
            continue
        if isinstance(value, bpy.types.Object):
            targets[attr] = value.name
    return targets


def constraint_records(idblock):
    records = []
    constraints = getattr(idblock, "constraints", None)
    if constraints is None:
        return records
    for con in constraints:
        target = getattr(con, "target", None)
        records.append({
            "owner": idblock.name,
            "name": con.name,
            "type": con.type,
            "target": target.name if isinstance(target, bpy.types.Object) else None,
            "subtarget": getattr(con, "subtarget", "") or "",
            "influence": round(float(getattr(con, "influence", 1.0)), 9),
        })
    return records


def driver_records(animation_data):
    records = []
    if animation_data is None:
        return records
    for driver in animation_data.drivers:
        variables = []
        for var in driver.driver.variables:
            targets = []
            for target in var.targets:
                idblock = target.id
                targets.append({
                    "id": idblock.name if idblock is not None else None,
                    "id_type": idblock.bl_rna.identifier if idblock is not None else None,
                    "data_path": target.data_path,
                    "bone_target": getattr(target, "bone_target", "") or "",
                })
            variables.append({"name": var.name, "type": var.type, "targets": targets})
        records.append({
            "data_path": driver.data_path,
            "array_index": driver.array_index,
            "expression": driver.driver.expression,
            "is_simple_expression": bool(driver.driver.is_simple_expression),
            "variables": variables,
        })
    return records


def action_names(animation_data):
    names = []
    if animation_data is None:
        return names
    action = getattr(animation_data, "action", None)
    if action is not None:
        names.append(action.name)
    for track in animation_data.nla_tracks:
        for strip in track.strips:
            if strip.action is not None:
                names.append(strip.action.name)
    return sorted(set(names))


def vertex_sha1(mesh):
    digest = hashlib.sha1()
    for vertex in mesh.vertices:
        co = vertex.co
        digest.update(("%.9f %.9f %.9f\n" % (co.x, co.y, co.z)).encode("ascii"))
    return digest.hexdigest()


def vec(values):
    return [round(float(v), 9) for v in values]


def object_record(obj, paths):
    record = {
        "name": obj.name,
        "collection_paths": paths,
        "type": obj.type,
        "library": library_path(obj),
        "parent": obj.parent.name if obj.parent is not None else None,
        "parent_type": obj.parent_type,
        "parent_bone": obj.parent_bone,
        "location": vec(obj.location),
        "rotation_mode": obj.rotation_mode,
        "rotation_euler": vec(obj.rotation_euler),
        "rotation_quaternion": vec(obj.rotation_quaternion),
        "scale": vec(obj.scale),
        "matrix_world": vec([v for row in obj.matrix_world for v in row]),
        "hide_viewport": bool(obj.hide_viewport),
        "hide_render": bool(obj.hide_render),
        "props": props_of(obj),
        "constraints": constraint_records(obj),
        "drivers": driver_records(getattr(obj, "animation_data", None)),
        "actions": action_names(getattr(obj, "animation_data", None)),
    }
    if obj.type == "MESH":
        mesh = obj.data
        record.update({
            "data": mesh.name,
            "data_library": library_path(mesh),
            "data_users": int(mesh.users),
            "data_props": props_of(mesh),
            "verts": len(mesh.vertices),
            "polys": len(mesh.polygons),
            "edges": len(mesh.edges),
            "loops": len(mesh.loops),
            "vertex_sha1": vertex_sha1(mesh),
            "materials": [m.name if m is not None else None for m in mesh.materials],
            "material_poly_counts": [sum(1 for p in mesh.polygons if p.material_index == i)
                                     for i in range(len(mesh.materials))],
            "material_images": {m.name: material_images(m) for m in mesh.materials if m is not None},
            "shade_smooth": any(p.use_smooth for p in mesh.polygons),
            "uv_layers": sorted(layer.name for layer in mesh.uv_layers),
            "color_attributes": sorted(attr.name for attr in mesh.color_attributes),
            "shape_keys": sorted(k.name for k in mesh.shape_keys.key_blocks) if mesh.shape_keys else [],
        })
        mods = []
        for modifier in obj.modifiers:
            target_map = modifier_targets(modifier)
            mods.append({
                "name": modifier.name,
                "type": modifier.type,
                "show_viewport": bool(modifier.show_viewport),
                "show_render": bool(modifier.show_render),
                "targets": target_map,
                "object": getattr(modifier, "object", None).name
                if isinstance(getattr(modifier, "object", None), bpy.types.Object) else None,
            })
        record["modifiers"] = mods
        mesh_images = set()
        for material in mesh.materials:
            mesh_images.update(material_images(material))
        record["images"] = sorted(mesh_images)
    elif obj.type == "ARMATURE":
        record.update({
            "data": obj.data.name,
            "data_users": int(obj.data.users),
            "data_props": props_of(obj.data),
            "bones": sorted(b.name for b in obj.data.bones),
            "pose_constraints": [entry for bone in obj.pose.bones
                                 for entry in constraint_records(bone)],
            "drivers_data": driver_records(getattr(obj.data, "animation_data", None)),
        })
    elif obj.type == "LIGHT":
        record.update({"data": obj.data.name, "data_props": props_of(obj.data)})
    elif obj.type == "CAMERA":
        record.update({"data": obj.data.name, "data_props": props_of(obj.data)})
    else:
        data = getattr(obj, "data", None)
        record.update({
            "data": data.name if data is not None else None,
            "data_props": props_of(data),
        })
    return record


def image_records():
    records = []
    for image in bpy.data.images:
        records.append({
            "name": image.name,
            "filepath": image.filepath,
            "source": image.source,
            "packed": image.packed_file is not None,
            "size": list(image.size),
            "users": int(image.users),
            "fake_user": bool(image.use_fake_user),
            "colorspace": image.colorspace_settings.name if image.colorspace_settings else None,
        })
    return sorted(records, key=lambda r: r["name"])


def main():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    parser = argparse.ArgumentParser(prog="base_inventory")
    parser.add_argument("--out", default="")
    parser.add_argument("--label", default="")
    opts = parser.parse_args(args)

    bpy.context.view_layer.update()
    scene = bpy.context.scene
    paths = object_paths(scene)
    objects = []
    for obj in scene.objects:
        objects.append(object_record(obj, paths.get(obj.name, [])))
    objects.sort(key=lambda r: r["name"])

    collections = collection_paths(scene)
    roots = sorted(o.name for o in scene.collection.objects)
    world = scene.world
    root_data = []
    for name in roots:
        obj = bpy.data.objects.get(name)
        if obj is not None:
            root_data.append(object_record(obj, [""]))

    payload = {
        "label": opts.label,
        "blend": bpy.data.filepath,
        "scene": scene.name,
        "scene_props": props_of(scene),
        "unit_settings": {
            "system": scene.unit_settings.system,
            "scale_length": scene.unit_settings.scale_length,
            "length_unit": scene.unit_settings.length_unit,
        },
        "render": {
            "engine": scene.render.engine,
            "resolution_x": scene.render.resolution_x,
            "resolution_y": scene.render.resolution_y,
            "fps": scene.render.fps,
        },
        "top_level_collections": [c.name for c in scene.collection.children],
        "scene_root_objects": roots,
        "scene_root_object_data": root_data,
        "world": {
            "name": world.name if world is not None else None,
            "props": props_of(world),
            "use_nodes": bool(world.use_nodes) if world is not None else False,
            "library": library_path(world) if world is not None else None,
        },
        "collections": collections,
        "view_layer": bpy.context.view_layer.name,
        "view_layer_states": view_layer_states(scene),
        "objects": objects,
        "object_count": len(objects),
        "mesh_count": sum(1 for o in objects if o["type"] == "MESH"),
        "images": image_records(),
        "image_count": len(bpy.data.images),
        "actions": sorted(a.name for a in bpy.data.actions),
        "libraries": sorted(lib.filepath for lib in bpy.data.libraries),
    }

    text = json.dumps(payload, indent=2, ensure_ascii=True, sort_keys=True)
    if opts.out:
        os.makedirs(os.path.dirname(os.path.abspath(opts.out)), exist_ok=True)
        with open(opts.out, "w", encoding="utf-8") as handle:
            handle.write(text)
    print("INVENTORY_JSON_BEGIN")
    print(text)
    print("INVENTORY_JSON_END")
    print("INVENTORY_DONE objects=%d meshes=%d images=%d collections=%d"
          % (payload["object_count"], payload["mesh_count"], payload["image_count"],
             len(payload["collections"])))


main()
