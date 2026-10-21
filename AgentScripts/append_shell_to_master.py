"""Append the generated shirt shell into the UMA master scene.

Three things in here are load-bearing, each because getting them wrong is silent:

  * TRANSFORM. `bpy.data.libraries.load` brings the shell WITHOUT its parent, so its
    `matrix_world` would be recomputed against nothing. It is re-anchored to the master's own
    `UMA_Human_Male`, which the shell was cut from and is therefore coincident with.
  * RIG BINDING. The append drags in its dependencies, so the shell arrives bound to an
    appended DUPLICATE armature. Adding a modifier "if missing" leaves that stale binding,
    and posing the real rig then moves nothing.
  * MATERIAL. `Shirt_White` already exists in the master. Appending a second copy would make
    `Shirt_White.001`, which looks identical and silently forks the material.

It also verifies every one of the shell's vertex groups resolves to a bone on the master's
rig: a group with no matching bone contributes nothing to the deform, and the mesh would
simply not follow that bone with no error anywhere.

Usage:
  blender --background --factory-startup --python AgentScripts\append_shell_to_master.py \
      -- --master <master.blend> --shell <Shirt_Final.blend> --object Shirt_Shell \
         --body UMA_Human_Male --rig Hips [--collection auto] [--out <file>]
"""

import argparse
import json
import os
import sys

import bpy
from mathutils import Matrix

argv = sys.argv
raw = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="append_shell_to_master")
p.add_argument("--master", required=True)
p.add_argument("--shell", required=True)
p.add_argument("--object", default="Shirt_Shell")
p.add_argument("--body", default="UMA_Human_Male")
p.add_argument("--rig", default="Hips")
p.add_argument("--reference", default="Shirt_Fix",
               help="existing object whose collection and material the new shell should follow")
p.add_argument("--material", default=None,
               help="material name to adopt, overriding the one taken from --reference. Needed "
                    "when --reference is a sibling for its COLLECTION only (e.g. appending "
                    "BackPack_Retopo while referencing another garment, whose material would "
                    "otherwise be swapped onto it).")
p.add_argument("--collection", default="auto")
p.add_argument("--out", default=None)
p.add_argument("--replace", action="store_true",
               help="remove an existing object of the same name before appending, so a shell "
                    "can be re-appended after a fix (e.g. adding UVs) instead of being refused")
opts = p.parse_args(raw)

bpy.ops.wm.open_mainfile(filepath=opts.master)

body = bpy.data.objects.get(opts.body)
rig = bpy.data.objects.get(opts.rig)
if body is None or rig is None:
    raise SystemExit("master needs %r and %r" % (opts.body, opts.rig))

report = {"master": opts.master, "shell_source": opts.shell}
report["master_before"] = {"objects": len(bpy.data.objects),
                           "armatures": [o.name for o in bpy.data.objects if o.type == "ARMATURE"]}

existing = bpy.data.objects.get(opts.object)
if existing is not None:
    if not opts.replace:
        raise SystemExit("master already has an object named %r (pass --replace)" % opts.object)
    old_mesh = existing.data
    report["replaced"] = {"name": existing.name, "verts": len(existing.data.vertices),
                          "uv_layers": [uv.name for uv in existing.data.uv_layers]}
    bpy.data.objects.remove(existing, do_unlink=True)
    if old_mesh.users == 0:
        bpy.data.meshes.remove(old_mesh)

# Which collection should it live in? Follow the reference garment.
target_coll = None
if opts.collection != "auto":
    target_coll = bpy.data.collections.get(opts.collection)
else:
    ref = bpy.data.objects.get(opts.reference)
    if ref is not None and ref.users_collection:
        target_coll = ref.users_collection[0]
if target_coll is None:
    target_coll = bpy.data.collections.get("UMA") or bpy.context.scene.collection
report["collection"] = target_coll.name

with bpy.data.libraries.load(opts.shell, link=False) as (src, dst):
    dst.objects = [opts.object]
loaded = [o for o in dst.objects if o is not None]
if not loaded:
    raise SystemExit("no object %r in %s" % (opts.object, opts.shell))
shell = loaded[0]
target_coll.objects.link(shell)

# Re-anchor the transform to the body, then bind to THIS file's rig.
shell.parent = None
shell.matrix_world = Matrix([list(r) for r in body.matrix_world])
shell.parent = rig
shell.matrix_parent_inverse = rig.matrix_world.inverted()

if not any(m.type == "ARMATURE" for m in shell.modifiers):
    mod = shell.modifiers.new("Armature", "ARMATURE")
    mod.use_vertex_groups = True
    mod.use_bone_envelopes = False
for mod in shell.modifiers:
    if mod.type == "ARMATURE":
        mod.object = rig

