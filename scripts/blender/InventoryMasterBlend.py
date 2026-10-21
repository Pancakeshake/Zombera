"""Dump the objects that matter for a clothing export out of a master .blend.

WHY A DEDICATED SCRIPT RATHER THAN REUSING survey_master.py. The master was reorganised: the single
`Weighted_Optimised_Clothes` collection became `Weighted_Optimised_Clothes_Male` and
`_Female`, and the object names changed with it (`Shirt_Shell` -> `White_Shirt_M`). Every existing
inventory in artifacts/ predates that, so acting on one would export objects by names that no longer
exist.

The read-only facts an export decision needs, per MESH:
  * which collection it lives in                     -> which body/rig it belongs to
  * armature modifier target + object scale          -> the 0.01-scale trap
  * vertex group names (first few)                   -> male or female skeleton
  * UV layer count                                   -> whether ensure_uv will project one
  * material + image nodes                           -> whether --textures can write anything
  * world bounds                                     -> sanity: is it near a body at all

Read-only. The .blend is opened and never written.
"""

import json
import os
import sys

import bpy
from mathutils import Vector

OUT = None


def log(message):
    print("[inventory] %s" % message, flush=True)


def world_points(obj):
    return [obj.matrix_world @ v.co for v in obj.data.vertices]


def bounds_of(points):
    if not points:
        return None
    low = [round(min(p[i] for p in points), 4) for i in range(3)]
    high = [round(max(p[i] for p in points), 4) for i in range(3)]
    return [low, high]


def collections_of(obj):
    return sorted(collection.name for collection in obj.users_collection)


def image_nodes(mesh_obj):
    found = []
    for slot in mesh_obj.material_slots:
        material = slot.material
        if material is None or not material.use_nodes or material.node_tree is None:
            continue
        for node in material.node_tree.nodes:
            if node.type == "TEX_IMAGE" and node.image is not None:
                found.append({"material": material.name,
                              "image": node.image.name,
                              "filepath": node.image.filepath,
                              "size": list(node.image.size)})
    return found


def describe_mesh(obj):
    armature = None
    modifiers = []
    for modifier in obj.modifiers:
        modifiers.append({"name": modifier.name, "type": modifier.type,
                          "object": modifier.object.name if getattr(modifier, "object", None) else None})
        if modifier.type == "ARMATURE" and modifier.object is not None and armature is None:
            armature = modifier.object

    groups = [group.name for group in obj.vertex_groups]
    points = world_points(obj)
    bounds = bounds_of(points)
    size = [round(bounds[1][i] - bounds[0][i], 4) for i in range(3)] if bounds else None
    weighted = sum(1 for v in obj.data.vertices if any(g.weight > 0.0 for g in v.groups))

    return {
        "name": obj.name,
        "collections": collections_of(obj),
        "verts": len(obj.data.vertices),
        "polys": len(obj.data.polygons),
        "uv_layers": [layer.name for layer in obj.data.uv_layers],
        "uv_count": len(obj.data.uv_layers),
        "materials": [slot.material.name if slot.material else None for slot in obj.material_slots],
        "images": image_nodes(obj),
        "vertex_groups": len(groups),
        "group_sample": groups[:14],
        "weighted_verts": weighted,
        "armature": armature.name if armature else None,
        "armature_scale": [round(v, 5) for v in armature.matrix_world.to_scale()] if armature else None,
        "object_scale": [round(v, 5) for v in obj.matrix_world.to_scale()],
        "modifiers": modifiers,
        "parent": obj.parent.name if obj.parent else None,
        "bounds": bounds,
        "world_size_m": size,
    }


def run():
    payload = {"blend": bpy.data.filepath, "collections": [], "meshes": [], "armatures": []}

    for collection in bpy.data.collections:
        meshes = [o for o in collection.objects if o.type == "MESH"]
        armatures = [o for o in collection.objects if o.type == "ARMATURE"]
        payload["collections"].append({
            "name": collection.name,
            "meshes": sorted(o.name for o in meshes),
            "armatures": sorted(o.name for o in armatures),
            "verts": sum(len(o.data.vertices) for o in meshes),
        })

    for obj in sorted(bpy.data.objects, key=lambda o: o.name):
        if obj.type == "MESH":
            payload["meshes"].append(describe_mesh(obj))

    for obj in sorted(bpy.data.objects, key=lambda o: o.name):
        if obj.type != "ARMATURE":
            continue
        names = [bone.name for bone in obj.data.bones]
        payload["armatures"].append({
            "name": obj.name,
            "bones": len(names),
            "has_wrapper_chain": all(b in names for b in ("Root", "Global", "Position", "Hips")),
            "has_uma_humanmale": "Uma_HumanMale" in names,
            "has_uma_humanfemale": "Uma_HumanFemale" in names,
            "has_hips": "Hips" in names,
            "sample": names[:16],
            "scale": [round(v, 5) for v in obj.matrix_world.to_scale()],
            "collections": collections_of(obj),
        })

    text = json.dumps(payload, indent=2)
    with open(OUT, "w", encoding="utf-8") as handle:
        handle.write(text)

    # A compact human-readable summary, because the JSON is large and the eye needs the shape.
    log("wrote %s (%d bytes)" % (OUT, len(text)))
    for entry in payload["collections"]:
        if not entry["meshes"] and not entry["armatures"]:
            continue
        log("COLLECTION %-34s meshes=%-3d armatures=%-2d verts=%d"
            % (entry["name"], len(entry["meshes"]), len(entry["armatures"]), entry["verts"]))
        for name in entry["meshes"]:
            log("    mesh  %s" % name)
    for arm in payload["armatures"]:
        log("ARMATURE %-28s bones=%-4d wrapper=%s male=%s female=%s scale=%s"
            % (arm["name"], arm["bones"], arm["has_wrapper_chain"],
               arm["has_uma_humanmale"], arm["has_uma_humanfemale"], arm["scale"]))


def main():
    global OUT
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []

    # The .blend MUST be opened here, not passed on Blender's command line: --factory-startup is in the
    # project's Blender convention (it keeps third-party addons from mutating state), and it also means a
    # positional file argument is ignored. The first run of this script therefore inventoried the default
    # startup scene - one "Cube" - and reported a healthy 938-byte result.
    blend = args[0]
    OUT = args[1]
    if not os.path.exists(blend):
        raise SystemExit("blend not found: %s" % blend)
    bpy.ops.wm.open_mainfile(filepath=blend)
    log("opened %s (objects=%d)" % (blend, len(bpy.data.objects)))
    run()


main()
