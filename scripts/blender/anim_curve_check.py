"""Report whether a baked action's curves actually vary, and what the object inventory looks like.

Two things to separate: an action whose curves are all constant (the bake captured identity, so the
constraint never evaluated) versus curves that vary but drive nothing (bones not in the deform chain,
or the mesh bound to a different armature).

Usage: blender -b --factory-startup --python anim_curve_check.py -- <blend>
"""
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
bpy.ops.wm.open_mainfile(filepath=args[0])

rig = next(o for o in bpy.data.objects if o.type == "ARMATURE")
act = rig.animation_data.action if rig.animation_data else None
print("RIG %r  action=%r  frame=%d" % (rig.name, act.name if act else None, bpy.context.scene.frame_current))


def curves_of(a):
    direct = getattr(a, "fcurves", None)
    if direct is not None:
        return list(direct)
    out = []
    for layer in getattr(a, "layers", []):
        for strip in getattr(layer, "strips", []):
            for bag in getattr(strip, "channelbags", []):
                out.extend(bag.fcurves)
    return out


curves = curves_of(act) if act else []
print("CURVES %d" % len(curves))
varying = 0
for fc in curves[:200]:
    vals = [kp.co[1] for kp in fc.keyframe_points]
    rng = (max(vals) - min(vals)) if vals else 0.0
    if rng > 1e-6:
        varying += 1
    if fc.data_path.endswith("rotation_quaternion") and fc.array_index == 0:
        print("  %-40s idx=%d keys=%d range=%.6f  %s"
              % (fc.data_path.split('"')[1] if '"' in fc.data_path else fc.data_path,
                 fc.array_index, len(vals), rng, "VARIES" if rng > 1e-6 else "constant"))
print("VARYING_CURVES %d of %d (sampled %d)" % (varying, len(curves), min(200, len(curves))))

# Object inventory - which mesh is bound to what.
print("OBJECTS:")
for o in bpy.data.objects:
    extra = ""
    if o.type == "MESH":
        mods = [(m.type, getattr(m, "object", None).name if getattr(m, "object", None) else None)
                for m in o.modifiers]
        extra = " verts=%d groups=%d mods=%s hide_render=%s" % (
            len(o.data.vertices), len(o.vertex_groups), mods, o.hide_render)
    elif o.type == "ARMATURE":
        extra = " bones=%d" % len(o.data.bones)
    print("  %-10s %-24r%s" % (o.type, o.name, extra))

# Does the MESH contain the bones the action keys? A mesh bound to a different armature explains a
# static result even when the curves vary.
keyed = sorted({fc.data_path.split('"')[1] for fc in curves if '"' in fc.data_path})
for o in bpy.data.objects:
    if o.type != "MESH":
        continue
    groups = {g.name for g in o.vertex_groups}
    hit = [k for k in keyed if k in groups]
    print("MESH %r vertex_groups=%d  keyed-bones-present=%d/%d  %s"
          % (o.name, len(groups), len(hit), len(keyed), hit[:8]))

print("DONE_CURVECHECK")
