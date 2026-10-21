r"""Is the exported mesh the one that is on screen?

THE ASSUMPTION UNDER TEST. `bake_mesh_to_world` reads `mesh_obj.data.vertices`, i.e. the RAW mesh with the
ARMATURE modifier unapplied, and keeps the world positions unchanged on the stated reasoning that "at rest
the armature deform is the identity". That is only true if the armature is actually AT REST. If the pose
has moved - even a little - the export carries the rest shape while Blender displays the posed one, and
every downstream measurement is taken against the wrong surface.

Reports, per mesh: whether the object has any deforming modifier, the largest and median gap between the
raw vertex positions and the evaluated (modifier-applied) ones in world space, and how many pose bones
on the controlling armature are away from their rest matrices.

Run:
    blender --background <master.blend> --python AgentScripts\shirt_pose_probe.py -- --mesh Shirt_Shell
"""

import sys

import bpy


def parse_args():
    argv = sys.argv
    argv = argv[argv.index("--") + 1:] if "--" in argv else []
    opts = {}
    key = None
    for token in argv:
        if token.startswith("--"):
            key = token[2:]
            opts[key] = True
        elif key:
            opts[key] = token
            key = None
    return opts


def main():
    opts = parse_args()
    name = opts.get("mesh", "Shirt_Shell")
    obj = bpy.data.objects.get(name)
    if obj is None or obj.type != "MESH":
        raise SystemExit("mesh %r not found" % name)

    print("[pose] object=%s verts=%d modifiers=%s"
          % (obj.name, len(obj.data.vertices), [m.type for m in obj.modifiers]))

    depsgraph = bpy.context.evaluated_depsgraph_get()
    evaluated = obj.evaluated_get(depsgraph)
    data = evaluated.to_mesh()
    try:
        raw = [obj.matrix_world @ v.co for v in obj.data.vertices]
        posed = [evaluated.matrix_world @ v.co for v in data.vertices]
        if len(raw) != len(posed):
            print("[pose] VERTEX COUNT DIFFERS raw=%d evaluated=%d - a modifier is changing topology"
                  % (len(raw), len(posed)))
            return
        gaps = sorted((a - b).length for a, b in zip(raw, posed))
        median = gaps[len(gaps) // 2]
        print("[pose] raw vs evaluated: max=%.6f m  median=%.6f m  moved>1mm=%d/%d"
              % (gaps[-1], median, sum(1 for g in gaps if g > 0.001), len(gaps)))
        if gaps[-1] > 0.001:
            print("[pose] VERDICT: the export is taking the REST mesh, but Blender shows a DIFFERENT one"
                  " - modifiers must be applied before baking")
        else:
            print("[pose] VERDICT: identical - modifiers are no-ops here, the raw mesh IS the display mesh")
    finally:
        evaluated.to_mesh_clear()

    for modifier in obj.modifiers:
        if modifier.type != "ARMATURE" or modifier.object is None:
            continue
        armature = modifier.object
        moved = []
        for bone in armature.pose.bones:
            delta = bone.matrix_basis.to_translation().length
            rotation = bone.matrix_basis.to_quaternion().angle
            scale = (bone.matrix_basis.to_scale() - __import__("mathutils").Vector((1, 1, 1))).length
            if delta > 1e-4 or abs(rotation) > 1e-4 or scale > 1e-4:
                moved.append((bone.name, delta, rotation))
        print("[pose] armature %r bones=%d posed=%d armature_scale=%s"
              % (armature.name, len(armature.pose.bones), len(moved),
                 [round(v, 4) for v in armature.matrix_world.to_scale()]))
        for bone_name, delta, rotation in moved[:8]:
            print("[pose]   posed bone %-24s translate=%.5f m rotate=%.4f rad"
                  % (bone_name, delta, rotation))


main()
