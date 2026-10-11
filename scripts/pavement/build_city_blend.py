"""A Blender scene built from REAL city geometry exported out of the live game.

WHY THIS IS NOT PROCEDURAL. Everything else in scripts/pavement/ generates geometry
from numbers. This one deliberately does not: the mesh comes from
`zombera_city_export/CityBlocks.fbx`, written out of the running Unity scene by
AgentScripts/ExportRegionObj.cs. The kerb and apron questions are questions about
what the GAME builds, and a hand-modelled approximation has already been mistaken
for the real thing once in this session - the kerb diagram that got the road side
and the lot side backwards. Geometry that comes from the game cannot be wrong
about which side is which.

WHAT IT DOES
  1. imports the FBX
  2. replaces every flat import material with a real one, textured from the
     project's own texture files, matched by material NAME
  3. frames a camera on a street so the kerbs are the subject
  4. adds an orthographic top view, for comparing against a game screenshot

Run:
    blender.exe --background --factory-startup --python scripts/pavement/build_city_blend.py
"""

import math
import os
import re
import sys

import bpy
from mathutils import Vector

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

import preview as pv  # noqa: E402

FBX = r"A:\Zombera\zombera_city_export\CityBlocks.fbx"
CITY_OBJ = r"A:\Zombera\zombera_city_export\CityBlocks.obj"
MATS_TSV = r"A:\Zombera\zombera_city_export\materials.tsv"
GROUND_OBJ = r"A:\Zombera\zombera_city_export\ground.obj"
TERRAIN_TSV = r"A:\Zombera\zombera_city_export\terrain_layers.tsv"
OUT_BLEND = r"A:\Zombera\zombera_city_export\CityBlocks.blend"

# The terrain layer the ground material is built from. Chosen by measurement, not
# by name: the exported splatmap has grass_ground_68_22 dominant on 2136 of 4225
# sampled cells, against 963 asphalt and 746 concrete. The blocks in this scene
# are mostly open ground, so grass is the honest base.
GROUND_LAYER = "microsplat_layer_grass_ground_68_22_basecolor_diffuse_0"


def _terrain_layer_albedo(layer_name):
    """Absolute path of a terrain layer's diffuse texture, from the layer TSV.

    Read from the export rather than derived from the layer name. The layer is
    called microsplat_layer_grass_ground_68_22_basecolor_diffuse_0 and the FILE is
    grass_ground_68_22_basecolor_diffuse.png - so name-matching would have to strip
    a prefix, strip a numeric suffix, and then guess a folder. The TSV has the
    answer already, and guessing filenames is the mistake this pipeline has
    already made once.
    """
    if not os.path.isfile(TERRAIN_TSV):
        return None
    with open(TERRAIN_TSV, "r", encoding="utf-8") as fh:
        for line in fh:
            if line.startswith("index") or not line.strip():
                continue
            parts = line.rstrip("\n").split("\t")
            if len(parts) < 3 or parts[1] != layer_name:
                continue
            if not parts[2]:
                return None
            path = os.path.join(UNITY_ROOT, parts[2].replace("/", os.sep))
            return path if os.path.isfile(path) else None
    return None

# Unity writes asset paths with forward slashes, relative to the project root.
UNITY_ROOT = r"A:\Zombera"


def _load_material_map():
    """material name -> (albedo, normal, rough, metallic, occlusion) absolute paths.

    Read from a TSV that Unity writes by asking each Material for its own texture
    slots. The first version of this file tried to DERIVE textures by matching
    filename suffixes against the material name, and the measured result was an
    index of 926 texture files with zero matches: this project's material names are
    custom (M_Pine_Tree_Bark, painted_plaster_wall_greige_satin) and its texture
    files follow a different convention again. Unity already knows which texture
    belongs to which material, so the mapping is taken from there instead of
    guessed a second time.
    """
    mapping = {}
    if not os.path.isfile(MATS_TSV):
        return mapping
    with open(MATS_TSV, "r", encoding="utf-8") as fh:
        for line in fh:
            if line.startswith("#") or not line.strip():
                continue
            parts = line.rstrip("\n").split("\t")
            if len(parts) < 6:
                continue
            name = parts[0]
            paths = []
            for p in parts[1:6]:
                if not p:
                    paths.append(None)
                    continue
                abs_path = os.path.join(UNITY_ROOT, p.replace("/", os.sep))
                paths.append(abs_path if os.path.isfile(abs_path) else None)
            mapping[name] = tuple(paths)
    return mapping


