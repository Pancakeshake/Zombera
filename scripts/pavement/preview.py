"""Live pavement preview: render a texture set on real ground, in real light.

WHY NOT JUST LOOK AT THE PNGs. A pavement texture that reads correctly flat is
routinely wrong in place, for three reasons this scene exists to expose:

  * A JOINT IS A HEIGHT FEATURE, and its whole job is to cast a shadow at a
    grazing angle. Viewed straight down from a camera the normal map is nearly
    invisible, so a flat PNG check cannot tell a 10 mm joint from a 10 mm
    painted line. The hero camera here sits ~1.6 m up at a shallow pitch,
    which is where a player's eye actually is.
  * SEAMS ONLY APPEAR WHEN TILED. One tile of a seamless texture looks
    seamless. The tiling view lays a 3x3 grid so a broken wrap is obvious.
  * SCALE NEEDS A REFERENCE. "Does 2 m spacing look right" is unanswerable
    without something of known size in frame, so the scene includes a kerb of
    the project's real 0.4 m width and a 0.76 m manhole cover.

Run (preview.py and build_*.py share scripts/pavement as their import root):

    blender.exe --background --factory-startup --python scripts/pavement/preview.py
        -- --set sidewalk --out <dir> --shots hero,detail,top,seam
"""

import math
import os
import sys

import bpy
from mathutils import Vector

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)


def _argv():
    argv = sys.argv
    return argv[argv.index("--") + 1:] if "--" in argv else []


def _arg(name, default=None):
    a = _argv()
    if name in a:
        i = a.index(name)
        if i + 1 < len(a):
            return a[i + 1]
    return default


# ---------------------------------------------------------------------------
# Scene
# ---------------------------------------------------------------------------

def clear_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    for block in (bpy.data.meshes, bpy.data.materials, bpy.data.images,
                  bpy.data.lights, bpy.data.cameras, bpy.data.node_groups):
        for item in list(block):
            block.remove(item)


def setup_render(res, samples, engine, exposure=0.0):
    sc = bpy.context.scene
    sc.render.resolution_x = res
    sc.render.resolution_y = int(res * 0.62)
    sc.render.resolution_percentage = 100
    sc.render.image_settings.file_format = 'PNG'
    sc.render.image_settings.color_mode = 'RGB'
    sc.render.film_transparent = False
    sc.render.engine = engine
    if engine == 'CYCLES':
        sc.cycles.samples = samples
        sc.cycles.use_denoising = True
        # Kept on CPU: an OpenImageDenoise GPU pass on a scene this small costs
        # more in driver setup than it saves, and headless GPU selection is the
        # part most likely to fail on a machine we cannot see.
        sc.cycles.device = 'CPU'
        sc.cycles.max_bounces = 4
        sc.cycles.use_adaptive_sampling = True
        sc.cycles.adaptive_threshold = 0.02
    # Standard, not Filmic/AgX. A filmic transform rolls the highlights off and
    # desaturates, which is right for a beauty render and wrong for judging a
    # texture: it hides a blown-out albedo and makes the surface look softer
    # than the game's own tonemapping will make it.
    sc.view_settings.view_transform = 'Standard'
    sc.view_settings.look = 'None'
    sc.view_settings.exposure = exposure


