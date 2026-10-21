r"""Decide WHY the exported shirt loses its back, by testing the FBX Unity actually consumes.

THE QUESTION
    The worn render shows the front of the shirt and no back at all. Two candidates, and they need
    different fixes:
      (a) the back panel's normals point inward, so Unity's single-sided UMA material culls it;
      (b) the back panel sits INSIDE the body mesh, so the body draws over it.

    Rendering the exported FBX alone answers it, because (b) is impossible with no body present.
    If the back still disappears with backface culling ON and reappears with it OFF, it is (a).

HOW TO READ THE OUTPUT
    normals.radial_positive_fraction  - share of faces whose normal points away from the garment's
                                        vertical axis. ~1.0 = consistent outward shell; ~0.5 = the
                                        mesh has an inner AND an outer wall (a solidified shell),
                                        which is legitimate; low in ONE half only = that half is
                                        inverted.
    normals.front / normals.back      - the same fraction computed per half. This is the number that
                                        distinguishes "two walls everywhere" from "back is flipped".

Run:
    blender --background --factory-startup --python AgentScripts\shirt_fbx_cullprobe.py -- \
        --fbx A:\Zombera\master-shirt-export\Shirt_Shell.fbx --outdir A:\Zombera\artifacts\uma-export\shirt-cull
"""

import json
import os
import sys

import bpy
from mathutils import Vector

FRONT = Vector((0.0, -1.0, 0.05))


def log(message):
    print("[cullprobe] %s" % message)


def parse_args():
    argv = sys.argv
    argv = argv[argv.index("--") + 1:] if "--" in argv else []
    opts = {}
    key = None
    for token in argv:
        if token.startswith("--"):
            key = token[2:]
            opts[key] = True
        elif key:
            opts[key] = token
            key = None
    return opts


def pick_engine(scene):
    available = [item.identifier for item in
                 bpy.types.RenderSettings.bl_rna.properties["engine"].enum_items]
    for candidate in ("BLENDER_EEVEE", "BLENDER_EEVEE_NEXT", "CYCLES", "BLENDER_WORKBENCH"):
        if candidate in available:
            scene.render.engine = candidate
            return candidate
    return scene.render.engine


def import_fbx(path):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=path)
    meshes = [obj for obj in bpy.data.objects if obj.type == "MESH"]
    if not meshes:
        raise SystemExit("no mesh imported from %s" % path)
    return max(meshes, key=lambda obj: len(obj.data.polygons))


def radial_stats(mesh_obj):
    """Fraction of faces whose normal points away from the garment's vertical axis, split by half."""
    matrix = mesh_obj.matrix_world
    normal_matrix = matrix.to_3x3().inverted().transposed()

    points = [matrix @ vert.co for vert in mesh_obj.data.vertices]
    centre = sum(points, Vector((0.0, 0.0, 0.0))) / len(points)
    axis = Vector((centre.x, centre.y))

    counts = {}
    for poly in mesh_obj.data.polygons:
        world_normal = (normal_matrix @ poly.normal).normalized()
        centre_world = matrix @ poly.center
        radial = Vector((centre_world.x, centre_world.y)) - axis
        if radial.length < 1e-6:
            continue
        outward = world_normal.to_2d().dot(radial.normalized())
        half = "front" if centre_world.y < centre.y else "back"
        bucket = counts.setdefault(half, [0, 0])
        bucket[0] += 1
        if outward > 0.0:
            bucket[1] += 1

    total = sum(b[0] for b in counts.values())
    positive = sum(b[1] for b in counts.values())
    report = {"faces": total, "radial_positive": positive,
              "radial_positive_fraction": round(positive / total, 4) if total else None}
    for half, (seen, good) in sorted(counts.items()):
        report[half] = {"faces": seen, "outward": good,
                        "fraction": round(good / seen, 4) if seen else None}
    return report


def make_culling_material(use_culling):
    material = bpy.data.materials.new("cull" if use_culling else "nocull")
    material.use_nodes = True
    material.use_backface_culling = use_culling
    principled = material.node_tree.nodes.get("Principled BSDF")
    if principled is not None:
        principled.inputs["Base Color"].default_value = (0.82, 0.83, 0.86, 1.0)
        principled.inputs["Roughness"].default_value = 0.55
    return material


def setup_scene(mesh_obj, use_culling, width=520, height=680):
    scene = bpy.context.scene
    engine = pick_engine(scene)
    scene.render.resolution_x = width
    scene.render.resolution_y = height
    scene.render.film_transparent = False

    mesh_obj.data.materials.clear()
    mesh_obj.data.materials.append(make_culling_material(use_culling))

    world = bpy.data.worlds.get("studio") or bpy.data.worlds.new("studio")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.12, 0.13, 0.15, 1.0)
    world.node_tree.nodes["Background"].inputs[1].default_value = 1.0
    scene.world = world

    for name, rotation, energy in (("key", (0.95, 0.15, 0.6), 4.0),
                                   ("fill", (1.2, -0.9, -2.4), 1.6)):
        light_data = bpy.data.lights.new(name, type="SUN")
        light_data.energy = energy
        light = bpy.data.objects.new(name, light_data)
        light.rotation_euler = rotation
        scene.collection.objects.link(light)

    cam_data = bpy.data.cameras.new("cam")
    cam_data.lens = 55
    cam = bpy.data.objects.new("cam", cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam

    points = [mesh_obj.matrix_world @ vert.co for vert in mesh_obj.data.vertices]
    low = [min(p[i] for p in points) for i in range(3)]
    high = [max(p[i] for p in points) for i in range(3)]
    centre = Vector(((low[0] + high[0]) / 2, (low[1] + high[1]) / 2, (low[2] + high[2]) / 2))
    reach = max(high[i] - low[i] for i in range(3))
    return cam, centre, reach, engine


def render_side(cam, centre, reach, direction, path):
    cam.location = centre + direction.normalized() * reach * 1.85
    cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
    bpy.context.scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    log("rendered %s" % path)


def main():
    opts = parse_args()
    fbx = opts.get("fbx")
    outdir = opts.get("outdir")
    if not fbx or not outdir:
        raise SystemExit("--fbx and --outdir are required")
    if not os.path.exists(fbx):
        raise SystemExit("missing FBX: %s" % fbx)
    if not os.path.isdir(outdir):
        os.makedirs(outdir, exist_ok=True)

    mesh_obj = import_fbx(fbx)
    report = {
        "fbx": fbx,
        "object": mesh_obj.name,
        "vertices": len(mesh_obj.data.vertices),
        "polygons": len(mesh_obj.data.polygons),
        "normals": radial_stats(mesh_obj),
    }
    log("normals: %s" % json.dumps(report["normals"]))

    back = (-FRONT).normalized()
    for use_culling in (True, False):
        cam, centre, reach, engine = setup_scene(mesh_obj, use_culling)
        report.setdefault("engines", []).append(engine)
        tag = "cull" if use_culling else "nocull"
        for name, direction in (("front", FRONT), ("back", back)):
            render_side(cam, centre, reach, direction,
                        os.path.join(outdir, "shirt-%s-%s.png" % (tag, name)))

    # Also answer (b) numerically: is any of the shell BEHIND the body's back?
    path = os.path.join(outdir, "shirt-cull-probe.json")
    with open(path, "w", encoding="utf-8") as handle:
        json.dump(report, handle, indent=2)
    log("wrote %s" % path)


main()
