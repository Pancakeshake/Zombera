"""
Render the farm-kit contact sheet and the mature-plot sheet.

Works by RE-IMPORTING the exported FBX files, so the sheet is also a round-trip
test: a lost pivot, swapped axis or baked scale shows up as a piece floating off
the ground line or lying on its side, before anything reaches Unity.

Writes:
  <kit>/preview/contact-sheet.png   every asset, labelled, true scale, with a
                                    1.8 m human reference and a 3x3 m plot outline
  <kit>/preview/plot-mature.png     a 3x3 m plot with 9 of each mature crop in
                                    four squares
  <kit>/preview/carrot-closeup.png  sprout / growing / mature carrots side by
                                    side, low camera, each filling its third
  <kit>/preview/plot-carrot.png     a 3x3 m plot with 9 mature carrots only,
                                    from the plot-mature camera

Run:
  blender --background --python scripts/blender/preview_farm_kit.py -- --out <kit dir>
  (--kit <kit dir> is accepted as an alias)
"""

import bpy
import json
import math
import os
import random
import sys
from mathutils import Vector

EEVEE_SAMPLES = 16


def clear():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def import_fbx(path):
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=path)
    new = [o for o in bpy.data.objects if o not in before]
    for o in list(new):
        if o.type not in ("MESH", "EMPTY"):
            bpy.data.objects.remove(o, do_unlink=True)
    return [o for o in bpy.data.objects if o in new and o.type == "MESH"]


def world_bounds(objs):
    lo = Vector((1e9, 1e9, 1e9))
    hi = Vector((-1e9, -1e9, -1e9))
    for ob in objs:
        for c in ob.bound_box:
            w = ob.matrix_world @ Vector(c)
            for i in range(3):
                lo[i] = min(lo[i], w[i])
                hi[i] = max(hi[i], w[i])
    return lo, hi


def move(objs, dx, dy, dz=0.0):
    for ob in objs:
        ob.location = ob.location + Vector((dx, dy, dz))


def make_material(name, spec, cache):
    if name in cache:
        return cache[name]
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    b = mat.node_tree.nodes.get("Principled BSDF")
    c = spec["color"]
    if b is not None:
        b.inputs["Base Color"].default_value = (c[0], c[1], c[2], 1.0)
        b.inputs["Roughness"].default_value = spec.get("roughness", 0.85)
        b.inputs["Metallic"].default_value = spec.get("metallic", 0.0)
        if spec.get("emission", 0.0) > 0.0:
            b.inputs["Emission Color"].default_value = (c[0], c[1], c[2], 1.0)
            b.inputs["Emission Strength"].default_value = spec["emission"]
    mat.diffuse_color = (c[0], c[1], c[2], 1.0)
    cache[name] = mat
    return mat


def flat_material(name, colour, roughness=0.9, emission=0.0, cache=None):
    spec = {"color": list(colour), "roughness": roughness, "metallic": 0.0,
            "emission": emission}
    if cache is not None:
        return make_material(name, spec, cache)
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    b = mat.node_tree.nodes.get("Principled BSDF")
    if b is not None:
        b.inputs["Base Color"].default_value = tuple(colour) + (1.0,)
        b.inputs["Roughness"].default_value = roughness
        if emission > 0.0:
            b.inputs["Emission Color"].default_value = tuple(colour) + (1.0,)
            b.inputs["Emission Strength"].default_value = emission
    mat.diffuse_color = tuple(colour) + (1.0,)
    return mat


def apply_palette(objs, entry, palette, cache):
    names = entry["materials"]
    mats = [make_material(n, palette[n], cache) for n in names]
    for ob in objs:
        slots = ob.data.materials
        for i, m in enumerate(mats):
            if i < len(slots):
                slots[i] = m
            else:
                slots.append(m)
        while len(slots) > len(mats):
            slots.pop()
        for p in ob.data.polygons:
            if p.material_index >= len(mats):
                p.material_index = 0


# ---------------------------------------------------------------- scene setup

