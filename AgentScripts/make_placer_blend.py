"""A SMALL, EDITABLE BLEND OF THE PLACER'S RESULT: the body, and the glove exactly where the placer left it.

The preview images answer "is it on the hand"; they cannot answer "how far off, and in which axis". For that the
shell has to be grab-able. This writes a file with two objects and nothing else:

  Body         the body mesh, evaluated and baked to world space (so it sits where the renders show it)
  Glove_Placer the placer's output, as a mesh whose vertices ARE the world positions the fit had at that moment,
               with an identity object transform. Move / rotate / scale that ONE object, save, and the delta is
               exactly what the placer got wrong - `AgentScripts/solve_place_from_edit.py` reads it back.

Kept separate from the assembled blend on purpose: that file is ~340 MB and opens with every garment in the master.
This is a few MB and has nothing in it but the two meshes, so it opens and rotates instantly.

    python AgentScripts\\make_placer_blend.py --build 156
    -> clothes-fit/build156/placer-preview/placer.blend
"""
import argparse
import glob
import json
import os
import subprocess
import sys
import tempfile

BLENDER = r"C:\Program Files\Blender Foundation\Blender 5.1\blender.exe"
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BODY = "UMA_Human_Male"


def stage_file(build):
    folder = os.path.join(ROOT, "clothes-fit", "build%d" % build, "placer-preview", "stages")
    files = sorted(glob.glob(os.path.join(folder, "*-placer.json")))
    if not files:
        raise SystemExit("no placer dump in %s - run AgentScripts/preview_glove_placer.py --build %d first"
                         % (folder, build))
    return files[-1]


EXTRACT = r'''
import bpy, json, os, sys
argv = sys.argv[sys.argv.index("--") + 1:]
out_json, body_name = argv[0], argv[1]
ob = bpy.data.objects.get(body_name)
if ob is None:
    raise SystemExit("no body %r" % body_name)
dg = bpy.context.evaluated_depsgraph_get()
ev = ob.evaluated_get(dg)
me = ev.to_mesh()
mw = ob.matrix_world
payload = {"points": [[round(c, 6) for c in (mw @ v.co)] for v in me.vertices],
           "tris": [list(p.vertices) for p in me.polygons]}
ev.to_mesh_clear()
json.dump(payload, open(out_json, "w"))
print("EXTRACTED %d verts" % len(payload["points"]))
'''

