"""Contact sheet: render each ORIGINAL / RETOPO pair from the merged master, then tile into one PNG.

Renders every pair on its own, one pair per image, and stitches them with Blender's own image API so
there is no external dependency. This replaced a single-scene grid layout that kept mis-framing because
`matrix_world` does not reflect a newly-assigned `location` until the dependency graph is updated -
per-object renders have no such coupling.

Read-only: opens the master, moves nothing that is saved.

Run:
  blender --background <master.blend> --python <this> -- --out DIR --pair Name [--pair Other] ...
"""

import argparse
import math
import os
import sys

import bpy
import mathutils

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser(prog="render_weapon_pairs")
p.add_argument("--out", required=True)
p.add_argument("--pair", action="append", default=[])
p.add_argument("--res", type=int, default=1100)
opts = p.parse_args(args)
os.makedirs(opts.out, exist_ok=True)

TILE_W = opts.res
# A tile must be tall enough for the TALLEST subject. These weapons are long and low (a shotgun is
# 1.91 x 0.31) but a pistol is nearly as tall as it is long (1.91 x 1.24), and at a 0.42 ratio the pistol
# overflowed its tile and was cropped. 0.55 fits the pistol with margin and still reads as a wide strip.
TILE_H = int(opts.res * 0.55)

scene = bpy.context.scene
scene.render.engine = "BLENDER_EEVEE"
scene.render.resolution_x = TILE_W
scene.render.resolution_y = TILE_H
scene.render.film_transparent = False
scene.render.image_settings.file_format = "PNG"

scene.world = bpy.data.worlds.new("w")
scene.world.use_nodes = True
scene.world.node_tree.nodes["Background"].inputs[0].default_value = (0.16, 0.17, 0.19, 1.0)

for i, (rot, energy) in enumerate((((math.radians(55), 0, math.radians(35)), 4.0),
                                   ((math.radians(70), 0, math.radians(-120)), 2.2),
                                   ((math.radians(115), 0, math.radians(190)), 2.5))):
    ld = bpy.data.lights.new("l%d" % i, type="SUN")
    ld.energy = energy
    lo = bpy.data.objects.new("l%d" % i, ld)
    lo.rotation_euler = rot
    scene.collection.objects.link(lo)

cam_data = bpy.data.cameras.new("cam")
cam_data.type = "ORTHO"
cam = bpy.data.objects.new("cam", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam

ALL_MESHES = [o for o in bpy.data.objects if o.type == "MESH"]


def frame(objs, tag):
    """Hide everything except `objs`, frame them, render to <tag>.png."""
    keep = set(o.name for o in objs)
    for o in ALL_MESHES:
        o.hide_render = o.name not in keep
    bpy.context.view_layer.update()

    mn = mathutils.Vector((1e9, 1e9, 1e9))
    mx = mathutils.Vector((-1e9, -1e9, -1e9))
    for o in objs:
        for corner in o.bound_box:
            w = o.matrix_world @ mathutils.Vector(corner)
            for k in range(3):
                mn[k] = min(mn[k], w[k])
                mx[k] = max(mx[k], w[k])
    centre = (mn + mx) * 0.5
    span = max(mx.x - mn.x, mx.z - mn.z)
    if span <= 0:
        span = 1.0

    # Ortho width must cover the widest axis AND respect the tile's aspect ratio.
    aspect = TILE_W / TILE_H
    ortho = max(span * 1.12, (span * 1.12) / aspect)
    cam_data.ortho_scale = ortho
    cam.location = (centre.x, centre.y - span * 3.0, centre.z)
    cam.rotation_euler = (math.radians(90), 0, 0)
    bpy.context.view_layer.update()

    path = os.path.join(opts.out, "%s.png" % tag)
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    print("TILE %-14s objs=%-2d span=%.3f ortho=%.3f -> %s"
          % (tag, len(objs), span, ortho, os.path.basename(path)), flush=True)
    return path


tiles = []
for spec in opts.pair:
    name = spec.strip()
    orig = bpy.data.objects.get(name)
    reto = bpy.data.objects.get(name + "_Retopo")
    if orig is None or reto is None:
        print("SKIP %s: original=%s retopo=%s" % (name, bool(orig), bool(reto)), flush=True)
        continue
    tiles.append((name, frame([orig], "%s-original" % name), frame([reto], "%s-retopo" % name)))

# ---- tile them into one sheet -------------------------------------------------------------------
if not tiles:
    raise SystemExit("no pairs rendered")

# 4 pairs across, each pair being a row of (original, retopo) - reads as "before | after" per weapon.
PAIRS_PER_ROW = 4
TILES_PER_ROW = PAIRS_PER_ROW * 2
rows = (len(tiles) + PAIRS_PER_ROW - 1) // PAIRS_PER_ROW
# Drop any stale datablock of the same name FIRST, and take the datablock back from the factory rather
# than trusting the name. MEASURED: bpy.data.images.new() silently renames to "sheet.001" when "sheet"
# already exists, so the variable `sheet` kept pointing at the OLD empty image while the pixels were
# written into a second datablock - and the file saved was the old one, 1 row tall and half black.
for stale in [i for i in bpy.data.images if i.name == "sheet" or i.name.startswith("sheet.")]:
    bpy.data.images.remove(stale)
bpy.data.images.new("sheet", width=TILE_W * TILES_PER_ROW, height=TILE_H * rows, alpha=False)
sheet = bpy.data.images["sheet"]  # look it up by name so the reference cannot drift
assert sheet.size[0] == TILE_W * TILES_PER_ROW and sheet.size[1] == TILE_H * rows, \
    "sheet is %s, expected %s" % (tuple(sheet.size), (TILE_W * TILES_PER_ROW, TILE_H * rows))

import numpy as np  # Blender ships numpy; far cheaper than per-pixel Python here.

layout = []
for i, (name, orig_png, reto_png) in enumerate(tiles):
    r, c = divmod(i, PAIRS_PER_ROW)
    layout.append((orig_png, r, c * 2))
    layout.append((reto_png, r, c * 2 + 1))

sheet_px = np.zeros((TILE_H * rows, TILE_W * TILES_PER_ROW, 4), dtype=np.float32)
# Each entry is (tile_path, row, col). `rows` is the number of GRID rows, not the tile count.
for path, row, col in layout:
    img = bpy.data.images.load(path, check_existing=False)
    px = np.array(img.pixels[:], dtype=np.float32).reshape(TILE_H, TILE_W, 4)
    # Images load bottom-up, so fill from the bottom of the sheet upward for row 0 at the top.
    top = TILE_H * (rows - 1 - row)
    left = TILE_W * col
    sheet_px[top:top + TILE_H, left:left + TILE_W, :] = px
    bpy.data.images.remove(img)

sheet.pixels = sheet_px.reshape(-1).tolist()
sheet.filepath_raw = os.path.join(opts.out, "weapon-pairs-sheet.png")
sheet.file_format = "PNG"
sheet.save()
print("SHEET %s  (%dx%d)" % (sheet.filepath_raw, TILE_W * TILES_PER_ROW, TILE_H * rows))
print("DONE_PAIRS")
