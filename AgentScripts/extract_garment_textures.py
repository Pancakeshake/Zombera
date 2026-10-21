"""Write each garment's textures to disk and reduce the master to a light, geometry-only work blend.

TWO JOBS, ONE 265 MB LOAD. Opening the master costs a minute; doing both here means paying it once.

WHY THE TEXTURES ARE WRITTEN RATHER THAN EMBEDDED. The Item Pipeline reads an item's textures from the item
folder next to the model, so they have to exist as real files whatever the FBX does. Once they are on disk
the work blend can drop its 19 packed 2048x2048 images, which is the entire reason it was 257 MB - stripped,
it is a few MB and the export can be iterated on cheaply.

WHY THE CHANNEL IS TRACED THROUGH THE NODE GRAPH RATHER THAN GUESSED FROM THE IMAGE NAME. Two of the
materials name their maps properly (Camo_pants_basecolor_2048.png) but the boots were packed out of a
third-party FBX and are called Image_3, Image_0.006, Image_1.006 and 'normal'. Filename is therefore not
evidence. What each map MEANS is read from which Principled input it actually drives, following one hop
through a Normal Map node because a normal map is never linked directly.

READS THE MASTER, NEVER SAVES IT.
"""

import json
import os
import shutil
import sys

import bpy

MASTER = r"C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Master\Master_with_UMA.blend"
STAGE = r"A:\Zombera\artifacts\uma-export\textures"
LIGHT_BLEND = r"A:\Zombera\artifacts\uma-export\garment_light.blend"
REPORT = r"A:\Zombera\artifacts\uma-export\textures.json"

ARMATURE_NAME = "Hips"
TARGETS = ["Shirt_Shell", "Pants_Shell", "BackPack_Retopo", "BackPack_Retopo.001", "Boots", "Camo_Hat_Retopo"]

# Principled input -> the channel name the file gets. Anything not listed is not written, so an
# unrecognised link shows up as a missing map rather than as a file called "unknown".
CHANNELS = {
    "Base Color": "basecolor",
    "Roughness": "roughness",
    "Metallic": "metallic",
    "Normal": "normal",
    "Emission Color": "emission",
    "Emission": "emission",
    "Alpha": "opacity",
    "Specular IOR Level": "specular",
    "Transmission Weight": "transmission",
}

lines = []


def say(text):
    lines.append(text)
    print(text)


def find_principled(material):
    if not material.use_nodes or material.node_tree is None:
        return None
    for node in material.node_tree.nodes:
        if node.type == "BSDF_PRINCIPLED":
            return node
    return None


def trace_channel(image_node, principled, max_hops=3):
    """The Principled input this image node ultimately drives, or None.

    Follows links forward from the image's outputs. One hop is needed in practice (image -> Normal Map ->
    Principled.Normal); the bound is only there so a cyclic graph cannot hang the run.
    """
    seen = {image_node}
    frontier = [(image_node, 0)]

    while frontier:
        node, depth = frontier.pop(0)
        if depth >= max_hops:
            continue
        for output in node.outputs:
            for link in output.links:
                target = link.to_node
                if target == principled:
                    return link.to_socket.name
                if target not in seen:
                    seen.add(target)
                    frontier.append((target, depth + 1))
    return None


def write_image(image, dest_path, label):
    """Prefer the original file on disk; fall back to saving the packed copy.

    Copying the source is byte-exact and instant, so it is the first choice. A packed image with no
    filepath (the boots) has to be written out from Blender, which is the only path that can slightly
    re-encode - so which route was taken is reported per file.
    """
    source = bpy.path.abspath(image.filepath) if image.filepath else ""
    if source and os.path.isfile(source) and os.path.splitext(source)[1].lower() == ".png":
        shutil.copyfile(source, dest_path)
        return {"route": "copied", "source": source}

    image.filepath_raw = dest_path
    image.file_format = "PNG"
    image.save()
    return {"route": "saved-from-pack", "source": source or "(none)"}


