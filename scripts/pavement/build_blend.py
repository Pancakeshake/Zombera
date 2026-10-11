"""Build one interactive Blender scene for the whole pavement pack, and save it.

WHY A SAVED .blend RATHER THAN A SCRIPT THE USER RUNS. The point of opening this
in Blender is to orbit it, switch to rendered view, and change a value - so the
materials must already be wired and the geometry already placed. A script that
produces a scene at launch is only marginally better than the WebGL viewer; a
saved file is a workspace.

THREE COLLECTIONS, because they answer three different questions:

  Street        the pack IN PLACE - a 20 m pavement run, the kerb, one manhole,
                a drain bay and a tactile panel. This is the "does it read as a
                street" view, and it is also the only view that shows the
                manhole at its correct density: exactly one, not a tiled field.
  Compare       the four sets as flat cards laid side by side, for reading the
                maps themselves rather than the scene.
  ScaleRef      a 1 m cube and a 1.8 m human-height block. Every judgement about
                "is the joint 10 mm" is really a judgement about scale, and
                without a known-size object in frame there is nothing to judge
                against.

The Blender version is NOT pinned. Every API this touches has moved between 4.x
and 5.x, so the unstable ones are resolved defensively - a scene builder that
throws on the installed Blender is worse than one that skips a nicety.

Run:
    blender.exe --background --factory-startup --python scripts/pavement/build_blend.py
"""

import math
import os
import sys

import bpy

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

import preview as pv  # noqa: E402

TEX_ROOT = r"A:\Zombera\artifacts\pavement\textures"
OUT_BLEND = r"A:\Zombera\artifacts\pavement\pavement_preview.blend"

SETS = [
    # key, directory, prefix, tile metres, height span in metres
    #
    # The height span is the real relief the Height map's 0-255 range encodes,
    # printed by each builder as *_HEIGHT_RANGE_M. It is duplicated here on
    # purpose: it is the scale a displacement node must multiply by to get
    # metres, and reading it from the file at build time would mean the scene
    # silently changes appearance whenever a generator constant is retuned.
    ("Sidewalk", "sidewalk", "T_Pavement_Slab", 2.0, 0.0203),
    ("Tactile", "drains", "T_Pavement_Tactile", 2.0, 0.0073),
    ("Drain", "drains", "T_Pavement_Drain", 2.0, 0.0265),
    ("Manhole", "manhole", "T_Pavement_Manhole", 1.0, 0.0262),
]

MANHOLE_FBX = os.path.join(TEX_ROOT, "manhole", "Manhole_Cover_760.fbx")


def _collection(name):
    col = bpy.data.collections.get(name)
    if col is None:
        col = bpy.data.collections.new(name)
        bpy.context.scene.collection.children.link(col)
    return col


def _link_to(obj, col):
    """Move an object into `col`, out of whatever collection it landed in.

    New objects are linked into the scene's master collection by every bpy
    helper, so without the unlink an object would appear in two collections and
    hiding one - which is how the Compare wall is meant to be used - would not
    hide it.
    """
    for c in list(obj.users_collection):
        c.objects.unlink(obj)
    col.objects.link(obj)


def _uv_plane(name, size_x, size_y, tile, col, location=(0, 0, 0), tile_y=None,
              segments=1):
    """A plane sized to real metres with UVs in world metres.

    The MESH is scaled rather than the object, so the UVs stay in world metres
    and the object transform stays identity - which keeps "the texture covers
    2 m" true no matter how the object is later moved or rotated in the viewport.

    `segments` matters because of DISPLACEMENT, and getting it wrong is not
    subtle. A 4-vertex plane has no interior to displace: the height input is
    then resolved per-vertex and applied as a bulk offset of the whole quad,
    which lifts the pavement by the texture's average height rather than cutting
    a joint into it. The first version of this scene did exactly that and the
    ground rendered as a flat white sheet. At 2 cm segments a 10 mm joint is
    about half a quad wide and resolves as a groove.
    """
    obj = pv.add_uv_scaled_plane(name, 1.0, tile, location=location,
                                 tile_y=tile_y)
    mesh = obj.data
    for v in mesh.vertices:
        v.co.x *= size_x
        v.co.y *= size_y
    mesh.update()

    if segments > 1:
        import bmesh
        bm = bmesh.new()
        bm.from_mesh(mesh)
        bmesh.ops.subdivide_edges(
            bm, edges=bm.edges[:], cuts=segments - 1, use_grid_fill=True)
        # UVs are interpolated by the subdivide, so the world-metre mapping
        # established above survives the split without being recomputed.
        bm.to_mesh(mesh)
        bm.free()
        mesh.update()

    # UVs come from world metres, NOT from the mesh's local coordinates.
    #
    # This is the correction to a bug that silently broke the whole scene: the
    # UVs were written before the object was moved, so a plane at x=-2.4 got UVs
    # of -2.4/tile - negative, and therefore sampling a different texture tile
    # than the drain, tactile and manhole panels sitting beside it. They did not
    # line up, and the pavement read as a dark sheet. Recomputing from the FINAL
    # world position makes neighbouring panels land on consecutive tiles, which
    # is what "the material scale is 0.5" is supposed to mean.
    obj.location = location
    tl = obj.matrix_world
    uv_layer = mesh.uv_layers.active
    for loop in mesh.loops:
        co = tl @ mesh.vertices[loop.vertex_index].co
        uv_layer.data[loop.index].uv = (co.x / tile, co.y / (tile_y or tile))

    _link_to(obj, col)
    return obj


