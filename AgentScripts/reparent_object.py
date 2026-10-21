"""Parent one object to another while keeping its world transform exactly.

`obj.parent = other` alone MOVES the child: Blender recomputes `matrix_world` as
`parent.matrix_world @ matrix_parent_inverse @ matrix_basis`, and with the default identity
parent-inverse the child jumps by the parent's whole transform. On this rig the parent's matrix
carries the 0.01 scale, so the child would land 100x off. The inverse is therefore set from the
new parent and the world bounding box is compared before and after -- a reparent that silently
teleports the mesh is the failure mode worth guarding.

Usage:
  blender --background --factory-startup --python AgentScripts\reparent_object.py \
      -- <file.blend> --child BackPack_Retopo.001 --parent BackPack_Retopo [--save]
"""

import argparse
import json
import sys

import bpy

argv = sys.argv
raw = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="reparent_object")
p.add_argument("file")
p.add_argument("--child", required=True)
p.add_argument("--parent", required=True)
p.add_argument("--unparent-rig", action="store_true",
               help="clear an ARMATURE modifier on the child so it stays rigid instead of "
                    "deforming through the rig separately from its new parent")
p.add_argument("--save", action="store_true")
p.add_argument("--json", default=None)
opts = p.parse_args(raw)

bpy.ops.wm.open_mainfile(filepath=opts.file)

child = bpy.data.objects.get(opts.child)
parent = bpy.data.objects.get(opts.parent)
if child is None:
    raise SystemExit("no child %r" % opts.child)
if parent is None:
    raise SystemExit("no parent %r" % opts.parent)
if child is parent:
    raise SystemExit("child and parent are the same object")

# Reading matrix_world on a hidden object returns a stale value, so make both visible first.
for o in (child, parent):
    if o.hide_viewport:
        o.hide_viewport = False
bpy.context.view_layer.update()


def world_bbox(obj):
    pts = [obj.matrix_world @ v.co for v in obj.data.vertices]
    return ([min(q[i] for q in pts) for i in range(3)],
            [max(q[i] for q in pts) for i in range(3)])


before = world_bbox(child)
report = {
    "child": child.name,
    "parent": parent.name,
    "parent_before": child.parent.name if child.parent else None,
    "parent_type_before": child.parent_type,
    "bbox_before": [[round(c, 6) for c in before[0]], [round(c, 6) for c in before[1]]],
    "scale_before": [round(c, 6) for c in child.matrix_world.decompose()[2]],
}

child.parent = parent
child.parent_type = "OBJECT"
child.matrix_parent_inverse = parent.matrix_world.inverted()
bpy.context.view_layer.update()

after = world_bbox(child)
report["bbox_after"] = [[round(c, 6) for c in after[0]], [round(c, 6) for c in after[1]]]
report["scale_after"] = [round(c, 6) for c in child.matrix_world.decompose()[2]]
drift = max(abs(after[0][i] - before[0][i]) for i in range(3))
drift = max(drift, max(abs(after[1][i] - before[1][i]) for i in range(3)))
report["world_drift_m"] = round(drift, 6)

removed = []
if opts.unparent_rig:
    for m in list(child.modifiers):
        if m.type == "ARMATURE":
            removed.append(m.object.name if m.object else "?")
            child.modifiers.remove(m)
report["removed_armature_modifiers"] = removed
report["child_modifiers"] = [(m.type, m.object.name if getattr(m, "object", None) else None)
                             for m in child.modifiers]

failures = []
if drift > 1e-5:
    failures.append("reparent moved the child by %.6f m" % drift)
report["failures"] = failures

print("REPARENT_JSON_BEGIN")
print(json.dumps(report, indent=1))
print("REPARENT_JSON_END")

if failures:
    raise SystemExit("REPARENT FAILED: %s" % "; ".join(failures))

if opts.save:
    bpy.ops.wm.save_as_mainfile(filepath=opts.file, compress=True)
    print("REPARENT saved %s" % opts.file)

if opts.json:
    import os
    os.makedirs(os.path.dirname(os.path.abspath(opts.json)), exist_ok=True)
    with open(opts.json, "w", encoding="utf-8") as fh:
        json.dump(report, fh, indent=1)
