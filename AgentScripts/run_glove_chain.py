"""Run the ACCEPTED glove chain verbatim and hand its result to the pipeline.

The chain - step 0 (pair at the origin), step 1 (split at X), step 2 (rotate), step 3 (scale + locate), step 5
(per-finger registration + conform) - lives in five standalone scripts that each open a blend and write one.
This orchestrator runs those scripts UNMODIFIED, in order, and then dumps the final Glove_L/Glove_R vertices to
JSON. `EquipClothesOnUmaBody` reads that JSON through the item's `glove_points` row and maps it onto its own
garment vertices, so the geometry in the build IS the chain's geometry, not a re-implementation of it.

    python AgentScripts/run_glove_chain.py --source <assembled.blend> --object Fire_Mans_Gloves \
        --out clothes-fit/build116/chain/fire --race M

Every stage's log lands beside its blend; the JSON is <out>/gloves.json.
"""
import argparse
import json
import os
import subprocess
import sys

BLENDER = r"C:\Program Files\Blender Foundation\Blender 5.1\blender.exe"
HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(HERE)


def run(stage, blend, script, args, log_dir):
    os.makedirs(log_dir, exist_ok=True)
    log = os.path.join(log_dir, "%s.log" % stage)
    cmd = [BLENDER, "-b", blend, "--python", os.path.join(HERE, script), "--"] + args
    print("CHAIN %-10s %s" % (stage, os.path.basename(blend)))
    with open(log, "w", encoding="utf-8") as fh:
        proc = subprocess.run(cmd, stdout=fh, stderr=subprocess.STDOUT)
    tail = ""
    try:
        with open(log, "r", encoding="utf-8", errors="replace") as fh:
            lines = [ln.strip() for ln in fh if ln.strip()]
        tail = lines[-1][:160] if lines else ""
    except OSError:
        pass
    print("CHAIN %-10s exit=%d  %s" % (stage, proc.returncode, tail))
    return proc.returncode


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--source", required=True, help="the assembled blend holding the cut glove object")
    ap.add_argument("--object", required=True, help="the glove object in it, e.g. Fire_Mans_Gloves")
    ap.add_argument("--out", required=True)
    ap.add_argument("--race", default="M", choices=("M", "F"))
    ap.add_argument("--rot-left", default="140,-11,55")
    ap.add_argument("--rot-right", default="140,11,-55")
    ap.add_argument("--scale", default="0.4")
    ap.add_argument("--loc-left", default="0.68,0.01,1.14")
    ap.add_argument("--loc-right", default="-0.71,0.01,1.14")
    args = ap.parse_args()
    out = os.path.abspath(args.out)
    source = os.path.abspath(args.source)
    os.makedirs(out, exist_ok=True)

    step0 = os.path.join(out, "step0")
    split = os.path.join(out, "split")
    place = os.path.join(out, "place")
    reg = os.path.join(out, "register")

    if run("step0", source, "make_glove_step0_blend.py",
           ["--blend", source, "--object", args.object, "--out", step0], out):
        return 1
    if run("split", os.path.join(step0, "gloves-step0.blend"), "make_glove_split_blend.py",
           ["--step0", os.path.join(step0, "gloves-step0.blend"), "--object", args.object,
            "--out", split, "--no-render"], out):
        return 1
    if run("transform", os.path.join(split, "gloves-split.blend"), "make_glove_transform_blend.py",
           ["--split", os.path.join(split, "gloves-split.blend"), "--out", place,
            "--rot-left", args.rot_left, "--rot-right", args.rot_right, "--scale", args.scale,
            "--loc-left", args.loc_left, "--loc-right", args.loc_right], out):
        return 1
    reg_args = ["--place", os.path.join(place, "gloves-placed.blend"), "--out", reg]
    if args.race == "F":
        reg_args.append("--female")
    if run("register", os.path.join(place, "gloves-placed.blend"), "make_glove_register_blend.py",
           reg_args, out):
        return 1

    final = os.path.join(reg, "gloves-registered.blend")
    if not os.path.exists(final):
        print("CHAIN: %s missing" % final)
        return 1
    points = os.path.join(out, "gloves.json")
    script = os.path.join(HERE, "glove_chain_dump.py")
    cmd = [BLENDER, "-b", final, "--python", script, "--", "--out", points]
    with open(os.path.join(out, "dump.log"), "w", encoding="utf-8") as fh:
        proc = subprocess.run(cmd, stdout=fh, stderr=subprocess.STDOUT)
    print("CHAIN dump       exit=%d  %s" % (proc.returncode, points))

    with open(points, "r", encoding="utf-8") as fh:
        data = json.load(fh)
    print("CHAIN DONE %d points -> %s" % (len(data["points"]), points))
    return 0


if __name__ == "__main__":
    sys.exit(main())
