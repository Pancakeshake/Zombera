"""Measure the bind discrepancy: are the mesh and the rig in different scales?

Reports the object scale on the body and rig, and compares the EVALUATED (deformed) vertex positions
of a few known landmarks against their rest positions. A uniform ~x20 mismatch is the signature of a
centimetre/metre bind error, which both explains a mangled skin and points at the fix.

Read-only. Writes artifacts/arp-rig/bind-scale.json.
"""
import bpy
import json
import os
import traceback
from mathutils import Vector

OUT_DIR = r"A:\Zombera\artifacts\arp-rig"
SRC = os.path.join(OUT_DIR, "nurse-rigged.blend")
REPORT = os.path.join(OUT_DIR, "bind-scale.json")

report = {}


def say(text):
    print(text, flush=True)


def run():
    bpy.ops.wm.open_mainfile(filepath=SRC)
    body = bpy.data.objects["Nurse"]
    rig = next(o for o in bpy.data.objects if o.type == "ARMATURE")

    report["body_scale"] = [round(v, 6) for v in body.scale]
    report["body_matrix_world_scale"] = [round(v, 6) for v in body.matrix_world.to_scale()]
    report["rig_scale"] = [round(v, 6) for v in rig.scale]
    report["rig_matrix_world_scale"] = [round(v, 6) for v in rig.matrix_world.to_scale()]
    report["body_parent"] = body.parent.name if body.parent else None
    say("body scale=%s worldScale=%s parent=%r"
        % (report["body_scale"], report["body_matrix_world_scale"], report["body_parent"]))
    say("rig  scale=%s worldScale=%s" % (report["rig_scale"], report["rig_matrix_world_scale"]))

    mod = next((m for m in body.modifiers if m.type == "ARMATURE"), None)
    if mod:
        report["modifier"] = {
            "object": mod.object.name if mod.object else None,
            "use_vertex_groups": mod.use_vertex_groups,
            "use_bone_envelopes": mod.use_bone_envelopes,
        }
        say("modifier %s" % report["modifier"])

    # Rest vs evaluated vertex positions.
    rest = [body.matrix_world @ v.co for v in body.data.vertices]
    deps = bpy.context.evaluated_depsgraph_get()
    evaluated = body.evaluated_get(deps)
    mesh_eval = evaluated.to_mesh()
    deformed = [evaluated.matrix_world @ v.co for v in mesh_eval.vertices]
    report["eval_vert_count"] = len(deformed)

    if len(deformed) == len(rest):
        ratios = []
        worst = None
        worst_d = 0.0
        for r, d in zip(rest, deformed):
            dist = (d - r).length
            if dist > worst_d:
                worst_d = dist
                worst = (r, d)
        # Overall scale ratio between the deformed cloud and the rest cloud.
        def span(pts):
            lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
            hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
            return hi - lo
        rs, ds = span(rest), span(deformed)
        report["rest_span"] = [round(v, 3) for v in rs]
        report["deformed_span"] = [round(v, 3) for v in ds]
        report["span_ratio"] = [round(ds[i] / rs[i], 6) if rs[i] else None for i in range(3)]
        report["max_vertex_displacement"] = round(worst_d, 4)
        report["mean_displacement"] = round(
            sum((d - r).length for r, d in zip(rest, deformed)) / len(rest), 4)
        say("rest span=%s" % report["rest_span"])
        say("deformed span=%s" % report["deformed_span"])
        say("SPAN RATIO=%s" % report["span_ratio"])
        say("max displacement=%.4f  mean=%.4f"
            % (report["max_vertex_displacement"], report["mean_displacement"]))
        if worst:
            say("worst rest=%s -> deformed=%s"
                % (tuple(round(v, 3) for v in worst[0]), tuple(round(v, 3) for v in worst[1])))

    # Bone rest positions, to see which space the skeleton is in.
    sample = [b for b in rig.data.bones if b.name in
              ("root.x", "spine_01.x", "head.x", "arm.l", "thigh.l", "foot.l")]
    report["bone_heads"] = {b.name: [round(v, 3) for v in (rig.matrix_world @ b.head_local)]
                            for b in sample}
    say("bone heads (world): %s" % report["bone_heads"])

    report["ok"] = True


def run_and_report():
    try:
        run()
    except Exception:  # noqa: BLE001
        report["fatal"] = traceback.format_exc()
        say("FATAL\n" + report["fatal"])
    with open(REPORT, "w", encoding="utf-8") as handle:
        json.dump(report, handle, indent=2)
    say("-> %s" % REPORT)


def _deferred():
    try:
        run_and_report()
    finally:
        bpy.ops.wm.quit_blender()
    return None


if bpy.app.background:
    run_and_report()
else:
    bpy.app.timers.register(_deferred, first_interval=0.5)
