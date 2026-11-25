"""Preview sheets for cliff_kit.py: one labelled tile per piece (LOD0) plus the assembled mesa.

Called by `cliff_kit.py -- --preview`; not run on its own. `cliff-kit-sheet.png` holds all 22 cliff
tiles (6 columns) over two views of the mesa; `rock-kit-sheet.png` holds the foreshore/rocks tiles
(no assembly) and only exists when one of those families was built.
"""

import math
import os

import bpy
import numpy as np
from mathutils import Vector

TILE = (346, 260)
COLS = 6
ASSEMBLY = (1038, 585)
PLAN = ((0, 0), (5, 0), (5, 3), (3, 3), (3, 5), (0, 5))  # grid units of W, counter-clockwise: rock on the left
W = 8.0
LID_INSET = 3.5
LID_Z = 23.7
VIEW = {"straight": (-0.45, -1, 0.4), "overhang": (-0.5, -1, 0.3), "corner_out": (0.9, -1, 0.5),
        "corner_in": (-0.9, -1, 0.5), "cap": (-0.3, -1, 1.3), "talus": (-0.5, -1, 0.7),
        "cap_corner_out": (0.9, -1, 1.1), "cap_corner_in": (-0.9, -1, 1.1),
        "talus_corner_out": (0.9, -1, 0.7), "talus_corner_in": (-0.9, -1, 0.7),
        "cliff_end": (-0.5, -1, 0.45)}
DEFAULT_VIEW = (-0.5, -1, 0.45)


def _material(name, rgb):
    mat = bpy.data.materials.new(name)
    try:
        mat.use_nodes = True
    except AttributeError:
        pass
    mat.node_tree.nodes.get("Principled BSDF").inputs["Base Color"].default_value = (*rgb, 1.0)
    return mat


def _setup():
    sc = bpy.context.scene
    sc.render.engine = "CYCLES"
    sc.cycles.device = "CPU"
    sc.cycles.samples = 16
    sc.cycles.use_denoising = True
    sc.render.image_settings.file_format = "PNG"
    sc.world = sc.world or bpy.data.worlds.new("preview_world")
    try:
        sc.world.use_nodes = True
    except AttributeError:
        pass
    bg = sc.world.node_tree.nodes.get("Background")
    bg.inputs[0].default_value = (0.62, 0.70, 0.80, 1.0)
    bg.inputs[1].default_value = 0.6
    sun = bpy.data.objects.new("preview_sun", bpy.data.lights.new("preview_sun", type="SUN"))
    sun.data.energy = 3.5
    sun.rotation_euler = (math.radians(50), 0.0, math.radians(-30))
    sc.collection.objects.link(sun)
    cam = bpy.data.objects.new("preview_cam", bpy.data.cameras.new("preview_cam"))
    cam.data.clip_end = 5000.0
    sc.collection.objects.link(cam)
    sc.camera = cam
    label = bpy.data.objects.new("preview_label", bpy.data.curves.new("preview_label", type="FONT"))
    label.data.align_y = "TOP"
    label.data.materials.append(_material("preview_ink", (0.01, 0.01, 0.01)))
    label.parent = cam
    sc.collection.objects.link(label)
    return sc, cam, label


def _frame(cam, objs, view, aspect):
    pts = [o.matrix_world @ Vector(c) for o in objs for c in o.bound_box]
    centre = sum(pts, Vector()) / len(pts)
    d = Vector(view).normalized()
    rot = (-d).to_track_quat("-Z", "Y")
    right, up = rot @ Vector((1, 0, 0)), rot @ Vector((0, 1, 0))
    xs = [(p - centre).dot(right) for p in pts]
    ys = [(p - centre).dot(up) for p in pts]
    centre += right * (max(xs) + min(xs)) * 0.5 + up * (max(ys) + min(ys)) * 0.5
    cam.data.type = "ORTHO"
    cam.data.ortho_scale = max(max(xs) - min(xs), (max(ys) - min(ys)) * 1.3 * aspect) * 1.1  # 1.3: room for the label
    cam.location = centre + d * 1000.0
    cam.rotation_euler = rot.to_euler()


