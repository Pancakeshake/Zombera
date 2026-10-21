"""Report exactly what the master holds for the five garments, so an exporter can be written against facts.

WHY THIS IS A SEPARATE STEP. The export has four things that silently ruin a garment and none of them are
visible from the file size: a missing UV layer, a mesh that is not actually skinned, a material whose
texture lives only in memory (packed, or not even packed), and a rig at 0.01 scale. Each is cheap to read
here and expensive to discover inside Unity, so this reports all of them at once.

READS ONLY. The master is opened and never saved.
"""

import json
import os
import sys

import bpy

MASTER = r"C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Master\Master_with_UMA.blend"
OUT = r"A:\Zombera\artifacts\uma-export\inspect-master.json"
ARMATURE_NAME = "Hips"

# The finished items, as they are named in the master. The backpack is deliberately two objects.
TARGETS = ["Shirt_Shell", "Pants_Shell", "BackPack_Retopo", "BackPack_Retopo.001", "Boots", "Camo_Hat_Retopo"]

lines = []


def say(text):
    lines.append(text)
    print(text)


def chain(obj):
    """The object's ancestor names, nearest first. UMA's Root/Global/Position wrappers live here as empties."""
    names = []
    node = obj.parent
    while node is not None and len(names) < 12:
        names.append(node.name)
        node = node.parent
    return names


def world_bounds(obj):
    world = [obj.matrix_world @ v.co for v in obj.data.vertices]
    if not world:
        return None
    return {
        "min": [round(min(c[i] for c in world), 4) for i in range(3)],
        "max": [round(max(c[i] for c in world), 4) for i in range(3)],
    }


def describe_mesh(obj):
    mesh = obj.data
    groups_used = {}
    weighted = 0
    influences = {}
    for vert in mesh.vertices:
        live = [g for g in vert.groups if g.weight > 0.0]
        if live:
            weighted += 1
        influences[len(live)] = influences.get(len(live), 0) + 1
        for g in live:
            name = obj.vertex_groups[g.group].name
            entry = groups_used.setdefault(name, [0, 0.0])
            entry[0] += 1
            entry[1] += g.weight

    top = sorted(groups_used.items(), key=lambda kv: -kv[1][1])[:13]

    return {
        "type": "MESH",
        "verts": len(mesh.vertices),
        "polys": len(mesh.polygons),
        "uv_layers": [layer.name for layer in mesh.uv_layers],
        "materials": [slot.material.name if slot.material else None for slot in obj.material_slots],
        "vertex_groups": len(obj.vertex_groups),
        "weighted_verts": weighted,
        "influences": {str(k): influences[k] for k in sorted(influences)},
        "max_influences": max(influences) if influences else 0,
        "top_groups": [{"group": n, "verts": v[0], "weight": round(v[1], 4)} for n, v in top],
        "parent": obj.parent.name if obj.parent else None,
        "parent_chain": chain(obj),
        "modifiers": [(m.type, getattr(m, "object", None).name if getattr(m, "object", None) else None)
                      for m in obj.modifiers],
        "object_scale": [round(v, 6) for v in obj.matrix_world.to_scale()],
        "world_bounds": world_bounds(obj),
        "hidden": {"hide_viewport": obj.hide_viewport, "hide_render": obj.hide_render},
    }


def describe_material(mat):
    """Which Principled inputs are driven by an image, and whether that image has real pixels."""
    images = []
    node_tree = mat.node_tree
    if node_tree is not None:
        for node in node_tree.nodes:
            if node.type != "TEX_IMAGE" or node.image is None:
                continue
            image = node.image
            images.append({
                "node": node.name,
                "image": image.name,
                "size": list(image.size),
                "packed": image.packed_file is not None,
                "filepath": bpy.path.abspath(image.filepath) if image.filepath else "",
                "source": image.source,
            })
    return {"name": mat.name, "users": mat.users, "use_nodes": mat.use_nodes, "images": images}


def report_image(image):
    return {
        "name": image.name,
        "size": list(image.size),
        "packed": image.packed_file is not None,
        "filepath": bpy.path.abspath(image.filepath) if image.filepath else "",
        "filepath_raw": image.filepath_raw,
        "source": image.source,
        "users": image.users,
    }


