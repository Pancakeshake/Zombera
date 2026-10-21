"""Swap a retopo MESH into a source FBX's existing rig, keeping that rig byte-for-byte.

WHY THIS SHAPE, after a failed attempt at the obvious one.

Rewiring a prefab to point at a separately-exported retopo FBX collapsed every character. The cause was
measured: the source files' armatures carry object scale 0.01 with bones in armature-local units, while the
retopo export used scale 1.0 with bones in metres. Both are valid - they are just different spaces - and a
bone array resolved by name does not fix that. The characters folded into themselves, and a bone-rotation
test passed anyway because it only proves the bind is LIVE, not that the rest pose is right.

This does the opposite of a rewire: it never touches the skeleton. The source FBX's armature is imported,
its mesh is discarded, and the retopo mesh is bound in its place - so bone names, hierarchy, transforms,
scale and bindposes all stay exactly as the shipping assets have them.

Usage:
    blender -b --factory-startup --python scripts/blender/swap_mesh_into_rig.py -- ^
        --source <original.fbx> --retopo <retopo_rigged.blend> --output <out.fbx>
"""
import argparse
import os
import sys

import bpy
from mathutils import Matrix, Vector


def log(m):
    print("[swap] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="swap_mesh_into_rig")
    p.add_argument("--source", required=True, help="the shipping FBX whose rig is kept")
    p.add_argument("--retopo", required=True, help="rigged .blend holding the new mesh + weights")
    p.add_argument("--output", required=True, help="FBX to write")
    return p.parse_args(args)


def world_bounds(obj):
    pts = [obj.matrix_world @ Vector(c) for c in obj.bound_box]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    return lo, hi


def main():
    opts = parse_opts()

    # ---- 1. the source rig, exactly as shipped
    for ob in list(bpy.data.objects):
        bpy.data.objects.remove(ob, do_unlink=True)
    bpy.ops.import_scene.fbx(filepath=opts.source)

    arm = next((o for o in bpy.data.objects if o.type == "ARMATURE"), None)
    old_meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    if arm is None:
        raise SystemExit("no armature in %s" % opts.source)
    if not old_meshes:
        raise SystemExit("no mesh in %s" % opts.source)

    old = old_meshes[0]
    old_lo, old_hi = world_bounds(old)
    log("source rig: armature '%s' bones=%d object_scale=%s"
        % (arm.name, len(arm.data.bones), tuple(round(v, 6) for v in arm.scale)))
    log("  source mesh '%s' verts=%d  world Z[%.4f..%.4f]"
        % (old.name, len(old.data.vertices), old_lo.z, old_hi.z))

    # Record the source material so the swap does not silently untexture the character.
    src_materials = [m for m in old.data.materials if m]
    src_material_names = [m.name for m in src_materials]

    # ---- 2. the retopo mesh, imported as raw data (its own rig is discarded)
    before_import = set(o.name for o in bpy.data.objects)
    with bpy.data.libraries.load(opts.retopo, link=False) as (src, dst):
        wanted = [n for n in src.objects]
        dst.objects = wanted

    new_objs = [o for o in bpy.data.objects if o.name not in before_import]
    new_mesh = next((o for o in new_objs if o.type == "MESH"), None)
    new_arms = [o for o in new_objs if o.type == "ARMATURE"]
    if new_mesh is None:
        raise SystemExit("no mesh in %s" % opts.retopo)

    new_lo, new_hi = world_bounds(new_mesh)
    log("retopo mesh '%s' verts=%d polys=%d groups=%d  world Z[%.4f..%.4f]"
        % (new_mesh.name, len(new_mesh.data.vertices), len(new_mesh.data.polygons),
           len(new_mesh.vertex_groups), new_lo.z, new_hi.z))

    # The retopo's own rig is not used; drop it so its transforms cannot leak into the export.
    for a in new_arms:
        bpy.data.objects.remove(a, do_unlink=True)

    # The retopo mesh must be in the SAME world space as the source mesh, or binding it to the source
    # armature would displace it exactly as a mismatched scale does.
    dz = abs((new_hi.z - new_lo.z) - (old_hi.z - old_lo.z))
    log("  height source=%.4f retopo=%.4f  difference=%.4f"
        % (old_hi.z - old_lo.z, new_hi.z - new_lo.z, dz))
    if dz > 0.05:
        log("  WARNING: heights differ by more than 5 cm; the bind may be displaced")

    # ---- 2b. convert the mesh into the rig's BONE space.
    #
    # World space agreeing is not enough. These files keep their bones in CENTIMETRES inside an armature
    # object scaled 0.01, and their mesh vertices in centimetres too - so the armature modifier, which
    # evaluates bone matrices in armature space, has both sides in the same units. The retopo pipeline
    # produces a mesh in METRES with a unit-scale armature. Binding one to the other leaves the bones'
    # rest-to-pose deltas 100x too small to move anything: measured, posing LeftUpLeg moved 0 of 749
    # vertices while world heights matched to 0.3 mm.
    #
    # So the mesh DATA is scaled into the bone space. The object transform is untouched, so world position
    # and apparent size are unchanged; only the units the vertices are expressed in change.
    bone_space_scale = arm.matrix_world.to_scale()
    factor = 1.0 / bone_space_scale.x if bone_space_scale.x else 1.0
    if abs(factor - 1.0) > 1e-4:
        new_mesh.data.transform(Matrix.Scale(factor, 4))
        new_mesh.data.update()
        log("  scaled mesh data by %.4f to match the rig's bone space (armature scale %.4f)"
            % (factor, bone_space_scale.x))

    # Bind. `matrix_parent_inverse` is set to IDENTITY deliberately: the mesh data is scaled up by
    # 1/armature_scale and the armature's own transform scales it straight back down, so world position is
    # preserved exactly. Reusing the armature's inverse here would cancel that and leave the vertices 100x
    # out, which is how the previous attempt reported a 123 m tall world position for a 1.7 m character.
    # ---- 3. bind the retopo mesh to the source rig, discarding the source mesh
    bpy.ops.object.select_all(action="DESELECT")
    bpy.data.objects.remove(old, do_unlink=True)

    # Keep the source material so the character stays textured through the swap.
    if src_materials:
        new_mesh.data.materials.clear()
        for m in src_materials:
            new_mesh.data.materials.append(m)
        log("  material kept: %s" % ", ".join(src_material_names))
    else:
        log("  WARNING: the source mesh had no material to carry over")

    # matrix_parent_inverse is IDENTITY deliberately: the mesh data was scaled up by 1/armature_scale and
    # the armature's own transform scales it straight back down, so world position is preserved exactly.
    # Using the armature's inverse here would cancel that and leave the vertices 100x out.
    new_mesh.parent = arm
    new_mesh.matrix_parent_inverse = Matrix.Identity(4)
    for m in list(new_mesh.modifiers):
        if m.type == "ARMATURE":
            new_mesh.modifiers.remove(m)
    mod = new_mesh.modifiers.new("Armature", "ARMATURE")
    mod.object = arm

    bpy.context.view_layer.update()
    lo2, hi2 = world_bounds(new_mesh)
    log("  after bind: world Z[%.4f..%.4f] height=%.4f (source %.4f)"
        % (lo2.z, hi2.z, hi2.z - lo2.z, old_hi.z - old_lo.z))
    if abs((hi2.z - lo2.z) - (old_hi.z - old_lo.z)) > 0.05:
        log("  WARNING: height moved away from the source's; the parenting maths is wrong")

    bpy.context.view_layer.update()

    # ---- 4. verify the bind before exporting: does posing move this mesh?
    probe = arm.pose.bones.get("LeftUpLeg")
    moved = -1
    if probe is not None:
        saved = probe.matrix_basis.copy()
        depsgraph = bpy.context.evaluated_depsgraph_get()
        ev = new_mesh.evaluated_get(depsgraph)
        v0 = [v.co.copy() for v in ev.to_mesh().vertices]
        ev.to_mesh_clear()

        probe.matrix_basis = saved @ Matrix.Rotation(0.6, 4, "X")
        bpy.context.view_layer.update()
        depsgraph = bpy.context.evaluated_depsgraph_get()
        ev = new_mesh.evaluated_get(depsgraph)
        v1 = [v.co.copy() for v in ev.to_mesh().vertices]
        ev.to_mesh_clear()

        probe.matrix_basis = saved
        bpy.context.view_layer.update()

        moved = sum(1 for a, b in zip(v0, v1) if (a - b).length > 1e-4)
        log("  bind test: posing LeftUpLeg moved %d/%d vertices" % (moved, len(v0)))
        if moved == 0:
            raise SystemExit("bind is inert - posing the rig does not move the mesh")

    lo, hi = world_bounds(new_mesh)
    log("  final: world Z[%.4f..%.4f] height=%.4f" % (lo.z, hi.z, hi.z - lo.z))

    # ---- 5. export, selecting only the mesh and its armature
    bpy.ops.object.select_all(action="DESELECT")
    arm.select_set(True)
    new_mesh.select_set(True)
    bpy.context.view_layer.objects.active = new_mesh
    bpy.ops.export_scene.fbx(
        filepath=opts.output,
        use_selection=True,
        object_types={"MESH", "ARMATURE"},
        apply_scale_options="FBX_SCALE_NONE",
        global_scale=1.0,
        axis_forward="-Z",
        axis_up="Y",
        add_leaf_bones=False,
        bake_anim=False,
        path_mode="AUTO",
        embed_textures=False,
        use_mesh_modifiers=False,
        use_armature_deform_only=False,
    )
    log("WROTE %s (%.1f KB)" % (opts.output, os.path.getsize(opts.output) / 1024.0))
    log("DONE_SWAP")


main()