def setup_render(width, height):
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_EEVEE"
    scene.eevee.taa_render_samples = EEVEE_SAMPLES
    scene.render.resolution_x = width
    scene.render.resolution_y = height
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.view_settings.view_transform = "Standard"
    scene.render.film_transparent = False

    world = bpy.data.worlds.new("PreviewWorld")
    scene.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes.get("Background")
    if bg is not None:
        bg.inputs[0].default_value = (0.34, 0.37, 0.41, 1.0)
        bg.inputs[1].default_value = 0.55


def add_lights():
    bpy.ops.object.light_add(type="SUN", location=(6, -8, 12))
    sun = bpy.context.active_object
    sun.data.energy = 3.4
    sun.data.angle = math.radians(6.0)
    sun.rotation_euler = (math.radians(48), 0, math.radians(32))

    bpy.ops.object.light_add(type="SUN", location=(-8, -4, 6))
    fill = bpy.context.active_object
    fill.data.energy = 1.1
    fill.rotation_euler = (math.radians(62), 0, math.radians(-118))


def add_ground(size=80.0):
    bpy.ops.mesh.primitive_plane_add(size=size, location=(0, 0, 0))
    plane = bpy.context.active_object
    plane.name = "PreviewGround"
    plane.data.materials.append(
        flat_material("PreviewGround", (0.285, 0.295, 0.300), 0.95))
    return plane


def add_camera():
    bpy.ops.object.camera_add(location=(0, 0, 0))
    return bpy.context.active_object


def aim(cam, target, distance, azimuth_deg, elevation_deg):
    az, el = math.radians(azimuth_deg), math.radians(elevation_deg)
    offset = Vector((math.cos(el) * math.sin(az),
                     -math.cos(el) * math.cos(az),
                     math.sin(el))) * distance
    cam.location = Vector(target) + offset
    cam.rotation_euler = (math.radians(90.0 - elevation_deg), 0.0, az)


def render_to(path):
    bpy.context.scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    print("WROTE " + path)


# ---------------------------------------------------------------- props / text

def mesh_box(name, x0, x1, y0, y1, z0, z1, mat):
    v = [(x0, y0, z0), (x1, y0, z0), (x1, y1, z0), (x0, y1, z0),
         (x0, y0, z1), (x1, y0, z1), (x1, y1, z1), (x0, y1, z1)]
    f = [(0, 3, 2, 1), (4, 5, 6, 7), (0, 1, 5, 4),
         (2, 3, 7, 6), (3, 0, 4, 7), (1, 2, 6, 5)]
    me = bpy.data.meshes.new(name)
    me.from_pydata(v, [], f)
    me.update()
    me.materials.append(mat)
    ob = bpy.data.objects.new(name, me)
    bpy.context.collection.objects.link(ob)
    return ob


def human_reference(x, y, yaw=0.0):
    """Blocky 1.8 m figure so the sheet states its vertical scale explicitly."""
    body = flat_material("PreviewHuman", (0.52, 0.53, 0.50), 0.92)
    dark = flat_material("PreviewHumanDark", (0.16, 0.17, 0.18), 0.95)
    parts = []
    parts.append(mesh_box("Human_boots", -0.155, -0.035, -0.15, 0.05, 0.0, 0.10, dark))
    parts.append(mesh_box("Human_boots", 0.035, 0.155, -0.15, 0.05, 0.0, 0.10, dark))
    parts.append(mesh_box("Human_legL", -0.145, -0.045, -0.07, 0.07, 0.10, 0.90, body))
    parts.append(mesh_box("Human_legR", 0.045, 0.145, -0.07, 0.07, 0.10, 0.90, body))
    parts.append(mesh_box("Human_torso", -0.20, 0.20, -0.10, 0.10, 0.88, 1.46, body))
    parts.append(mesh_box("Human_shoulder", -0.25, 0.25, -0.10, 0.10, 1.34, 1.44, body))
    parts.append(mesh_box("Human_armL", -0.29, -0.20, -0.07, 0.07, 0.92, 1.38, body))
    parts.append(mesh_box("Human_armR", 0.20, 0.29, -0.07, 0.07, 0.92, 1.38, body))
    parts.append(mesh_box("Human_neck", -0.045, 0.045, -0.05, 0.05, 1.44, 1.52, body))
    parts.append(mesh_box("Human_head", -0.095, 0.095, -0.085, 0.085, 1.52, 1.76, body))
    parts.append(mesh_box("Human_cap", -0.10, 0.10, -0.09, 0.09, 1.76, 1.80, dark))
    for p in parts:
        p.location = Vector((x, y, 0.0))
        p.rotation_euler[2] = yaw
    return parts


