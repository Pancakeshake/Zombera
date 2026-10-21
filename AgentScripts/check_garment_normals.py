"""Check whether a garment's normals point AWAY from the body, before and after export.

THE QUESTION THIS SETTLES. The master mesh looks correct in Blender, but the exported garment renders
inside-out in Unity (bare chest, sleeve flaps). Two very different causes fit that symptom:

  (a) the master mesh's normals are already inverted, or
  (b) they are fine in the master and the FBX EXPORT/axis conversion flips the handedness.

`ExportShirtToInbox.py` added a `--flip-winding` flag for (b), with the note that the axis conversion
introduced a handedness flip. This script measures both meshes the same way, so the answer is a number
rather than an inference.

METHOD. For every garment vertex, compare its own normal with the body surface normal at the nearest
point on the body. Dot > 0 means the garment faces outward there; dot < 0 means it faces into the body.
Also re-measures SIGNED clearance, because nearest-VERTEX distance (used earlier) cannot sign the answer.

Run:
  blender --background --factory-startup --python AgentScripts/check_garment_normals.py -- ^
      --blend <master.blend> --body UMA_Human_Male --mesh Shirt_Shell --garment <exported.fbx>
"""

import argparse
import json
import sys

import bpy


def log(message):
    print("[normals] %s" % message, flush=True)


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    parser = argparse.ArgumentParser(prog="check_garment_normals")
    parser.add_argument("--blend", required=True)
    parser.add_argument("--body", default="UMA_Human_Male")
    parser.add_argument("--mesh", default="Shirt_Shell")
    parser.add_argument("--garment", default=None, help="exported FBX to check as well")
    return parser.parse_args(args)


def analyse(body, mesh_obj, label):
    inverse = body.matrix_world.inverted()
    body_normal_matrix = inverse.transposed().to_3x3()
    mesh_normal_matrix = mesh_obj.matrix_world.to_3x3().inverted().transposed()

    outward = 0
    inward = 0
    dots = []
    signed = []

    for vert in mesh_obj.data.vertices:
        world = mesh_obj.matrix_world @ vert.co
        ok, location, normal, _index = body.closest_point_on_mesh(inverse @ world)
        if not ok:
            continue

        body_normal = (body_normal_matrix @ normal).normalized()
        mesh_normal = (mesh_normal_matrix @ vert.normal).normalized()
        dot = body_normal.dot(mesh_normal)
        dots.append(dot)
        if dot > 0.0:
            outward += 1
        else:
            inward += 1

        world_closest = body.matrix_world @ location
        signed.append((world - world_closest).dot(body_normal))

    total = len(dots)
    if total == 0:
        log("%s: no samples" % label)
        return None

    ordered = sorted(signed)
    at = lambda p: ordered[max(0, min(len(ordered) - 1, int(len(ordered) * p)))]
    dots.sort()

    report = {
        "label": label,
        "object": mesh_obj.name,
        "vertices": total,
        "normals_outward": outward,
        "normals_inward": inward,
        "fraction_inward": round(inward / total, 4),
        "mean_normal_dot": round(sum(dots) / total, 4),
        "median_normal_dot": round(dots[len(dots) // 2], 4),
        "clearance_min_m": round(ordered[0], 4),
        "clearance_median_m": round(at(0.5), 4),
        "clearance_p95_m": round(at(0.95), 4),
        "clearance_max_m": round(ordered[-1], 4),
        "fraction_inside_body": round(sum(1 for v in ordered if v < 0) / total, 4),
    }
    log("%s -> %s" % (label, json.dumps(report)))
    return report


def main():
    opts = parse_opts()
    bpy.ops.wm.open_mainfile(filepath=opts.blend)

    body = bpy.data.objects.get(opts.body)
    if body is None:
        raise SystemExit("body %r not found" % opts.body)

    results = []

    master = bpy.data.objects.get(opts.mesh)
    if master is not None:
        results.append(analyse(body, master, "MASTER " + opts.mesh))
    else:
        log("master mesh %r not found" % opts.mesh)

    if opts.garment:
        before = {o.name for o in bpy.data.objects}
        bpy.ops.import_scene.fbx(filepath=opts.garment, automatic_bone_orientation=True)
        imported = [o for o in bpy.data.objects if o.type == "MESH" and o.name not in before]
        if not imported:
            raise SystemExit("imported no mesh from %s" % opts.garment)
        garment = max(imported, key=lambda o: len(o.data.vertices))
        results.append(analyse(body, garment, "EXPORT " + garment.name))

    if len(results) == 2:
        a, b = results[0]["fraction_inward"], results[1]["fraction_inward"]
        verdict = ("EXPORT FLIPS HANDEDNESS: master %.1f%% inward vs export %.1f%% inward"
                   % (a * 100, b * 100)) if b > 0.5 > a else \
                  ("master and export agree (%.1f%% / %.1f%% inward) - the fault, if any, is in the "
                   "master mesh, not in the export" % (a * 100, b * 100))
        log(verdict)


main()
