"""How far does each finger's FLESH sit off its bone axis? Decides whether centring on the flesh is safe.

Centring the cloth on the flesh axis instead of the bone is what closed the female's digits 03/04 (38
exposed skin vertices -> 13) but it cost the male three vertices on digits he was already covering, which
says the correction should only apply where the bone is a bad proxy. This prints the magnitude per digit
for both races, so a threshold can be chosen from measurement rather than taste.

    blender --background <blend with both rigs> --python AgentScripts/probe_flesh_offset.py
"""
import sys

import bpy
import numpy as np
from mathutils import Vector

sys.path.insert(0, r"A:\Zombera\scripts\blender")
import glove_register


def flesh_offset(digit, hand_pts, sample_from=0.35):
    offs = []
    for p in hand_pts:
        da = (p - digit["base"]).dot(digit["axis"])
        u = da / max(1e-6, digit["len"])
        if u < sample_from or u > 1.0:
            continue
        offs.append((p - digit["base"]) - digit["axis"] * da)
    if len(offs) < 6:
        return None
    return sum(offs, Vector()) / len(offs)


def radius_about(digit, hand_pts, axis_offset, lo=0.35, hi=1.0):
    vals = []
    for p in hand_pts:
        da = (p - digit["base"]).dot(digit["axis"])
        u = da / max(1e-6, digit["len"])
        if u < lo or u > hi:
            continue
        vals.append((p - digit["base"] - digit["axis"] * da - axis_offset).length)
    return float(np.median(vals)) if len(vals) > 6 else None


for rig_name, body_name in (("Hips", "UMA_Human_Male"), ("Hips_Female", "UMA_Human_Female")):
    rig, body = bpy.data.objects.get(rig_name), bpy.data.objects.get(body_name)
    if rig is None or body is None:
        print("\n%s: absent" % rig_name)
        continue
    groups = {g.index: g.name for g in body.vertex_groups}
    per = {}
    for v in body.data.vertices:
        best, weight = None, -1.0
        for g in v.groups:
            if g.weight > weight:
                best, weight = groups.get(g.group), g.weight
        if not best:
            continue
        for side in ("Left", "Right"):
            for chain in ("01", "02", "03", "04", "05"):
                if best.startswith("%sHandFinger%s" % (side, chain)):
                    per.setdefault((side, chain), []).append(body.matrix_world @ v.co)
    print("\n===== %s (%s)" % (rig_name, body_name))
    print("  %-5s %-4s %10s %10s" % ("hand", "fin", "offset_mm", "bone_radius"))
    for side in ("Left", "Right"):
        digits = glove_register._fingers(rig, side)
        for chain in ("01", "02", "03", "04", "05"):
            d = digits.get(chain)
            if d is None:
                continue
            pts = per.get((side, chain)) or []
            off = flesh_offset(d, pts)
            if off is None:
                continue
            r = radius_about(d, pts, off)
            print("  %-5s %-4s %10.2f %10.2f"
                  % (side, chain, off.length * 1e3, (r or 0.0) * 1e3))