def label(text, x, y, size, mat, z=0.012, exact=None, exact_size=None):
    def one(body, size_v, yy):
        curve = bpy.data.curves.new(type="FONT", name="Label")
        curve.body = body
        curve.size = size_v
        curve.align_x = "CENTER"
        curve.align_y = "TOP"
        ob = bpy.data.objects.new("Label_" + body, curve)
        ob.location = (x, yy, z)
        ob.data.materials.append(mat)
        bpy.context.collection.objects.link(ob)
        return ob

    out = [one(text, size, y)]
    if exact:
        out.append(one(exact, exact_size or size * 0.58, y - size * 1.18))
    return out


def add_plot_outline(cx, cy):
    outline = flat_material("PreviewOutline", (0.85, 0.72, 0.28), 0.7, 0.35)
    half, w, h = 1.5, 0.045, 0.045
    parts = [
        mesh_box("Outline_n", cx - half, cx + half, cy - half, cy - half + w,
                 0.0, h, outline),
        mesh_box("Outline_s", cx - half, cx + half, cy + half - w, cy + half,
                 0.0, h, outline),
        mesh_box("Outline_w", cx - half, cx - half + w, cy - half, cy + half,
                 0.0, h, outline),
        mesh_box("Outline_e", cx + half - w, cx + half, cy - half, cy + half,
                 0.0, h, outline),
    ]
    for sx in (-1, 1):
        for sy in (-1, 1):
            parts.append(mesh_box(
                "Outline_corner", cx + sx * half - 0.06, cx + sx * half + 0.06,
                cy + sy * half - 0.06, cy + sy * half + 0.06, 0.0, 0.16,
                outline))
    return parts


# ---------------------------------------------------------------- contact sheet

SHEET_ELEVATION = 55.0
SHEET_AZIMUTH = 0.0
SHEET_SIN = math.sin(math.radians(SHEET_ELEVATION))
SHEET_COS = math.cos(math.radians(SHEET_ELEVATION))
CELL_GAP_X = 0.22
CELL_PAD_X = 0.10
CELL_PAD_V = 0.10
ROW_GAP = 0.22
LABEL_GAP = 0.10

# One list per row: friendly label, asset name. "@" names are built here rather
# than imported from FBX. Every position is derived from the measured footprint
# and the projected height, so no shelf can reach into the row above.
LAYOUT_ROWS = [
    [
        ("Potato sprout", "Crop_potato_Sprout"),
        ("Potato growing", "Crop_potato_Growing"),
        ("Potato mature", "Crop_potato_Mature"),
        ("Carrot sprout", "Crop_carrot_Sprout"),
        ("Carrot growing", "Crop_carrot_Growing"),
        ("Carrot mature", "Crop_carrot_Mature"),
    ],
    [
        ("Corn sprout", "Crop_corn_Sprout"),
        ("Corn growing", "Crop_corn_Growing"),
        ("Corn mature", "Crop_corn_Mature"),
        ("Tomato sprout", "Crop_tomato_Sprout"),
        ("Tomato growing", "Crop_tomato_Growing"),
        ("Tomato mature", "Crop_tomato_Mature"),
    ],
    [
        ("Planted mound", "Crop_mound"),
        ("Rain barrel", "Rain_barrel"),
        ("Generator", "Generator"),
        ("Campfire unlit", "Campfire_Unlit"),
        ("Campfire lit", "Campfire_Lit"),
    ],
    [
        ("Soil plot", "Farm_plot"),
        ("Rain tank", "Rain_tank"),
    ],
    [
        ("1.8 m human", "@human"),
        ("3 x 3 m plot outline", "@plot"),
    ],
]


