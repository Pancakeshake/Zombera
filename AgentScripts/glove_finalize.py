"""Finalise the rebuilt glove: unwrap UVs, name the objects, save and export.

    blender -b clothes-fit\gloves\dev\n6.blend --python AgentScripts\glove_finalize.py -- \
        --out clothes-fit\gloves\perfect-glove.blend --fbx clothes-fit\gloves\perfect-glove.fbx

The glove is now the hand's own surface offset 4 mm, so its UVs cannot come from the authored glove - they are
generated. Smart UV Project at a 66-degree angle gives one island per flat region, which is what a retexture
pass needs to paint on without smearing across a seam.
"""

import os
import sys

import bpy


def say(message=""):
    print(message, flush=True)


def options(argv, defaults):
    box = dict(defaults)
    i = 0
    while i < len(argv):
        if argv[i].startswith("--") and i + 1 < len(argv):
            box[argv[i][2:]] = argv[i + 1]
            i += 2
        else:
            i += 1
    return box


def orient_outward(obj, arm):
    """Flip every face whose normal points toward the hand's bone instead of away from it.

    `mesh.normals_make_consistent` was tried first and did not change a single face here: the glove is an OPEN
    shell (open at the cuff), so the operator's inside/outside test has nothing to work with. The one direction
    that is unambiguous for a garment built on a limb is the radial one: a face's normal must have a positive
    dot with the vector from its own nearest bone point to its centre. Measured on the rebuilt glove before
    this: 517 of 1162 faces inward on the female, 521 of 1168 on the male.
    """
    import bmesh
    mw = arm.matrix_world
    bones = arm.data.bones
    segments = []
    for side in ("Left", "Right"):
        for name in [side + "Hand"] + [n for n in bones.keys() if n.startswith(side + "HandFinger")]:
            segments.append((mw @ bones[name].head_local, mw @ bones[name].tail_local))
    matrix = obj.matrix_world
    flip = []
    for poly in obj.data.polygons:
        centre = matrix @ poly.center
        best = None
        for a, b in segments:
            ab = b - a
            denom = ab.dot(ab)
            t = 0.0 if denom < 1e-12 else max(0.0, min(1.0, (centre - a).dot(ab) / denom))
            q = a + ab * t
            distance = (centre - q).length
            if best is None or distance < best[1]:
                best = (q, distance)
        direction = centre - best[0]
        if direction.length < 1e-9:
            continue
        normal = (matrix.to_3x3() @ poly.normal).normalized()
        if normal.dot(direction.normalized()) < 0.0:
            flip.append(poly.index)
    if not flip:
        return 0
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bm.faces.ensure_lookup_table()
    bmesh.ops.reverse_faces(bm, faces=[bm.faces[i] for i in flip])
    bm.to_mesh(obj.data)
    bm.free()
    obj.data.update()
    return len(flip)


def main(argv):
    box = options(argv, {"out": "clothes-fit/gloves/perfect-glove.blend",
                         "fbx": "clothes-fit/gloves/perfect-glove.fbx"})
    keep = [name for name in ("Swat Gloves_M", "Swat Gloves_F") if bpy.data.objects.get(name)]
    if not keep:
        raise SystemExit("no rebuilt glove objects in this file")
    # keep only the glove objects and their meshes, so the file opens on the deliverable
    for obj in list(bpy.data.objects):
        if obj.type == "MESH" and obj.name not in keep:
            bpy.data.objects.remove(obj, do_unlink=True)
    neutral = bpy.data.materials.get("Glove_Base") or bpy.data.materials.new("Glove_Base")
    neutral.use_nodes = True
    shader = neutral.node_tree.nodes.get("Principled BSDF")
    if shader is not None:
        shader.inputs["Base Color"].default_value = (0.05, 0.05, 0.055, 1.0)
        shader.inputs["Roughness"].default_value = 0.55
        shader.inputs["Metallic"].default_value = 0.0
    for name in keep:
        obj = bpy.data.objects[name]
        for modifier in list(obj.modifiers):
            obj.modifiers.remove(modifier)
        for group in list(obj.vertex_groups):
            obj.vertex_groups.remove(group)
        # THE OLD MATERIAL SAMPLES THE OLD ATLAS THROUGH NEW UVs - which renders as white patches and
        # speckle, not as cloth. The mesh is the deliverable; a neutral material makes that obvious.
        obj.data.materials.clear()
        obj.data.materials.append(neutral)
        for poly in obj.data.polygons:
            poly.material_index = 0
        bpy.context.view_layer.objects.active = obj
        for other in bpy.context.selected_objects:
            other.select_set(False)
        obj.select_set(True)
        # ORIENT THE SHELL OUTWARD (see orient_outward): the body's winding is inconsistent and the open cuff
        # defeats `normals_make_consistent`, so each face is judged against its own nearest hand bone.
        arm_name = "Hips_Female" if name.endswith("_F") else "Hips"
        arm = bpy.data.objects.get(arm_name)
        flipped = orient_outward(obj, arm) if arm is not None else -1
        say("      oriented %d face(s) outward on %s" % (flipped, name))
        if not obj.data.uv_layers:
            obj.data.uv_layers.new(name="UVMap")
        bpy.ops.object.mode_set(mode="EDIT")
        bpy.ops.mesh.select_all(action="SELECT")
        bpy.ops.uv.smart_project(angle_limit=1.1519, island_margin=0.01)
        bpy.ops.object.mode_set(mode="OBJECT")
        say("FINAL %-16s verts=%-4d faces=%-4d uv_layers=%d"
            % (name, len(obj.data.vertices), len(obj.data.polygons), len(obj.data.uv_layers)))

    out = os.path.abspath(box["out"])
    os.makedirs(os.path.dirname(out), exist_ok=True)
    # a 596-vertex glove does not need the body's 300 MB of textures carried along as orphans
    for _ in range(3):
        bpy.ops.outliner.orphans_purge(do_local_ids=True, do_linked_ids=True, do_recursive=True)
    bpy.ops.wm.save_as_mainfile(filepath=out)
    say("SAVED %s (%.1f MB)" % (out, os.path.getsize(out) / 1048576.0))
    if box.get("fbx"):
        fbx = os.path.abspath(box["fbx"])
        bpy.ops.export_scene.fbx(filepath=fbx, use_selection=False, apply_scale_options="FBX_SCALE_ALL",
                                 mesh_smooth_type="FACE", add_leaf_bones=False)
        say("EXPORTED %s" % fbx)


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)
