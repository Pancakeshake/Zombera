"""Is the male->female hand carry sound? The female's right thumb is the one thing no pass touches.

`glove_xform` places the pair on the MALE hands and then carries it onto hers with `F_female @ inv(F_male)`
per digit, where `hand_frame` builds its axes from the hand bone plus the knuckle and takes the hand's roll
from the bone's own Z column. If that frame is not mirrored consistently between the two rigs, the carry
that is correct on her left hand is wrong on her right - and the thumb, sitting 43 degrees off the fingers,
is the digit that pays for it. This prints both frames, the carry transform for each side, and what the
carry does to a point on each thumb.

    blender --background <blend with Hips and Hips_Female> --python AgentScripts/probe_glove_carry.py
"""
import math
import sys

import bpy
from mathutils import Vector

sys.path.insert(0, r"A:\Zombera\scripts\blender")
import glove_xform
import glove_register

male = bpy.data.objects.get("Hips")
female = bpy.data.objects.get("Hips_Female")
if male is None or female is None:
    raise SystemExit("need both Hips and Hips_Female in the file")


def describe(matrix):
    scale = matrix.to_scale()
    euler = matrix.to_euler("XYZ")
    return ("loc (%.3f, %.3f, %.3f)  scale %.4f  euler (%6.1f, %6.1f, %6.1f)"
            % (matrix.translation.x, matrix.translation.y, matrix.translation.z,
               scale.x, math.degrees(euler.x), math.degrees(euler.y), math.degrees(euler.z)))


print("=== hand frames (origin at the wrist, +Y along the fingers, +Z out of the palm) ===")
frames = {}
for label, rig in (("male", male), ("female", female)):
    for side in ("Left", "Right"):
        f = glove_xform.hand_frame(rig, side)
        frames[(label, side)] = f
        print("  %-6s %-5s %s" % (label, side, describe(f) if f else "NONE"))

print("\n=== the carry F_female @ inv(F_male), per side ===")
for side in ("Left", "Right"):
    a, b = frames[("male", side)], frames[("female", side)]
    if a is None or b is None:
        print("  %-5s missing" % side)
        continue
    xform = b @ a.inverted()
    print("  %-5s %s" % (side, describe(xform)))
    # what it does to the thumb's tip: a well-behaved carry keeps each thumb on its own thumb
    male_digits = glove_register._fingers(male, side)
    female_digits = glove_register._fingers(female, side)
    if "05" in male_digits and "05" in female_digits:
        m = male_digits["05"]
        f = female_digits["05"]
        m_tip = m["base"] + m["axis"] * m["len"]
        moved = xform @ m_tip
        f_tip = f["base"] + f["axis"] * f["len"]
        print("        thumb tip: male %s -> carried %s, hers %s  (carry error %.1f mm, and %.1f mm from"
              " her wrist along her thumb axis)"
              % (tuple(round(v, 3) for v in m_tip), tuple(round(v, 3) for v in moved),
                 tuple(round(v, 3) for v in f_tip), (moved - f_tip).length * 1e3,
                 (moved - f["base"]).dot(f["axis"]) * 1e3))
        # the same test for the middle finger, as the control: if the fingers are right and the thumb is
        # wrong, the fault is the thumb's frame relationship, not the carry itself
        if "03" in male_digits and "03" in female_digits:
            m3, f3 = male_digits["03"], female_digits["03"]
            moved3 = xform @ (m3["base"] + m3["axis"] * m3["len"])
            print("        finger 03 tip: carry error %.1f mm" % ((moved3 - (f3["base"] + f3["axis"] * f3["len"])).length * 1e3))
