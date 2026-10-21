"""Build the retopo SOURCE .blend for a weapon: import its FBX and wire the REAL texture files.

WHY THIS STEP EXISTS.

The weapon FBX files in this project reference their textures by bare filename - `Image_0.jpg`,
`Image_3.jpg`, `normal.png` - and those files are not beside the FBX. Blender therefore imports every one
of them **unloaded**: the image datablock exists, is wired into the material, and has **no pixel data at
all**. Measured on `Fire_Axe.fbx`: three image nodes, all reporting `size 0x0`.

That matters because stage 2 bakes *from these materials*. A bake from an unloaded image produces a black
map, and the failure is silent - the bake reports `BAKED basecolor -> ...` and writes a correctly sized
PNG of solid black. The retopo'd asset then ships black with a green log.

Worse, the bare filenames COLLIDE across the project. `Image_3.jpg` also exists under
`Assets/01_Game/04_Zombies/Assets/Civilian Zombie/`, so the Fire_Axe material's `_EmissionMap` in Unity
resolves to a **zombie's** texture while the axe's own `Material/Emission_Map.jpg` is referenced by
nothing at all. This script wires the weapon's own files, by explicit path, so the bake cannot pick up
another asset's texture by accident.

WHAT IT WIRES. Only the channels the bake actually transfers, and only when the source file exists:

    Base Color      <- <texdir>/Base_Map.jpg        (sRGB)
    Normal          <- <texdir>/normal.png          (Non-Color, through a Normal Map node)
    Emission Color  <- <texdir>/Emission_Map.jpg    (sRGB)

Roughness is deliberately NOT wired. The obvious candidate, `Metallic_Map.png`, is a greyscale metallic
map whose alpha channel is uniformly 1.0 and whose file has no alpha channel at all - in URP the alpha is
the smoothness, so it carries no roughness information whatsoever. Wiring it would bake roughness 0
everywhere, which is worse than leaving the rebuilt material's 0.85 default. `qr_bake_textures.py` skips
any socket that is not linked, so leaving it unwired is a supported path rather than an omission.

METALLIC IS NOT BAKED BY THIS PIPELINE. Blender has no metallic bake type, and `qr_bake_textures.py`
hardcodes `Metallic = 0.0` on the material it rebuilds. A metal asset therefore comes out dielectric,
and for a weapon that is the single most visible property. `Metallic_Map.png`'s red channel (measured
mean 0.485, range 0.235-0.753) is exactly the data that is being dropped - kept here in the source
material as a constant so the loss is visible rather than forgotten.

Usage:
    blender --background --factory-startup --python prepare-weapon-source.py -- \\
        --fbx <model.fbx> --texdir <Material folder> --output <out.blend> [--object Axe]
"""
import os
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []


def opt(name, default=None):
    if name in args:
        return args[args.index(name) + 1]
    return default


FBX = opt("--fbx")
TEXDIR = opt("--texdir")
OUTPUT = opt("--output")
OBJ_NAME = opt("--object")

if not FBX or not TEXDIR or not OUTPUT:
    raise SystemExit("usage: ... -- --fbx <model.fbx> --texdir <dir> --output <out.blend> [--object NAME]")

# Candidate filenames per channel, in preference order. The weapon folders are not consistent between
# assets, so this accepts either the friendly names or the modeller's original exports.
CANDIDATES = {
    "basecolor": ["Base_Map.jpg", "Base_Map.png", "BaseColor.png", "BaseColor.jpg", "albedo.png"],
    "normal": ["normal.png", "Normal.png", "NormalMap.png", "normal.jpg"],
    "emission": ["Emission_Map.jpg", "Emission_Map.png", "Emission.png", "emissive.png"],
}


def find_tex(channel):
    for name in CANDIDATES[channel]:
        path = os.path.join(TEXDIR, name)
        if os.path.isfile(path):
            return path
    return None


