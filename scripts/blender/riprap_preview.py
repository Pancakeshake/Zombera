"""Render a placed riprap wall mockup from the generated rock library.

This is the real verification for the library: it assembles a berm exactly the
way Unity scatter would (random library pick, random Z rotation, +/-15% scale,
optional mirror) and renders it from a low angle along the wall, so silhouette
repetition - the failure mode that kills a small rock library - is visible
rather than assumed.

Writes a PNG only. Exports nothing, touches no FBX.

    python scripts/blender_mcp_client.py exec --file scripts/blender/riprap_preview.py
"""

import math
import os
import random

import bpy
from mathutils import Vector

OUT_PNG = r"A:\Zombera\artifacts\blender\riprap_preview.png"
COLLECTION = "RIPRAP_KIT"
PREVIEW_COLL = "RIPRAP_PREVIEW"
SEED = 77

WALL_LENGTH = 26.0        # metres of shoreline to mock up
# x offset, z offset, size multiplier, centre spacing, which rocks to draw from.
# Five courses build a berm that is widest and heaviest at the waterline and
# steps back/up toward the grass, as in the reference.
ROWS = ((0.00, -0.70, 1.00, 1.05, "large"),
        (0.70, -0.40, 0.95, 0.85, "all"),
        (1.35, -0.05, 0.85, 0.75, "all"),
        (1.95, 0.25, 0.70, 0.65, "medium"),
        (2.45, 0.48, 0.55, 0.55, "small"))
FILLER_COUNT = 130        # small stone dropped into the voids
FILLER_X = (-0.50, 2.60)
FILLER_Z = (-0.80, 0.35)
SCALE_RANGE = (0.80, 1.10)
JITTER_X = 0.34           # large jitter breaks up visible row banding
JITTER_Y = 0.30

# bank profile: (x, z) pairs. The rock berm straddles the slope so its toe sits
# in the water and its crest meets the grass, as in the reference.
BANK = ((-80.0, -0.95), (0.20, -0.95), (2.90, 0.55), (80.0, 0.55))
WATER_X = (-80.0, 0.45)
WATER_Z = -0.45


def clear_preview():
    old = bpy.data.collections.get(PREVIEW_COLL)
    if old is not None:
        for obj in list(old.objects):
            bpy.data.objects.remove(obj, do_unlink=True)
        bpy.data.collections.remove(old)


def library():
    coll = bpy.data.collections.get(COLLECTION)
    if coll is None:
        raise RuntimeError("collection %r not found - run riprap_kit.py first" % COLLECTION)
    return sorted([o for o in coll.objects if o.type == "MESH"], key=lambda o: o.name)


def _pools(all_rocks):
    """Clusters are pre-fused fills; they must not be mixed into rock-scale rows."""
    singles = [o for o in all_rocks if "Cluster" not in o.name]
    return {
        "all": singles,
        "large": [o for o in singles if "_L_" in o.name] or singles,
        "medium": [o for o in singles if "_M_" in o.name] or singles,
        "small": [o for o in singles if "_S_" in o.name] or singles,
    }


def _place(coll, src, rng, x, y, z, size_mul):
    obj = bpy.data.objects.new("rw_%s_%d" % (src.name, len(coll.objects)), src.data)
    coll.objects.link(obj)
    s = size_mul * rng.uniform(*SCALE_RANGE)
    obj.location = (x, y, z)
    obj.rotation_euler = (rng.uniform(-0.14, 0.14),
                          rng.uniform(-0.14, 0.14),
                          rng.uniform(0.0, math.tau))
    # mirror on X for extra silhouette variety without authoring a new mesh
    obj.scale = (s * rng.choice((1.0, -1.0)), s, s)
    return obj


def build_wall(rocks):
    rng = random.Random(SEED)
    pools = _pools(rocks)
    coll = bpy.data.collections.new(PREVIEW_COLL)
    bpy.context.scene.collection.children.link(coll)

    for x_off, z_off, size_mul, step, pool_name in ROWS:
        pool = pools[pool_name]
        count = int(WALL_LENGTH / step)
        for i in range(count):
            src = pool[rng.randrange(len(pool))]
            # src.dimensions is the object's full SIZE, not a radius: scaling by it
            # oversizes every asset. Scale is a pure multiplier - the meshes are
            # already authored at real-world size.
            _place(coll, src, rng,
                   x_off + rng.uniform(-JITTER_X, JITTER_X),
                   -WALL_LENGTH * 0.5 + i * step + rng.uniform(-JITTER_Y, JITTER_Y),
                   z_off + rng.uniform(-0.10, 0.10),
                   size_mul)

    # fillers: small stone wedged into the voids, which is what stops the berm
    # from reading as a sparse line of separate boulders
    fillers = pools["small"] + pools["medium"]
    for _ in range(FILLER_COUNT):
        src = fillers[rng.randrange(len(fillers))]
        _place(coll, src, rng,
               rng.uniform(*FILLER_X),
               rng.uniform(-WALL_LENGTH * 0.5, WALL_LENGTH * 0.5),
               rng.uniform(*FILLER_Z),
               rng.uniform(0.55, 1.0))
    return coll


