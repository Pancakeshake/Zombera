"""Hash what a fit was NOT asked to touch, so an incremental re-fit can prove it left it alone.

WHY THREE HASHES. Each catches a different way a re-fit can damage a neighbour, and any one alone misses two
of the three - all of these are failures this pipeline has actually produced:

    verts   the geometry moved. A re-fit shares the MASTER, so a transform baked onto the wrong object, a mesh
            reused by a duplicate, or a pose left dirty all show up here and nowhere else.
    mats    the material SLOT assignment changed. Appending an object whose material already exists makes
            Blender suffix the new one, and pruning the old one re-points slots - `AssembleGarmentSources.py`
            exists largely to undo exactly that.
    images  the material still reads the same images. This is the duplicate-atlas failure: a build carrying
            the UNPADDED atlas under the clean name and the padded one one suffix away measured 349.8 MB
            against 334.9 MB after pruning, and rendered dark while every log read success.
    (rig)   added separately, as POSE lines: `verify()` used to leave every rig at rest with
            rotation_mode=XYZ on every bone.

WHAT IS HASHED IS THE STORED DATA, not the evaluated result. That is deliberate: the question is "did this
run write anything different into the file", and an evaluated hash would also move for a pose change that
the restore above is supposed to prevent - two different faults collapsing into one number. This is why the
transform term is `matrix_basis` + `matrix_parent_inverse` and never `matrix_world`, which is derived; reading it
on a freshly loaded file in a background process returned the same stale value for every object and made the gate
report ten untouched garments as moved (see `verts_digest`).

Run beside the fit, before and after:
    blender -b build24.blend --python scripts/complete-asset/hash_fit.py -- --objects A,B --rigs Hips
"""

import hashlib
import sys

import bpy

argv = sys.argv
sep = argv.index("--") if "--" in argv else len(argv)
tail = argv[sep + 1:] if sep < len(argv) else []

objects, rigs, excepts, json_out = [], [], [], None
i = 0
while i < len(tail):
    key = tail[i]
    if key == "--objects" and i + 1 < len(tail):
        objects = [n.strip() for n in tail[i + 1].split(",") if n.strip()]
        i += 2
    elif key == "--rigs" and i + 1 < len(tail):
        rigs = [n.strip() for n in tail[i + 1].split(",") if n.strip()]
        i += 2
    elif key == "--except" and i + 1 < len(tail):
        excepts = [n.strip() for n in tail[i + 1].split(",") if n.strip()]
        i += 2
    elif key == "--json" and i + 1 < len(tail):
        json_out = tail[i + 1]
        i += 2
    else:
        i += 1


def fitted_to(rig_name):
    """Every mesh this rig deforms.

    Discovery is by the ARMATURE MODIFIER, not by collection name, because the collection name in this project
    is not reliable: `BODIES` asks for "Weighted_Optimised_Clothes_Female" and build 24 holds "Outfit 1 F",
    because a collection of that name already existed when the script ran and the result was renamed by hand.
    The modifier binding is the invariant `verify()` itself checks ("modifier -> <rig>"), so an object found
    this way is exactly an object the fit owns.
    """
    out = []
    for obj in bpy.data.objects:
        if obj.type != "MESH":
            continue
        for mod in obj.modifiers:
            if mod.type == "ARMATURE" and mod.object is not None and mod.object.name == rig_name:
                out.append(obj.name)
                break
    return out


def sha(text):
    return hashlib.sha256(text.encode("utf-8")).hexdigest()[:16]


def verts_digest(obj):
    """Positions and triangle indices, plus the object's own STORED transform.

    Rounded to six decimals (micrometres at this model's scale) so a float that differs only in its last
    bits does not read as a change, and so a genuine 0.1 mm move still does.

    THE TRANSFORM TERM IS `matrix_basis` AND `matrix_parent_inverse`, NOT `matrix_world`. `matrix_world` is
    DERIVED, and in a background process it is only as fresh as the last depsgraph evaluation - so reading it on
    a freshly loaded file returned the same stale value for every object, and comparing that against a file saved
    by a process that HAD evaluated (the fit calls `view_layer.update()` throughout its pose test) reported every
    neighbour as moved. Measured on build 92: all ten garments and the body came back "verts changed" while their
    stored `v.co`, polygon indices, `matrix_basis` and `matrix_parent_inverse` were all byte-identical, and the
    derived world matrix was the only term that differed. That is the module's own stated contract being broken
    by the one line that reached for an evaluated value.
    """
    mesh = obj.data
    parts = ["B%s" % ",".join("%.6f" % v for v in row) for row in obj.matrix_basis]
    parts.extend("P%s" % ",".join("%.6f" % v for v in row) for row in obj.matrix_parent_inverse)
    parts.extend(",".join("%.6f" % c for c in v.co) for v in mesh.vertices)
    parts.extend(",".join(str(i) for i in p.vertices) for p in mesh.polygons)
    return sha("|".join(parts))