def image_stats(path):
    """Load and report the pixel statistics that prove the file really has data."""
    img = bpy.data.images.load(path, check_existing=False)
    w, h = img.size
    if w == 0 or h == 0:
        return img, None
    px = list(img.pixels[0:4096])
    lum = px[0::4]
    p50 = sorted(lum)[len(lum) // 2]
    black = sum(1 for v in lum if v < 0.02) / max(1, len(lum))
    return img, (w, h, p50, black)


bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=FBX, automatic_bone_orientation=False)

meshes = [o for o in bpy.data.objects if o.type == "MESH"]
if OBJ_NAME:
    target = bpy.data.objects.get(OBJ_NAME)
else:
    target = max(meshes, key=lambda o: len(o.data.polygons)) if meshes else None

if target is None:
    raise SystemExit("no mesh object matched %r; found %s" % (OBJ_NAME, [o.name for o in meshes]))

print("PREP fbx=%s" % FBX)
print("PREP texdir=%s" % TEXDIR)
print("PREP object=%r verts=%d polys=%d" % (target.name, len(target.data.vertices), len(target.data.polygons)))
print("PREP imported images (all expected to be UNLOADED):")
for img in bpy.data.images:
    print("PREP     %-24s size=%dx%d fp=%r" % (img.name, img.size[0], img.size[1], img.filepath))

# ---- Build the material from explicit paths, replacing whatever the FBX brought in.
mat = bpy.data.materials.new("Axe_source")
mat.use_nodes = True
nt = mat.node_tree
nodes, links = nt.nodes, nt.links
bsdf = next(n for n in nodes if n.type == "BSDF_PRINCIPLED")

wired = {}
for channel in ("basecolor", "normal", "emission"):
    path = find_tex(channel)
    if path is None:
        print("PREP MISSING %s - tried %s" % (channel, CANDIDATES[channel]))
        continue

    img, stats = image_stats(path)
    if stats is None:
        print("PREP UNUSABLE %s at %s (0x0)" % (channel, path))
        continue
    w, h, p50, black = stats
    print("PREP %s <- %s  %dx%d  p50=%.4f black=%.3f"
          % (channel, os.path.basename(path), w, h, p50, black))
    if black > 0.98:
        print("PREP WARNING %s is >98%% black - the bake will produce an empty %s map" % (channel, channel))

    tex = nodes.new("ShaderNodeTexImage")
    tex.image = img
    tex.location = (-800, 400 - 300 * len(wired))
    tex.image.colorspace_settings.name = "Non-Color" if channel == "normal" else "sRGB"

    if channel == "normal":
        nm = nodes.new("ShaderNodeNormalMap")
        nm.location = (-450, 100)
        links.new(tex.outputs["Color"], nm.inputs["Color"])
        links.new(nm.outputs["Normal"], bsdf.inputs["Normal"])
    elif channel == "emission":
        links.new(tex.outputs["Color"], bsdf.inputs["Emission Color"])
        bsdf.inputs["Emission Strength"].default_value = 1.0
    else:
        links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])

    wired[channel] = path

# Metallic is not bakeable here; set it from the map's red channel so the material is at least honest
# about the asset being metal, rather than silently reading as plastic.
metal_path = os.path.join(TEXDIR, "Metallic_Map.png")
if os.path.isfile(metal_path):
    mimg, mstats = image_stats(metal_path)
    if mstats:
        px = list(mimg.pixels[0:4096])
        mean_metal = sum(px[0::4]) / max(1, len(px[0::4]))
        bsdf.inputs["Metallic"].default_value = round(mean_metal, 3)
        print("PREP metallic (constant, NOT baked) = %.3f from %s"
              % (mean_metal, os.path.basename(metal_path)))

target.data.materials.clear()
target.data.materials.append(mat)

for img in bpy.data.images:
    if img.size[0] and not img.packed_file:
        try:
            img.pack()
        except Exception as exc:  # noqa: BLE001
            print("PREP pack failed %r: %s" % (img.name, exc))

os.makedirs(os.path.dirname(os.path.abspath(OUTPUT)), exist_ok=True)
bpy.ops.wm.save_as_mainfile(filepath=OUTPUT)
print("PREP wired=%s" % list(wired))
print("PREP SAVED %s" % OUTPUT)
print("DONE_PREP")
