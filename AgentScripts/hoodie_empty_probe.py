"""Dump the EMPTY (non-deforming node) hierarchy from Hoodie_rigged.blend with world positions.

    blender --background --factory-startup --python AgentScripts\\hoodie_empty_probe.py
"""

import traceback

import bpy

BLEND = r"A:\Zombera\hoodie-roundtrip\Hoodie_rigged.blend"
WANT = ["MaleHoodie_Skinned", "Root", "Global", "Position", "Hips",
        "LeftLeg", "RightLeg", "LeftFoot", "RightFoot", "LeftToeBase", "RightToeBase"]


def main():
    bpy.ops.wm.open_mainfile(filepath=BLEND)

    empties = {o.name: o for o in bpy.data.objects if o.type == "EMPTY"}
    print("\n===== EMPTY PROBE =====")
    print("empty count = %d" % len(empties))

    for name in WANT:
        obj = empties.get(name)
        if obj is None:
            print("%-22s ABSENT (maybe a bone/armature)" % name)
            continue
        w = obj.matrix_world.translation
        local = obj.location
        print("%-22s parent=%-22s world=(%9.4f, %9.4f, %9.4f) local=(%9.4f, %9.4f, %9.4f)"
              % (name, obj.parent.name if obj.parent else "-", w.x, w.y, w.z,
                 local.x, local.y, local.z))

    # immediate children of Hips
    hips = empties.get("Hips") or next((o for o in bpy.data.objects if o.name == "Hips"), None)
    if hips is not None:
        print("\nchildren of Hips object: %s" % [c.name for c in hips.children])
        chain = []
        cur = hips
        while cur is not None:
            chain.append(cur.name)
            cur = cur.parent
        print("Hips parent chain (bottom-up): %s" % " <- ".join(chain))

    # every top-level (parentless) object
    print("\nparentless objects: %s" % sorted(o.name for o in bpy.data.objects if o.parent is None))

    # empties that are direct children of an armature
    for arm in [o for o in bpy.data.objects if o.type == "ARMATURE"]:
        kids = [c.name for c in arm.children]
        print("armature %-12s has %d object children: %s" % (arm.name, len(kids), kids[:10]))


try:
    main()
except Exception:
    traceback.print_exc()