def _render(sc, path, size):
    sc.render.resolution_x, sc.render.resolution_y = size
    sc.render.filepath = path
    bpy.ops.render.render(write_still=True)


def _tiles(sc, cam, label, built, families, out_dir):
    meshes = [o for o in sc.objects if o.type == "MESH"]
    aspect = TILE[0] / TILE[1]
    paths = []
    for name, role, family, obj, tris in built:
        if family not in families:
            continue
        for o in meshes:
            o.hide_render = o is not obj
        _frame(cam, [obj], VIEW.get(role, DEFAULT_VIEW), aspect)
        s = cam.data.ortho_scale
        label.data.body = "%s\nLOD0 %d / LOD1 %d / LOD2 %d / col %d" % (
            name[3:] if name.startswith("SM_") else name, tris["LOD0"], tris["LOD1"], tris["LOD2"], tris["Collider"])
        label.data.size = s * 0.045
        label.location = (-s * 0.48, s / aspect * 0.48, -1.0)
        path = os.path.join(out_dir, "tile_%s.png" % name)
        _render(sc, path, TILE)
        paths.append(path)
    return paths


def _inset(poly, distance):
    """Inward offset of a counter-clockwise polygon by `distance` (line-intersection corners)."""
    lines = []
    n = len(poly)
    for k in range(n):
        a, b = Vector(poly[k]), Vector(poly[(k + 1) % n])
        h = (b - a).normalized()
        lines.append((a + Vector((-h.y, h.x)) * distance, h))
    out = []
    for k in range(n):
        p1, h1 = lines[k - 1]
        p2, h2 = lines[k]
        den = h1.x * h2.y - h1.y * h2.x
        t = ((p2.x - p1.x) * h2.y - (p2.y - p1.y) * h2.x) / den
        out.append(p1 + h1 * t)
    return out


def _assembly(sc, built):
    lookup = {name: obj for name, _role, family, obj, _tris in built if family == "cliff"}
    coll = bpy.data.collections.new("preview_assembly")
    sc.collection.children.link(coll)

    def place(name, xy, z, heading):
        o = lookup[name].copy()
        o.parent = None
        o.hide_render = False
        o.location = (xy.x, xy.y, z)
        o.rotation_euler = (0.0, 0.0, math.atan2(heading.y, heading.x))
        coll.objects.link(o)

    pts = [Vector(p) * W for p in PLAN]
    n = len(pts)
    edges = []
    for k in range(n):
        a, b = pts[k], pts[(k + 1) % n]
        edges.append(((b - a).normalized(), round((b - a).length / W) - 2))
    for k in range(n):
        h_in, h_out = edges[k - 1][0], edges[k][0]
        kind = "CornerOut" if h_in.x * h_out.y - h_in.y * h_out.x > 0 else "CornerIn"
        place("SM_Cliff_%s_16" % kind, pts[k], 0.0, h_in)
        place("SM_Cliff_%s_08" % kind, pts[k], 16.0, h_in)
        place("SM_Cliff_Cap%s_08" % kind, pts[k], 24.0, h_in)
        place("SM_Cliff_Talus%s_08" % kind, pts[k], 0.0, h_in)
    for k in range(n):
        a, (h, slots) = pts[k], edges[k]
        for i in range(slots):
            centre = a + h * W * (1.5 + i)
            variant = "" if (k + i) % 2 == 0 else "B"
            place("SM_Cliff_Straight%s_08" % variant, centre, 16.0, h)
            place("SM_Cliff_Cap_08", centre, 24.0, h)
            if k == 0:
                continue  # overhang edge: overhang below, no talus under it
            place("SM_Cliff_Straight%s_16" % variant, centre, 0.0, h)
            place("SM_Cliff_Talus_08", centre, 0.0, h)
        if k == 0:
            place("SM_Cliff_Overhang_16", a + h * W * 2.0, 0.0, h)
            for i in range(2, slots):
                place("SM_Cliff_Straight_16" if (k + i) % 2 == 0 else "SM_Cliff_StraightB_16",
                      a + h * W * (1.5 + i), 0.0, h)
    terrain = _material("preview_terrain", (0.22, 0.26, 0.14))
    lid = _inset(PLAN, LID_INSET / W)  # PLAN is in W units
    shapes = ((0.0, [(-200, -200), (240, -200), (240, 240), (-200, 240)]),
              (LID_Z, [(x * W, y * W) for x, y in lid]))
    for z, verts in shapes:
        me = bpy.data.meshes.new("preview_ground")
        me.from_pydata([(x, y, z) for x, y in verts], [], [list(range(len(verts)))])
        me.materials.append(terrain)
        ground = bpy.data.objects.new("preview_ground", me)
        coll.objects.link(ground)
    return coll