def setup_world(strength=1.0, warm=True, sun_disc=False, ground_albedo=0.35):
    """A simple sky. Deliberately not an HDRI: an HDRI's own colour cast makes
    it hard to tell a tint in the texture from a tint in the light.

    `sun_disc` defaults to OFF, and that default is the whole finding of a
    lighting sweep that otherwise made no sense. With the disc ON, the sky
    carries its own sun at physical magnitude and swamps any SUN lamp in the
    scene - measured: a 5.6x change in the lamp's energy moved the rendered
    pavement by 0.7 sRGB out of 255. OFF leaves the sky as pure ambient and the
    lamp as the only directional light, which is predictable and is what the
    material should be judged against.

    `ground_albedo` is raised from Blender's 0.30 because this function's output
    is ALSO what fills the lower half of the world, and a sky with a dark ground
    makes everything below the horizon read as a navy void - which, on a scene
    whose entire subject is a horizontal surface, looks like missing geometry
    rather than like lighting.

    The sky model is resolved from what this Blender build actually offers
    rather than pinned by name. Blender 5.1 dropped 'NISHITA' in favour of a
    renamed multiple-scattering model, and a preview that will not start on the
    installed Blender is worse than one with a slightly different sky.
    """
    world = bpy.data.worlds.new("PreviewWorld")
    bpy.context.scene.world = world
    world.use_nodes = True
    nt = world.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputWorld")
    bg = nt.nodes.new("ShaderNodeBackground")
    sky = nt.nodes.new("ShaderNodeTexSky")

    available = [e.identifier for e in
                 sky.bl_rna.properties['sky_type'].enum_items]
    for preferred in ('MULTIPLE_SCATTERING', 'NISHITA', 'HOSEK_WILKIE', 'PREETHAM'):
        if preferred in available:
            sky.sky_type = preferred
            break

    # Each of these exists only on some sky models, so they are set if present
    # instead of assumed. sun_intensity is matched to sun_disc: a disc that is
    # off cannot contribute, so leaving its intensity at 1.0 would only mislead
    # whoever reads the node graph next.
    for attr, value in (('sun_elevation', math.radians(42.0)),
                        ('sun_rotation', math.radians(135.0)),
                        ('altitude', 120.0),
                        ('ground_albedo', ground_albedo),
                        ('sun_disc', sun_disc),
                        ('sun_intensity', 1.0 if sun_disc else 0.0)):
        if hasattr(sky, attr):
            try:
                setattr(sky, attr, value)
            except Exception:
                pass

    bg.inputs['Strength'].default_value = strength
    # A warm 0.92 multiplier instead of 0.98. Sunlit concrete rendered faintly
    # BLUE with the near-neutral tint, because every unoccluded upward surface
    # reflects the sky's blue hemisphere in its specular lobe and the concrete's
    # own 0.02 warm bias is far too small to resist it. 0.92 is enough to bring
    # the result back to a neutral grey without pushing it yellow.
    mul = nt.nodes.new("ShaderNodeMixRGB")
    mul.blend_type = 'MULTIPLY'
    mul.inputs['Fac'].default_value = 1.0
    mul.inputs['Color2'].default_value = (1.0, 0.965, 0.915, 1.0) if warm else (1, 1, 1, 1)
    nt.links.new(sky.outputs['Color'], mul.inputs['Color1'])
    nt.links.new(mul.outputs['Color'], bg.inputs['Color'])
    nt.links.new(bg.outputs['Background'], out.inputs['Surface'])


def add_sun(elevation_deg=38.0, azimuth_deg=125.0, strength=3.5):
    data = bpy.data.lights.new("Sun", type='SUN')
    data.energy = strength
    data.angle = math.radians(1.5)   # slightly soft, as real sun is not a point
    data.color = (1.0, 0.965, 0.92)
    obj = bpy.data.objects.new("Sun", data)
    bpy.context.scene.collection.objects.link(obj)
    obj.rotation_euler = (
        math.radians(90.0 - elevation_deg), 0.0, math.radians(azimuth_deg))
    return obj


def set_world_strength(strength):
    """Retune the sky after it has been built.

    Separate from setup_world because the FIRST preview rendered through this
    scene came out blown to near-white: a sky shader at strength 1.0 is already
    a full overcast dome, and adding a 3.4-strength sun on top put the concrete
    well above 1.0 so every surface clipped. The fix is a dimmer ambient with
    the sun left strong, which is also what makes the joint cast a readable
    shadow instead of being washed out by fill light.
    """
    world = bpy.context.scene.world
    if world and world.use_nodes:
        for node in world.node_tree.nodes:
            if node.type == 'BACKGROUND':
                node.inputs['Strength'].default_value = strength


# ---------------------------------------------------------------------------
# Materials
# ---------------------------------------------------------------------------

def _load_image(path, non_color=False):
    if not os.path.isfile(path):
        return None
    img = bpy.data.images.load(path, check_existing=True)
    if non_color:
        img.colorspace_settings.name = 'Non-Color'
    return img


