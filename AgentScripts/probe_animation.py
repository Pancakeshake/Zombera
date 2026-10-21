"""Find every piece of animation in the master: actions, NLA tracks, drivers, constraints.

The question: what does the MALE rig have that the female rig does not, so it can be copied exactly
rather than re-created by guesswork.

Blender 5.1 uses SLOTTED actions: `action.fcurves` no longer exists for a layered action, and the
curves live under layers -> strips -> channelbags (per slot). This reads both shapes.

Read-only.

Run:
  blender --background <master.blend> --python AgentScripts/probe_animation.py
"""

import bpy


def fcurves_of(action):
    """Every fcurve of an action, across the legacy and the slotted/layered API."""
    try:
        legacy = action.fcurves
    except AttributeError:
        legacy = None
    if legacy is not None:
        try:
            if len(legacy):
                return list(legacy)
        except TypeError:
            return list(legacy)
    out = []
    for layer in getattr(action, "layers", []):
        for strip in getattr(layer, "strips", []):
            for bag in getattr(strip, "channelbags", []):
                out.extend(bag.fcurves)
    return out


def slot_names(action):
    names = []
    for slot in getattr(action, "slots", []):
        names.append("%s(%s)" % (slot.name_display or slot.name, slot.target_id_type))
    return names


print("=" * 100)
print("ACTIONS in the file: %d" % len(bpy.data.actions))
print("=" * 100)
for action in bpy.data.actions:
    curves = fcurves_of(action)
    keys = 0
    groups = set()
    paths = set()
    for fc in curves:
        keys += len(fc.keyframe_points)
        groups.add(fc.group.name if fc.group else "-")
        head = fc.data_path.split("[")[0]
        parts = head.split(".")
        paths.add(parts[-1] if len(parts) > 1 else head)
    users = []
    for obj in bpy.data.objects:
        ad = obj.animation_data
        if ad is None:
            continue
        if ad.action is action:
            users.append(obj.name)
        for track in ad.nla_tracks:
            for strip in track.strips:
                if strip.action is action:
                    users.append("%s[nla:%s]" % (obj.name, track.name))
    print()
    print("  %s" % action.name)
    print("    fcurves=%d keys=%d frame_range=%s"
          % (len(curves), keys, tuple(round(v, 2) for v in action.frame_range)))
    print("    users=%s" % users)
    print("    slots=%s  fake_user=%s" % (slot_names(action), action.use_fake_user))
    print("    properties: %s" % sorted(paths))
    print("    groups: %s" % sorted(groups)[:14])
    a, b = int(action.frame_range[0]), int(action.frame_range[1])
    if curves:
        fc = curves[0]
        print("    sample fcurve: %s [%d]  keys@%s = %s"
              % (fc.data_path, fc.array_index,
                 [round(k.co[0], 1) for k in list(fc.keyframe_points)[:6]],
                 [round(k.co[1], 4) for k in list(fc.keyframe_points)[:6]]))

print()
print("=" * 100)
print("OBJECTS with animation data, NLA, drivers or constraints")
print("=" * 100)
for obj in sorted(bpy.data.objects, key=lambda o: o.name):
    bits = []
    ad = obj.animation_data
    if ad is not None:
        if ad.action is not None:
            slot = getattr(ad, "action_slot", None)
            bits.append("action=%s%s" % (ad.action.name,
                                        (" slot=%s" % (slot.name_display or slot.name)) if slot else ""))
        if ad.nla_tracks:
            bits.append("nla=%s" % [(t.name, [s.name for s in t.strips],
                                     [t.mute for t in ad.nla_tracks]) for t in ad.nla_tracks])
        if ad.drivers:
            bits.append("drivers=%d" % len(ad.drivers))
    if obj.constraints:
        bits.append("constraints=%s" % [(c.type, getattr(c, "target", None).name
                                         if getattr(c, "target", None) else None)
                                        for c in obj.constraints])
    if obj.type == "ARMATURE":
        bone_constraints = [("%s:%s" % (pb.name, c.type)) for pb in obj.pose.bones
                            for c in pb.constraints]
        if bone_constraints:
            bits.append("bone_constraints=%s" % bone_constraints[:8])
        if obj.data.animation_data is not None:
            bits.append("ARM-DATA action=%s" % (
                obj.data.animation_data.action.name if obj.data.animation_data.action else None))
    if obj.type == "MESH" and obj.data.shape_keys and obj.data.shape_keys.animation_data:
        sk = obj.data.shape_keys.animation_data
        bits.append("shapekeys action=%s" % (sk.action.name if sk.action else None))
    if bits:
        print("  %-30s %-9s %s" % (obj.name, obj.type, "  ".join(bits)))

print()
print("=" * 100)
print("SCENE / TIMELINE")
print("=" * 100)
scene = bpy.context.scene
print("  frame_current=%d  start=%d  end=%d  fps=%d"
      % (scene.frame_current, scene.frame_start, scene.frame_end, scene.render.fps))
print("  markers=%s" % [(m.name, m.frame) for m in scene.timeline_markers])

print()
print("=" * 100)
print("RIG POSE STATE at the current frame")
print("=" * 100)
for rig in sorted([o for o in bpy.data.objects if o.type == "ARMATURE"], key=lambda o: o.name):
    if len(rig.data.bones) < 100:
        continue
    posed = []
    for pb in rig.pose.bones:
        m = pb.matrix_basis
        moved = (m.to_translation().length > 1e-6
                 or abs(m.to_quaternion().angle) > 1e-6)
        if moved:
            posed.append(pb.name)
    print("  %-14s bones=%d posed=%d %s"
          % (rig.name, len(rig.data.bones), len(posed), posed[:10]))

print()
print("PROBE_DONE")