BUILD = r'''
import bpy, json, os, sys
argv = sys.argv[sys.argv.index("--") + 1:]
body_json, glove_json, out_blend, note = argv[0], argv[1], argv[2], argv[3]

# NO `read_factory_settings`: it fires every addon's load_pre handler, and this install has addons that expect the
# scene they were saved in (measured: `'Scene' object has no attribute 'arp_debug_mode'`, then the script died).
# Deleted objects in a factory-startup session give the same empty scene without running that machinery.
for ob in list(bpy.data.objects):
    bpy.data.objects.remove(ob, do_unlink=True)
scene = bpy.context.scene
from mathutils import Vector


def mesh_object(name, data):
    me = bpy.data.meshes.new(name)
    me.from_pydata([tuple(p) for p in data["points"]], [], [tuple(t) for t in data["tris"]])
    me.update()
    ob = bpy.data.objects.new(name, me)
    scene.collection.objects.link(ob)
    return ob


body = mesh_object("Body", json.load(open(body_json)))
glove = json.load(open(glove_json))
body.color = (0.62, 0.58, 0.55, 1.0)

# ONE OBJECT PER HAND, because the placer applies one transform per hand and a single object would force both to
# move together. LABELLED BY THE BODY'S OWN HANDS, not by the sign of X: on this rig `LeftHand` sits at x = +0.546
# and `RightHand` at x = -0.532 (measured on Civilian_Male_RetopoRig in the assembled blend). Splitting on
# `x < 0 -> L` therefore put the RIGHT glove in an object called `_L` and sent a report that the left glove was the
# wrong hand. The placer itself assigns by nearest arm bone, so `_L` here means the shell that lives on the body's
# left hand.
pts_all = glove["points"]
tris_all = glove["tris"]
for tag, keep in (("L", [p[0] > 0.0 for p in pts_all]), ("R", [p[0] <= 0.0 for p in pts_all])):
    index = {old: new for new, old in enumerate(i for i, ok in enumerate(keep) if ok)}
    points = [pts_all[i] for i, ok in enumerate(keep) if ok]
    tris = [[index[v] for v in t] for t in tris_all if all(v in index for v in t)]
    ob = mesh_object("Glove_Placer_%s" % tag, {"points": points, "tris": tris})
    ob.color = (0.85, 0.25, 0.15, 1.0) if tag == "L" else (0.20, 0.45, 0.85, 1.0)
    # ORIGIN AT THE GLOVE'S OWN GEOMETRY. Objects built from world-space points get their origin at the world
    # origin, so rotating one in the viewport swings the glove through a metre of space instead of turning it on
    # the spot - useless for the task this file exists for. The vertices are moved into object space and the
    # object's location set to the centroid, so world positions are unchanged and R rotates about the glove.
    centre = [sum(p[k] for p in points) / len(points) for k in range(3)]
    for v in ob.data.vertices:
        v.co = v.co - Vector(centre)
    ob.data.update()
    ob.location = Vector(centre)
    # WHAT "UNEDITED" MEANS, recorded so the reader can subtract it: the transform the placer left behind.
    ob["place_baseline"] = centre

# A plain camera on the left hand, so the file opens looking at the thing under discussion.
pts = [Vector(p) for p in json.load(open(glove_json))["points"]]
left = [p for p in pts if p.x > 0.0] or pts
lo = Vector((min(p.x for p in left), min(p.y for p in left), min(p.z for p in left)))
hi = Vector((max(p.x for p in left), max(p.y for p in left), max(p.z for p in left)))
c = (lo + hi) * 0.5
span = max((hi - lo).x, (hi - lo).y, (hi - lo).z)
cam_data = bpy.data.cameras.new("Cam")
cam_data.type = "ORTHO"
cam_data.ortho_scale = span * 3.0
cam = bpy.data.objects.new("Cam", cam_data)
scene.collection.objects.link(cam)
cam.location = (c.x, c.y - 0.8, c.z)
cam.rotation_euler = (1.5708, 0.0, 0.0)
scene.camera = cam

text = bpy.data.texts.new("HOW_TO_REPORT")
text.write(note)

# LABELS IN THE VIEWPORT. "Left" is ambiguous in a render - the character's left hand is at x = +0.55, which is the
# RIGHT side of the screen from the front - and a report of "the left glove is wrong" has already been acted on
# once as the other glove. These two objects name the BODY's hands where they are, in the file itself.
for tag, x, word in (("L", 1, "BODY LEFT  (x +)"), ("R", -1, "BODY RIGHT (x -)")):
    curve = bpy.data.curves.new("Label_%s" % tag, type="FONT")
    curve.body = word
    curve.size = 0.03
    curve.align_x = "CENTER"
    lab = bpy.data.objects.new("Label_%s" % tag, curve)
    scene.collection.objects.link(lab)
    hand = [p for p in pts_all if (p[0] > 0.0) == (x > 0)]
    if hand:
        cx = sum(p[0] for p in hand) / len(hand)
        cy = min(p[1] for p in hand)
        cz = sum(p[2] for p in hand) / len(hand)
        lab.location = (cx, cy - 0.02, cz + 0.09)
        lab.rotation_euler = (1.5708, 0.0, 0.0)
        lab.color = (1.0, 1.0, 1.0, 1.0)

bpy.ops.wm.save_as_mainfile(filepath=out_blend)
print("WROTE %s (%d objects)" % (out_blend, len(bpy.data.objects)))
'''


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--build", type=int, default=0)
    parser.add_argument("--out", default="")
    opt = parser.parse_args(sys.argv[1:])
    builds = [int(n) for n in
              (os.path.basename(p).replace("build", "") for p in
               glob.glob(os.path.join(ROOT, "clothes-fit", "build*")) if os.path.isdir(p))
              if n.isdigit()]
    build = opt.build or max(builds)
    glove_json = stage_file(build)
    # A DUMP OLDER THAN THE PLACER IS A PICTURE OF THE OLD PLACER. The loop never hits this (it rebuilds straight
    # after the fit), but this script is separately runnable for an earlier build - which is exactly how a stale
    # blend gets passed around as current.
    fit_script = os.path.join(ROOT, "scripts", "blender", "EquipClothesOnUmaBody.py")
    if os.path.getmtime(glove_json) < os.path.getmtime(fit_script):
        print("   WARNING: %s predates EquipClothesOnUmaBody.py - this blend may show an OLDER placer. Run"
              " AgentScripts\\preview_glove_placer.py --build %d to refresh dump and blend together."
              % (glove_json, build))
    assembled = os.path.join(ROOT, "clothes-fit", "build%d" % build, "steps", "03-assemble", "assembled.blend")
    if not os.path.exists(assembled):
        raise SystemExit("missing %s" % assembled)
    out_blend = opt.out or os.path.join(ROOT, "clothes-fit", "build%d" % build, "placer-preview", "placer.blend")

    # THE RUN RECORD, so the note describes THIS dump. Its absence is reported rather than papered over: a blend
    # without provenance is exactly the file that gets mistaken for the current one.
    record = os.path.join(ROOT, "clothes-fit", "build%d" % build, "placer-preview", "placer-run.json")
    run = {}
    if os.path.exists(record):
        try:
            run = json.load(open(record, encoding="utf-8"))
        except ValueError as exc:
            print("   placer-run.json did not parse (%s) - the note will not quote this run" % exc)

    note = (("PLACER PREVIEW - what this file was made from. `AgentScripts\\preview_glove_placer.py` rebuilds it\n")
            + "on every run of the loop, so it is never the previous iteration's file.\n\n"
            + "  build   %d\n" % build
            + "  run     " + run.get("when", "unknown - no placer-run.json beside this file") + "\n"
            + "  source  clothes-fit/build%d/placer-preview/placer-run.json (the fit's own lines)\n" % build
            + "  the fit's placer pass said:\n"
            + ("\n".join("    " + line.strip() for line in run.get("placer", []))
               or "    (empty - this blend was rebuilt from a dump that predates the run record)")
            + "\n\n"
            "Objects - the name is the BODY'S hand, not the sign of X:\n"
            "  Glove_Placer_L   the shell on the body's LEFT hand  (x > 0 on this rig: LeftHand is at x +0.546)\n"
            "  Glove_Placer_R   the shell on the body's RIGHT hand (x < 0)\n\n"
            "Move / rotate / scale EITHER one so it sits where it should, save this file, and say so. Their object\n"
            "transforms start at identity, so whatever you leave in them IS the placement error, per hand.\n"
            "`python AgentScripts\\solve_place_from_edit.py --build %d` reads it back as a rotation about that\n"
            "hand's own centroid plus a shift in mm - the same form as `glove_place` in items.py, so it can go\n"
            "straight into the registry.\n\n"
            "`python AgentScripts\\probe_placer_handedness.py --build %d` reports which HAND each shell is. It is\n"
            "a WINDING check and cannot answer the hand question on its own (handoff §5.3), which is why the\n"
            "render is what confirms handedness.\n\n"
            "ONE HAND AT A TIME. `items.py` accepts `glove_place_l` / `glove_place_r` (this same axis/deg/shift\n"
            "form) and `glove_roll_l` / `glove_roll_r`, so a correction on one hand cannot move the other. Drag\n"
            "ONE glove into place, save, and `python AgentScripts\\solve_place_from_edit.py --build %d` prints the\n"
            "row lines to paste.\n\n"
            "The placer's rules, for reading the lines above:\n"
            "  seat   = cuff rim centroid (16 boundary vertices)\n"
            "  aim    = rotation_difference(seat -> farthest vertex, shoulder -> hand)\n"
            "  scale  = hand_reach * glove_scale / extent  (ONE uniform factor from ONE extreme point)\n"
            "  roll   = swept, keeps the fewest vertices inside the body; handedness chosen per hand\n"
            "  the fingers are NOT lengthened and the conform has NOT run - this is the raw placement."
            % (build, build, build))
    with tempfile.TemporaryDirectory() as tmp:
        body_json = os.path.join(tmp, "body.json")
        script = os.path.join(tmp, "extract.py")
        open(script, "w", encoding="utf-8").write(EXTRACT)
        subprocess.run([BLENDER, "-b", assembled, "--python", script, "--", body_json, BODY], check=True)
        script = os.path.join(tmp, "build.py")
        open(script, "w", encoding="utf-8").write(BUILD)
        subprocess.run([BLENDER, "-b", "--factory-startup", "--python", script, "--",
                        body_json, glove_json, out_blend, note], check=True)
    print(out_blend)


if __name__ == "__main__":
    main()
