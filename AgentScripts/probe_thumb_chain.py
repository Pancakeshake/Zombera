"""Which chain is the THUMB? `glove_register` skips `THUMB = "05"` and only that digit is still exposed.

A thumb is identifiable without guessing: it is the digit whose bone chain sits furthest from the palm's
knuckle line and whose axis is furthest from the other four. This prints, per chain, the axis, the angle
to the middle digit, and the tip's distance from the wrist, for both rigs and both races.

    blender --background <blend with both rigs> --python AgentScripts/probe_thumb_chain.py
"""
import sys

import bpy

sys.path.insert(0, r"A:\Zombera\scripts\blender")
import glove_register

for rig_name, sides in (("Hips", ("Left", "Right")), ("Hips_Female", ("Left", "Right"))):
    rig = bpy.data.objects.get(rig_name)
    if rig is None:
        print("\n%s: absent" % rig_name)
        continue
    print("\n===== %s" % rig_name)
    for side in sides:
        digits = glove_register._fingers(rig, side)
        if not digits:
            continue
        wrist = rig.matrix_world @ rig.pose.bones[side + "Hand"].head
        middle = digits.get("03")
        print("  %s" % side)
        for chain in sorted(digits):
            d = digits[chain]
            tip = d["base"] + d["axis"] * d["len"]
            angle = 0.0
            if middle is not None and chain != "03":
                angle = d["axis"].angle(middle["axis"]) * 57.29578
            print("    finger %s  len %6.1f mm  tip->wrist %6.1f mm  base->wrist %6.1f mm  angle-to-03 %5.1f deg"
                  % (chain, d["len"] * 1e3, (tip - wrist).length * 1e3,
                     (d["base"] - wrist).length * 1e3, angle))