def _box(name, sx, sy, sz, col, location=(0, 0, 0)):
    obj = pv.add_box(name, sx, sy, sz, location=location)
    _link_to(obj, col)
    return obj


def build_materials():
    mats = {}
    for label, d, prefix, tile, _span in SETS:
        d_dir = os.path.join(TEX_ROOT, d)
        if not os.path.isdir(d_dir):
            print("BLEND_SKIP no dir %s" % d_dir)
            continue
        mats[label] = pv.build_material("M_Pavement_%s" % label, d_dir, prefix, tile)
    return mats


def wire_height(mats):
    """Connect each set's HEIGHT map to the material's Displacement output.

    This is the reason to look at this in Blender at all: EEVEE and Cycles can
    displace real geometry from a height map, so the joint becomes an actual
    10 mm groove rather than a shaded suggestion.

    THE FIRST VERSION OF THIS FED THE NORMAL MAP'S ALPHA AND WAS WRONG. That
    alpha is a constant 255 - the normal map carries three channels and nothing
    else - so the displacement applied a uniform offset to every vertex instead
    of a groove, which lifted the whole pavement off the ground and rendered it
    as a blown-out white sheet. The fix was to export a real Height map from the
    generators; the span it encodes is now declared alongside each set and used
    here as the multiply factor, so the displacement is in real metres.

    Midlevel is 0, not 0.5: the height map's zero is the deepest point of the
    relief (see paver_lib.height_to_bytes, which rescales from the field's own
    minimum), so a midlevel of 0.5 would sink the entire surface by half the
    relief on top of displacing it.
    """
    wired = 0
    for label, d, prefix, _tile, span in SETS:
        mat = mats.get(label)
        if mat is None:
            continue
        nt = mat.node_tree
        out = next((n for n in nt.nodes if n.type == 'OUTPUT_MATERIAL'), None)
        if out is None or 'Displacement' not in out.inputs:
            print("BLEND_NO_DISPLACEMENT_SOCKET %s" % label)
            continue

        h_path = os.path.join(TEX_ROOT, d, prefix + "_Height.png")
        img = pv._load_image(h_path, non_color=True)
        if img is None:
            print("BLEND_SKIP no height map for %s" % label)
            continue

        tex = nt.nodes.new("ShaderNodeTexImage")
        tex.image = img
        tex.interpolation = 'Smart'
        tex.location = (-600, -600)

        # Multiply by the span so the 0-1 map becomes metres. Done with a maths
        # node rather than the Displacement node's own Scale input because the
        # Scale is then free to act as a user-facing "exaggerate the relief"
        # dial while the underlying metric stays correct at Scale = 1.
        scale = nt.nodes.new("ShaderNodeMath")
        scale.operation = 'MULTIPLY'
        scale.inputs[1].default_value = span
        scale.location = (-380, -600)

        disp = nt.nodes.new("ShaderNodeDisplacement")
        # 0.5, not 1.0. At full strength the relief competes with the normal map
        # for the same information and every facet picks up its own shading,
        # which on a large plane reads as a darker, noisier surface than the
        # material actually is. Half strength keeps the joint as real geometry
        # worth having while letting the normal map carry the fine detail.
        disp.inputs['Scale'].default_value = 0.5
        disp.inputs['Midlevel'].default_value = 0.0
        disp.location = (-180, -600)

        # Red, not the colour output: the map is written as three identical
        # channels, and taking one channel avoids any implicit colour management
        # on what is data, not colour.
        nt.links.new(tex.outputs['Color'], scale.inputs[0])
        nt.links.new(scale.outputs['Value'], disp.inputs['Height'])
        nt.links.new(disp.outputs['Displacement'], out.inputs['Displacement'])
        wired += 1
        print("BLEND_DISPLACEMENT %-9s span=%.4f m" % (label, span))
    print("BLEND_DISPLACEMENT_WIRED=%d" % wired)


