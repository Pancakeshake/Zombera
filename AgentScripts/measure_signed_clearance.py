"""Measure the SIGNED clearance of the exported garment against the reference body.

WHY SIGNED. The export pass only measured unsigned nearest-vertex distance, which cannot tell
"5 mm outside the chest" from "5 mm inside it" - and an inside garment is invisible where it is buried,
which is exactly the symptom in the worn render (bare skin showing through the lower front, back poking
out). closest_point_on_mesh gives a surface normal, so the sign is the dot product of (vertex - closest)
with that normal: negative means swallowed by the body.

Also prints the body's FORWARD direction from the eye bones, so a correction offset can be given a sign
that is measured rather than assumed.

Run:
  blender --background --factory-startup --python AgentScripts/measure_signed_clearance.py -- ^
      --blend <master.blend> --body UMA_Human_Male --garment <exported.fbx>
"""

import argparse
import json
import os
import sys

import bpy
from mathutils import Vector


def log(message):
    print("[signed] %s" % message, flush=True)


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    parser = argparse.ArgumentParser(prog="measure_signed_clearance")
    parser.add_argument("--blend", required=True)
    parser.add_argument("--body", default="UMA_Human_Male")
    parser.add_argument("--garment", required=True)
    parser.add_argument("--out", default=None)
    return parser.parse_args(args)


def forward_direction(armature):
    """Head -> LeftEye is a forward vector, so 'forward' is measured, not assumed from the axis name."""
    pose = armature.pose.bones if armature.type == "ARMATURE" else None
    if pose is None:
        return None
    head = pose.get("Head")

    eye = None
    for name in ("LeftEye", "RightEye", "LeftEyeGlobe"):
        if pose.get(name) is not None:
            eye = pose.get(name)
            break
    if head is None or eye is None:
        return None
    matrix = armature.matrix_world
    return ((matrix @ eye.head) - (matrix @ head.head)).normalized()


def signed_clearance(body_obj, points):
    """Signed distance from each world point to the body surface, along the surface normal."""
    inverse = body_obj.matrix_world.inverted()
    normal_matrix = inverse.transposed().to_3x3()
    signed = []
    normals = []
    for point in points:
        ok, location, normal, _index = body_obj.closest_point_on_mesh(inverse @ point)
        if not ok:
            continue
        world_closest = body_obj.matrix_world @ location
        world_normal = (normal_matrix @ normal).normalized()
        signed.append((point - world_closest).dot(world_normal))
        normals.append(world_normal)
    return signed, normals


def stats(values):
    if not values:
        return None
    ordered = sorted(values)
    at = lambda p: ordered[max(0, min(len(ordered) - 1, int(len(ordered) * p)))]
    return {
        "n": len(ordered),
        "min": round(ordered[0], 4),
        "p05": round(at(0.05), 4),
        "median": round(at(0.5), 4),
        "p95": round(at(0.95), 4),
        "max": round(ordered[-1], 4),
        "fraction_inside": round(sum(1 for v in ordered if v < 0) / len(ordered), 4),
    }


def main():
    opts = parse_opts()
    bpy.ops.wm.open_mainfile(filepath=opts.blend)

    body = bpy.data.objects.get(opts.body)
    if body is None:
        raise SystemExit("body %r not found" % opts.body)

    report = {"blend": opts.blend, "body": opts.body, "garment_file": opts.garment}

    armature = next((o for o in bpy.data.objects if o.type == "ARMATURE" and o.name == "Hips"), None)
    if armature is not None:
        direction = forward_direction(armature)
        if direction is not None:
            report["forward"] = [round(v, 4) for v in direction]
            log("body FORWARD (Head -> Eye), world: (%.3f, %.3f, %.3f)" % tuple(direction))

    # Reference: the garment as it sits in the master, which the Blender render showed correctly placed.
    reference = bpy.data.objects.get("Shirt_Shell")
    if reference is not None:
        points = [reference.matrix_world @ v.co for v in reference.data.vertices]
        signed, normals = signed_clearance(body, points)
        report["in_master"] = stats(signed)
        log("blend Shirt_Shell vs body: %s" % json.dumps(report["in_master"]))
        reported = Vector((0.0, 0.0, 0.0))
        for normal in normals:
            reported += normal
        if normals:
            mean_normal = (reported / len(normals)).normalized()
            report["master_mean_normal"] = [round(v, 4) for v in mean_normal]
            log("  mean outward normal: (%.3f, %.3f, %.3f)" % tuple(mean_normal))

    # The exported FBX, imported into the same scene, so both are measured against the same body.
    # Capture the mesh set FIRST: the master already holds a dozen meshes (including a Black_Jeep with
    # 15,802 verts), so "the biggest mesh that is not the body" picked the jeep on the first run.
    before = {o.name for o in bpy.data.objects}
    bpy.ops.import_scene.fbx(filepath=opts.garment, automatic_bone_orientation=True)
    imported = [o for o in bpy.data.objects
                if o.type == "MESH" and o.name not in before]
    if not imported:
        raise SystemExit("imported no garment mesh from %s" % opts.garment)
    garment = max(imported, key=lambda o: len(o.data.vertices))
    points = [garment.matrix_world @ v.co for v in garment.data.vertices]
    signed, normals = signed_clearance(body, points)
    report["exported"] = stats(signed)
    log("exported %r vs body: %s" % (garment.name, json.dumps(report["exported"])))

    if report.get("in_master") and report["exported"]:
        drift = report["exported"]["median"] - report["in_master"]["median"]
        report["median_drift_m"] = round(drift, 4)
        log("median signed clearance drifted %+.4f m between the master and the export" % drift)

    if signed:
        ordered = sorted(signed)
        report["suggested_translation_m"] = [
            round(-ordered[len(ordered) // 2], 4),
            "along the local outward normal; sign per-axis needs the mean normal above",
        ]

    text = json.dumps(report, indent=2)
    log(text)
    if opts.out:
        os.makedirs(os.path.dirname(opts.out), exist_ok=True)
        with open(opts.out, "w", encoding="utf-8") as handle:
            handle.write(text)
        log("wrote %s" % opts.out)


main()