def _perspective(cam, target, offset):
    cam.data.type = "PERSP"
    cam.data.lens = 30.0
    cam.location = target + offset
    cam.rotation_euler = (-offset).to_track_quat("-Z", "Y").to_euler()


def _composite(tiles, views, path):
    def load(p):
        img = bpy.data.images.load(p)
        w, h = img.size
        a = np.empty(w * h * 4, np.float32)
        img.pixels.foreach_get(a)
        return a.reshape(h, w, 4)

    tw, th = TILE
    loaded = [load(p) for p in tiles]
    rows = (len(tiles) + COLS - 1) // COLS
    width = tw * COLS
    height = th * rows + (ASSEMBLY[1] if views else 0)
    sheet = np.empty((height, width, 4), np.float32)
    sheet[:] = loaded[0][0, 0] if loaded else 1.0  # blank cells match the render backdrop

    def paste(a, x, y_top):  # image rows run bottom-up
        sheet[height - y_top - a.shape[0]:height - y_top, x:x + a.shape[1]] = a

    for i, a in enumerate(loaded):
        paste(a, (i % COLS) * tw, (i // COLS) * th)
    for i, p in enumerate(views):
        paste(load(p), i * ASSEMBLY[0], rows * th)
    out = bpy.data.images.new("preview_sheet", width, height)
    out.pixels.foreach_set(sheet.ravel())
    out.filepath_raw = path
    out.file_format = "PNG"
    out.save()


def render(built, out_dir):
    os.makedirs(out_dir, exist_ok=True)
    sc, cam, label = _setup()
    cliff = [b for b in built if b[2] == "cliff"]
    rock = [b for b in built if b[2] in ("foreshore", "rocks")]
    cliff_tiles = _tiles(sc, cam, label, cliff, ("cliff",), out_dir) if cliff else []
    rock_tiles = _tiles(sc, cam, label, rock, ("foreshore", "rocks"), out_dir) if rock else []
    label.hide_render = True
    for o in sc.objects:
        if o.type == "MESH":
            o.hide_render = True
    if cliff:
        _assembly(sc, built)
        target = Vector((20.0, 20.0, 9.0))
        views = []
        for i, offset in enumerate((Vector((-58.0, -74.0, 40.0)), Vector((66.0, 60.0, 38.0)))):
            _perspective(cam, target, offset)
            views.append(os.path.join(out_dir, "assembly_%d.png" % i))
            _render(sc, views[-1], ASSEMBLY)
        sheet = os.path.join(out_dir, "cliff-kit-sheet.png")
        _composite(cliff_tiles, views, sheet)
        print("PREVIEW_SHEET=" + sheet)
    if rock:
        sheet = os.path.join(out_dir, "rock-kit-sheet.png")
        _composite(rock_tiles, [], sheet)
        print("PREVIEW_SHEET=" + sheet)