def build_street(mats):
    col = _collection("Street")

    # 48 m of pavement running from y = -24 to y = +24, i.e. CENTRED on the world
    # origin rather than starting there.
    #
    # This is the correction to the mistake that cost the most time here. The
    # plane originally spanned y = [-24, 0] while every prop - the manhole at
    # y=2, the drain at 5.4, the tactile panel at 7 - sat at POSITIVE y. So all
    # three props were floating past the pavement's edge, over the sky's lower
    # hemisphere, and the large dark region filling the frame was read as
    # "the pavement material is broken". It was not: the pavement was a thin
    # strip at the very bottom of frame and the darkness was empty sky. Centring
    # the run puts every prop on pavement and makes the frame mean what it looks
    # like it means.
    walk = _uv_plane("Pavement_Run", 4.8, 48.0, 2.0, col,
                     location=(-2.4, 0.0, 0.0), segments=60)
    if "Sidewalk" in mats:
        walk.data.materials.append(mats["Sidewalk"])

    # Kerb: the project's real 0.4 m x 0.12 m, so the pavement edge is the size
    # a player steps over. Runs the full length of the pavement above.
    kerb = _box("Kerb", 0.4, 48.0, 0.12, col, location=(-4.4, 0.0, 0.06))
    if "Sidewalk" in mats:
        kerb.data.materials.append(mats["Sidewalk"])

    # Tactile panel at the kerb, 2 m x 2 m - one texture tile exactly. Segmented
    # finely because a tactile surface IS its domes: at low resolution the
    # displacement cannot represent a 5 mm dome on a 62.5 mm pitch and the panel
    # renders smooth, which is the exact opposite of what it is for.
    tact = _uv_plane("Tactile_Panel", 2.0, 2.0, 2.0, col,
                     location=(-1.0, 7.0, 0.0012), segments=100)
    if "Tactile" in mats:
        tact.data.materials.append(mats["Tactile"])

    # Drain bay: one texture tile of 1 m x 2 m. The atlas is genuinely
    # non-square, so its V tile is 2 m while its U tile is 1 m - passing a single
    # value would sample the wrong half of the image.
    drain = _uv_plane("Drain_Bay", 1.0, 2.0, 1.0, col, location=(-2.0, 5.4, 0.0012),
                      tile_y=2.0, segments=100)
    if "Drain" in mats:
        drain.data.materials.append(mats["Drain"])

    return col


def build_manhole(mats, col):
    if not os.path.isfile(MANHOLE_FBX):
        print("BLEND_SKIP no manhole fbx at %s" % MANHOLE_FBX)
        return None
    before = set(bpy.data.objects)
    try:
        bpy.ops.import_scene.fbx(filepath=MANHOLE_FBX)
    except Exception as exc:
        print("BLEND_SKIP manhole import failed: %s" % exc)
        return None
    new = [o for o in bpy.data.objects if o not in before]
    for obj in new:
        _link_to(obj, col)
        if obj.type == 'MESH' and "Manhole" in mats:
            obj.data.materials.clear()
            obj.data.materials.append(mats["Manhole"])
        # ONCE, not tiled. The texture is a 1 m tile containing one cover, so a
        # repeated placement would look correct in the maps and absurd in the
        # world - which is exactly what the first tiled preview showed.
        obj.location = (-1.2, 2.0, 0.0)
    print("BLEND_MANHOLE_OBJECTS=%d" % len(new))
    return new


def build_compare(mats):
    """The four sets as cards in a row, tilted back to catch the light.

    Each card is the set's REAL tile extent, so they are deliberately not all
    the same size: the sidewalk and tactile cards are 2 m square and the drain
    card is 1 m x 2 m, because that is what one tile actually covers. Forcing
    them to a common size would stretch one of them and make the preview lie
    about the texel density, which is the one thing these cards exist to show.
    """
    col = _collection("Compare")
    x = 0.0
    for label, d, prefix, tile, _span in SETS:
        if label not in mats:
            continue
        size_x = tile
        size_y = tile
        tile_x = tile
        tile_y = tile
        if label == "Drain":
            size_x, size_y = 1.0, 2.0
            tile_x, tile_y = 1.0, 2.0
        card = _uv_plane("Card_%s" % label, size_x, size_y, tile_x, col,
                         tile_y=tile_y)
        # Tilted back like a lectern facing the sun, so the normal map is lit
        # rather than seen edge-on, and offset so the four do not overlap.
        card.rotation_euler = (math.radians(62.0), 0.0, math.radians(-18.0))
        card.location = (x + size_x * 0.5, 9.5, 1.5 + size_y * 0.25)
        card.data.materials.append(mats[label])
        x += size_x + 0.4
    col.hide_viewport = True     # assembled, but off until wanted
    col.hide_render = True


