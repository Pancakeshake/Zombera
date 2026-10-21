"""Probe the UMA shirt shell and its rig inside Master_with_UMA.blend.

Read-only: opens the master, measures, never saves.

Run:
  blender --background <master.blend> --python AgentScripts/probe_master_shirt.py
"""

import sys

import bpy
from mathutils import Vector

MESH = "Shirt_Shell"
ARMATURE = "Hips"
BODY = "UMA_Human_Male"

# UMA's wrapper chain: the nodes UMAMeshData.FindRoot walks, plus UmaValidateRigStage.RequiredBones[0].
WRAPPERS = ["Uma_HumanMale", "Root", "Global", "Position"]
REQUIRED = ["Hips", "LowerBack", "Spine", "Spine1", "Neck", "Head",
            "LeftShoulder", "LeftArm", "RightShoulder", "RightArm",
            "LeftUpLeg", "RightUpLeg"]

out = []


def say(text=""):
    out.append(text)
    print(text, flush=True)


def bbox(points):
    if not points:
        return None
    lo = Vector((min(p.x for p in points), min(p.y for p in points), min(p.z for p in points)))
    hi = Vector((max(p.x for p in points), max(p.y for p in points), max(p.z for p in points)))
    return lo, hi


def describe_mesh(obj):
    world = [obj.matrix_world @ v.co for v in obj.data.vertices]
    raw = bbox(world)

    depsgraph = bpy.context.evaluated_depsgraph_get()
    evaluated = obj.evaluated_get(depsgraph)
    data = evaluated.to_mesh()
    posed = [obj.matrix_world @ v.co for v in data.vertices]
    evaluated.to_mesh_clear()
    pos = bbox(posed)

    loc, rot, scl = obj.matrix_world.decompose()
    say("  matrix_world: loc=(%.4f, %.4f, %.4f) rot_euler=(%.2f, %.2f, %.2f) scale=(%.4f, %.4f, %.4f)"
        % (loc.x, loc.y, loc.z,
           rot.to_euler().x, rot.to_euler().y, rot.to_euler().z, scl.x, scl.y, scl.z))
    say("  parent=%s (type=%s)  parent_bone=%s"
        % (obj.parent.name if obj.parent else None, obj.parent_type,
           obj.parent_bone or "-"))
    say("  verts=%d polys=%d tris=%d"
        % (len(obj.data.vertices), len(obj.data.polygons),
           sum(max(0, len(p.vertices) - 2) for p in obj.data.polygons)))
    say("  uv_layers=%s   materials=%s"
        % ([u.name for u in obj.data.uv_layers],
           [s.material.name if s.material else None for s in obj.material_slots]))
    say("  modifiers=%s"
        % [(m.type, getattr(m.object, "name", None) if getattr(m, "object", None) else None)
           for m in obj.modifiers])
    if raw:
        say("  REST  bbox x %.3f..%.3f  y %.3f..%.3f  z %.3f..%.3f   size %.4f x %.4f x %.4f m"
            % (raw[0].x, raw[1].x, raw[0].y, raw[1].y, raw[0].z, raw[1].z,
               raw[1].x - raw[0].x, raw[1].y - raw[0].y, raw[1].z - raw[0].z))
    if pos:
        say("  POSED bbox x %.3f..%.3f  y %.3f..%.3f  z %.3f..%.3f"
            % (pos[0].x, pos[1].x, pos[0].y, pos[1].y, pos[0].z, pos[1].z))

    groups = [g.name for g in obj.vertex_groups]
    say("  vertex_groups=%d: %s" % (len(groups), ", ".join(sorted(groups)) or "-"))

    weighted = 0
    influences = {}
    for vert in obj.data.vertices:
        live = [g for g in vert.groups if g.weight > 0.0]
        if live:
            weighted += 1
        influences[len(live)] = influences.get(len(live), 0) + 1
    say("  weighted verts %d/%d   influences/vert %s"
        % (weighted, len(obj.data.vertices),
           {k: influences[k] for k in sorted(influences)}))


def describe_armature(obj):
    bones = [b.name for b in obj.data.bones]
    loc, rot, scl = obj.matrix_world.decompose()
    say("  bones=%d" % len(bones))
    say("  matrix_world: loc=(%.4f, %.4f, %.4f) scale=(%.4f, %.4f, %.4f)"
        % (loc.x, loc.y, loc.z, scl.x, scl.y, scl.z))
    say("  parent=%s" % (obj.parent.name if obj.parent else None))
    say("  has 'Hips' BONE: %s   (armature OBJECT is named %r)"
        % ("Hips" in bones, obj.name))
    say("  wrapper chain present: %s"
        % {w: (w in bones) for w in WRAPPERS})
    missing = [b for b in REQUIRED if b not in bones]
    say("  RequiredBones missing: %s" % (missing or "none"))
    roots = [b.name for b in obj.data.bones if b.parent is None]
    say("  root bones (no parent): %s" % roots)
    # A posed armature would bake its pose into the garment on export.
    posed = {pb.name: tuple(round(v, 4) for v in pb.matrix_basis.to_translation())
             for pb in obj.pose.bones
             if pb.matrix_basis != pb.matrix_basis.Identity(4)}
    say("  posed bones (non-identity matrix_basis): %d %s"
        % (len(posed), list(posed.items())[:6]))


say("=" * 90)
say("SOURCE: %s" % bpy.data.filepath)
say("=" * 90)

for name in (MESH, ARMATURE, BODY):
    obj = bpy.data.objects.get(name)
    say("")
    say("--- %s ---" % name)
    if obj is None:
        say("  MISSING")
        continue
    say("  type=%s collections=%s"
        % (obj.type, sorted(c.name for c in obj.users_collection)))
    say("  hide_viewport=%s hide_get=%s hide_render=%s"
        % (obj.hide_viewport, obj.hide_get(), obj.hide_render))
    if obj.type == "MESH":
        describe_mesh(obj)
    elif obj.type == "ARMATURE":
        describe_armature(obj)

# Which other meshes carry weights to this rig? Useful to see the sibling garments.
say("")
say("--- other skinned meshes on the UMA armature ---")
arm = bpy.data.objects.get(ARMATURE)
for obj in sorted(bpy.data.objects, key=lambda o: o.name):
    if obj.type != "MESH" or obj is arm:
        continue
    if any(m.type == "ARMATURE" and m.object is arm for m in obj.modifiers) or obj.parent is arm:
        say("  %-22s verts=%5d uv=%d groups=%3d coll=%s"
            % (obj.name, len(obj.data.vertices), len(obj.data.uv_layers),
               len(obj.vertex_groups), sorted(c.name for c in obj.users_collection)))

say("")
say("Blender %s" % bpy.app.version_string)