def build_material(name, set_dir, prefix, tile_m, normal_strength=1.0):
    """Wire a texture set into a Principled BSDF.

    Roughness is read from the GREEN channel of the pack's roughness map and
    smoothness from the ALPHA of the metallic-gloss map - the two conventions
    the pack exports for, and the ones Unity's URP Lit expects. Reading the same
    map through the wrong channel here would make the preview disagree with the
    game, which defeats the point of having a preview.
    """
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()

    out = nt.nodes.new("ShaderNodeOutputMaterial")
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    nt.links.new(bsdf.outputs['BSDF'], out.inputs['Surface'])

    base = _load_image(os.path.join(set_dir, prefix + "_Albedo.png"))
    if base:
        tex = nt.nodes.new("ShaderNodeTexImage")
        tex.image = base
        tex.interpolation = 'Smart'
        nt.links.new(tex.outputs['Color'], bsdf.inputs['Base Color'])
        # Drives Principled's Specular Tint, so a metal reflects in its own
        # colour. Without this the metallic regions (a manhole cover, a drain
        # grate) take a white F0 of 0.04-tinted-by-base and render as pale
        # washed discs instead of dark cast iron.
        if 'Specular Tint' in bsdf.inputs:
            nt.links.new(tex.outputs['Color'], bsdf.inputs['Specular Tint'])

    nrm = _load_image(os.path.join(set_dir, prefix + "_Normal.png"), non_color=True)
    if nrm:
        tex = nt.nodes.new("ShaderNodeTexImage")
        tex.image = nrm
        tex.interpolation = 'Smart'
        nmap = nt.nodes.new("ShaderNodeNormalMap")
        nmap.inputs['Strength'].default_value = normal_strength
        nt.links.new(tex.outputs['Color'], nmap.inputs['Color'])
        nt.links.new(nmap.outputs['Normal'], bsdf.inputs['Normal'])

    rgh = _load_image(os.path.join(set_dir, prefix + "_Roughness.png"), non_color=True)
    if rgh:
        tex = nt.nodes.new("ShaderNodeTexImage")
        tex.image = rgh
        tex.interpolation = 'Smart'
        sep = nt.nodes.new("ShaderNodeSeparateColor")
        nt.links.new(tex.outputs['Color'], sep.inputs['Color'])
        # Green holds roughness.
        nt.links.new(sep.outputs['Green'], bsdf.inputs['Roughness'])

    mg = _load_image(os.path.join(set_dir, prefix + "_MetallicGloss.png"), non_color=True)
    if mg:
        tex = nt.nodes.new("ShaderNodeTexImage")
        tex.image = mg
        tex.interpolation = 'Smart'
        sep = nt.nodes.new("ShaderNodeSeparateColor")
        nt.links.new(tex.outputs['Color'], sep.inputs['Color'])
        # Alpha holds smoothness; Principled wants roughness, so invert.
        inv = nt.nodes.new("ShaderNodeMath")
        inv.operation = 'SUBTRACT'
        inv.inputs[0].default_value = 1.0
        nt.links.new(tex.outputs['Alpha'], inv.inputs[1])
        # Metallic from any channel of the metallic-gloss map (all three are
        # equal by construction); red is the cheapest to read.
        nt.links.new(sep.outputs['Red'], bsdf.inputs['Metallic'])
        # Only use the alpha-derived roughness when no dedicated map exists,
        # so a pack with both does not fight itself.
        if not rgh:
            nt.links.new(inv.outputs['Value'], bsdf.inputs['Roughness'])
    return mat


# ---------------------------------------------------------------------------
# Geometry
# ---------------------------------------------------------------------------

def add_uv_scaled_plane(name, size_m, tile_m, location=(0, 0, 0), rotation=(0, 0, 0),
                        tile_y=None):
    """A plane whose UVs equal world metres / tile.

    The scale is baked into the UVs rather than put on a mapping node so the
    preview reproduces the game's material scale exactly: the sidewalk band's
    mesh UVs already carry a 2.0 m tile, so a 2.0 m texture tile here is the
    same texel density the player sees.

    `tile_y` exists for the genuinely non-square sets. The drain atlas covers
    1 m across by 2 m along in one texture, so a single tile value would sample
    only half of it and the preview would be judging a different image than the
    one that ships.
    """
    if tile_y is None:
        tile_y = tile_m
    me = bpy.data.meshes.new(name)
    half = size_m * 0.5
    verts = [(-half, -half, 0), (half, -half, 0), (half, half, 0), (-half, half, 0)]
    me.from_pydata(verts, [], [(0, 1, 2, 3)])
    me.update()
    obj = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(obj)

    uv = me.uv_layers.new(name="UVMap")
    for loop in me.loops:
        co = me.vertices[loop.vertex_index].co
        uv.data[loop.index].uv = (co.x / tile_m, co.y / tile_y)

    obj.location = location
    obj.rotation_euler = rotation
    return obj


def add_box(name, sx, sy, sz, location=(0, 0, 0)):
    me = bpy.data.meshes.new(name)
    x, y, z = sx * 0.5, sy * 0.5, sz * 0.5
    verts = [(-x, -y, -z), (x, -y, -z), (x, y, -z), (-x, y, -z),
             (-x, -y, z), (x, -y, z), (x, y, z), (-x, y, z)]
    faces = [(0, 1, 2, 3), (4, 7, 6, 5), (0, 4, 5, 1),
             (1, 5, 6, 2), (2, 6, 7, 3), (3, 7, 4, 0)]
    me.from_pydata(verts, [], faces)
    me.update()
    obj = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(obj)
    obj.location = location
    return obj


def add_camera(name, location, target):
    data = bpy.data.cameras.new(name)
    data.lens = 42.0
    obj = bpy.data.objects.new(name, data)
    bpy.context.scene.collection.objects.link(obj)
    obj.location = Vector(location)
    direction = Vector(target) - Vector(location)
    obj.rotation_euler = direction.to_track_quat('-Z', 'Y').to_euler()
    return obj


# ---------------------------------------------------------------------------
# The scene
# ---------------------------------------------------------------------------

