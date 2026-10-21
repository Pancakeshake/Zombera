"""WHY `arm_section` SOMETIMES REPORTS A 1 cm ARM, AND WHICH BANDS IT LIES ABOUT.

`sleeve_landmark.fit`'s `wrap` term pulls a sleeve ring toward the body's measured section at that station.
On the SWAT armour the measured sections ran, cuff to armhole:

  0.0428 0.0349 0.0296 0.0116 0.0106 0.0460 0.0560 0.0611 0.0611 0.0629 0.0537 0.0294 0.0508 ...
                     ^^^^^^^^^^^^                                                  ^^^^
and `wrap` 0.7 did exactly as told: band 3's ring went from a faithful 0.0586 m to 0.0257 m, which is
inside the 0.0348 m wrist. That is the collapsed sleeve, and it is not the shoulder at all.

`arm_section` casts 24 rays perpendicular to the arm axis from the station and averages the ones that HIT,
discarding the misses.  From a point inside a closed limb every ray hits; from a point outside the limb most
rays miss and the handful that graze a surface average to a nonsense small number.  So the average alone
cannot tell "thin arm" from "the station is not inside the arm".

This prints, per band, how many of the 24 rays hit, the spread, and the point's own distance to the body
surface - which is what distinguishes the two cases.  Read-only.

  blender --background <fitted.blend> --python probe_arm_section.py -- --map map.json --body UMA_Human_Male
"""

import argparse
import json
import math
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import bpy  # noqa: E402
from mathutils import Vector  # noqa: E402
from mathutils.bvhtree import BVHTree  # noqa: E402


def parse_args():
    argv = sys.argv
    argv = argv[argv.index("--") + 1:] if "--" in argv else []
    ap = argparse.ArgumentParser()
    ap.add_argument("--map", required=True, help="a --sleeve-dump JSON, for start/t per band")
    ap.add_argument("--body", default="UMA_Human_Male")
    ap.add_argument("--armature", default="Hips")
    ap.add_argument("--rays", type=int, default=24)
    ap.add_argument("--report", default="")
    return ap.parse_args(argv)


def body_bvh(body):
    """The same construction `EquipClothesOnUmaBody.body_bvh` uses: evaluated, world space."""
    depsgraph = bpy.context.evaluated_depsgraph_get()
    evaluated = body.evaluated_get(depsgraph)
    mesh = evaluated.to_mesh()
    matrix = body.matrix_world
    verts = [matrix @ v.co for v in mesh.vertices]
    polys = [tuple(poly.vertices) for poly in mesh.polygons]
    evaluated.to_mesh_clear()
    return BVHTree.FromPolygons(verts, polys, all_triangles=False), verts


def bone_head(armature, name):
    bone = armature.data.bones.get(name)
    return None if bone is None else armature.matrix_world @ bone.head_local