def text_extent(ob):
    """Measured size of a font object, with a conservative fallback."""
    bpy.context.view_layer.update()
    width = len(ob.data.body) * ob.data.size * 0.60
    depth = ob.data.size * 1.20
    return max(ob.dimensions.x, width), max(ob.dimensions.y, depth)


def make_item(friendly, objs, labels):
    lo, hi = world_bounds(objs)
    dx, dy, dz = hi.x - lo.x, hi.y - lo.y, hi.z - lo.z
    label_w, label_d = 0.0, 0.0
    for ob in labels:
        w, d = text_extent(ob)
        label_w = max(label_w, w + 0.02)
        label_d = max(label_d, d)
    ys = [ob.location.y for ob in labels]
    if ys:
        label_d += max(ys) - min(ys) + 0.02
    return {
        "name": friendly,
        "objs": objs,
        "labels": labels,
        "dx": dx, "dy": dy, "dz": dz,
        "lo_y": lo.y, "hi_y": hi.y, "hi_z": hi.z,
        "label_w": label_w, "label_d": label_d,
        "cell_w": max(dx, label_w) + 2.0 * CELL_PAD_X,
        "cell_h": (SHEET_SIN * dy + SHEET_COS * dz + LABEL_GAP +
                   SHEET_SIN * label_d + CELL_PAD_V),
    }


def layout_sheet(rows):
    """Pack rows left to right by real footprint, then stack them in screen
    space: v = sin(elevation) * y + cos(elevation) * z."""
    widths = []
    for row in rows:
        x = 0.0
        for it in row:
            it["cell_x"] = x
            x += it["cell_w"] + CELL_GAP_X
        widths.append(x - CELL_GAP_X)
    max_w = max(widths) if widths else 0.0

    v_top = 0.0
    for row, row_w in zip(rows, widths):
        shift = (max_w - row_w) * 0.5
        for it in row:
            it["cell_x"] += shift
            x = it["cell_x"] + it["cell_w"] * 0.5
            y = (v_top - SHEET_SIN * it["hi_y"] -
                 SHEET_COS * it["hi_z"]) / SHEET_SIN
            move(it["objs"], x, y)
            label_y = y + it["lo_y"] - LABEL_GAP / SHEET_SIN
            for ob in it["labels"]:
                ob.location.x += x
                ob.location.y += label_y
            it["x0"] = it["cell_x"]
            it["x1"] = it["cell_x"] + it["cell_w"]
            it["v1"] = v_top
            it["v0"] = v_top - it["cell_h"]
        v_top -= max(it["cell_h"] for it in row) + ROW_GAP
    return max_w


def contact_sheet(kit, report):
    clear()
    setup_render(3200, 3200)
    add_lights()
    add_ground(90.0)

    palette = report["materials"]
    by_name = {a["name"]: a for a in report["assets"]}
    cache = {}
    label_mat = flat_material("PreviewLabel", (0.93, 0.92, 0.86), 0.8, 0.55,
                              cache)

    rows = []
    for layout_row in LAYOUT_ROWS:
        row = []
        for friendly, name in layout_row:
            if name == "@human":
                objs = human_reference(0.0, 0.0, math.radians(195.0))
                lo, hi = world_bounds(objs)
                move(objs, -(lo.x + hi.x) * 0.5, -(lo.y + hi.y) * 0.5, -lo.z)
                labels = label(friendly, 0.0, 0.0, 0.20, label_mat)
            elif name == "@plot":
                objs = add_plot_outline(0.0, 0.0)
                labels = label(friendly, 0.0, 0.0, 0.24, label_mat)
            else:
                entry = by_name.get(name)
                path = os.path.join(kit, entry["file"]) if entry else os.path.join(
                    kit, "fbx", name + ".fbx")
                if not os.path.exists(path):
                    print("MISSING " + path)
                    continue
                objs = import_fbx(path)
                if not objs:
                    print("NO MESH " + name)
                    continue
                apply_palette(objs, entry, palette, cache)
                lo, hi = world_bounds(objs)
                move(objs, -(lo.x + hi.x) * 0.5, -(lo.y + hi.y) * 0.5, -lo.z)
                labels = label(friendly, 0.0, 0.0, 0.20, label_mat, exact=name,
                               exact_size=0.115)
            item = make_item(friendly, objs, labels)
            print("ITEM %-22s footprint=(%.3f, %.3f) height=%.3f "
                  "cell=(%.3f, %.3f)" % (friendly, item["dx"], item["dy"],
                                         item["dz"], item["cell_w"],
                                         item["cell_h"]))
            row.append(item)
        if row:
            rows.append(row)

    layout_sheet(rows)

    left = min(it["x0"] for row in rows for it in row)
    right = max(it["x1"] for row in rows for it in row)
    top = max(it["v1"] for row in rows for it in row)
    bottom = min(it["v0"] for row in rows for it in row)

    cam = add_camera()
    cam.data.type = "ORTHO"
    cam.data.ortho_scale = max(right - left, top - bottom) * 1.06
    aim(cam, ((left + right) * 0.5, ((top + bottom) * 0.5) / SHEET_SIN, 0.0),
        30.0, SHEET_AZIMUTH, SHEET_ELEVATION)
    bpy.context.scene.camera = cam
    png = os.path.join(kit, "preview", "contact-sheet.png")
    render_to(png)
    return png


