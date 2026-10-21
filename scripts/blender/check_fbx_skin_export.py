"""Check an FBX export round-trip: does the exported file still carry the armature and the skin weights?

`assemble_retopo_export.py` exported a rigged mesh and the re-import came back with `vgroups=0` - no
skinning at all. That is the difference between a character that animates and a static prop, and it is
silent: the FBX opens, the mesh looks right, and nothing is weighted.

This separates the two possible causes: the export call, or the file being exported. It reports the source
blend first, then exports with the settings the project's own exporters use, and re-imports.

Usage:
    blender -b --factory-startup --python scripts/blender/check_fbx_skin_export.py -- ^
        --blend <rigged.blend> --object char1 --fbx <out.fbx>
"""
import argparse
import sys

import bpy


def log(m):
    print("[skin] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="check_fbx_skin_export")
    p.add_argument("--blend", required=True)
    p.add_argument("--object", default=None)
    p.add_argument("--fbx", required=True)
    return p.parse_args(args)


def describe(label):
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    arms = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    log("%s: %d mesh(es), %d armature(s)" % (label, len(meshes), len(arms)))
    for a in arms:
        log("   armature '%s' bones=%d scale=%s"
            % (a.name, len(a.data.bones), tuple(round(v, 4) for v in a.scale)))
    for m in meshes:
        weighted = sum(1 for v in m.data.vertices if any(g.weight > 0 for g in v.groups))
        mods = [(md.type, getattr(md, "object", None).name if getattr(md, "object", None) else "-")
                for md in m.modifiers]
        parent = m.parent.name if m.parent else "-"
        log("   mesh '%s' verts=%d vgroups=%d weighted=%d/%d parent=%s modifiers=%s"
            % (m.name, len(m.data.vertices), len(m.vertex_groups), weighted,
               len(m.data.vertices), parent, mods))


def main():
    opts = parse_opts()

    bpy.ops.wm.open_mainfile(filepath=opts.blend)
    log("=== SOURCE BLEND ===")
    describe("source")

    obj = bpy.data.objects.get(opts.object) if opts.object else None
    if obj is None:
        obj = next((o for o in bpy.data.objects if o.type == "MESH"), None)
    if obj is None:
        raise SystemExit("no mesh")

    # The project's other exporters pass these; the ones that matter for skinning are
    # use_armature_deform_only / add_leaf_bones / bake_anim, plus selecting BOTH objects so the
    # exporter can see the armature as the deformer.
    arm = obj.find_armature()
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    if arm is not None:
        arm.select_set(True)
        log("armature found via modifier: '%s'" % arm.name)
    else:
        log("NO armature found via the mesh's modifiers - skinning cannot export")
    bpy.context.view_layer.objects.active = obj

    bpy.ops.export_scene.fbx(
        filepath=opts.fbx,
        use_selection=True,
        object_types={"MESH", "ARMATURE"},
        apply_scale_options="FBX_SCALE_NONE",
        global_scale=1.0,
        axis_forward="-Z",
        axis_up="Y",
        add_leaf_bones=False,
        bake_anim=False,
        use_mesh_modifiers=False,      # do NOT apply the armature modifier away
        use_armature_deform_only=False,
    )
    log("exported %s" % opts.fbx)

    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o, do_unlink=True)
    bpy.ops.import_scene.fbx(filepath=opts.fbx)
    log("")
    log("=== RE-IMPORTED ===")
    describe("round-trip")
    log("DONE_SKIN")


main()
