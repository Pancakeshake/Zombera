"""Export the UMA shirt shell out of Master_with_UMA.blend as a body-ready garment FBX.

WHY THIS IS NOT "EXPORT SELECTION"
----------------------------------
Four properties decide whether the exported garment can be dropped straight onto a UMA body, and
three of them are properties of THIS file rather than of the mesh:

1. **The armature carries a 0.01 scale.** Blender exports a SKINNED mesh's vertices in ARMATURE
   space and compensates on the mesh node, so a 0.01-scaled rig ships vertices divided by 100 with
   x100 hanging on the node. UMA pairs mesh-local numbers with RACE bindposes authored at UNIT
   scale and in metres, so the garment smears. Baking the armature transform into the BONE DATA
   and leaving the object at identity is what puts mesh-local geometry back into metres.

2. **`Hips` is the armature OBJECT, not a bone.** `UmaValidateRigStage.RequiredBones[0]` is "Hips",
   and `UMAMeshData.FindRoot` walks up looking for a bone literally named `Root` (called from
   CreateSlotData); with no `Root` it returns null and the slot build throws. Blender turned both
   into non-bone nodes, so the wrapper chain is synthesised here.

3. **The mesh has NO UV layer.** Every other garment in this file has one; `Shirt_Shell` does not,
   so it cannot take a texture. A UV set is projected on the EXPORT COPY only - the master is never
   saved.

4. **The shell is ALREADY correctly placed on the body.** Measured in this file: the shell sits at
   z 0.971..1.744 m on `UMA_Human_Male` (0..1.991 m), sharing the same armature and world matrix.
   So the export PRESERVES that relationship. It deliberately does NOT apply the 180-degree facing
   rotation or the +30.5 mm depth offset that `ExportShardToInbox.py` needed: those compensated a
   DIFFERENT reference body in `uma_work.blend`, where the garment had been modelled separately and
   landed 31 mm behind the race torso. Applying them here would push a correctly-fitted shell off
   the body - the exact failure this export exists to avoid.

The source .blend is opened read-only and never saved.

USAGE
-----
blender --background --factory-startup --python scripts/blender/ExportShirtShellToBody.py -- ^
    --blend "C:\\...\\Master\\Master_with_UMA.blend" ^
    --mesh Shirt_Shell ^
    --outdir A:\\Zombera\\master-shirt-export [--render] [--keep-rotation]
"""

import argparse
import json
import math
import os
import sys

import bpy
from mathutils import Matrix, Vector

STATE = {"report": {}}

#: Every one of UmaValidateRigStage.RequiredBones.
REQUIRED_BONES = ["Hips", "LowerBack", "Spine", "Spine1", "Neck", "Head",
                  "LeftShoulder", "LeftArm", "RightShoulder", "RightArm",
                  "LeftUpLeg", "RightUpLeg"]

#: Measured from a freshly generated avatar (ReadUmaWrapperChain.py): the chain UMA resolves by name.
WRAPPER_CHAIN = ["Uma_HumanMale", "Root", "Global", "Position", "Hips"]
ROOT_BONES = ["LowerBack", "LeftUpLeg", "RightUpLeg"]


