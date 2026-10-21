"""Render a rigged character with each albedo variant applied, for review.

Reads the .blend's own material, swaps only the base-colour image, and renders head-and-torso so hair and
clothing are both legible. Writes a labelled contact sheet plus the individual tiles.

Run:
  blender --background <rigged.blend> --python <this> -- --out DIR --texture name=path [...]
"""

import argparse
import math
import os
import sys

import bpy
import numpy as np

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser(prog="render_variants")
p.add_argument("--out", required=True)
p.add_argument("--texture", action="append", default=[], help="Label=path.png")
p.add_argument("--object", default="")
p.add_argument("--res", type=int, default=420)
opts = p.parse_args(args)

os.makedirs(opts.out, exist_ok=True)
TW, TH = opts.res, int(opts.res * 1.32)

obj = bpy.data.objects.get(opts.object) if opts.object else None
if obj is None:
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    if not meshes:
        raise SystemExit("no mesh in file")
    obj = meshes[0]
print(f"[rvar] mesh {obj.name!r} verts={len(obj.data.vertices)}")

# Locate the base-colour image node on the mesh's first material.
mat = None
for slot in obj.material_slots:
    if slot.material and slot.material.use_nodes:
        mat = slot.material
        break
if mat is None:
    raise SystemExit("mesh has no node material to swap a texture on")

def norm_socket(socket):
    """Lowercase and strip spaces/underscores from a socket's identifier or name."""
    return ((socket.identifier or "") + "|" + (socket.name or "")).lower() \
        .replace(" ", "").replace("_", "")


def link_targets_base_colour(link):
    """True when this link feeds a Base Color input.

    MEASURED on this asset: the Principled BSDF's base-colour socket has `identifier == 'Base Color'`,
    WITH A SPACE. Comparing against "basecolor" therefore never matched, the search fell through to a size
    heuristic, and it swapped the NORMAL map - which still rendered something plausible. Spaces and
    underscores are normalised away on both the identifier and the name so the match does not depend on
    how a given shader spells it.
    """
    if link.to_socket is None:
        return False
    norm = norm_socket(link.to_socket)
    return "basecolor" in norm


base_node = None
# GROUND TRUTH, printed before any matching is attempted. Two successive "find the base colour node"
# attempts failed silently and swapped the normal map instead, so the sockets are now reported rather
# than assumed - a matcher that returns False on a link that demonstrably exists is invisible otherwise.
print(f"[rvar] material {mat.name!r} has {len(mat.node_tree.nodes)} nodes, "
      f"{len(mat.node_tree.links)} links")
for n in mat.node_tree.nodes:
    if n.type != "TEX_IMAGE":
        continue
    print(f"[rvar]   image node {n.name!r} image="
          f"{n.image.name if n.image else None}")
    for out in n.outputs:
        for l in out.links:
            print(f"[rvar]     {out.identifier!r} -> node={l.to_node.name!r} "
                  f"socket_name={l.to_socket.name!r} socket_id={l.to_socket.identifier!r} "
                  f"norm={norm_socket(l.to_socket)!r}")

# SEARCH THE LINKS, NOT THE NODES. Iterating nodes and testing "does this node own a base-colour link"
# returned nothing even though the ground-truth dump above prints that exact link with a normalised
# socket of 'basecolor|basecolor'. Walking the links instead asks the question the other way round - for
# each link, is it a base-colour link, and if so which node feeds it - which has no way to miss a link
# that exists. The zero-size image guard matters too: the roughness map here is a datablock with size
# (0,0), so `image is None` does not exclude it.
base_node = None
for l in mat.node_tree.links:
    if not link_targets_base_colour(l):
        continue
    src = l.from_node
    if src is not None and src.type == "TEX_IMAGE":
        base_node = src
        break