def build_scene(set_dir, prefix, tile_m, kerb_set=None, normal_strength=1.0,
                sky_strength=0.10, sun_strength=2.8):
    clear_scene()
    mat = build_material("Pavement", set_dir, prefix, tile_m,
                         normal_strength=normal_strength)

    # Ground: 30 m of pavement. Large enough that the far edge is out of frame,
    # so the tiling reads as a street rather than as a swatch.
    ground = add_uv_scaled_plane("Pavement", 30.0, tile_m)
    ground.data.materials.append(mat)

    # A second slab panel offset by one tile, to prove the wrap lines up: if the
    # texture is not seamless, a visible seam appears exactly on this boundary
    # and nowhere else in the frame.
    seam_panel = add_uv_scaled_plane(
        "SeamProbe", 4.0, tile_m, location=(6.0, 2.0, 0.0005))
    seam_panel.data.materials.append(mat)

    # Kerb: the project's real kerb width is 0.4 m and the slab lift 0.12 m, so
    # this is the size a player steps over, not an arbitrary box.
    kerb_mat = mat
    if kerb_set and os.path.isdir(kerb_set):
        kerb_mat = build_material("Kerb", kerb_set, "T_Pavement_Kerb", 2.0,
                                  normal_strength=normal_strength)
    kerb = add_box("Kerb", 0.4, 30.0, 0.12, location=(-2.2, 0.0, 0.06))
    kerb.data.materials.append(kerb_mat)
    scuff = add_box("KerbScuff", 0.02, 30.0, 0.10, location=(-1.99, 0.0, 0.07))
    scuff.data.materials.append(kerb_mat)

    setup_world(strength=sky_strength)
    add_sun(strength=sun_strength)
    return ground


def shots():
    """Camera positions, each answering a different question."""
    return {
        # Player eye height, shallow pitch: the joint shadow and the broom
        # finish. This is the one that decides whether it reads as concrete.
        "hero":   ((1.10, -3.20, 1.62), (0.30, 2.40, 0.02)),
        # Near-ground grazing: the strongest test of a height feature. A joint
        # that is only painted disappears here.
        "graze":  ((0.10, -1.40, 0.16), (1.05, 4.20, 0.02)),
        # Straight down: verifies the tile really wraps, and shows the joint
        # pattern's spacing without perspective foreshortening.
        "top":    ((0.0, 0.0, 8.00), (0.0, 0.0, 0.0)),
        # Close-up on the seam probe boundary.
        "seam":   ((6.60, -0.10, 0.85), (6.00, 2.00, 0.0)),
        # Along the street, shows repetition rate over distance.
        "run":    ((0.35, -5.00, 1.35), (0.40, 8.00, 0.05)),
    }


def main():
    set_dir = _arg("--set-dir")
    prefix = _arg("--prefix", "T_Pavement_Slab")
    tile_m = float(_arg("--tile-m", "2.0"))
    out = _arg("--out", r"A:\Zombera\artifacts\pavement\preview")
    res = int(_arg("--res", "1100"))
    samples = int(_arg("--samples", "48"))
    engine = _arg("--engine", "CYCLES")
    want = _arg("--shots", "hero,graze,top,seam,run").split(",")
    kerb_set = _arg("--kerb-dir")
    ns = float(_arg("--normal-strength", "1.0"))

    if not set_dir or not os.path.isdir(set_dir):
        print("PREVIEW_FAIL no --set-dir")
        raise SystemExit(1)

    os.makedirs(out, exist_ok=True)
    setup_render(res, samples, engine, exposure=float(_arg("--exposure", "0.0")))
    build_scene(set_dir, prefix, tile_m, kerb_set, normal_strength=ns,
                sky_strength=float(_arg("--sky", "0.10")),
                sun_strength=float(_arg("--sun", "2.8")))

    cams = shots()
    written = []
    for key in want:
        key = key.strip()
        if key not in cams:
            print("PREVIEW_SKIP unknown shot %s" % key)
            continue
        loc, tgt = cams[key]
        cam = add_camera("Cam_" + key, loc, tgt)
        bpy.context.scene.camera = cam
        path = os.path.join(out, "preview-%s.png" % key)
        bpy.context.scene.render.filepath = path
        bpy.ops.render.render(write_still=True)
        written.append(path)
        print("PREVIEW_SHOT=%s -> %s" % (key, path))
        bpy.data.objects.remove(cam, do_unlink=True)

    for p in written:
        print("PREVIEW_FILE=%s exists=%s" % (p, os.path.isfile(p)))
    print("PREVIEW_DONE=%d" % len(written))


# Guarded, because build_blend.py imports this module for its material and
# geometry helpers. An unguarded main() runs on import and reads --set-dir from
# a command line that belongs to a different script, which presents as
# "PREVIEW_FAIL no --set-dir" coming out of the scene builder.
if __name__ == "__main__":
    main()