# ---------------------------------------------------------------- mature plot

QUADRANTS = [
    ("Crop_potato_Mature", 0.75, 0.75),
    ("Crop_carrot_Mature", -0.75, 0.75),
    ("Crop_corn_Mature", 0.75, -0.75),
    ("Crop_tomato_Mature", -0.75, -0.75),
]


def plot_mature(kit, report):
    clear()
    setup_render(2000, 1400)
    add_lights()
    add_ground(40.0)

    palette = report["materials"]
    by_name = {a["name"]: a for a in report["assets"]}
    cache = {}
    rng = random.Random(77123)

    plot_path = os.path.join(kit, by_name["Farm_plot"]["file"])
    plot_objs = import_fbx(plot_path)
    apply_palette(plot_objs, by_name["Farm_plot"], palette, cache)
    lo, hi = world_bounds(plot_objs)
    move(plot_objs, -(lo.x + hi.x) * 0.5, -(lo.y + hi.y) * 0.5, -lo.z)

    for name, cx, cy in QUADRANTS:
        path = os.path.join(kit, by_name[name]["file"])
        objs = import_fbx(path)
        if not objs:
            print("NO MESH " + name)
            continue
        apply_palette(objs, by_name[name], palette, cache)
        src = objs[0]
        for iy in (-1, 0, 1):
            for ix in (-1, 0, 1):
                dup = src.copy()
                dup.data = src.data
                bpy.context.collection.objects.link(dup)
                dup.location = (cx + ix * 0.40, cy + iy * 0.40, 0.055)
                dup.rotation_euler[2] = rng.uniform(0.0, math.tau)
                s = rng.uniform(0.92, 1.06)
                dup.scale = (s, s, s)

    cam = add_camera()
    cam.data.type = "PERSP"
    cam.data.lens = 38.0
    aim(cam, (0.0, 0.0, 0.80), 8.6, 38.0, 30.0)
    bpy.context.scene.camera = cam
    png = os.path.join(kit, "preview", "plot-mature.png")
    render_to(png)
    return png


# ---------------------------------------------------------------- carrot close-up