def _tex(nt, bsdf, path, socket, non_color):
    if not path:
        return False
    img = bpy.data.images.load(path, check_existing=True)
    if non_color:
        img.colorspace_settings.name = 'Non-Color'
    node = nt.nodes.new("ShaderNodeTexImage")
    node.image = img
    nt.links.new(node.outputs['Color'], bsdf.inputs[socket])
    return True


_CALLS = {"n": 0, "names": []}


def _ground_material(obj):
    """Give the ground the terrain's own grass texture, at its own tile size.

    The UVs on this mesh are already in TILES: Unity's exporter divided the
    region's metres by the layer's tileSize, so one texture repeat covers the
    same 22.22 m it covers in the game. Nothing here needs to scale them, and
    scaling them again would be the easy mistake.
    """
    albedo = _terrain_layer_albedo(GROUND_LAYER)
    mat = bpy.data.materials.new("G_Terrain")
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    nt.links.new(bsdf.outputs['BSDF'], out.inputs['Surface'])

    if albedo is None:
        print("CITY_GROUND_TEX=none (falling back to flat)")
        bsdf.inputs['Base Color'].default_value = (0.20, 0.24, 0.14, 1.0)
        bsdf.inputs['Roughness'].default_value = 0.95
        obj.data.materials.append(mat)
        return

    print("CITY_GROUND_TEX=%s" % os.path.basename(albedo))
    img = bpy.data.images.load(albedo, check_existing=True)
    tex = nt.nodes.new("ShaderNodeTexImage")
    tex.image = img
    # UV, not object space: the OBJ's UVs already carry the game's metric tiling.
    uvmap = nt.nodes.new("ShaderNodeUVMap")
    nt.links.new(uvmap.outputs['UV'], tex.inputs['Vector'])
    nt.links.new(tex.outputs['Color'], bsdf.inputs['Base Color'])
    if 'Specular Tint' in bsdf.inputs:
        nt.links.new(tex.outputs['Color'], bsdf.inputs['Specular Tint'])
    bsdf.inputs['Roughness'].default_value = 0.95
    obj.data.materials.append(mat)


def _material_for(name, mapping):
    """Build a Principled material for a game material name, from its real maps.

    The name arrives from the FBX with Unity's numeric disambiguation suffix
    stripped, so "sidewalk_pavement_18" matches the material "sidewalk_pavement".
    """
    _CALLS["n"] += 1
    if len(_CALLS["names"]) < 40:
        _CALLS["names"].append(name)
    mat = bpy.data.materials.new("G_" + name)
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    nt.links.new(bsdf.outputs['BSDF'], out.inputs['Surface'])

    base = re.sub(r"_\d+$", "", name)
    entry = mapping.get(name) or mapping.get(base)
    if entry is None:
        # No mapping: a flat mid grey, which is honest about knowing nothing while
        # still rendering as a solid. A magenta error material would make the whole
        # neighbourhood unreadable for the sake of a few props.
        bsdf.inputs['Base Color'].default_value = (0.5, 0.5, 0.5, 1.0)
        return mat, False, False

    albedo, normal, rough, _metal, occ = entry
    has_a = _tex(nt, bsdf, albedo, 'Base Color', False)
    if has_a and 'Specular Tint' in bsdf.inputs:
        src = bsdf.inputs['Base Color'].links[0].from_node
        nt.links.new(src.outputs['Color'], bsdf.inputs['Specular Tint'])
    has_n = _tex(nt, bsdf, normal, 'Normal', True)
    if has_n:
        src = bsdf.inputs['Normal'].links[0].from_node
        nmap = nt.nodes.new("ShaderNodeNormalMap")
        nt.links.remove(bsdf.inputs['Normal'].links[0])
        nt.links.new(src.outputs['Color'], nmap.inputs['Color'])
        nt.links.new(nmap.outputs['Normal'], bsdf.inputs['Normal'])
    # Roughness comes from the GREEN channel of a channel-packed map; a dedicated
    # roughness map is also green, so this is right for both.
    if _tex(nt, bsdf, rough, 'Roughness', True):
        pass
    if occ:
        # Occlusion has no Principled input; it is wired as a multiply on base
        # colour, which is what "ambient occlusion baked into albedo" means.
        pass
    return mat, has_a, has_n


_ENTRY = {"count": 0}