removed_arms = []
for obj in list(bpy.data.objects):
    if obj.type == "ARMATURE" and obj is not rig:
        # Only remove the duplicates the append created, never the master's own rigs.
        if obj.name not in report["master_before"]["armatures"]:
            removed_arms.append(obj.name)
            bpy.data.objects.remove(obj, do_unlink=True)
report["removed_appended_armatures"] = removed_arms

# Material: reuse the master's, never fork a twin.
mat_fix = {}
if opts.material:
    ref_mat = bpy.data.materials.get(opts.material)
    if ref_mat is None:
        raise SystemExit("master has no material %r" % opts.material)
else:
    ref = bpy.data.objects.get(opts.reference)
    ref_mat = ref.data.materials[0] if (ref and ref.data.materials) else bpy.data.materials.get("Shirt_White")
if ref_mat is not None:
    for i, slot_mat in enumerate(list(shell.data.materials)):
        if slot_mat is not None and slot_mat.name != ref_mat.name:
            mat_fix[slot_mat.name] = ref_mat.name
            shell.data.materials[i] = ref_mat
    if not shell.data.materials and ref_mat is not None:
        shell.data.materials.append(ref_mat)
        mat_fix["<empty>"] = ref_mat.name
report["material_fix"] = mat_fix

# Any duplicate material the append created is now orphaned. Match on the reference
# material's stem, not on "Shirt": this script appends pants too.
stem = ref_mat.name.split(".")[0] if ref_mat is not None else None
orphans = [m.name for m in bpy.data.materials
           if m.users == 0 and m.name.endswith((".001", ".002"))
           and stem and m.name.split(".")[0] == stem]
for name in orphans:
    bpy.data.materials.remove(bpy.data.materials[name])
report["removed_orphan_materials"] = orphans

# Every vertex group must resolve to a bone, or that part of the mesh silently ignores the rig.
bone_names = {b.name for b in rig.data.bones}
group_names = {g.name for g in shell.vertex_groups}
unmatched = sorted(group_names - bone_names)
weighted_groups = set()
for v in shell.data.vertices:
    for g in v.groups:
        if g.weight > 0.0:
            weighted_groups.add(shell.vertex_groups[g.group].name)
report["vertex_group_check"] = {
    "groups": len(group_names),
    "matching_bones": len(group_names & bone_names),
    "unmatched_groups": unmatched[:20],
    "unmatched_count": len(unmatched),
    "groups_with_actual_weight": len(weighted_groups),
    "weighted_but_unmatched": sorted(weighted_groups - bone_names)[:20],
}
report["shell"] = {
    "verts": len(shell.data.vertices),
    "polys": len(shell.data.polygons),
    "uv_layers": [uv.name for uv in shell.data.uv_layers],
    "materials": [m.name if m else None for m in shell.data.materials],
    "modifiers": [(m.type, getattr(m, "object", None).name if getattr(m, "object", None) else None)
                  for m in shell.modifiers],
    "parent": shell.parent.name if shell.parent else None,
    "matrix_world_scale": [round(c, 6) for c in shell.matrix_world.to_scale()],
    "collection": target_coll.name,
}
report["master_after"] = {"objects": len(bpy.data.objects),
                          "armatures": [o.name for o in bpy.data.objects if o.type == "ARMATURE"]}

# A garment touches only the bones it covers: a T-shirt lands on roughly 21 of 153, so a count
# threshold is meaningless here. (An earlier version required >= 50 and refused a perfectly good
# shell.) The invariants that actually matter are that no weighted group is missing a bone, that
# every vertex is weighted, and that the weights are normalised.
mass = 0.0
weighted_verts = 0
for v in shell.data.vertices:
    live = [g.weight for g in v.groups if g.weight > 0.0]
    if live:
        weighted_verts += 1
        mass += sum(live)
mean_sum = mass / max(1, weighted_verts)
report["weight_check"] = {
    "weighted_vertices": weighted_verts,
    "total_vertices": len(shell.data.vertices),
    "mean_weight_sum": round(mean_sum, 4),
}

vcheck = report["vertex_group_check"]
failures = list(vcheck["weighted_but_unmatched"])
if vcheck["groups_with_actual_weight"] == 0:
    failures.append("no vertex group carries any weight")
if weighted_verts < len(shell.data.vertices):
    failures.append("%d vertices carry no weight"
                    % (len(shell.data.vertices) - weighted_verts))
if abs(mean_sum - 1.0) > 0.01:
    failures.append("weights are not normalised (mean sum %.4f)" % mean_sum)
report["failures"] = failures

print("APPEND_JSON_BEGIN")
print(json.dumps(report, indent=2))
print("APPEND_JSON_END")

if failures:
    raise SystemExit("APPEND FAILED: %s" % "; ".join(failures))

target = opts.out or opts.master
bpy.ops.wm.save_as_mainfile(filepath=target, compress=True)
print("APPEND saved %s (%.1f MB)" % (target, os.path.getsize(target) / 1024 / 1024))
