"""Inspect the Meshy-textured body now sitting in Master_with_UMA.blend.

Read-only. Reports every mesh, and for the ones carrying a Meshy result: the material, every image
texture slot with its resolution and colour space, whether those images are packed into the .blend or
pointing at a file somewhere, and whether the body kept UMA's UV layout. Then renders it, because
"the texture is wired" and "the texture looks right on the body" are different claims.

Run:
  blender --background "<master>.blend" --python AgentScripts/inspect_meshy_in_master.py -- --out <dir>
"""

import argparse
import os
import sys

import bpy
from mathutils import Vector


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    parser = argparse.ArgumentParser()
    parser.add_argument("--out", required=True)
    parser.add_argument("--render", action="store_true")
    return parser.parse_args(args)


def log(message):
    print("[meshy-check] %s" % message, flush=True)
    sys.stdout.flush()


def texture_slots(material):
    """Every image texture node on a material, with the property it feeds."""
    rows = []
    if material is None or not material.use_nodes or material.node_tree is None:
        return rows
    for node in material.node_tree.nodes:
        if node.type != "TEX_IMAGE" or node.image is None:
            continue
        image = node.image
        consumers = []
        for link in material.node_tree.links:
            if link.from_node is node:
                consumers.append("%s.%s" % (link.to_node.type, link.to_socket.name))
        rows.append({
            "node": node.name,
            "image": image.name,
            "size": [image.size[0], image.size[1]],
            "colorspace": image.colorspace_settings.name,
            "packed": image.packed_file is not None,
            "filepath": image.filepath,
            "feeds": consumers,
        })
    return rows


def main():
    opts = parse_opts()
    log("file: %s" % bpy.data.filepath)

    meshes = sorted([o for o in bpy.data.objects if o.type == "MESH"], key=lambda o: o.name)
    log("%d mesh objects, %d images total" % (len(meshes), len(bpy.data.images)))

    # Anything whose material carries an image of 4K or larger is a candidate for the Meshy result.
    big = []
    for image in bpy.data.images:
        if max(image.size) >= 4096:
            big.append((image.name, tuple(image.size), image.packed_file is not None, image.filepath))
    log("images at 4K or larger: %d" % len(big))
    for name, size, packed, path in sorted(big, key=lambda r: -max(r[1])):
        log("   %-42s %sx%s  packed=%s  %s" % (name[:42], size[0], size[1], packed, path[:70]))

    log("")
    log("%-32s %7s %7s %4s %-22s %s" % ("MESH", "verts", "polys", "uv", "material", "image textures"))
    for body in meshes:
        slots = []
        for slot in body.material_slots:
            for row in texture_slots(slot.material):
                slots.append("%s@%dx%d" % (row["image"][:18], row["size"][0], row["size"][1]))
        material_name = body.material_slots[0].material.name if body.material_slots and body.material_slots[0].material else "-"
        log("%-32s %7d %7d %4d %-22s %s"
            % (body.name[:32], len(body.data.vertices), len(body.data.polygons),
               len(body.data.uv_layers), material_name[:22], ", ".join(slots) or "-"))

    log("")
    log("--- material details for meshes carrying a texture ---")
    seen = set()
    for body in meshes:
        for slot in body.material_slots:
            material = slot.material
            if material is None or material.name in seen:
                continue
            rows = texture_slots(material)
            if not rows:
                continue
            seen.add(material.name)
            log("material %r on %r  shader=%s" % (material.name, body.name,
                                                  material.node_tree.nodes[0].type if material.use_nodes else "-"))
            for row in rows:
                log("   %-26s %sx%s  %-9s packed=%-5s feeds=%s"
                    % (row["image"][:26], row["size"][0], row["size"][1],
                       row["colorspace"], row["packed"], row["feeds"]))
                if not row["packed"]:
                    log("       file: %s" % row["filepath"])

    # UV check: did the body keep UMA's layout, or was it re-unwrapped?
    log("")
    for body in meshes:
        if not body.data.uv_layers:
            continue
        layer = body.data.uv_layers.active
        us = [d.uv[0] for d in layer.data]
        vs = [d.uv[1] for d in layer.data]
        log("UV %-30s layer=%-10s u=%.4f..%.4f  v=%.4f..%.4f"
            % (body.name[:30], layer.name, min(us), max(us), min(vs), max(vs)))

    if not opts.render:
        return

    os.makedirs(opts.out, exist_ok=True)
    scene = bpy.context.scene
    available = [i.identifier for i in
                 bpy.types.RenderSettings.bl_rna.properties["engine"].enum_items]
    for candidate in ("BLENDER_EEVEE", "BLENDER_EEVEE_NEXT", "CYCLES"):
        if candidate in available:
            scene.render.engine = candidate
            break
    scene.render.resolution_x = 640
    scene.render.resolution_y = 860

    world = bpy.data.worlds.new("w")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.18, 0.18, 0.20, 1.0)
    scene.world = world
    sun_data = bpy.data.lights.new("sun", type="SUN")
    sun_data.energy = 3.0
    sun = bpy.data.objects.new("sun", sun_data)
    sun.rotation_euler = (0.9, 0.2, 0.7)
    bpy.context.collection.objects.link(sun)

    camera_data = bpy.data.cameras.new("cam")
    camera_data.lens = 60
    camera = bpy.data.objects.new("cam", camera_data)
    bpy.context.collection.objects.link(camera)
    scene.camera = camera

    targets = [o for o in meshes if any(texture_slots(s.material) for s in o.material_slots)]
    if not targets:
        log("nothing textured to render")
        return
    body = max(targets, key=lambda o: len(o.data.vertices))
    points = [body.matrix_world @ Vector(c) for c in body.bound_box]
    low = [min(p[i] for p in points) for i in range(3)]
    high = [max(p[i] for p in points) for i in range(3)]
    centre = Vector(((low[0] + high[0]) / 2, (low[1] + high[1]) / 2, (low[2] + high[2]) / 2))
    reach = max(high[i] - low[i] for i in range(3))

    views = {"front": Vector((0.0, -1.0, 0.0)), "back": Vector((0.0, 1.0, 0.0)),
             "head": Vector((0.35, -1.0, 0.10))}
    for name, direction in views.items():
        if name == "head":
            target = Vector((centre.x, centre.y, high[2] - 0.12))
            camera.location = target + direction.normalized() * reach * 0.55
            camera.rotation_euler = (target - camera.location).to_track_quat("-Z", "Y").to_euler()
        else:
            camera.location = centre + direction.normalized() * reach * 1.9
            camera.rotation_euler = (centre - camera.location).to_track_quat("-Z", "Y").to_euler()
        path = os.path.join(opts.out, "meshy-in-master-%s.png" % name)
        scene.render.filepath = path
        bpy.ops.render.render(write_still=True)
        log("rendered %s" % path)


main()