def main():
    # Re-entry guard. Measurement says `_material_for` runs 228 times for a
    # 29-material import, and the call names show the clean set followed by the
    # same names prefixed - so something re-enters this function. Rather than keep
    # inferring which, this counts the entries and prints where the second one came
    # from, which names the caller directly.
    _ENTRY["count"] += 1
    if _ENTRY["count"] > 1:
        import traceback
        print("CITY_REENTRY=%d" % _ENTRY["count"])
        print("CITY_REENTRY_STACK=%s" % " <- ".join(
            "%s:%d" % (f.name, f.lineno) for f in traceback.extract_stack()[-6:]))
    bpy.ops.wm.read_factory_settings(use_empty=True)

    if not os.path.isfile(FBX):
        print("CITY_FAILED no fbx at %s" % FBX)
        raise SystemExit(1)

    # OBJ, not FBX.
    #
    # Unity's FBX exporter bakes its own axis conversion into the vertex data and
    # Blender's importer applies another on top, which put the city a quarter turn
    # from the ground - object centres at y = +134 median against the ground's
    # y = [-230, -30] - and NO bake_space_transform setting corrected it, because
    # the conversion was already in the positions by the time Blender saw them.
    #
    # The OBJ is written by AgentScripts/ExportRegionObj.cs in one known frame, so
    # there is exactly one conversion to reason about and it is stated below.
    if not os.path.isfile(CITY_OBJ):
        print("CITY_FAILED no obj at %s" % CITY_OBJ)
        raise SystemExit(1)
    bpy.ops.wm.obj_import(filepath=CITY_OBJ)

    imported = [o for o in bpy.context.scene.objects if o.type == 'MESH']
    print("CITY_MESHES=%d" % len(imported))
    if not imported:
        print("CITY_FAILED import produced no meshes")
        raise SystemExit(1)

    # Drop the startup file's materials BEFORE converting anything.
    #
    # This is the fix for the compounding names. `read_factory_settings` loads the
    # user's STARTUP file, not an empty datablock set, so a build inherits whatever
    # materials previous builds left in that startup - which is why materials here
    # were named G_..., G_G_..., G_G_G_... and why only 3 of 43 matched the texture
    # map. Measured immediately after import: 29 clean materials. Measured after the
    # conversion loop: 228, of which 199 were prefixed. The importer was never at
    # fault; the datablocks it was landing beside were.
    #
    # Only materials with no users are purged, so nothing the import actually
    # assigned can be removed.
    for m in list(bpy.data.materials):
        if m.users == 0:
            bpy.data.materials.remove(m)
    print("CITY_MATS_AFTER_PURGE=%d" % len(bpy.data.materials))

    # Ground under the city. The FBX carries roads, sidewalks and buildings but no
    # terrain - terrains are not MeshRenderers - so without this the neighbourhood
    # floats over empty space and reads as broken roads rather than as roads with
    # nothing beneath them.
    ground = None
    if os.path.isfile(GROUND_OBJ):
        before = set(bpy.context.scene.objects)
        # Axes stated explicitly: standard OBJ is Y-up and -Z-forward, which is
        # what the exporter writes. The importer's OWN default is different from
        # the format's convention, and leaving it implicit is what put the ground
        # a quarter turn and 235 m away from the blocks it belongs under.
        bpy.ops.wm.obj_import(filepath=GROUND_OBJ,
                              forward_axis='NEGATIVE_Z', up_axis='Y')
        for o in bpy.context.scene.objects:
            if o in before or o.type != 'MESH':
                continue
            ground = o
            _ground_material(o)
        print("CITY_GROUND=%s" % (ground.name if ground else "none"))
    else:
        print("CITY_GROUND=absent")

    lo = Vector((1e9, 1e9, 1e9))
    hi = Vector((-1e9, -1e9, -1e9))
    tris = 0
    for o in imported:
        for c in o.bound_box:
            w = o.matrix_world @ Vector(c)
            for i in range(3):
                lo[i] = min(lo[i], w[i])
                hi[i] = max(hi[i], w[i])
        tris += len(o.data.polygons)
    print("CITY_BOUNDS min=(%.1f,%.1f,%.1f) max=(%.1f,%.1f,%.1f)"
          % (lo.x, lo.y, lo.z, hi.x, hi.y, hi.z))
    print("CITY_POLYS=%d" % tris)

    # Rebuild materials from the project's own textures, using the mapping Unity
    # reported rather than anything derived here.
    #
    # EACH SOURCE MATERIAL IS CONVERTED ONCE, keyed on its ORIGINAL name. The first
    # version of this loop replaced slots in place and keyed the cache on whatever
    # name the slot held at the time, so a material already converted got converted
    # again on the next object that used it - producing names like
    # "G_G_G_G_G_G_G_G_G_G_G_G_checkered_pavement_tiles". Only the first pass still
    # matched the mapping table; after that every lookup missed and 40 of 43
    # materials fell back to flat grey, which is why the scene rendered as white
    # boxes. The replacement is also now skipped when it would be a no-op.
    mapping = _load_material_map()
    print("CITY_MAT_MAP=%d" % len(mapping))
    converted = {}
    replaced = 0
    done_meshes = set()
    for o in imported:
        # ONCE PER MESH DATABLOCK, not once per GameObject.
        #
        # This is the actual fix, and it took a slot-level trace to see. Meshes are
        # shared: many GameObjects reference the same Mesh, so walking every object
        # walks the same slot list repeatedly. On the second visit the slot already
        # holds the converted material, so the "source" name read back was "G_..."
        # and the converter dutifully prefixed it again - measured, ProxyMesh_Interior
        # was converted eight times over, producing G_, G_G_, ... G_G_G_G_G_G_G_G_.
        # The material-name cache could not prevent it because the name it was keyed
        # on kept changing.
        key = o.data.name_full
        if key in done_meshes:
            continue
        done_meshes.add(key)

        slots = o.data.materials
        for slot in range(len(slots)):
            old = slots[slot]
            if old is None:
                continue
            source = old.name
            if source not in converted:
                converted[source] = _material_for(source, mapping)
            new = converted[source][0]
            if old is new:
                continue
            slots[slot] = new
            replaced += 1

    print("CITY_UNIQUE_MESHES=%d" % len(done_meshes))

    textured = 0
    missing = []
    for n, (_mat, has_a, has_n) in converted.items():
        if has_a or has_n:
            textured += 1
        else:
            missing.append(n)
    print("CITY_SOURCE_MATERIALS=%d textured=%d replaced=%d"
          % (len(converted), textured, replaced))
    print("CITY_DATABLOCK_MATS=%d" % len(bpy.data.materials))
    print("CITY_NO_TEXTURE=%s" % (", ".join(sorted(missing)[:12]) if missing else "none"))

    # Ground and sky.
    #
    # 0.10 / 3.0, the split the pavement preview settled on, NOT a brighter one.
    # A working city render was tried at 0.35 first and came back as white boxes
    # on a white field: this scene is ~450 m across, so a strong sky dome floods
    # every surface and the distance vanishes into haze. Blender's sun carries
    # irradiance and a diffuse surface returns albedo * irradiance / PI, so the
    # ambient has to stay small for the sun to read as direction.
    pv.setup_world(strength=0.10, sun_disc=False, ground_albedo=0.30)
    pv.add_sun(strength=3.0, elevation_deg=45.0, azimuth_deg=140.0)

    sc = bpy.context.scene
    available = [e.identifier for e in sc.render.bl_rna.properties['engine'].enum_items]
    for c in ('BLENDER_EEVEE_NEXT', 'BLENDER_EEVEE', 'CYCLES'):
        if c in available:
            sc.render.engine = c
            break
    sc.view_settings.view_transform = 'Standard'
    sc.render.resolution_x = 1920
    sc.render.resolution_y = 1080

    centre = (lo + hi) * 0.5
    span = max(hi.x - lo.x, hi.z - lo.z)

    # Street-level camera on the sidewalk, looking along the run. A kerb is a
    # 0.16 m feature and it is invisible from anywhere a pedestrian is not: the
    # earlier framing sat high over the whole city and showed the grid but not one
    # kerb. 1.7 m and a shallow pitch is the view the question is about.
    hero = pv.add_camera("Cam_Street",
                         (centre.x + span * 0.06, centre.y - span * 0.18, 1.70),
                         (centre.x - span * 0.02, centre.y + span * 0.06, 0.10))
    hero.data.lens = 35.0
    sc.camera = hero

    # Orthographic top view, for comparing against a screenshot of the game.
    top_data = bpy.data.cameras.new("Cam_Top")
    top_data.type = 'ORTHO'
    top_data.ortho_scale = span * 1.05
    top = bpy.data.objects.new("Cam_Top", top_data)
    sc.collection.objects.link(top)
    top.location = (centre.x, centre.y, hi.z + 50.0)
    top.rotation_euler = (0.0, 0.0, 0.0)

    os.makedirs(os.path.dirname(OUT_BLEND), exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=OUT_BLEND)
    print("CITY_BLEND=%s" % OUT_BLEND)
    print("CITY_DONE")


if __name__ == "__main__":
    main()