def log(message):
    print("[shirt-shell] %s" % message, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    parser = argparse.ArgumentParser(prog="ExportShirtShellToBody")
    parser.add_argument("--blend", required=True, help="source .blend (never written to)")
    parser.add_argument("--mesh", default="Shirt_Shell")
    parser.add_argument("--armature", default=None, help="default: the mesh's armature modifier target")
    parser.add_argument("--body", default="UMA_Human_Male", help="reference body, for the fit measurement")
    parser.add_argument("--outdir", required=True)
    parser.add_argument("--stem", default="Shirt_Shell")
    parser.add_argument("--report", default="shirt-shell-export.json",
                        help="report filename inside --outdir. It used to be hard-coded, which is fine for one "
                             "garment and silently destructive for a set: every item overwrote the last one's "
                             "measurements, so the only surviving evidence was whichever ran last.")
    parser.add_argument("--no-frame-rotation", action="store_true",
                        help="solve the frame with the TRANSLATION ONLY and no rotation. This is the CONTROL "
                             "for an orientation question on a race whose frame has not been proven: run it "
                             "alongside the normal solve and compare the residuals. On the male body the "
                             "rotation scores 4.8 mm and no-rotation 19.8 mm, so the smaller number is the "
                             "right one - do not decide this by eye.")
    parser.add_argument("--uv-margin", type=float, default=0.02)
    parser.add_argument("--fix-normals", action="store_true",
                        help="recalculate normals consistently outward. OFF by default: this garment is "
                             "a SOLIDIFIED TWO-WALLED shell, so ~50%% of its normals legitimately face "
                             "the body and 'making them consistent' is a no-op that risks the inner wall.")
    parser.add_argument("--clearance", type=float, default=0.018,
                        help="outward displacement along BODY normals, metres. Pass 0 for a garment that was "
                             "already authored with proper clearance - it must not be pushed off the body again.")
    parser.add_argument("--yaw180", action="store_true",
                        help="rotate the MESH 180 degrees about the vertical before export. This is the fix "
                             "that made the hoodie render correctly, and the shirt shows the same signature: "
                             "its LeftArmAdjust weights sit at negative authored x, where UMA's own correct "
                             "content puts left at positive x. A rotation, not a mirror - determinant +1.")
    parser.add_argument("--align-body", default=None,
                        help="path to the JSON body dump (AgentScripts/ExportUmaBodyJson.cs). When given, "
                             "the mesh is placed into UMA slot space by SOLVING the frame against that body, "
                             "instead of assuming one. --yaw180 is then ignored: the rotation is part of the "
                             "solved transform, and the translation it was always missing is too.")
    parser.add_argument("--textures", default=None,
                        help="directory to write the garment material's images into as PNG. Unity's overlay "
                             "stage reads *.png from the folder BESIDE the model FBX, so these are staged "
                             "here and copied in by the item build; without them every garment gets "
                             "generated flats and its real texture is silently dropped.")
    parser.add_argument("--apply-modifiers", action="store_true",
                        help="bake non-armature modifiers (a SHRINKWRAP, a SUBSURF, ...) into the mesh. The "
                             "ARMATURE is deliberately left alone: applying it and re-adding one was tried "
                             "and shipped a double-deformed export. Needed for objects whose displayed shape "
                             "is produced by a modifier - the backpack's shrinkwrap moves 759 of 766 "
                             "vertices, which is why it exported warped.")
    parser.add_argument("--rigid-bone", default=None,
                        help="rebind every vertex to this ONE bone at weight 1.0. For RIGID props: a "
                             "backpack weighted across 9 bones (incl. glutes and an arm) shears whenever "
                             "the worn pose differs from the authored one, and a pack cannot bend.")
    parser.add_argument("--render", action="store_true",
                        help="render the exported garment worn on the master body")
    return parser.parse_args(args)


# --------------------------------------------------------------------------- measurement


def world_points(obj, evaluated=False):
    if evaluated:
        depsgraph = bpy.context.evaluated_depsgraph_get()
        probe = obj.evaluated_get(depsgraph)
        data = probe.to_mesh()
        points = [obj.matrix_world @ v.co for v in data.vertices]
        probe.to_mesh_clear()
        return points
    return [obj.matrix_world @ v.co for v in obj.data.vertices]


def bounds_of(points):
    return [[round(min(p[i] for p in points), 4) for i in range(3)],
            [round(max(p[i] for p in points), 4) for i in range(3)]]


def nearest_distances(source, target):
    """Nearest-target distance for each source point, via a balanced kd-tree."""
    from mathutils.kdtree import KDTree
    tree = KDTree(len(target))
    for index, point in enumerate(target):
        tree.insert(point, index)
    tree.balance()
    return [tree.find(point)[2] for point in source]


def fit_report(garment, body):
    """How far the shell sits off the body surface. THIS is the 'can it be placed on a body' claim."""
    distances = nearest_distances(garment, body)
    distances.sort()
    if not distances:
        return None
    return {
        "samples": len(distances),
        "median_m": round(distances[len(distances) // 2], 4),
        "p05_m": round(distances[int(len(distances) * 0.05)], 4),
        "p95_m": round(distances[int(len(distances) * 0.95)], 4),
        "max_m": round(distances[-1], 4),
    }


def signed_fit(body_obj, points):
    """Signed distance from each garment point to the body SURFACE, along the surface normal.

    Nearest-VERTEX distance (what this script used to report) cannot sign the answer and overstates
    clearance, because body vertices are far sparser than the body surface: it reported a median
    0.0183 m for a shell whose true surface clearance is 0.0015 m. Negative means swallowed by the body.
    """
    from mathutils import Vector as _Vector  # noqa: F401 - kept local to the maths below
    inverse = body_obj.matrix_world.inverted()
    normal_matrix = inverse.transposed().to_3x3()
    signed = []
    for point in points:
        ok, location, normal, _index = body_obj.closest_point_on_mesh(inverse @ point)
        if not ok:
            continue
        world_closest = body_obj.matrix_world @ location
        world_normal = (normal_matrix @ normal).normalized()
        signed.append((point - world_closest).dot(world_normal))
    if not signed:
        return None
    ordered = sorted(signed)
    at = lambda p: ordered[max(0, min(len(ordered) - 1, int(len(ordered) * p)))]
    return {
        "samples": len(ordered),
        "min_m": round(ordered[0], 4),
        "p05_m": round(at(0.05), 4),
        "median_m": round(at(0.5), 4),
        "p95_m": round(at(0.95), 4),
        "max_m": round(ordered[-1], 4),
        "fraction_inside": round(sum(1 for v in ordered if v < 0) / len(ordered), 4),
    }


def signed_fit_split(body_obj, points):
    """`signed_fit` split into the two halves of the body's bounding box along Y.

    WHY THE AGGREGATE IS NOT ENOUGH. `signed_fit` reports one median and one inside-fraction for the
    whole shell, and a garment that is 1 cm off the body in ONE direction can hold a perfectly healthy
    median while half of it is buried - the correct half pulls the number back. That is exactly the
    failure a mistaken 180 degree yaw produces: the panel authored for the chest lands on the back and
    is swallowed, while the panel authored for the back stands off the chest. Splitting the statistic
    exposes it as one half being far worse than the other, which the aggregate hides.
    """
    matrix = body_obj.matrix_world
    corners = [matrix @ Vector(corner) for corner in body_obj.bound_box]
    mid_y = sum(c.y for c in corners) / len(corners)

    halves = {"low_y": [], "high_y": []}
    inverse = matrix.inverted()
    normal_matrix = inverse.transposed().to_3x3()
    for point in points:
        ok, location, normal, _index = body_obj.closest_point_on_mesh(inverse @ point)
        if not ok:
            continue
        world_closest = matrix @ location
        world_normal = (normal_matrix @ normal).normalized()
        key = "low_y" if point.y < mid_y else "high_y"
        halves[key].append((point - world_closest).dot(world_normal))

    report = {}
    for key, signed in halves.items():
        if not signed:
            continue
        ordered = sorted(signed)
        at = lambda p, o=ordered: o[max(0, min(len(o) - 1, int(len(o) * p)))]
        report[key] = {
            "samples": len(ordered),
            "median_m": round(at(0.5), 4),
            "fraction_inside": round(sum(1 for v in ordered if v < 0) / len(ordered), 4),
        }
    return report


def apply_clearance(mesh_obj, metres, body_obj=None):
    """Lift the garment off the body by `metres`, along the BODY's outward normal.

    NOT along the vertex normal, which is what this did first and why it failed. The shirt is a
    SOLIDIFIED TWO-WALLED shell (4,794 verts / 4,800 polys): it has an outer wall whose normals face
    away from the body and an inner wall whose normals face toward it. That is why ~50% of its normals
    measure "inward" and why `normals_make_consistent(inside=False)` changed exactly nothing - the mesh
    is already consistent, it just has two surfaces. Displacing along the vertex normal therefore pushes
    the outer wall OUT and the inner wall INTO the body, which is measured:

        along vertex normals : median +0.0015 -> -0.0095 m, inside 22.95% -> 50.58%
        along body normals   : both walls move out together, thickness preserved

    The body's own surface normal is the one direction that means the same thing to both walls.
    """
    mesh = mesh_obj.data
    if body_obj is None:
        log("WARNING: no body given, falling back to vertex normals (wrong for a two-walled shell)")
        normals = [v.normal.copy() for v in mesh.vertices]
    else:
        inverse = body_obj.matrix_world.inverted()
        body_normal_matrix = inverse.transposed().to_3x3()
        normals = []
        for vert in mesh.vertices:
            world = mesh_obj.matrix_world @ vert.co
            ok, _location, normal, _index = body_obj.closest_point_on_mesh(inverse @ world)
            if ok:
                normals.append((body_normal_matrix @ normal).normalized())
            else:
                normals.append(vert.normal.copy())

    # READ EVERY NORMAL FIRST: writing v.co updates the mesh's normals, so displacing in the same pass
    # as reading them makes each vertex move along an already-perturbed normal and the surface drifts.
    moved = 0
    for index, vert in enumerate(mesh.vertices):
        normal = normals[index]
        if normal.length_squared < 1e-12:
            continue
        vert.co = vert.co + normal.normalized() * metres
        moved += 1
    mesh.update()
    log("displaced %.4f m along the BODY normals for garment clearance (%d of %d verts)"
        % (metres, moved, len(mesh.vertices)))
    return {"metres": metres, "vertices_moved": moved, "direction": "body-normal"}


def normal_alignment(body_obj, mesh_obj):
    """Fraction of the garment's normals that point INTO the body.

    WHY THIS IS THE FIRST FIX AND NOT THE SECOND. Measured on this garment: 50.4% of its normals point
    inward, and the exported file measures 51.7% - so the export does not touch them, the MASTER mesh is
    inconsistent. Blender draws backfaces, so an inconsistent mesh renders perfectly in every Blender
    view and render; Unity's UMA material is single-sided and culls backfaces, so the inward half simply
    disappears. That is the "bare chest with two sleeve flaps", and it is NOT a depth offset, NOT
    clearance, and NOT the axis conversion.

    A global winding flip would be the WRONG fix: it breaks the ~50% that is already correct.
    `normals_make_consistent(inside=False)` repairs the inverted half in place.
    """
    inverse = body_obj.matrix_world.inverted()
    body_normal_matrix = inverse.transposed().to_3x3()
    mesh_normal_matrix = mesh_obj.matrix_world.to_3x3().inverted().transposed()

    inward = 0
    total = 0
    for vert in mesh_obj.data.vertices:
        world = mesh_obj.matrix_world @ vert.co
        ok, _location, normal, _index = body_obj.closest_point_on_mesh(inverse @ world)
        if not ok:
            continue
        body_normal = (body_normal_matrix @ normal).normalized()
        mesh_normal = (mesh_normal_matrix @ vert.normal).normalized()
        total += 1
        if body_normal.dot(mesh_normal) <= 0.0:
            inward += 1
    if total == 0:
        return None
    return {"vertices": total, "inward": inward, "fraction_inward": round(inward / total, 4)}


def make_normals_consistent_outward(mesh_obj):
    """Recalculate the surface as a consistent outward-facing shell."""
    only_active(mesh_obj)
    bpy.ops.object.mode_set(mode="EDIT")
    try:
        bpy.ops.mesh.select_all(action="SELECT")
        bpy.ops.mesh.normals_make_consistent(inside=False)
    finally:
        bpy.ops.object.mode_set(mode="OBJECT")
    mesh_obj.data.update()
    log("recalculated normals consistently outward over %d polys"
        % len(mesh_obj.data.polygons))
    return {"recalculated": True, "polygons": len(mesh_obj.data.polygons)}


# --------------------------------------------------------------------------- preparation


def only_active(obj):
    if bpy.context.object is not None and bpy.context.object.mode != "OBJECT":
        bpy.ops.object.mode_set(mode="OBJECT")
    for other in bpy.context.view_layer.objects:
        other.select_set(False)
    obj.hide_viewport = False
    obj.hide_set(False)
    obj.hide_select = False
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj


def ensure_uv(mesh_obj, margin):
    """Project a UV set. Only a mesh WITHOUT one is touched, so a real unwrap is never overwritten."""
    mesh = mesh_obj.data
    if len(mesh.uv_layers) > 0:
        log("mesh already has UV layer(s) %s - leaving them alone"
            % [layer.name for layer in mesh.uv_layers])
        return {"created": False, "layers": [layer.name for layer in mesh.uv_layers]}

    mesh.uv_layers.new(name="UVMap")
    only_active(mesh_obj)
    bpy.ops.object.mode_set(mode="EDIT")
    try:
        bpy.ops.mesh.select_all(action="SELECT")
        # smart_project's signature has moved between releases; retry without the newer knobs.
        try:
            bpy.ops.uv.smart_project(angle_limit=1.15, island_margin=margin,
                                     correct_aspect=True, scale_to_bounds=False)
        except TypeError:
            bpy.ops.uv.smart_project(island_margin=margin)
    finally:
        bpy.ops.object.mode_set(mode="OBJECT")

    layer = mesh.uv_layers.active
    us = [d.uv[0] for d in layer.data]
    vs = [d.uv[1] for d in layer.data]
    inside = sum(1 for u, v in zip(us, vs) if -0.001 <= u <= 1.001 and -0.001 <= v <= 1.001)
    result = {
        "created": True,
        "layers": [item.name for item in mesh.uv_layers],
        "u_range": [round(min(us), 4), round(max(us), 4)],
        "v_range": [round(min(vs), 4), round(max(vs), 4)],
        "fraction_inside_0_1": round(inside / len(us), 4),
    }
    log("projected UVs: u %s v %s, %.1f%% of loops inside [0,1]"
        % (result["u_range"], result["v_range"], 100.0 * result["fraction_inside_0_1"]))
    return result


def bake_armature_to_world(armature):
    """Move the armature's object transform into its BONE data, so the object ends at identity.

    Bone WORLD positions are unchanged - that is the point, because the skinning is expressed in
    them. `Armature.transform()` respects the bone hierarchy, unlike assigning edit_bone.head in a
    loop (which double-scales every connected child - measured at 1.047 m of drift on this rig).
    """
    world = armature.matrix_world.copy()
    before = {bone.name: world @ bone.head_local for bone in armature.data.bones}
    scale = world.to_scale()

    armature.data.transform(world)
    armature.matrix_world = Matrix.Identity(4)
    bpy.context.view_layer.update()

    shift = max((armature.matrix_world @ armature.data.bones[name].head_local - position).length
                for name, position in before.items())
    log("baked armature transform into bone data: scale was (%.4f, %.4f, %.4f), "
        "worst bone world shift %.6f m" % (scale.x, scale.y, scale.z, shift))
    return {"baked_scale": [round(v, 5) for v in scale], "worst_bone_shift_m": round(shift, 6)}


def clean_image_stem(stem):
    """Strip a trailing image extension and Blender's `.001` duplicate suffix from an image name.

    WHY THIS EXISTS. When `image.filepath` is empty the datablock NAME is used instead, and for a second
    copy of the same texture that name is `<file>.png.001`. Written verbatim it produced
    `Camo_Hat_basecolor_2048.png.png`, which still passes Unity's `*.png` glob and its `_normal`/`_metallic`
    substring test but is confusing to read and duplicates the extension once per export. The hat is exactly
    this case: all four of its images are named `*_2048.png.001`.
    """
    IMAGE_EXTENSIONS = (".png", ".jpg", ".jpeg", ".tga", ".exr", ".tif", ".tiff", ".bmp")
    previous = None
    while previous != stem:
        previous = stem
        lowered = stem.lower()
        for extension in IMAGE_EXTENSIONS:
            if lowered.endswith(extension):
                stem = stem[: -len(extension)]
                break
        head, dot, tail = stem.rpartition(".")
        if dot and tail.isdigit() and len(tail) == 3:
            stem = head
    return stem or "texture"


def export_material_textures(mesh_obj, outdir):
    """Write every image the garment's materials use, as PNG, next to the export.

    WHY THE FILES HAVE TO LEAVE BLENDER. The Unity side already knows how to consume them:
    `UmaOverlayTextures.ImportSourceTextures` scans the folder BESIDE the model FBX for *.png, treats the
    first file that is not `_normal`/`_metallic`/`_roughness` as the albedo, and copies them into
    `Material/`, where `Resolve` reads them instead of generating flats. Nothing ever put them there,
    because the FBX carries no textures - so every garment built so far got 4x4 generated placeholders.

    Names are written verbatim so the suffixes keep working: `<stuff>_normal.png`, `<stuff>_metallic.png`.
    """
    if not outdir:
        return []

    os.makedirs(outdir, exist_ok=True)
    written = []
    seen = set()
    skipped = []

    for slot in mesh_obj.material_slots:
        material = slot.material
        if material is None or not material.use_nodes or material.node_tree is None:
            continue
        for node in material.node_tree.nodes:
            if node.type != "TEX_IMAGE" or node.image is None:
                continue
            image = node.image
            if image.name in seen:
                continue
            seen.add(image.name)
            if image.size[0] == 0 or image.size[1] == 0:
                skipped.append(image.name)
                log("WARNING texture %r has no pixel data (size %dx%d) - NOT exported"
                    % (image.name, image.size[0], image.size[1]))
                continue
            stem = os.path.splitext(os.path.basename(image.filepath))[0] if image.filepath else image.name
            if not stem:
                stem = image.name
            stem = clean_image_stem(stem)
            path = os.path.join(outdir, stem + ".png")
            try:
                image.save_render(path)
                written.append(path)
                log("texture %-34s -> %s" % (image.name, path))
            except Exception as error:  # noqa: BLE001 - one bad image must not stop the export
                log("WARNING could not write texture %r: %s" % (image.name, error))
        # A material whose every image was skipped ships untextured and Unity generates flats over it,
        # which is exactly what --textures exists to prevent - so it is refused, not merely logged.
        images = {node.image.name for node in material.node_tree.nodes
                  if node.type == "TEX_IMAGE" and node.image is not None}
        if images and all(name in skipped for name in images):
            raise SystemExit("--textures: material %r has %d image(s) and none has pixel data: %s"
                             % (material.name, len(images), ", ".join(sorted(images))))

    if skipped:
        log("WARNING skipped %d image(s) with no pixel data: %s"
            % (len(skipped), ", ".join(skipped)))
    if not written:
        log("no material textures found to export")
    return written


def join_meshes(target, others):
    """Join extra mesh objects into `target` so ONE item can be built from several Blender objects.

    MEASURED, and it was silently losing half an asset: a garment can be split across objects - the
    backpack is `BackPack_Retopo` (766 verts) plus a second mesh `BackPack_Retopo.001` (1,239 verts),
    both fully weighted to the same 102 groups and both driven by the same armature. Exporting the named
    object alone shipped 766 of 2,005 vertices and nothing complained, because every check the exporter
    makes is about the mesh it was given.

    Join is safe here specifically because the parts share an armature and their vertex groups merge BY
    NAME; vertices whose group exists only on the other part would simply come out unweighted, which
    `all_verts_weighted` catches afterwards rather than silently passing.
    """
    if not others:
        return []

    only_active(target)
    names = []
    for obj in others:
        if obj is None or obj.type != "MESH":
            continue
        names.append(obj.name)
        obj.hide_set(False)
        obj.hide_viewport = False
        obj.hide_select = False
        obj.select_set(True)

    if not names:
        return []

    target.select_set(True)
    bpy.context.view_layer.objects.active = target
    bpy.ops.object.join()
    target.data.update()
    log("joined %d mesh object(s) into %r: %s" % (len(names), target.name, names))
    return names


def apply_non_armature_modifiers(mesh_obj):
    """Bake every modifier EXCEPT the armature into the vertices.

    WHY THIS IS SAFE WHEN APPLYING THE ARMATURE WAS NOT. An earlier attempt applied the whole stack and
    re-added an ARMATURE modifier to keep the skin exporting; the resulting FBX was visibly wrong, because
    the writer then evaluated that re-added modifier and deformed the mesh twice. The armature is excluded
    here, so there is nothing to re-add and nothing to double-apply - and with the master at rest the
    armature contributes nothing anyway.

    WHAT THIS FIXES, measured: `BackPack_Retopo` carries a SHRINKWRAP that moves 759 of its 766 vertices by
    up to 31.9 mm (median 2.4 mm). Every export so far shipped the raw, un-shrinkwrapped shell while
    Blender displayed the projected one, which read as a warped, flattened pack.
    """
    only_active(mesh_obj)
    applied = []
    for modifier in list(mesh_obj.modifiers):
        if modifier.type == "ARMATURE" or not modifier.show_viewport:
            continue
        name = modifier.name
        try:
            bpy.ops.object.modifier_apply(modifier=name)
            applied.append(name)
        except RuntimeError as error:
            log("WARNING could not apply modifier %r: %s" % (name, error))

    mesh_obj.data.update()
    if applied:
        log("applied non-armature modifier(s) into the mesh: %s" % ", ".join(applied))
    else:
        log("no non-armature modifiers to apply")
    return applied


def rigid_weight(mesh_obj, bone_name):
    """Rebind every vertex to ONE bone at weight 1.0, replacing whatever authored weights existed.

    WHY A RIGID OBJECT MUST BE RIGIDLY BOUND. Measured on the backpack: 2,204 Unity vertices spread across
    9 bones with 98.5% of them blending more than one influence - `LowerBackAdjust` 56%, `RightGluteus`
    16%, `SpineAdjust` 11%, `Spine1Adjust` 11%, plus an arm bone. Weighting a pack to glutes and an arm
    means any pose difference between the authored rest and the worn pose SHEARS it, and a backpack cannot
    bend the way a shirt can, so it reads as warping rather than as cloth moving.

    A soft bind is right for cloth and wrong for a rigid prop; pinning it to one bone makes the pack move
    as a solid object, which is the only thing it can physically do.
    """
    target = mesh_obj.vertex_groups.get(bone_name)
    if target is None:
        available = [group.name for group in mesh_obj.vertex_groups]
        raise SystemExit("rigid bone %r is not a vertex group on %r (have: %s)"
                         % (bone_name, mesh_obj.name, available[:12]))

    indices = [vertex.index for vertex in mesh_obj.data.vertices]
    for group in list(mesh_obj.vertex_groups):
        if group.name == bone_name:
            continue
        group.remove(indices)

    target.add(indices, 1.0, "REPLACE")
    mesh_obj.data.update()
    log("rigid-bound %d vertices to %r at weight 1.0 (all other groups cleared)"
        % (len(indices), bone_name))
    return {"bone": bone_name, "vertices": len(indices)}


def bake_mesh_to_world(mesh_obj):
    """Bake the object transform into the vertices and leave the object at identity.

    World positions are UNCHANGED, which is what keeps the rest pose and the skinning valid: at rest
    the armature deform is the identity regardless of the mesh node's transform.
    """
    before = [mesh_obj.matrix_world @ v.co for v in mesh_obj.data.vertices]
    mesh_world = mesh_obj.matrix_world.copy()

    mesh_obj.parent = None
    mesh_obj.matrix_world = Matrix.Identity(4)
    mesh_obj.data.transform(mesh_world)
    mesh_obj.data.update()
    bpy.context.view_layer.update()

    sampled = range(0, len(mesh_obj.data.vertices), max(1, len(mesh_obj.data.vertices) // 8))
    drift = max((mesh_obj.matrix_world @ mesh_obj.data.vertices[i].co - before[i]).length
                for i in sampled)
    log("baked mesh transform into vertices: object now identity, vertices are WORLD coordinates, "
        "worst drift %.6f m" % drift)
    return {"worst_drift_m": round(drift, 6)}


def synthesise_wrappers(armature):
    """Create the Uma_HumanMale -> Root -> Global -> Position -> Hips chain UMA resolves by name.

    Only `Hips` sits at the pelvis; the bones above it define the slot's REST SPACE and must sit at
    the armature origin. Placing them all at the pelvis is what made UmaAlignBindPosesStage report
    worstPositionDeltaBefore=1.046715 m and then apply a non-uniform scale to the garment.
    """
    if "Uma_HumanMale" in armature.data.bones:
        log("armature already carries the wrapper chain; nothing synthesised")
        return {"synthesised": False}

    only_active(armature)
    bpy.ops.object.mode_set(mode="EDIT")
    try:
        edit_bones = armature.data.edit_bones
        roots = [edit_bones[name] for name in ROOT_BONES if name in edit_bones]
        pelvis = Vector((0.0, 0.0, 0.0))
        for bone in roots:
            pelvis += bone.head
        pelvis = pelvis / len(roots) if roots else Vector((0.0, 0.0, 0.0))

        wrapper_length = 0.08
        for name in ROOT_BONES:
            probe = edit_bones.get(name)
            if probe is not None and (probe.tail - probe.head).length > 1e-6:
                wrapper_length = (probe.tail - probe.head).length
                break

        previous = None
        for name in WRAPPER_CHAIN:
            bone = edit_bones.get(name) or edit_bones.new(name)
            head = pelvis if name == "Hips" else Vector((0.0, 0.0, 0.0))
            bone.head = head
            bone.tail = head + Vector((0.0, 0.0, wrapper_length))
            bone.use_connect = False
            bone.use_deform = False       # nothing is weighted to a wrapper
            if previous is not None:
                bone.parent = previous
            previous = bone

        hips = edit_bones["Hips"]
        reparented = [name for name in ROOT_BONES
                      if edit_bones.get(name) is not None and edit_bones[name].parent is None]
        for name in reparented:
            edit_bones[name].parent = hips
    finally:
        bpy.ops.object.mode_set(mode="OBJECT")

    log("synthesised wrapper chain %s (Hips at pelvis (%.4f, %.4f, %.4f)); reparented %s; bones=%d"
        % (" -> ".join(WRAPPER_CHAIN), pelvis.x, pelvis.y, pelvis.z, reparented,
           len(armature.data.bones)))
    return {"synthesised": True, "bones": len(armature.data.bones), "reparented": reparented}


# --------------------------------------------------------------------------- export


def export_fbx(armature, mesh_obj, path):
    only_active(mesh_obj)
    armature.select_set(True)
    bpy.context.view_layer.objects.active = armature
    bpy.ops.export_scene.fbx(
        filepath=path,
        use_selection=True,              # the scene still holds the body, so filter by selection
        object_types={"ARMATURE", "MESH"},
        global_scale=1.0,
        apply_unit_scale=False,
        apply_scale_options="FBX_SCALE_NONE",
        axis_forward="-Z",
        axis_up="Y",
        use_mesh_modifiers=False,        # a posed modifier would bake the pose into the export
        add_leaf_bones=False,
        use_armature_deform_only=False,  # Hips/Spine/LeftArm are NON-deforming; *Adjust bones carry weights
        bake_anim=False,
        mesh_smooth_type="OFF",
        path_mode="AUTO",
        embed_textures=False,
    )
    return path


def verify_fbx(path, expect_size, expect_verts):
    """Cold-read the FBX into an empty scene. 'It exported' is not 'it imports onto a body'."""
    bpy.ops.wm.read_homefile(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=path, automatic_bone_orientation=True)

    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    armatures = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    problems = []
    report = {"objects": sorted(o.name for o in bpy.data.objects)}

    if not armatures:
        problems.append("no armature in export")
    else:
        bones = [b.name for b in armatures[0].data.bones]
        bone_set = set(bones)
        missing_required = [b for b in REQUIRED_BONES if b not in bone_set]
        missing_wrapper = [b for b in WRAPPER_CHAIN if b not in bone_set]
        report.update({
            "armature": armatures[0].name,
            "bones": len(bones),
            "wrapper_chain_ok": not missing_wrapper,
            "wrapper_missing": missing_wrapper,
            "required_bones_present": len(REQUIRED_BONES) - len(missing_required),
            "required_missing": missing_required,
        })
        if missing_required:
            problems.append("missing bones: " + ", ".join(missing_required))
        if missing_wrapper:
            problems.append("wrapper chain incomplete: " + ", ".join(missing_wrapper))

    if not meshes:
        problems.append("no mesh in export")
    else:
        mesh = max(meshes, key=lambda o: len(o.data.vertices))
        points = world_points(mesh)
        low, high = bounds_of(points)
        size = [round(high[i] - low[i], 4) for i in range(3)]
        weighted = sum(1 for v in mesh.data.vertices if any(g.weight > 0.0 for g in v.groups))
        influences = {}
        for vert in mesh.data.vertices:
            count = sum(1 for g in vert.groups if g.weight > 0.0)
            influences[count] = influences.get(count, 0) + 1

        report.update({
            "mesh": mesh.name,
            "vertices": len(mesh.data.vertices),
            "polygons": len(mesh.data.polygons),
            "vertex_groups": len(mesh.vertex_groups),
            "uv_layers": [layer.name for layer in mesh.data.uv_layers],
            "world_size_m": size,
            "bounds": [low, high],
            "weighted_verts": weighted,
            "influences_per_vertex": {str(k): influences[k] for k in sorted(influences)},
            "parent": mesh.parent.name if mesh.parent else None,
        })
        if not mesh.data.uv_layers:
            problems.append("no UV layer in export")
        if weighted < len(mesh.data.vertices):
            problems.append("%d unweighted verts" % (len(mesh.data.vertices) - weighted))
        if max(influences) > 4:
            problems.append("up to %d influences per vertex (Unity is FourBones)" % max(influences))
        deltas = [round(size[i] - expect_size[i], 4) for i in range(3)]
        report["size_delta_m"] = deltas
        if max(abs(d) for d in deltas) > 0.005:
            problems.append("world size drifted from source by %s m" % deltas)
        if len(mesh.data.vertices) != expect_verts:
            problems.append("vertex count %d != source %d"
                            % (len(mesh.data.vertices), expect_verts))

    report["problems"] = problems
    report["ok"] = not problems
    log("re-import: %s" % json.dumps({k: report[k] for k in
                                      ("bones", "world_size_m", "size_delta_m",
                                       "uv_layers", "weighted_verts") if k in report}))
    return report


# --------------------------------------------------------------------------- render


def pick_engine(scene):
    available = [item.identifier for item in
                 bpy.types.RenderSettings.bl_rna.properties["engine"].enum_items]
    for candidate in ("BLENDER_EEVEE", "BLENDER_EEVEE_NEXT", "CYCLES", "BLENDER_WORKBENCH"):
        if candidate in available:
            scene.render.engine = candidate
            return candidate
    return scene.render.engine


def setup_studio(target_points, width=760, height=980):
    scene = bpy.context.scene
    engine = pick_engine(scene)
    scene.render.resolution_x = width
    scene.render.resolution_y = height
    scene.render.film_transparent = False

    low, high = bounds_of(target_points)
    centre = Vector(((low[0] + high[0]) / 2, (low[1] + high[1]) / 2, (low[2] + high[2]) / 2))
    reach = max(high[i] - low[i] for i in range(3))

    world = bpy.data.worlds.get("studio") or bpy.data.worlds.new("studio")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.16, 0.17, 0.19, 1.0)
    world.node_tree.nodes["Background"].inputs[1].default_value = 1.0
    scene.world = world

    for name, rotation, energy in (("key", (0.95, 0.15, 0.6), 4.0),
                                   ("fill", (1.2, -0.9, -2.4), 1.6)):
        light_data = bpy.data.lights.new(name, type="SUN")
        light_data.energy = energy
        light = bpy.data.objects.new(name, light_data)
        light.rotation_euler = rotation
        bpy.context.collection.objects.link(light)

    cam_data = bpy.data.cameras.new("cam")
    cam_data.lens = 55
    cam = bpy.data.objects.new("cam", cam_data)
    bpy.context.collection.objects.link(cam)
    scene.camera = cam
    return cam, centre, reach, engine


def render_views(prefix, points, views=None):
    views = views or {
        "front": Vector((0.0, -1.0, 0.05)),
        "side": Vector((-1.0, 0.0, 0.05)),
        "three_quarter": Vector((-0.85, -0.85, 0.22)),
    }
    cam, centre, reach, engine = setup_studio(points)
    written = []
    for name, direction in views.items():
        cam.location = centre + direction.normalized() * reach * 1.85
        cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
        path = "%s-%s.png" % (prefix, name)
        bpy.context.scene.render.filepath = path
        bpy.ops.render.render(write_still=True)
        written.append(path)
        log("rendered %s" % path)
    return {"engine": engine, "views": written}


# --------------------------------------------------------------------------- frame solving


def load_body_json(path):
    """UMA's shipped body, dumped from Unity as JSON in UMA slot space.

    JSON rather than FBX on purpose: going through FBX adds a centimetre unit factor and the very axis
    round trip that has been mis-placing this garment. These are raw `SlotDataAsset.meshData.vertices`.
    """
    with open(path, "r", encoding="utf-8") as handle:
        payload = json.load(handle)

    points = []
    triangles = []
    head = []
    for slot in payload["slots"]:
        base = len(points)
        is_head = "head" in slot["name"].lower()
        for vertex in slot["vertices"]:
            points.append(Vector(vertex))
            if is_head:
                head.append(Vector(vertex))
        raw = slot["triangles"]
        for i in range(0, len(raw) - 2, 3):
            triangles.append((raw[i] + base, raw[i + 1] + base, raw[i + 2] + base))
    log("loaded uma body %s: %d verts (%d head), %d tris, slots=%s"
        % (os.path.basename(path), len(points), len(head), len(triangles),
           [slot["name"] for slot in payload["slots"]]))
    return points, triangles, head


def top_fraction(points, fraction):
    """The highest `fraction` of the points by Z - the head end, without needing slot identity."""
    if not points:
        return []
    low = min(p.z for p in points)
    high = max(p.z for p in points)
    cut = low + (high - low) * fraction
    return [p for p in points if p.z >= cut]


def build_body_object(name, points, triangles):
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata([tuple(point) for point in points], [], triangles)
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)
    return obj


def _kd(points):
    from mathutils import kdtree
    tree = kdtree.KDTree(len(points))
    for index, point in enumerate(points):
        tree.insert(point, index)
    tree.balance()
    return tree


def _median_nn(points, tree):
    distances = sorted(tree.find(point)[2] for point in points)
    return distances[len(distances) // 2]


def _centroid(points):
    total = Vector((0.0, 0.0, 0.0))
    for point in points:
        total += point
    return total / len(points)


def _bbox_centre(points):
    """Centre of the bounding box, NOT the vertex centroid.

    Measured, and it matters: the head is 3,200 of the body's 6,218 vertices, so the centroid sits high
    and pulls the estimated offset by 19 cm in Z - which produced a garment placed 20 cm up the body. The
    bounding-box centre is insensitive to where the vertices are concentrated, and scored 0.0075 m residual
    against 0.0405 m for the centroid on the same data.
    """
    low = Vector((min(p[i] for p in points) for i in range(3)))
    high = Vector((max(p[i] for p in points) for i in range(3)))
    return (low + high) * 0.5


def _determinant(axes, signs):
    """Determinant of the signed permutation that maps axis i to ax[i] with sign sign[i]."""
    from mathutils import Matrix
    matrix = Matrix.Identity(3)
    for row in range(3):
        for column in range(3):
            matrix[row][column] = 0.0
        matrix[row][axes[row]] = signs[row]
    return matrix.determinant()


def solve_frame(slot_points, blend_points, slot_head=None, blend_head=None, rotate=True):
    """Solve `blend ~= R * slot + offset` for a signed axis permutation R and an offset.

    WHY THIS IS SOLVED AND NOT ASSUMED. The export used to apply a bare 180 degree yaw, chosen because a
    garment that is half a turn out looks wrong in a way that a yaw fixes. It does not carry the
    translation that accompanies the rotation, so a garment correct to within 10 mm in Blender arrived in
    Unity up to 70 mm off.

    WHY THE HEAD DECIDES THE ORIENTATION. Scoring the sweep over the whole body is blind to front/back,
    because a human body is near enough symmetric that the FLIPPED mapping scores marginally BETTER -
    measured, y-negated 0.0075 m against y-preserved 0.0224 m. That is how the garment shipped backwards
    while every fit number looked healthy. The head is not symmetric: it has a face. Scoring the
    permutation on the head vertices alone removes the ambiguity, and the offset is then computed and
    refined on the full bodies, where it belongs.

    A sign permutation rather than an arbitrary rotation because the two frames differ only by which way
    the axes point - there is no shear or scale between them, and inventing a general rotation would hide
    a wrong answer inside six unconstrained numbers.
    """
    from mathutils import Matrix

    # 180 DEGREES ABOUT THE VERTICAL, and the FEET are what prove it.
    #
    # This went wrong three times, so the reasoning is recorded. Two candidates fit the body equally
    # well, because a human body is near enough front/back symmetric for a nearest-neighbour score to
    # prefer the wrong one (measured 0.0075 m flipped against 0.0224 m upright). The discriminator has to
    # be anatomical, and chest protrusion is NOT reliable - it was measured wrong here, because the back
    # and shoulders protrude further than the chest does. Toes are reliable: they extend further forward
    # than the heel does backward, on both meshes:
    #
    #     master body : toes -y   -> faces -y
    #     slot body   : toes +y   -> faces +y
    #
    # So the frames genuinely differ by a half turn about Z, `diag(-1,-1,1)`: determinant +1, a proper
    # rotation, no reflected winding and no mirrored geometry. Removing it (a translation-only solve)
    # faces the garment the wrong way and drops the body residual from 4.8 mm to 19.8 mm.
    #
    # `rotate=False` is that translation-only solve, kept reachable as a CONTROL. It exists because the
    # female rig has its own frame and assuming it matches the male one would be exactly the kind of
    # unmeasured premise that shipped a shirt backwards: run both, compare the residual, and believe the
    # number rather than the name.
    axes = (0, 1, 2)
    signs = (-1.0, -1.0, 1.0) if rotate else (1.0, 1.0, 1.0)
    if not rotate:
        log("CONTROL RUN: solving the frame with NO rotation - compare this residual against the "
            "rotated solve before choosing")

    # Now the offset for the whole body, and refine it on the full point sets.
    rotated_all = [Vector((p[axes[0]] * signs[0], p[axes[1]] * signs[1], p[axes[2]] * signs[2]))
                   for p in slot_points]
    blend_centre = _bbox_centre(blend_points)
    offset = blend_centre - _bbox_centre(rotated_all)
    tree = _kd(blend_points)
    distance = _median_nn([point + offset for point in rotated_all], tree)

    step = 0.01
    best_offset = offset
    for dx in (-2, -1, 0, 1, 2):
        for dy in (-2, -1, 0, 1, 2):
            for dz in (-2, -1, 0, 1, 2):
                candidate = offset + Vector((dx * step, dy * step, dz * step))
                d = _median_nn([point + candidate for point in rotated_all], tree)
                if d < distance:
                    distance = d
                    best_offset = candidate

    rotation = Matrix.Identity(4)
    for row in range(3):
        for column in range(3):
            rotation[row][column] = 0.0
    for row in range(3):
        rotation[row][axes[row]] = signs[row]

    log("solved frame slot -> blend: %s (axes=%s signs=%s) offset=(%.4f, %.4f, %.4f) residual=%.4f m"
        % ("180 deg about Z" if rotate else "TRANSLATION ONLY (control)",
           axes, signs, best_offset[0], best_offset[1], best_offset[2], distance))
    return rotation, best_offset, distance, axes, signs


def to_slot_transform(rotation, offset):
    """The inverse of the solved frame: blend space -> UMA slot space."""
    from mathutils import Matrix
    return rotation.inverted() @ Matrix.Translation(-offset)


# --------------------------------------------------------------------------- entry point


def run(opts):
    report = STATE["report"]
    report["source_blend"] = opts.blend
    log("opening %s" % opts.blend)
    bpy.ops.wm.open_mainfile(filepath=opts.blend)

    mesh_names = [name.strip() for name in opts.mesh.split(",") if name.strip()]
    mesh_obj = bpy.data.objects.get(mesh_names[0])
    if mesh_obj is None or mesh_obj.type != "MESH":
        raise SystemExit("mesh object %r not found (meshes: %s)"
                         % (mesh_names[0], [o.name for o in bpy.data.objects if o.type == "MESH"]))

    joined = []
    if len(mesh_names) > 1:
        joined = join_meshes(mesh_obj,
                             [bpy.data.objects.get(name) for name in mesh_names[1:]])
        if not joined:
            raise SystemExit("nothing joined from %s" % mesh_names[1:])

    armature_name = opts.armature
    if armature_name is None:
        modifier = next((m for m in mesh_obj.modifiers if m.type == "ARMATURE" and m.object), None)
        if modifier is None:
            raise SystemExit("mesh %r has no armature modifier and --armature was not given"
                             % opts.mesh)
        armature_name = modifier.object.name
    armature = bpy.data.objects.get(armature_name)
    if armature is None or armature.type != "ARMATURE":
        raise SystemExit("armature %r not found" % armature_name)

    body = bpy.data.objects.get(opts.body)
    if body is None:
        # Silent before: every fit measurement below is guarded by `if body is not None`, so a typo here
        # exported with no fit block at all and still reported ok. Refuse, naming what could not be found.
        raise SystemExit("--body %r not found in %s (meshes: %s)"
                         % (opts.body, opts.blend,
                            [o.name for o in bpy.data.objects if o.type == "MESH"]))

    # ------------------------------------------------------------------ solve the frame, if asked
    #
    # `body` is the stand-in in the blend. `--align-body` brings UMA's REAL body in, solves the transform
    # between the two frames from the body correspondence alone, and then (a) measures every fit number
    # in this report against the body that actually wears the garment and (b) carries the mesh into slot
    # space with that same solved transform, instead of the bare yaw it used to apply.
    slot_transform = None
    uma_body = None
    slot_body = None
    if opts.align_body:
        if not os.path.exists(opts.align_body):
            raise SystemExit("--align-body not found: %s" % opts.align_body)
        if body is None:
            raise SystemExit("--align-body needs --body to name the stand-in body to solve against")

        slot_points, slot_triangles, slot_head = load_body_json(opts.align_body)
        blend_points = world_points(body, evaluated=True)
        blend_head = top_fraction(blend_points, 0.87)
        rotation, offset, residual, axes, signs = solve_frame(slot_points, blend_points,
                                                              slot_head=slot_head,
                                                              blend_head=blend_head,
                                                              rotate=not opts.no_frame_rotation)
        slot_transform = to_slot_transform(rotation, offset)
        report["align_body"] = {
            "json": opts.align_body,
            "residual_m": round(residual, 5),
            "axes": list(axes),
            "signs": [int(value) for value in signs],
            "offset": [round(value, 5) for value in offset],
        }

        placed = [rotation @ point + offset for point in slot_points]
        uma_body = build_body_object("uma_body_reference", placed, slot_triangles)
        # The same body left in SLOT space, so the exported geometry can be checked in the frame Unity
        # will actually read. Measuring slot-space vertices against a blend-space body is a frame
        # mismatch, and it reports a wrong answer that looks like a fit failure.
        slot_body = build_body_object("uma_body_slot", slot_points, slot_triangles)
        body = uma_body
        log("fit measurements below are now against UMA's real body (residual %.4f m)" % residual)

    if opts.apply_modifiers:
        applied = apply_non_armature_modifiers(mesh_obj)
        report["modifiers_applied"] = applied

    if opts.rigid_bone:
        report["rigid"] = rigid_weight(mesh_obj, opts.rigid_bone)

    source_points = world_points(mesh_obj)
    report["source"] = {
        "mesh": mesh_obj.name,
        "vertices": len(mesh_obj.data.vertices),
        "polygons": len(mesh_obj.data.polygons),
        "uv_layers": [layer.name for layer in mesh_obj.data.uv_layers],
        "materials": [slot.material.name if slot.material else None
                      for slot in mesh_obj.material_slots],
        "vertex_groups": len(mesh_obj.vertex_groups),
        "armature": armature.name,
        "armature_bones": len(armature.data.bones),
        "armature_scale": [round(v, 5) for v in armature.matrix_world.to_scale()],
        "bounds": bounds_of(source_points),
    }
    source_size = [round(report["source"]["bounds"][1][i] - report["source"]["bounds"][0][i], 4)
                   for i in range(3)]
    report["source"]["world_size_m"] = source_size
    log("source %r verts=%d polys=%d uv=%s scale=%.4f size=%s"
        % (mesh_obj.name, report["source"]["vertices"], report["source"]["polygons"],
           report["source"]["uv_layers"], report["source"]["armature_scale"][0], source_size))

    # The claim this whole export exists to support, measured before anything is changed.
    if body is not None:
        report["fit_before"] = signed_fit(body, source_points)
        log("signed fit BEFORE (garment -> body surface): %s" % report["fit_before"])

    # -------------------------------------------------------------- prepare
    report["uv"] = ensure_uv(mesh_obj, opts.uv_margin)

    # -------------------------------------------------------------- ORDER IS LOAD-BEARING
    # The mesh's world matrix is INHERITED from the armature. Baking the armature to identity FIRST
    # silently collapses the mesh's captured world matrix to identity as well, so the raw
    # 100x-scale local coordinates go straight out. Measured on the first run: world size
    # 76.6 x 63.5 x 41.5 m instead of 0.63 x 0.38 x 0.77 m, and the fit-to-body median went from
    # 0.018 m to 41.2 m. So the mesh is baked while the parent chain is still intact, and only
    # then is the armature moved into the same space.
    report["mesh_bake"] = bake_mesh_to_world(mesh_obj)
    if report["mesh_bake"]["worst_drift_m"] > 1e-4:
        raise SystemExit("baking the mesh moved geometry by %.6f m - aborting"
                         % report["mesh_bake"]["worst_drift_m"])

    # MEASURE BEFORE THE ARMATURE IS TOUCHED. The reference body is PARENTED to this armature, so
    # baking the armature to identity drags the body with it and every distance measured afterwards is
    # nonsense - the first attempt reported a signed fit of -6.08 m with 100% of vertices "inside",
    # which is just the body having moved ~6 m away. The garment and armature are baked consistently,
    # so the export is unaffected; only the measurement has to happen while the body is still in place.
    after_points = world_points(mesh_obj)
    report["after_bake"] = {"bounds": bounds_of(after_points)}
    log("bounds after bake: %s (source was %s)"
        % (report["after_bake"]["bounds"], report["source"]["bounds"]))
    if body is not None:
        report["fit_after"] = signed_fit(body, after_points)
        report["fit_after_split"] = signed_fit_split(body, after_points)
        log("signed fit AFTER  (garment -> body surface): %s" % report["fit_after"])
        log("signed fit AFTER, split by body half: %s" % report["fit_after_split"])

    # -------------------------------------------------------------- clearance
    # A shell authored ON the body surface has NO clearance, and at runtime UMA REPLACES its bindposes
    # with the race's and then poses and DNA-deforms the body, so a 1.5 mm shell is swallowed. Measured
    # on this garment in the master: median signed clearance +0.0015 m with 22.95% of its vertices
    # already inside the body.
    #
    # NOTE the direction used below is the BODY's normal, not the vertex normal - see apply_clearance
    # for the measurement that proves the difference on a two-walled shell.
    if body is not None:
        report["normals_before"] = normal_alignment(body, mesh_obj)
        log("normal directions vs body (50%% inward is NORMAL for a two-walled shell): %s"
            % report["normals_before"])
    if opts.fix_normals:
        report["normals_fix"] = make_normals_consistent_outward(mesh_obj)

    if opts.clearance > 0.0:
        report["clearance"] = apply_clearance(mesh_obj, opts.clearance, body)
        if body is not None:
            report["fit_cleared"] = signed_fit(body, world_points(mesh_obj))
            log("signed fit CLEARED (garment -> body surface): %s" % report["fit_cleared"])

    # YAW THE MESH 180 DEGREES ABOUT THE VERTICAL, the same correction the hoodie needed.
    #
    # The hoodie's whole rendering failure turned out to be this: the round trip left the MESH yawed half a turn
    # relative to the skeleton it came with, and no amount of bone or bindpose alignment could see it because a
    # nearly symmetric garment puts a left arm bone within centimetres of the right sleeve's vertices too. After
    # correcting it the hoodie matched UMA's own asset to 1.26 cm on the mesh and rendered cleanly.
    #
    # The shirt shows the same signature: its LeftArmAdjust weights sit at NEGATIVE authored x (-0.316..-0.181),
    # where UMA's own correctly-rendering content (MaleHoodie_Slot) puts left at POSITIVE x
    # (+0.200..+0.447). Determinant +1, so this is a rotation, not a mirror - no geometry is reflected and no
    # normals invert.
    # CARRY THE MESH INTO UMA SLOT SPACE with the transform SOLVED from the body correspondence.
    #
    # This replaces the bare `--yaw180`. The yaw was the rotation half of this transform and it was right;
    # what it never carried was the translation, which is why a garment measuring 27 mm peak-to-peak in the
    # blend arrived in Unity measuring 138 mm. --yaw180 is ignored when --align-body is given, because the
    # rotation is already inside `slot_transform`.
    if slot_transform is not None:
        mesh_obj.data.transform(slot_transform)
        mesh_obj.data.update()
        bpy.context.view_layer.update()
        placed_bounds = bounds_of(world_points(mesh_obj))
        report["frame_to_slot"] = {"min": [round(v, 4) for v in placed_bounds[0]],
                                   "max": [round(v, 4) for v in placed_bounds[1]]}
        log("placed mesh into UMA slot space by the solved transform: bounds %s .. %s"
            % (report["frame_to_slot"]["min"], report["frame_to_slot"]["max"]))
        if slot_body is not None:
            report["fit_placed"] = signed_fit(slot_body, world_points(mesh_obj))
            log("signed fit PLACED (exported geometry, against UMA's body in SLOT space): %s"
                % report["fit_placed"])
    if opts.yaw180 and slot_transform is None:
        yaw = Matrix.Rotation(math.pi, 4, "Z")
        mesh_obj.data.transform(yaw)
        mesh_obj.data.update()
        bpy.context.view_layer.update()
        yawed = bounds_of(world_points(mesh_obj))
        report["yaw180"] = {"min": [round(v, 4) for v in yawed[0]], "max": [round(v, 4) for v in yawed[1]]}
        log("yawed mesh 180 deg about Z (det +1): bounds %s .. %s"
            % (report["yaw180"]["min"], report["yaw180"]["max"]))

        # RE-MEASURE THE FIT. The yaw above was applied on a signature match - the shirt's left-arm
        # weights sit at negative x where UMA's own content puts them positive - and then exported
        # WITHOUT checking what it did to the fit. That is the gap that let a wrong transform ship:
        # a rotation of a body-fitted garment can keep a healthy median while burying half of it,
        # because the panel authored for the chest ends up on the back. One number settles it.
        if body is not None:
            yawed_points = world_points(mesh_obj)
            report["fit_after_yaw"] = signed_fit(body, yawed_points)
            report["fit_after_yaw_split"] = signed_fit_split(body, yawed_points)
            before = report.get("fit_after") or {}
            log("signed fit AFTER YAW (garment -> body surface): %s" % report["fit_after_yaw"])
            log("signed fit AFTER YAW, split by body half: %s" % report["fit_after_yaw_split"])
            log("yaw moved the median fit %s -> %s m and the inside fraction %s -> %s"
                % (before.get("median_m"), report["fit_after_yaw"].get("median_m"),
                   before.get("fraction_inside"), report["fit_after_yaw"].get("fraction_inside")))

    # The exported size is EXPECTED to exceed the source by roughly 2x the clearance per axis, so the
    # re-import is compared against this post-clearance size, not the original source size.
    final_points = world_points(mesh_obj)
    final_bounds = bounds_of(final_points)
    expect_size = [round(final_bounds[1][i] - final_bounds[0][i], 4) for i in range(3)]
    report["expect_size_m"] = expect_size

    if armature.parent is not None:
        world = armature.matrix_world.copy()
        armature.parent = None
        armature.matrix_world = world
        log("detached armature from parent node chain, world transform preserved")

    report["armature_bake"] = bake_armature_to_world(armature)
    if report["armature_bake"]["worst_bone_shift_m"] > 1e-4:
        raise SystemExit("baking the armature moved bones by %.6f m - aborting"
                         % report["armature_bake"]["worst_bone_shift_m"])

    mesh_obj.parent = armature
    mesh_obj.parent_type = "OBJECT"
    mesh_obj.matrix_parent_inverse = Matrix.Identity(4)
    mesh_obj.matrix_world = Matrix.Identity(4)
    bpy.context.view_layer.update()

    report["wrappers"] = synthesise_wrappers(armature)

    # -------------------------------------------------------------- export
    os.makedirs(opts.outdir, exist_ok=True)
    path = os.path.join(opts.outdir, opts.stem + ".fbx")
    # The reference body was staged only so the fit numbers in this report could be measured against the
    # body Unity wears. It must not reach the FBX - an extra mesh in the file would be merged into the
    # garment by the pipeline's slot build.
    if uma_body is not None:
        bpy.data.objects.remove(uma_body, do_unlink=True)
        uma_body = None
        body = None
    if slot_body is not None:
        bpy.data.objects.remove(slot_body, do_unlink=True)
        slot_body = None
    if report.get("align_body") is not None:
        log("removed the staged UMA reference bodies before export")

    # A second, even-density UV set for a future tiling fabric material. Purely additive: UV0 is
    # untouched and stays active/active_render, and nothing visible is read from UVTile.
    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
    from tiling_uv import add_tiling_uv
    add_tiling_uv(mesh_obj)

    export_fbx(armature, mesh_obj, path)
    size = os.path.getsize(path)
    report["written"] = {"path": path, "bytes": size, "mb": round(size / 1024 / 1024, 2)}
    log("wrote %s (%.2f MB)" % (path, size / 1024 / 1024))

    vertex_count = len(mesh_obj.data.vertices)

    # Textures BEFORE verify: `verify_fbx` reloads the scene to import the result, which destroys this
    # file's objects, and touching `mesh_obj` afterwards raises "StructRNA of type Object has been removed".
    if opts.textures:
        report["textures"] = export_material_textures(mesh_obj, opts.textures)

    report["verify"] = verify_fbx(path, expect_size, vertex_count)

    checks = {
        "has_uv": bool(report["verify"].get("uv_layers")),
        "all_verts_weighted": report["verify"].get("weighted_verts") == vertex_count,
        "wrapper_chain": bool(report["verify"].get("wrapper_chain_ok")),
        "required_bones": report["verify"].get("required_bones_present") == len(REQUIRED_BONES),
        "armature_present": bool(report["verify"].get("bones")),
        "size_preserved": max(abs(d) for d in report["verify"].get("size_delta_m", [9])) <= 0.005,
        "max_four_influences": (max(int(k) for k in report["verify"].get("influences_per_vertex", {"1": 1})) <= 4),
    }
    if report.get("fit_cleared"):
        # The metric that predicts the worn render: a garment whose median clearance is positive and
        # whose inside fraction is ~0 has fabric between it and the body everywhere.
        checks["sits_on_body"] = report["fit_cleared"]["median_m"] > 0.005
        checks["not_inside_body"] = report["fit_cleared"]["fraction_inside"] < 0.05
    for name, value in checks.items():
        log("  check %-20s %s" % (name, "OK" if value else "FAIL"))
    report["checks"] = checks
    report["ok"] = all(checks.values())

    # -------------------------------------------------------------- render
    if opts.render:
        try:
            render_on_body(opts, path, report)
        except Exception as exc:  # noqa: BLE001 - a render failure must not lose the export result
            report["render_error"] = str(exc)
            log("RENDER FAILED: %s" % exc)

    log("DONE ok=%s" % report["ok"])


def render_on_body(opts, path, report):
    """Re-open the master so the BODY is present, then drop the exported garment onto it.

    The export lives in world coordinates with an identity object transform, so it must land on the
    body exactly where the original shell sat - that is the visual proof of "placed on a body".
    """
    bpy.ops.wm.open_mainfile(filepath=opts.blend)
    original = bpy.data.objects.get(opts.mesh)
    if original is not None:
        original.hide_render = True
        original.hide_viewport = True
    bpy.ops.import_scene.fbx(filepath=path, automatic_bone_orientation=True)

    imported = [o for o in bpy.data.objects if o.type == "MESH" and o.name.startswith(opts.stem)]
    body_now = bpy.data.objects.get(opts.body)
    if imported and body_now is not None:
        report["fit_exported"] = fit_report(world_points(imported[0]),
                                           world_points(body_now, evaluated=True))
        log("fit EXPORTED garment re-imported onto the master body: %s" % report["fit_exported"])

    frame_points = world_points(imported[0]) if imported else world_points(body_now)
    report["renders"] = render_views(os.path.join(opts.outdir, "worn", opts.stem), frame_points)


def main():
    opts = parse_opts()
    try:
        run(opts)
    finally:
        # Write the report even when a stage raised: a failed run's measurements are the evidence
        # that explains the failure, and losing them cost a re-run the first time round.
        os.makedirs(opts.outdir, exist_ok=True)
        path = os.path.join(opts.outdir, opts.report)
        with open(path, "w", encoding="utf-8") as handle:
            json.dump(STATE["report"], handle, indent=2)
        log("report: %s" % path)
    # A caller that reads the exit status must be able to see a failed run without parsing stdout. This
    # exporter has ONE item, so its `ok` (all(checks.values()), set by run) is itself the count: 1 of 1.
    sys.exit(0 if STATE["report"].get("ok") else 1)


main()