def main():
    if not os.path.exists(MASTER):
        raise SystemExit("master not found: %s" % MASTER)

    bpy.ops.wm.open_mainfile(filepath=MASTER)
    say("opened master")

    for obj in bpy.data.objects:
        obj.hide_viewport = False
        obj.hide_render = False
        try:
            obj.hide_set(False)
        except RuntimeError:
            pass
    bpy.context.view_layer.update()

    report = {"items": {}, "textures": []}

    say("")
    say("=== textures per item ===")
    for name in TARGETS:
        obj = bpy.data.objects.get(name)
        if obj is None or obj.type != "MESH":
            say("  MISSING %s" % name)
            continue

        item_dir = os.path.join(STAGE, name)
        os.makedirs(item_dir, exist_ok=True)
        written = []

        for slot in obj.material_slots:
            material = slot.material
            if material is None:
                continue
            principled = find_principled(material)
            if principled is None:
                say("  %-22s material %-22s has NO Principled BSDF" % (name, material.name))
                continue

            for node in material.node_tree.nodes:
                if node.type != "TEX_IMAGE" or node.image is None:
                    continue
                channel = trace_channel(node, principled)
                mapped = CHANNELS.get(channel)
                if mapped is None:
                    say("  %-22s %-22s drives %-18s -> not a channel we export"
                        % (name, node.image.name, channel))
                    continue

                width, height = node.image.size
                filename = "%s_%s_%d.png" % (name, mapped, width)
                dest = os.path.join(item_dir, filename)
                info = write_image(node.image, dest, name)
                size_kb = os.path.getsize(dest) / 1024.0

                entry = {
                    "item": name,
                    "material": material.name,
                    "channel": mapped,
                    "principled_input": channel,
                    "image": node.image.name,
                    "size": [width, height],
                    "dest": dest,
                    "kb": round(size_kb, 1),
                    "route": info["route"],
                    "source": info["source"],
                }
                written.append(entry)
                report["textures"].append(entry)
                say("  %-22s %-10s <- %-24s %dx%d  %8.1f KB  (%s)"
                    % (name, mapped, node.image.name, width, height, size_kb, info["route"]))

        report["items"][name] = {
            "materials": [s.material.name if s.material else None for s in obj.material_slots],
            "textures": written,
        }

    # ---------------------------------------------------------------- strip to a light work blend
    say("")
    keep_names = set(TARGETS) | {ARMATURE_NAME}
    keep = [o for o in bpy.data.objects if o.name in keep_names]
    saved = {o.name: o.matrix_world.copy() for o in keep}

    for obj in keep:
        obj.parent = None
    for obj in [o for o in bpy.data.objects if o.name not in keep_names]:
        bpy.data.objects.remove(obj, do_unlink=True)
    for obj in keep:
        obj.matrix_world = saved[obj.name]
    bpy.context.view_layer.update()

    # Drop every image datablock. The textures now exist as files, and these 19 buffers are the whole
    # reason the previous work blend was 257 MB.
    image_count = len(bpy.data.images)
    for image in list(bpy.data.images):
        bpy.data.images.remove(image)
    bpy.data.orphans_purge(do_recursive=True)

    bpy.ops.wm.save_as_mainfile(filepath=LIGHT_BLEND)
    size_mb = os.path.getsize(LIGHT_BLEND) / (1024.0 * 1024.0)
    say("dropped %d packed images; light work blend is %.2f MB -> %s" % (image_count, size_mb, LIGHT_BLEND))

    report["light_blend"] = LIGHT_BLEND
    report["light_blend_mb"] = round(size_mb, 2)
    report["images_dropped"] = image_count

    os.makedirs(os.path.dirname(REPORT), exist_ok=True)
    with open(REPORT, "w", encoding="utf-8") as handle:
        json.dump(report, handle, indent=2)
    say("WROTE %s" % REPORT)
    print("TEXTURES_DONE")


main()