def main():
    if not os.path.exists(MASTER):
        raise SystemExit("master not found: %s" % MASTER)

    bpy.ops.wm.open_mainfile(filepath=MASTER)
    say("opened %s" % MASTER)

    # UNHIDE EVERYTHING BEFORE READING ANY MATRIX. A viewport-hidden object is dropped from the depsgraph and
    # its matrix_world then reads STALE (the parent's transform is missing), which is exactly the measurement
    # error that once made a correct 0.01-scale object look like it was at 1.0. Nothing is saved, so this is
    # safe; it only exists so the numbers below are real.
    for obj in bpy.data.objects:
        obj.hide_viewport = False
        obj.hide_render = False
        try:
            obj.hide_set(False)
        except RuntimeError:
            pass
    bpy.context.view_layer.update()

    report = {"master": MASTER, "objects": {}, "materials": {}, "images": {}, "armature": None}

    say("")
    say("=== targets ===")
    for name in TARGETS:
        obj = bpy.data.objects.get(name)
        if obj is None:
            say("  MISSING  %s" % name)
            report["objects"][name] = {"type": "MISSING"}
            continue
        if obj.type != "MESH":
            report["objects"][name] = {"type": obj.type}
            say("  %-22s type=%s (not a mesh)" % (name, obj.type))
            continue

        info = describe_mesh(obj)
        report["objects"][name] = info
        bounds = info["world_bounds"]
        say("  %-22s verts=%-6d polys=%-6d uv=%-14s groups=%-4d weighted=%-6d maxInf=%d scale=%s"
            % (name, info["verts"], info["polys"],
               ",".join(info["uv_layers"]) or "(NONE)", info["vertex_groups"],
               info["weighted_verts"], info["max_influences"], info["object_scale"]))
        say("      mats=%s" % info["materials"])
        say("      parent=%s  chain=%s  mods=%s"
            % (info["parent"], " <- ".join(info["parent_chain"]) or "(none)", info["modifiers"]))
        if bounds:
            say("      world x %.3f..%.3f  y %.3f..%.3f  z %.3f..%.3f"
                % (bounds["min"][0], bounds["max"][0], bounds["min"][1], bounds["max"][1],
                   bounds["min"][2], bounds["max"][2]))

    say("")
    say("=== armature chain ===")
    armature = bpy.data.objects.get(ARMATURE_NAME)
    if armature is None:
        say("  MISSING armature %s" % ARMATURE_NAME)
    else:
        bones = [b.name for b in armature.data.bones]
        wrappers = ["Uma_HumanMale", "Root", "Global", "Position"]
        report["armature"] = {
            "name": armature.name,
            "bones": len(bones),
            "wrapper_bones_present": [w for w in wrappers if w in bones],
            "wrapper_bones_missing": [w for w in wrappers if w not in bones],
            "parent": armature.parent.name if armature.parent else None,
            "parent_chain": chain(armature),
            "object_scale": [round(v, 6) for v in armature.matrix_world.to_scale()],
            "location": [round(v, 6) for v in armature.matrix_world.translation],
            "has_root_bone": "Root" in bones,
        }
        say("  %s bones=%d scale=%s loc=%s"
            % (armature.name, len(bones), report["armature"]["object_scale"],
               report["armature"]["location"]))
        say("  parent=%s  chain=%s"
            % (report["armature"]["parent"], " <- ".join(report["armature"]["parent_chain"]) or "(none)"))
        say("  wrapper bones present=%s  missing=%s"
            % (report["armature"]["wrapper_bones_present"] or "none",
               report["armature"]["wrapper_bones_missing"] or "none"))

    say("")
    say("=== materials on the targets ===")
    seen = set()
    for name in TARGETS:
        obj = bpy.data.objects.get(name)
        if obj is None or obj.type != "MESH":
            continue
        for slot in obj.material_slots:
            mat = slot.material
            if mat is None or mat.name in seen:
                continue
            seen.add(mat.name)
            info = describe_material(mat)
            report["materials"][mat.name] = info
            say("  %-28s users=%d images=%d" % (mat.name, info["users"], len(info["images"])))
            for image in info["images"]:
                say("      %-22s %sx%s packed=%s src=%s"
                    % (image["image"], image["size"][0], image["size"][1], image["packed"], image["source"]))
                say("          %s" % (image["filepath"] or "(no filepath)"))

    say("")
    say("=== all images referenced by those materials ===")
    for name, info in report["materials"].items():
        for image in info["images"]:
            key = image["image"]
            if key in report["images"]:
                continue
            live = bpy.data.images.get(key)
            report["images"][key] = report_image(live) if live else {"name": key, "missing": True}
    for key, info in sorted(report["images"].items()):
        say("  %-28s %sx%s packed=%s users=%s" % (key, info["size"][0], info["size"][1],
                                                  info.get("packed"), info.get("users")))
        if not info.get("packed"):
            say("      unpacked -> %s" % (info.get("filepath") or "(NO FILEPATH - pixels live only in the .blend)"))

    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, "w", encoding="utf-8") as handle:
        json.dump(report, handle, indent=2)
    say("")
    say("WROTE %s" % OUT)
    print("INSPECT_DONE")


main()