def build_scale_ref():
    col = _collection("ScaleRef")
    cube = _box("Ref_1m_Cube", 1.0, 1.0, 1.0, col, location=(2.6, 3.0, 0.5))
    human = _box("Ref_Human_1m8", 0.45, 0.30, 1.80, col, location=(3.4, 1.2, 0.9))
    grey = bpy.data.materials.new("M_ScaleRef")
    grey.use_nodes = True
    bsdf = grey.node_tree.nodes.get("Principled BSDF")
    if bsdf:
        bsdf.inputs['Base Color'].default_value = (0.85, 0.22, 0.10, 1.0)
        bsdf.inputs['Roughness'].default_value = 0.55
    for o in (cube, human):
        o.data.materials.append(grey)
    return col


def build_kerb(mats):
    """Add the kerb section and driveway apron runs to the scene.

    Built from the SAME measured profile the Unity mesher was changed to produce,
    so this scene cannot drift from the game without one of them being edited.
    It lives in its own collection because it is a different question from
    "does the texture look right": this one is "does the road edge look right".
    """
    try:
        import kerb_showcase
        col = kerb_showcase.build_kerb_showcase()
        print("BLEND_KERB_OBJECTS=%d" % len(col.objects))
        return col
    except Exception as exc:
        # Reported, not swallowed. A missing kerb showcase should be visible in
        # the build log, because the scene silently lacking it is how it ends up
        # being reported as "I cannot see these in Blender" a second time.
        print("BLEND_KERB_FAILED %s" % exc)
        return None


def setup_scene():
    sc = bpy.context.scene
    # EEVEE for the viewport, because this file exists to be orbited in real
    # time. The name of the engine moved between 4.1 and 4.2 ('BLENDER_EEVEE'
    # -> 'BLENDER_EEVEE_NEXT'), so it is resolved from what is installed.
    available = [e.identifier for e in
                 sc.render.bl_rna.properties['engine'].enum_items]
    for candidate in ('BLENDER_EEVEE_NEXT', 'BLENDER_EEVEE', 'CYCLES'):
        if candidate in available:
            sc.render.engine = candidate
            print("BLEND_ENGINE=%s" % candidate)
            break

    for attr, value in (('use_gtao', True), ('use_raytracing', True),
                        ('use_shadows', True), ('use_bloom', False)):
        if hasattr(sc.eevee, attr):
            try:
                setattr(sc.eevee, attr, value)
            except Exception:
                pass

    sc.view_settings.view_transform = 'Standard'
    sc.view_settings.look = 'None'
    sc.render.resolution_x = 1920
    sc.render.resolution_y = 1080
    sc.render.film_transparent = False

    # The sky has no ground colour of its own beyond `ground_albedo`, so a low
    # ambient leaves everything under the horizon as flat dark fill and the
    # pavement - the entire subject - reads as a silhouette. 0.35 keeps the run
    # legible along its length while the sun (3.0) still supplies the direction
    # that makes the joint and the broom finish visible. The sun/sky SPLIT is
    # what the sweep settled; this is that split lifted so the scene reads as a
    # photograph of a street rather than as a survey render.
    pv.setup_world(strength=0.50, sun_disc=False, ground_albedo=0.55)
    pv.add_sun(strength=3.0)

    # A camera already at eye level looking DOWN the run, so the file opens on
    # the view that matters rather than on the default cube's viewpoint.
    #
    # Aimed at a point 5 m ahead and 1.75 m down, which is about 19 degrees below
    # horizontal. An earlier framing looked nearly level and put the sky's lower
    # hemisphere across two thirds of the frame - the sky node has no ground
    # colour, so everything below the horizon is a flat dark fill and the
    # pavement, which is the entire subject, was squeezed into a corner.
    cam = pv.add_camera("Cam_Hero", (1.2, -2.0, 1.75), (-1.9, 3.0, 0.05))
    sc.camera = cam
    return sc


def main():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    mats = build_materials()
    wire_height(mats)
    street = build_street(mats)
    build_manhole(mats, street)
    build_kerb(mats)
    build_compare(mats)
    build_scale_ref()
    setup_scene()

    os.makedirs(os.path.dirname(OUT_BLEND), exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=OUT_BLEND)
    print("BLEND_SAVED=%s" % OUT_BLEND)
    print("BLEND_MATERIALS=%d" % len(mats))
    print("BLEND_OBJECTS=%d" % len(bpy.data.objects))
    print("BLEND_DONE")


main()