def main():
    args = parse_args()
    lines = []
    say = lines.append
    with open(os.path.abspath(args.map), encoding="utf-8") as handle:
        data = json.load(handle)
    body = bpy.data.objects.get(args.body)
    armature = bpy.data.objects.get(args.armature)
    if body is None or armature is None:
        raise SystemExit("need body %r and armature %r; this file has %s"
                         % (args.body, args.armature,
                            ", ".join(o.name for o in bpy.data.objects)))
    bvh, verts = body_bvh(body)
    say("body %s: %d evaluated verts; armature %s" % (body.name, len(verts), armature.name))
    say("")
    say("mesh objects in this blend (the arm may not belong to %r at all):" % body.name)
    others = []
    for obj in sorted(bpy.data.objects, key=lambda o: o.name):
        if obj.type != "MESH":
            continue
        world = [obj.matrix_world @ v.co for v in obj.data.vertices]
        if not world:
            continue
        low = [min(p[k] for p in world) for k in range(3)]
        high = [max(p[k] for p in world) for k in range(3)]
        others.append((obj.name, world))
        say("  %-24s %5d verts  x %.3f..%.3f  y %.3f..%.3f  z %.3f..%.3f"
            % (obj.name, len(world), low[0], high[0], low[1], high[1], low[2], high[2]))

    for side_row in data["sides"]:
        side = side_row["side"]
        shoulder = bone_head(armature, "LeftArm" if side == "left" else "RightArm")
        elbow = bone_head(armature, "LeftForeArm" if side == "left" else "RightForeArm")
        wrist = bone_head(armature, "LeftHand" if side == "left" else "RightHand")
        if shoulder is None or elbow is None or wrist is None:
            say("%s: bones missing" % side)
            continue
        start = Vector(side_row["start"])
        upper = elbow - shoulder
        lower = wrist - elbow
        say("")
        say("%s: shoulder (%.3f, %.3f, %.3f) elbow (%.3f, %.3f, %.3f) wrist (%.3f, %.3f, %.3f)"
            % (side, shoulder.x, shoulder.y, shoulder.z, elbow.x, elbow.y, elbow.z,
               wrist.x, wrist.y, wrist.z))
        say("   |shoulder->elbow| %.4f  |elbow->wrist| %.4f   armhole start (%.3f, %.3f, %.3f), "
            "%.4f m from the shoulder"
            % (upper.length, lower.length, start.x, start.y, start.z, (start - shoulder).length))
        say("   band     t    origin                    |o->surface| inside  hits  min    mean   max")

        def station(t):
            if t <= 0.5:
                return start + (elbow - start) * (t / 0.5), (elbow - start).normalized()
            return elbow + (wrist - elbow) * ((t - 0.5) / 0.5), (wrist - elbow).normalized()

        band_t = {}
        band_target = {}
        for row in data["meta"]:
            if row["side"] != side:
                continue
            band_t.setdefault(row["band"], row["t"])
            if row.get("target") is not None:
                band_target.setdefault(row["band"], row["target"])
        for band in sorted(band_t):
            t = band_t[band]
            origin, axis = station(t)
            helper = Vector((0.0, 0.0, 1.0)) if abs(axis.z) < 0.9 else Vector((1.0, 0.0, 0.0))
            e1 = axis.cross(helper).normalized()
            e2 = e1.cross(axis).normalized()
            hits = []
            for s in range(args.rays):
                ang = 2.0 * math.pi * s / float(args.rays)
                direction = (e1 * math.cos(ang) + e2 * math.sin(ang)).normalized()
                found = bvh.ray_cast(origin, direction, 0.30)
                if found[0] is not None:
                    hits.append(found[3])
            nearest = bvh.find_nearest(origin, 0.30)
            to_surface = nearest[3] if nearest[0] is not None else float("nan")
            say("   %4d %5.2f  (%7.3f, %7.3f, %7.3f)  %10.4f  %-6s %3d/%-2d %.4f %.4f %.4f  "
                "fit target %.4f"
                % (band, t, origin.x, origin.y, origin.z, to_surface,
                   "YES" if len(hits) == args.rays else "no", len(hits), args.rays,
                   min(hits) if hits else float("nan"),
                   (sum(hits) / len(hits)) if hits else float("nan"),
                   max(hits) if hits else float("nan"),
                   band_target.get(band, float("nan"))))
            if band in (0, 6, 10, 15, 16):
                rows = []
                for name, world in others:
                    best = min(((origin - p).length, i) for i, p in enumerate(world))
                    rows.append((best[0], name))
                rows.sort()
                say("        nearest mesh to this station: %s"
                    % ", ".join("%s %.4f m" % (name, dist) for dist, name in rows[:3]))

    text = "\n".join(lines)
    print(text)
    if args.report:
        out = os.path.abspath(args.report)
        os.makedirs(os.path.dirname(out) or ".", exist_ok=True)
        with open(out, "w", encoding="utf-8") as handle:
            handle.write(text + "\n")
        print("\nREPORT %s" % out)


main()
