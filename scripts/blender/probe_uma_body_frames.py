"""Probe a UMA source-body FBX standalone: object names, rig, units, and how far mesh and skeleton sit apart.

The headline number is the bone-to-mesh gap as a FRACTION OF BODY LENGTH, not in metres. Both UMA source
bodies arrive with the mesh and the skeleton in two different frames and both read ~107%; the male's
absolute gap is 2.14 m and the female's is 2.15 cm only because her file imports 100x smaller. Thresholded
in metres, the same defect calls the male "MIS-FRAMED" and the female "ALIGNED".

READ-ONLY - opens nothing, saves nothing.

Run:
  blender --background --factory-startup --python scripts\\blender\\probe_uma_body_frames.py -- ^
      --fbx <path-to-body.fbx>
"""

import sys

import bpy
from mathutils import Matrix, Vector

argv = sys.argv
rest = argv[argv.index("--") + 1:] if "--" in argv else []
FBX = rest[0] if rest else r"A:\Zombera\artifacts\uma-export\source\Female_Unified_binary.fbx"

WATCH = ["LowerBack", "Spine", "Head", "LeftHand", "RightHand",
         "LeftFoot", "RightFoot", "LeftToeBase", "RightToeBase"]


def fmt_vec(v):
    return "(%.4f, %.4f, %.4f)" % (v.x, v.y, v.z)


bpy.ops.wm.read_factory_settings(use_empty=True)
imported = bpy.ops.import_scene.fbx(filepath=FBX, automatic_bone_orientation=True)
print("=" * 88)
print("UMA SOURCE BODY PROBE")
print("=" * 88)
print("fbx   : %s" % FBX)
print("result: %s" % (imported,))

objects = list(bpy.data.objects)
print()
print("--- OBJECTS AFTER IMPORT (%d) ---" % len(objects))
for o in sorted(objects, key=lambda x: x.name):
    extra = ""
    if o.type == "MESH":
        extra = " verts=%d vgroups=%d uv=%d" % (len(o.data.vertices), len(o.vertex_groups),
                                                len(o.data.uv_layers))
    elif o.type == "ARMATURE":
        extra = " bones=%d" % len(o.data.bones)
    mw = o.matrix_world
    loc, rot, scale = mw.decompose()
    print("  %-24s %-9s parent=%-16s loc=%-28s scale=%s%s"
          % (o.name, o.type, o.parent.name if o.parent else "-",
             fmt_vec(loc), fmt_vec(scale), extra))

arms = [o for o in objects if o.type == "ARMATURE"]
meshes = [o for o in objects if o.type == "MESH"]
if len(arms) != 1 or len(meshes) != 1:
    print()
    print("!! expected exactly 1 armature + 1 mesh, got %d + %d" % (len(arms), len(meshes)))
    raise SystemExit(0)

arm, mesh = arms[0], meshes[0]

print()
print("--- ARMATURE '%s' ---" % arm.name)
print("  matrix_world: loc=%s scale=%s"
      % (fmt_vec(arm.matrix_world.to_translation()), fmt_vec(arm.matrix_world.to_scale())))
print("  top-level bones: %s"
      % ", ".join(b.name for b in arm.data.bones if b.parent is None))
print("  bone names matching mesh vgroups: %d / %d"
      % (len({g.name for g in mesh.vertex_groups} & {b.name for b in arm.data.bones}),
         len(mesh.vertex_groups)))

print()
print("--- MESH '%s' ---" % mesh.name)
print("  matrix_world: loc=%s scale=%s"
      % (fmt_vec(mesh.matrix_world.to_translation()), fmt_vec(mesh.matrix_world.to_scale())))
print("  modifiers: %s"
      % ", ".join("%s->%s" % (m.type, getattr(m.object, "name", "-")) for m in mesh.modifiers))
wpts = [mesh.matrix_world @ v.co for v in mesh.data.vertices]
print("  world bounds: %s .. %s"
      % (fmt_vec(Vector((min(p.x for p in wpts), min(p.y for p in wpts), min(p.z for p in wpts)))),
         fmt_vec(Vector((max(p.x for p in wpts), max(p.y for p in wpts), max(p.z for p in wpts))))))
lpts = [v.co for v in mesh.data.vertices]
print("  local bounds: %s .. %s"
      % (fmt_vec(Vector((min(p.x for p in lpts), min(p.y for p in lpts), min(p.z for p in lpts)))),
         fmt_vec(Vector((max(p.x for p in lpts), max(p.y for p in lpts), max(p.z for p in lpts))))))

print()
print("--- HOW FAR THE SKELETON IS FROM THE MESH IT DRIVES (world space) ---")
gaps = []
for group in mesh.vertex_groups:
    bone = arm.data.bones.get(group.name)
    if bone is None:
        continue
    acc = Vector((0.0, 0.0, 0.0))
    wsum = 0.0
    for v in mesh.data.vertices:
        for vg in v.groups:
            if vg.group == group.index and vg.weight > 0.0:
                acc += wpts[v.index] * vg.weight
                wsum += vg.weight
    if wsum <= 0.0:
        continue
    bone_world = arm.matrix_world @ bone.head_local
    gaps.append(((acc / wsum) - bone_world).length)
gaps.sort()
if gaps:
    # The gap is measured in WORLD space, so the normaliser must be the WORLD extent too. Mixing the
    # world gap with the mesh's LOCAL extent is a silent factor-of-100 error on this file: her local
    # coordinates are metres while her object carries a 0.01 scale, so local 1.994 m is world 0.0199 m.
    span = max(max(p[i] for p in wpts) - min(p[i] for p in wpts) for i in range(3))
    print("  bones with weights: %d" % len(gaps))
    print("  gap median=%.5f m  p90=%.5f m  max=%.5f m" % (gaps[len(gaps) // 2],
                                                         gaps[int(0.9 * len(gaps))], gaps[-1]))
    # Judge the gap as a FRACTION OF BODY LENGTH, never in absolute metres. Measured on this file: the
    # gap is 2.15 cm, which reads as tiny - but the figure is only 1.99 cm tall, so that gap is 108% of
    # her body. An absolute threshold calls that "ALIGNED" and hides the very fault it exists to catch.
    fraction = gaps[len(gaps) // 2] / span if span else 0.0
    print("  world longest extent=%.5f m -> median gap is %.1f%% of body length"
          % (span, 100 * fraction))
    print("  VERDICT: %s (a correct rig reads a few percent; a mesh/skeleton frame split reads ~100%%)"
          % ("ALIGNED" if fraction <= 0.15 else "MIS-FRAMED - a rigid fit is needed"))

print()
print("--- PER-BONE HEAD, ARMATURE-LOCAL vs WORLD ---")
for name in WATCH:
    bone = arm.data.bones.get(name)
    if bone is None:
        print("  %-14s MISSING" % name)
        continue
    print("  %-14s head_local=%-28s head_world=%s"
          % (name, fmt_vec(bone.head_local), fmt_vec(arm.matrix_world @ bone.head_local)))

print()
print("PROBE DONE (nothing saved)")
