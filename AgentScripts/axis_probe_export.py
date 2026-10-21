"""Export five tiny marker cubes at known Blender coordinates with the EXACT garment export flags, so
Unity's imported positions reveal the Blender -> Unity axis conversion instead of it being guessed.

    blender --background --factory-startup --python AgentScripts\\axis_probe_export.py

Read the result with AgentScripts\\ReadAxisProbe.cs. The markers are deliberately far apart and all
positive so a sign flip, an axis swap and a uniform scale are each separable from the numbers.
"""

import os
import traceback

import bpy

OUT = r"A:\Zombera\hoodie-roundtrip\axis-probe.fbx"
MARKS = [(0.0, 0.0, 0.0), (1.0, 2.0, 3.0), (11.0, 2.0, 3.0), (1.0, 22.0, 3.0), (1.0, 2.0, 33.0)]


def main():
    bpy.ops.wm.read_homefile(use_empty=True)

    for index, mark in enumerate(MARKS):
        bpy.ops.mesh.primitive_cube_add(size=0.02, location=mark)
        cube = bpy.context.active_object
        cube.name = "M%d" % index
        # Bake rotation+scale into the geometry, keep the LOCATION as the object transform so the
        # exported node position is the marker itself.
        bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)

    bpy.ops.object.select_all(action="SELECT")
    print("exporting %d markers to %s" % (len(MARKS), OUT))
    bpy.ops.export_scene.fbx(
        filepath=OUT,
        use_selection=False,
        object_types={"MESH"},
        global_scale=1.0,
        apply_unit_scale=False,
        apply_scale_options="FBX_SCALE_NONE",
        axis_forward="-Z",
        axis_up="Y",
        use_mesh_modifiers=False,
        add_leaf_bones=False,
        bake_anim=False,
        mesh_smooth_type="OFF",
        path_mode="AUTO",
        embed_textures=False,
    )

    print("markers (blender coords): %s" % (MARKS,))
    print("wrote %s (%d bytes)" % (OUT, os.path.getsize(OUT)))

    # Cold re-read: Blender's own round trip should be identity, which isolates Unity as the only
    # unknown left.
    bpy.ops.wm.read_homefile(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=OUT)
    for obj in sorted((o for o in bpy.data.objects if o.type == "MESH"), key=lambda o: o.name):
        loc = obj.matrix_world.translation
        print("  reimported %-6s world=(%8.4f, %8.4f, %8.4f)" % (obj.name, loc.x, loc.y, loc.z))


try:
    main()
except Exception:
    traceback.print_exc()
    raise
