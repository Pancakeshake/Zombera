"""Compare a garment's torso width against the body's, at the same heights.

If a shirt is wider than the torso it is worn on, the surplus fabric has to pile up somewhere, and no
amount of relaxing removes it - it only moves. This measures whether that is what is happening, and by
how much, before any correction is attempted.

Read-only.

Run:
  blender --background <master.blend> --python AgentScripts/probe_width_match.py
"""

import bpy


def evaluated_points(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    pts = [mw @ v.co for v in me.vertices]
    ev.to_mesh_clear()
    return pts


def widths(points, z0, z1, half_limit, centre_x):
    """X extent and Y extent of points in a height band, keeping only the torso column."""
    sel = [p for p in points if z0 <= p.z <= z1 and abs(p.x - centre_x) <= half_limit]
    if not sel:
        return None
    xs = [p.x for p in sel]
    ys = [p.y for p in sel]
    return (max(xs) - min(xs), max(ys) - min(ys), len(sel))


for tag, body_name, rig_name, garments in (
        ("Male", "UMA_Human_Male", "Hips", ("White_Shirt_M",)),
        ("Female", "UMA_Human_Female", "Hips_Female", ("White_Shirt_F",))):
    rig = bpy.data.objects[rig_name]
    mw = rig.matrix_world
    bones = rig.data.bones
    lower_back = mw @ bones["LowerBack"].head_local
    spine1_tail = mw @ bones["Spine1"].tail_local
    left_arm = mw @ bones["LeftArm"].head_local
    right_arm = mw @ bones["RightArm"].head_local
    centre_x = (left_arm.x + right_arm.x) / 2.0
    half = abs(left_arm.x - right_arm.x) / 2.0

    body = evaluated_points(bpy.data.objects[body_name])
    height = max(p.z for p in body) - min(p.z for p in body)

    print()
    print("=" * 92)
    print("%s   torso band %.3f..%.3f   centre_x %+.4f   shoulder half-width %.4f"
          % (tag, lower_back.z, spine1_tail.z, centre_x, half))
    print("=" * 92)

    # three bands up the torso, so a surplus in one place is not averaged away
    span = spine1_tail.z - lower_back.z
    for label, lo, hi in (("waist", 0.0, 0.35), ("mid", 0.35, 0.70), ("chest", 0.70, 1.05)):
        z0 = lower_back.z + lo * span
        z1 = lower_back.z + hi * span
        bw = widths(body, z0, z1, half, centre_x)
        if bw is None:
            print("  %-8s z %.3f..%.3f  (no body points)" % (label, z0, z1))
            continue
        print("  %-8s z %.3f..%.3f  body   width %.4f  depth %.4f  (%d pts)"
              % (label, z0, z1, bw[0], bw[1], bw[2]))
        for g in garments:
            gp = evaluated_points(bpy.data.objects[g])
            gw = widths(gp, z0, z1, half, centre_x)
            if gw is None:
                print("           %-16s (no points in band)" % g)
                continue
            print("           %-16s width %.4f  depth %.4f  (%d pts)   width ratio %.3f  depth ratio %.3f"
                  % (g, gw[0], gw[1], gw[2], gw[0] / bw[0] if bw[0] else 0.0,
                     gw[1] / bw[1] if bw[1] else 0.0))
    print("  body height %.4f" % height)

print()
print("PROBE_DONE")
