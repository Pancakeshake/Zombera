"""FURPIPE `template` fit method for Fur_Rimmed_Jacket (M/F).

The garment is Brown_Leather_Jacket's fitted, weighted build-347 cell; Fur's authored atlas supplies
the rims, the open collar and a deterministic olive-canvas tile.  The whole T5 chain (template ->
cuff extension -> FurUV -> tile -> clearance -> slivers -> open collar -> dense push -> weight fix)
runs in one Blender session, then the delivered cell is saved.

Invoked by pipeline.py exactly like the other methods:
    blender -b <assembled.blend> --python furpipe_template.py -- --item Fur_Rimmed_Jacket \
        --race male --template-item Brown_Leather_Jacket --template-build 347 \
        --out <cell.blend> --report <cell.json>
"""
import argparse
import json
import os
import shutil
import subprocess
import sys
import time

import bpy

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
CLOTHES = os.path.join(ROOT, "clothes-fit")
BROWN_BUILD = 347
FUR_SOURCE_BUILD = 990
ATLAS_DIR = os.path.join(CLOTHES, "retopo-build236", "textures-q1000")
T0 = time.time()

sys.path.insert(0, HERE)
from furpipe_common import (RACES, body_reference, clear_rig, log, orient_mesh_islands_outward,
                            weight_stats)  # noqa: E402
from furpipe_base import build_template, polish_cuffs  # noqa: E402
from furpipe_uv import fur_uv_transfer  # noqa: E402
from furpipe_tile_mat import tile_material  # noqa: E402
from furpipe_clear import clear_pass  # noqa: E402
from furpipe_holes import push_slivers  # noqa: E402
from furpipe_collar import build_open_collar  # noqa: E402
from furpipe_final import final_fix, fix_weight_defects  # noqa: E402


def parse():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    ap = argparse.ArgumentParser()
    ap.add_argument("--item", required=True)
    ap.add_argument("--race", required=True, choices=["male", "female"])
    ap.add_argument("--template-item", default="Brown_Leather_Jacket")
    ap.add_argument("--template-build", type=int, default=BROWN_BUILD)
    ap.add_argument("--out", required=True)
    ap.add_argument("--report", required=True)
    return ap.parse_args(argv)


def main():
    args = parse()
    if args.item != "Fur_Rimmed_Jacket":
        raise SystemExit("FURPIPE: the template method is registered for Fur_Rimmed_Jacket only")
    race = "M" if args.race == "male" else "F"
    body_name, rig_name, garment_name, _ = RACES[race]
    body = bpy.data.objects.get(body_name)
    rig = bpy.data.objects.get(rig_name)
    if body is None or rig is None:
        raise SystemExit("FURPIPE: body/rig %s/%s missing from %s"
                         % (body_name, rig_name, bpy.data.filepath))
    for obj in bpy.data.objects:
        if obj.type == "ARMATURE" and obj.animation_data:
            obj.animation_data_clear()
    clear_rig(rig)
    existing = bpy.data.objects.get(garment_name)
    if existing is not None:
        bpy.data.objects.remove(existing, do_unlink=True)
    report = {"method": "template", "race": race, "item": args.item,
              "source_blend": bpy.data.filepath, "template_item": args.template_item,
              "template_build": args.template_build, "fur_source_build": FUR_SOURCE_BUILD,
              "atlas_dir": ATLAS_DIR, "steps": []}
    brown_cell = os.path.join(CLOTHES, "build%d" % args.template_build, "steps", "04-fit",
                              "method", "%s_%s.blend" % (args.template_item, race))
    fur_cell = os.path.join(CLOTHES, "build%d" % FUR_SOURCE_BUILD, "steps", "04-fit",
                            "method", "Fur_Rimmed_Jacket_%s.blend" % race)
    for path in (brown_cell, fur_cell):
        if not os.path.isfile(path):
            raise SystemExit("FURPIPE: required pinned input missing: %s" % path)

    garment = build_template(body, rig, brown_cell, race, report)
    garment = polish_cuffs(rig, garment, race, report)
    garment = fur_uv_transfer(garment, body, fur_cell, race, report)

    out_dir = os.path.dirname(os.path.abspath(args.out))
    tile_dir = os.path.join(out_dir, "textures_%s" % race)
    have_tiles = all(os.path.isfile(os.path.join(tile_dir, "olive_canvas_%s_1024.png" % key))
                     for key in ("basecolor", "normal", "roughness", "metallic"))
    if not have_tiles:
        python = os.environ.get("FURPIPE_PYTHON") or shutil.which("python")
        tile_script = os.path.join(HERE, "furpipe_tile.py")
        proc = subprocess.run([python, tile_script, "--atlas-dir", ATLAS_DIR, "--out-dir", tile_dir],
                              stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
        if proc.returncode != 0:
            raise SystemExit("FURPIPE: tile generation failed: %s"
                             % proc.stdout.decode("utf-8", "replace")[-1000:])
        report["tile_python"] = proc.stdout.decode("utf-8", "replace").strip().splitlines()[-1:]
    else:
        report["tile_python"] = "reused"
    garment = tile_material(garment, race, tile_dir, report)

    tile_positions = [tuple(v.co) for v in garment.data.vertices]
    report["steps"].append({"stage": "clear", **clear_pass(body, rig, garment, race, tag="clear")})
    report["steps"].append({"stage": "slivers", **push_slivers(body, rig, garment, race)})
    report["steps"].append({"stage": "clear2", **clear_pass(body, rig, garment, race, tag="clear2")})
    garment = build_open_collar(body, rig, garment, race, tile_positions, report)
    garment = final_fix(body, rig, garment, race, report)
    fix_weight_defects(garment, body, rig, race, report)

    # LAST geometry operation, deliberately: the reversing pass changes face normals, and every
    # position/UV stage is sensitive to those. See orient_mesh_islands_outward's docstring.
    report["winding"] = orient_mesh_islands_outward(garment, body_reference(body))
    log(race, "winding islands", report["winding"])

    if rig.animation_data:
        rig.animation_data_clear()
    clear_rig(rig)
    for obj in bpy.data.objects:
        if obj.animation_data:
            obj.animation_data_clear()
    report["final"] = {"garment": garment.name, "verts": len(garment.data.vertices),
                       "polys": len(garment.data.polygons),
                       "materials": [m.name if m else None for m in garment.data.materials],
                       "uv_layers": [l.name for l in garment.data.uv_layers],
                       "weights": weight_stats(garment.data),
                       "modifiers": [(m.type, m.object.name if getattr(m, "object", None) else None)
                                     for m in garment.modifiers],
                       "rig": rig.name, "matrix_world": [round(x, 8) for row in garment.matrix_world for x in row]}
    os.makedirs(out_dir, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(args.out))
    os.makedirs(os.path.dirname(os.path.abspath(args.report)), exist_ok=True)
    with open(args.report, "w", encoding="utf-8") as handle:
        json.dump(report, handle, indent=1)
    log(race, "SAVED", os.path.abspath(args.out), "in %.1fs" % (time.time() - T0))


if __name__ == "__main__":
    main()