if base_node is None:
    # Fall back to the largest image in the material: the albedo atlas is far bigger than a
    # roughness or normal map on these assets (measured 2048x2048 against 1024x1024).
    cands = [n for n in mat.node_tree.nodes if n.type == "TEX_IMAGE" and n.image is not None]
    print(f"[rvar] no Base Color link found; {len(cands)} image node(s): "
          f"{[(n.image.name, tuple(n.image.size)) for n in cands]}")
    sized = [n for n in cands if n.image.size[0] > 0]
    if not sized:
        raise SystemExit("material has no usable image texture node")
    base_node = max(sized, key=lambda n: n.image.size[0] * n.image.size[1])
    print(f"[rvar] falling back to the largest image: {base_node.image.name} "
          f"({base_node.image.size[0]}x{base_node.image.size[1]})")

# Other image channels (normal, roughness, metallic) must keep pointing at the originals.
orig_base = base_node.image
print(f"[rvar] base-colour node image = {orig_base.name} "
      f"({orig_base.size[0]}x{orig_base.size[1]})")

scene = bpy.context.scene
scene.render.engine = "BLENDER_EEVEE"
scene.render.resolution_x = TW
scene.render.resolution_y = TH
scene.render.film_transparent = False
scene.view_settings.view_transform = "Standard"

scene.world = bpy.data.worlds.new("w")
scene.world.use_nodes = True
scene.world.node_tree.nodes["Background"].inputs[0].default_value = (0.16, 0.17, 0.19, 1.0)
scene.world.node_tree.nodes["Background"].inputs[1].default_value = 1.0

for i, (rot, energy) in enumerate((((math.radians(52), 0, math.radians(30)), 3.2),
                                   ((math.radians(72), 0, math.radians(-120)), 1.6),
                                   ((math.radians(115), 0, math.radians(190)), 1.8))):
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

# Frame the head and shoulders: the regions that change are hair and clothing.
bb = [obj.matrix_world @ __import__("mathutils").Vector(c) for c in obj.bound_box]
zmin = min(v.z for v in bb)
zmax = max(v.z for v in bb)
cx = sum(v.x for v in bb) / 8.0
cz = zmin + (zmax - zmin) * 0.82
span = (zmax - zmin) * 0.34

cam_data.ortho_scale = span * 2.0
cam.location = (cx, -2.0, cz)
cam.rotation_euler = (math.radians(90), 0, 0)

tiles = []
for spec in opts.texture:
    label, _, path = spec.partition("=")
    if not os.path.exists(path):
        print(f"[rvar] SKIP missing texture {path}")
        continue
    img = bpy.data.images.load(path, check_existing=False)
    base_node.image = img
    bpy.context.view_layer.update()

    out = os.path.join(opts.out, "%s.png" % label)
    scene.render.filepath = out
    bpy.ops.render.render(write_still=True)
    tiles.append((label, out))
    print(f"[rvar] rendered {label} -> {os.path.basename(out)}", flush=True)
    bpy.data.images.remove(img)

if not tiles:
    raise SystemExit("nothing rendered")

# ---- contact sheet -------------------------------------------------------------------------
COLS = 4
rows = (len(tiles) + COLS - 1) // COLS
for stale in [i for i in bpy.data.images if i.name == "sheet" or i.name.startswith("sheet.")]:
    bpy.data.images.remove(stale)
bpy.data.images.new("sheet", width=TW * COLS, height=TH * rows, alpha=False)
sheet = bpy.data.images["sheet"]

sheet_px = np.zeros((TH * rows, TW * COLS, 4), dtype=np.float32)
for i, (label, path) in enumerate(tiles):
    r, c = divmod(i, COLS)
    img = bpy.data.images.load(path, check_existing=False)
    px = np.array(img.pixels[:], dtype=np.float32).reshape(TH, TW, 4)
    top = TH * (rows - 1 - r)
    sheet_px[top:top + TH, c * TW:(c + 1) * TW, :] = px
    bpy.data.images.remove(img)

sheet.pixels = sheet_px.reshape(-1).tolist()
sheet.filepath_raw = os.path.join(opts.out, "variant-sheet.png")
sheet.file_format = "PNG"
sheet.save()
print(f"[rvar] SHEET {sheet.filepath_raw} ({TW*COLS}x{TH*rows})")
print("[rvar] order: " + ", ".join(t[0] for t in tiles))
print("DONE_RENDER_VARIANTS")