def mats_digest(obj):
    """The ORDERED material slot list - order matters, because a face's material_index selects by position."""
    return sha("|".join((s.material.name if s.material else "-") for s in obj.material_slots))


def images_digest(obj):
    """Every image the object's material tree samples, sorted, so a re-pointed texture changes the hash."""
    names = set()
    for slot in obj.material_slots:
        mat = slot.material
        if mat is None or not mat.use_nodes:
            continue
        for node in mat.node_tree.nodes:
            if node.type == "TEX_IMAGE" and node.image is not None:
                names.add(node.image.name)
    return sha("|".join(sorted(names)))


def pose_digest(rig):
    """Every pose bone's transform and its rotation MODE, plus the rig OBJECT's own stored transform.

    The mode is included because switching a QUATERNION bone to XYZ does not clear its quaternion, it makes it
    inert: the pose visually collapses while `rotation_quaternion` still reads pristine. A digest of the
    quaternion alone would call that unchanged.

    THE OBJECT'S MATRIX IS PART OF THE POSE, and it used to be missing: every garment is parented to the rig, so a
    rig that MOVED (or whose basis was baked) takes all of them with it while each child's own `matrix_basis` stays
    put. That move is exactly what `verts_digest` no longer sees now that it hashes stored data, so it has to be
    caught here or it would be caught nowhere.
    """
    parts = ["OBJ%s" % ",".join("%.6f" % v for v in row) for row in rig.matrix_basis]
    for pb in rig.pose.bones:
        parts.append("%s:%s:%.6f,%.6f,%.6f:%.6f,%.6f,%.6f:%.6f,%.6f,%.6f,%.6f:%.6f,%.6f,%.6f" % (
            pb.name, pb.rotation_mode,
            pb.location.x, pb.location.y, pb.location.z,
            pb.rotation_euler.x, pb.rotation_euler.y, pb.rotation_euler.z,
            pb.rotation_quaternion.w, pb.rotation_quaternion.x,
            pb.rotation_quaternion.y, pb.rotation_quaternion.z,
            pb.scale.x, pb.scale.y, pb.scale.z))
    return sha("|".join(parts))


found = 0
records = {}
# FORCE ONE EVALUATION BEFORE READING ANYTHING. Every term hashed below is stored data, but `mesh.vertices` is only
# valid once the file's own data is loaded and the settled pose is known - and the fault this guards against (a
# derived value read stale) cannot be detected from a number that never got computed.
bpy.context.view_layer.update()
# With no explicit --objects, hash every garment the rigs deform. That is the incremental case: the caller
# knows which items it is FITTING and wants proof about all the rest, whose names it does not know.
if not objects:
    for rig_name in rigs:
        objects.extend(fitted_to(rig_name))
    objects = sorted(set(objects) - set(excepts))
    print("HASH_AUTO %d object(s) not in the fit set" % len(objects), flush=True)

for name in objects:
    obj = bpy.data.objects.get(name)
    if obj is None or obj.type != "MESH":
        # A MISSING OBJECT IS ANNOUNCED, never skipped. "it was not hashed" and "it hashed equal" are the two
        # readings an incremental gate must never confuse.
        print("HASH_MISSING %s" % name, flush=True)
        continue
    digest = (verts_digest(obj), mats_digest(obj), images_digest(obj))
    records[name] = digest
    found += 1
    print("HASH %s verts=%s mats=%s images=%s" % (name, digest[0], digest[1], digest[2]), flush=True)

posed = 0
for name in rigs:
    rig = bpy.data.objects.get(name)
    if rig is None or rig.type != "ARMATURE":
        print("HASH_MISSING %s" % name, flush=True)
        continue
    records[name] = (pose_digest(rig),)
    for pb in rig.pose.bones:
        basis = pb.matrix_basis
        if any(abs(basis[r][c] - (1.0 if r == c else 0.0)) > 1e-6 for r in range(4) for c in range(4)):
            posed += 1
            break
    print("POSE %s %s" % (name, pose_digest(rig)), flush=True)

print("HASHED %d object(s), %d rig(s), %s" % (found, len(records) - found,
                                              "at rest" if posed == 0 else "POSED"), flush=True)

if json_out:
    import json
    with open(json_out, "w", encoding="utf-8") as handle:
        json.dump({k: list(v) for k, v in records.items()}, handle, indent=2)
    print("HASH_WROTE %s" % json_out, flush=True)