def carrot_closeup(kit, report):
    """Three carrot stages side by side, each normalised to fill its third.

    The contact sheet is the true-scale view. This sheet is the close-up: each
    stage is uniformly scaled to the same height so the stems and the leaflet
    attachment are legible, then placed in its own third of a low 20 degree
    orthographic camera.
    """
    clear()
    setup_render(2400, 800)
    add_lights()
    add_ground(40.0)

    palette = report["materials"]
    by_name = {a["name"]: a for a in report["assets"]}
    cache = {}
    target_height = 0.72
    stages = (
        ("Crop_carrot_Sprout", -1.1),
        ("Crop_carrot_Growing", 0.0),
        ("Crop_carrot_Mature", 1.1),
    )
    for name, x in stages:
        entry = by_name[name]
        objs = import_fbx(os.path.join(kit, entry["file"]))
        if not objs:
            print("NO MESH " + name)
            continue
        apply_palette(objs, entry, palette, cache)
        lo, hi = world_bounds(objs)
        height = hi.z - lo.z
        scale = target_height / height if height > 1e-6 else 1.0
        for ob in objs:
            ob.scale = tuple(v * scale for v in ob.scale)
        bpy.context.view_layer.update()
        lo, hi = world_bounds(objs)
        move(objs, x - (lo.x + hi.x) * 0.5, -(lo.y + hi.y) * 0.5, -lo.z)
    bpy.context.view_layer.update()

    cam = add_camera()
    cam.data.type = "ORTHO"
    cam.data.ortho_scale = 3.3
    aim(cam, (0.0, 0.0, 0.36), 4.0, 0.0, 20.0)
    bpy.context.scene.camera = cam
    png = os.path.join(kit, "preview", "carrot-closeup.png")
    render_to(png)
    return png


# ---------------------------------------------------------------- carrot plot

def plot_carrot(kit, report):
    """A 3x3 m plot with nine mature carrots and no other crop."""
    clear()
    setup_render(2000, 1400)
    add_lights()
    add_ground(40.0)

    palette = report["materials"]
    by_name = {a["name"]: a for a in report["assets"]}
    cache = {}
    rng = random.Random(90210)

    plot_path = os.path.join(kit, by_name["Farm_plot"]["file"])
    plot_objs = import_fbx(plot_path)
    apply_palette(plot_objs, by_name["Farm_plot"], palette, cache)
    lo, hi = world_bounds(plot_objs)
    move(plot_objs, -(lo.x + hi.x) * 0.5, -(lo.y + hi.y) * 0.5, -lo.z)

    name = "Crop_carrot_Mature"
    objs = import_fbx(os.path.join(kit, by_name[name]["file"]))
    if not objs:
        print("NO MESH " + name)
        return None
    apply_palette(objs, by_name[name], palette, cache)
    src = objs[0]
    positions = [(ix * 0.78, iy * 0.78)
                 for iy in (-1, 0, 1) for ix in (-1, 0, 1)]
    for i, (x, y) in enumerate(positions):
        if i == 0:
            dup = src
        else:
            dup = src.copy()
            dup.data = src.data
            bpy.context.collection.objects.link(dup)
        dup.location = (x, y, 0.055)
        dup.rotation_euler[2] = rng.uniform(0.0, math.tau)
        s = rng.uniform(0.92, 1.06)
        dup.scale = (s, s, s)

    cam = add_camera()
    cam.data.type = "PERSP"
    cam.data.lens = 38.0
    aim(cam, (0.0, 0.0, 0.80), 8.6, 38.0, 30.0)
    bpy.context.scene.camera = cam
    png = os.path.join(kit, "preview", "plot-carrot.png")
    render_to(png)
    return png


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    kit_arg = None
    for flag in ("--out", "--kit"):
        if flag in argv:
            kit_arg = argv[argv.index(flag) + 1]
            break
    kit = os.path.abspath(
        kit_arg if kit_arg
        else os.path.join("artifacts", "farming-cooking", "kit"))
    report_path = os.path.join(kit, "kit-report.json")
    with open(report_path) as fh:
        report = json.load(fh)
    os.makedirs(os.path.join(kit, "preview"), exist_ok=True)

    sheet = contact_sheet(kit, report)
    plot = plot_mature(kit, report)
    closeup = carrot_closeup(kit, report)
    carrot_plot = plot_carrot(kit, report)
    print("PREVIEW_CONTACT=" + sheet)
    print("PREVIEW_PLOT=" + plot)
    print("PREVIEW_CARROT_CLOSEUP=" + closeup)
    if carrot_plot:
        print("PREVIEW_PLOT_CARROT=" + carrot_plot)
    print("PREVIEW_DONE")


main()