def _strip(name, xz_points, color, roughness):
    """A ground strip extruded along Y from an (x,z) bank profile."""
    mesh = bpy.data.meshes.new(name)
    verts = []
    for x, z in xz_points:
        verts.append((x, -80.0, z))
        verts.append((x, 80.0, z))
    faces = []
    for i in range(len(xz_points) - 1):
        a, b = i * 2, i * 2 + 1
        c, d = (i + 1) * 2 + 1, (i + 1) * 2
        faces.append((a, b, c, d))
    mesh.from_pydata(verts, [], faces)
    mat = bpy.data.materials.new("M_" + name)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    if bsdf:
        bsdf.inputs["Base Color"].default_value = color
        bsdf.inputs["Roughness"].default_value = roughness
    mesh.materials.append(mat)
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    return obj


def add_ground():
    """Water on -X, a sloped grass bank on +X, so the berm reads as a shoreline."""
    bank = _strip("preview_grass", BANK, (0.20, 0.30, 0.12, 1.0), 0.95)
    water = _strip("preview_water",
                   ((WATER_X[0], WATER_Z), (WATER_X[1], WATER_Z)),
                   (0.09, 0.18, 0.24, 1.0), 0.12)
    return bank, water


def add_camera_and_light():
    cam_data = bpy.data.cameras.new("preview_cam")
    cam_data.lens = 35.0
    cam = bpy.data.objects.new("preview_cam", cam_data)
    bpy.context.scene.collection.objects.link(cam)

    # 3/4 view from the water side: shows the berm's width and its run at once,
    # which an end-on shot hides.
    eye = Vector((-8.5, -13.0, 2.35))
    target = Vector((1.3, 7.0, 0.15))
    cam.location = eye
    cam.rotation_euler = (target - eye).to_track_quat("-Z", "Y").to_euler()
    bpy.context.scene.camera = cam

    sun_data = bpy.data.lights.new("preview_sun", type="SUN")
    sun_data.energy = 3.2
    sun_data.angle = math.radians(4.0)
    sun = bpy.data.objects.new("preview_sun", sun_data)
    sun.rotation_euler = (math.radians(55), math.radians(8), math.radians(-125))
    bpy.context.scene.collection.objects.link(sun)

    world = bpy.context.scene.world
    if world is None:
        world = bpy.data.worlds.new("preview_world")
        bpy.context.scene.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes.get("Background")
    if bg:
        bg.inputs[0].default_value = (0.55, 0.68, 0.85, 1.0)   # sky
        bg.inputs[1].default_value = 0.7
    return cam


def main():
    rocks = library()
    names = [o.name for o in rocks]
    clear_preview()
    coll = build_wall(rocks)

    # remove a previous ground/camera/light so re-runs stay idempotent
    for stale in ("preview_ground", "preview_water", "preview_grass",
                  "preview_cam", "preview_sun"):
        old = bpy.data.objects.get(stale)
        if old is not None:
            bpy.data.objects.remove(old, do_unlink=True)

    add_ground()
    add_camera_and_light()

    sc = bpy.context.scene
    sc.render.engine = "BLENDER_EEVEE"
    sc.render.resolution_x = 1280
    sc.render.resolution_y = 720
    sc.render.resolution_percentage = 100
    sc.render.image_settings.file_format = "PNG"
    sc.render.filepath = OUT_PNG
    try:
        sc.eevee.taa_render_samples = 32
    except Exception:  # noqa: BLE001 - property name varies across versions
        pass

    os.makedirs(os.path.dirname(OUT_PNG), exist_ok=True)
    bpy.ops.render.render(write_still=True)

    placed = len(coll.objects)
    tris = sum(len(o.data.polygons) for o in coll.objects)
    print("LIBRARY(%d): %s" % (len(names), ", ".join(names)))
    print("PLACED_INSTANCES=%d  approx_faces=%d" % (placed, tris))
    print("USED_MESHES=%d distinct" % len({o.data.name for o in coll.objects}))
    print("RENDERED:", OUT_PNG)


main()
