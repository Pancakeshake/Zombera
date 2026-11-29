"""A13: headless stage 1 for ONE garment, picked by garment class. Plain Python; it launches Blender per step.

    python scripts/blender/headless_garment.py --garment Rubber_Gloves --input <work>/Rubber_Gloves_source.blend \
        --output <work>/Rubber_Gloves_500.blend --work <work>/headless-Rubber_Gloves --fit-master <base>.blend
    python scripts/blender/headless_garment.py --fit-args Long_shirt      # the probe flags that won A12
    python scripts/blender/headless_garment.py --self-check

run_clothes_source_remesh.ps1 -Engine headless (the default since A13) calls this in place of Quad Remesher.
Exit 3 means the garment's class has no headless preset (jackets; A16 added helmets, armour and backpack), and the caller
falls back to QR. The output holds <g> (the retopo) and <g>_source (the extraction), which is what stage 2 bakes.

The presets are the A10-A12 class winners (artifacts/asset-factory/state.json, A12 10/10 passed):
shirt cs10, pants kr20f6 (A15: faired, authored weights), boots hs12, gloves gs500, caps hb1. Class comes from items.CATEGORIES.
"""
import argparse
import os
import re
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, "..", "complete-asset"))
from items import CATEGORIES, ITEMS  # noqa: E402

SMOOTH = ["--backend", "smooth"]
DECIMATE = ["--backend", "decimate"]
# A16 Director default: smooth beat decimate on the paired critic median (Swat Helmet 87/83, Fire_Man_Helmet
# 84/79, Backpack 79/74); the armour ties (81/81) but only decimate passes the rate gate.
HELMET_RETOPO = SMOOTH
BACKPACK_RETOPO = SMOOTH
# A16: Police_Helmet's face bars and rivets (parts under 40 verts) retopo into shards across the eyes;
# the shipped QR mesh keeps only the larger pieces, so drop them first as the boots preset does.
# A17: 75 also drops the liner strips (47-70 verts) that sit up to 40 mm inside the forehead and jaw
DROP_SMALL_PARTS = ("fair", ["--levels", "0", "--rim-iters", "0", "--smooth-iters", "0", "--min-part-verts", "75"])
SHIRT_FIT = ("--fit-iters 8 --fit-damping 0.1 --fit-max-push 0.03 --weight-smooth 6 --body-weights 0.6 "
             "--smooth-corrective arms_up --cuff-hug 3 --cuff-hug-clearance 0.010")
FOOT_HAND = "--fit-iters 8 --fit-damping 0.3 --fit-max-push 0.015 --joint-max-push 0.03 --weight-smooth 12"

# Each step is (kind, args) and runs on the previous step's blend. "shell" ignores its input (built from the body).
PRESETS = {
    "shirt": {
        "steps": [("retopo", SMOOTH + ["--crease-deg", "180", "--open-fair", "3", "--open-fair-iters", "15",
                                       "--quads", "1500"]),
                  ("fair", ["--levels", "0", "--rim-iters", "15", "--rim-rings", "4", "--smooth-iters", "6",
                            "--max-dev", "0.006"])],
        "fit": SHIRT_FIT,
    },
    "pants": {
        # A15: fair the retopo (rest dents, notched hems) and skin with the authored weights only; body weights and
        # joint densify made the sharp inner-knee folds in squat. All 5 pants pass the rate gate without them.
        "steps": [("retopo", SMOOTH + ["--crease-deg", "180", "--quads", "1200"]),
                  ("fair", ["--levels", "0", "--rim-iters", "15", "--rim-rings", "4", "--smooth-iters", "40",
                            "--max-dev", "0.015"])],
        "fit": ("--fit-iters 8 --fit-damping 0.1 --fit-max-push 0.02 --joint-max-push 0.035 "
                "--corrective squat --knee-split --corrective-max-push 0.02 "
                "--weight-smooth 6 --knee-back-clearance 0.020 --knee-front-clearance 0.006"),
    },
    "boots": {
        "steps": [("fair", ["--levels", "0", "--rim-iters", "0", "--smooth-iters", "0", "--min-part-verts", "32"]),
                  ("retopo", SMOOTH + ["--quads", "500"])],
        "fit": FOOT_HAND + " --joint-bones LeftFoot,RightFoot --rigid-openings 1",
    },
    "gloves": {
        "steps": [("shell", []), ("retopo", SMOOTH + ["--quads", "500"])],
        "fit": FOOT_HAND + " --joint-bones LeftHand,RightHand",
    },
    # A16: rigid gear. Decimate keeps the authored source's own vertices; the rate gate passed both it and smooth
    # retopo on helmets and the backpack, and only decimate on the armour (with the squat corrective).
    "helmet": {"steps": [("retopo", HELMET_RETOPO + ["--quads", "500"])], "fit": FOOT_HAND},
    "armour": {"steps": [("retopo", DECIMATE + ["--quads", "1500"])],
               "fit": "--fit-iters 8 --fit-damping 0.1 --fit-max-push 0.03 --weight-smooth 6 --body-weights 0.6"
                      " --smooth-corrective arms_up --corrective squat --corrective-max-push 0.06"},
    "backpack": {"steps": [("retopo", BACKPACK_RETOPO + ["--quads", "1500"])], "fit": FOOT_HAND},
    "cap": {
        "steps": [("cap", []), ("retopo", SMOOTH + ["--quads", "500"])],
        "fit": "--fit-iters 8 --fit-damping 0.1 --carry-smooth 16",
    },
}
CLASS_OF_CATEGORY = {"shirts": "shirt", "pants": "pants", "shorts": "pants", "shoes": "boots", "gloves": "gloves",
                     "hats/helmets": "helmet", "armour": "armour", "backpack": "backpack"}
# Per-garment probe extras on top of the class flags (A11/A12 winners).
FIT_EXTRA = {
    "Singlet_Shirt": "--body female --corrective squat --side-lateral 0.08 --side-weights 0.25",
    # shortcut: lg15's densify radius/bones were not recorded in a11c2; only its squat corrective is reproduced here.
    "Long_shirt": "--corrective squat",
}
# Per-garment steps in place of the class steps. A15: hat_rebuild models a baseball bill, so a peaked
# cap's visor came out as wings; Police_Hat's source is already clean quads, so retopo it directly.
STEPS_EXTRA = {"Police_Hat": [("retopo", SMOOTH + ["--quads", "500"])],
               # A16: the two full-face helmets keep their 1000-quad budget (Swat Helmet is a 500-quad shell)
               "Fire_Man_Helmet": [("retopo", HELMET_RETOPO + ["--quads", "1000"])],  # the drop cut its cheek strap (A16 c2)
               "Police_Helmet": [DROP_SMALL_PARTS, ("retopo", HELMET_RETOPO + ["--quads", "1000"])],
               # A17: the source has a 4-face fly edge and 4 bowtie verts; preclean splits them before the retopo
               "Swat Pants": [(k, a + ["--preclean"] if k == "retopo" else a) for k, a in PRESETS["pants"]["steps"]],
               # A17: at the default 2.5 mm the 500-quad faces chord into the knuckles (faces-through 1.4% vs QR 0.4%)
               "Swat_Gloves": [("shell", ["--clearance", "0.006"]), PRESETS["gloves"]["steps"][1]]}
SCRIPTS = {"retopo": "retopo_headless.py", "fair": "source_fair.py", "cap": "hat_rebuild.py",
           "shell": "glove_shell_source.py", "attach": "attach_bake_source.py"}


def garment_class(g):
    """Preset class for a garment, or None. Caps only: hat_rebuild builds a billed cap, not a helmet."""
    if (ITEMS.get(g) or {}).get("placer") == "headwear_cap":
        return "cap"
    for category, names in CATEGORIES.items():
        if g in names:
            return CLASS_OF_CATEGORY.get(category)
    return None


def fit_args(g):
    return (PRESETS[garment_class(g)]["fit"] + " " + FIT_EXTRA.get(g, "")).strip()


def bake_source(opts):
    """Where the glove shell step puts the textured glove reshaped to the shell; attach bakes from it when present."""
    return os.path.join(opts.work, "bake-source.blend")


def step_command(kind, args, g, src, out, opts):
    script = os.path.join(HERE, SCRIPTS[kind])
    blend = [opts.fit_master] if kind == "shell" else ["--factory-startup"]
    head = [opts.blender, "--background"] + blend + ["--threads", "4", "--python-exit-code", "1", "--python", script, "--"]
    if kind == "retopo":
        return head + ["--input", src, "--object", g, "--out-root", opts.work, "--output", out] + args
    if kind == "shell":
        return head + ["--garment", g, "--out", out, "--bake-source-out", bake_source(opts)] + args
    if kind == "attach":
        bake = bake_source(opts) if os.path.exists(bake_source(opts)) else opts.input
        return head + ["--blend", src, "--source", bake, "--object", g, "--output", out]
    return head + ["--input", src, "--object", g, "--out", out] + args


def run(opts):
    g = opts.garment
    klass = garment_class(g)
    if klass is None:
        print("HEADLESS_NO_PRESET garment=%s -> qr fallback" % g, flush=True)
        return 3
    os.makedirs(opts.work, exist_ok=True)
    if os.path.exists(bake_source(opts)):
        os.remove(bake_source(opts))  # a stale one from an earlier run must not reach attach
    steps = STEPS_EXTRA.get(g, PRESETS[klass]["steps"]) + [("attach", [])]
    print("HEADLESS garment=%s class=%s steps=%s" % (g, klass, ",".join(k for k, _ in steps)), flush=True)
    src = opts.input
    for i, (kind, args) in enumerate(steps):
        out = opts.output if kind == "attach" else os.path.join(opts.work, "%d-%s.blend" % (i + 1, kind))
        if os.path.exists(out):
            os.remove(out)  # a stale file must not pass the existence check below
        cmd = step_command(kind, args, g, src, out, opts)
        print("STEP %d %s: %s" % (i + 1, kind, subprocess.list2cmdline(cmd)), flush=True)
        proc = subprocess.run(cmd, capture_output=True, text=True, errors="replace")
        tail = [ln for ln in proc.stdout.splitlines() if re.search(r"DONE|ATTACH|SHELL|SOURCE_FRAME|HAT |OK|record|Error|Traceback", ln)]
        for ln in tail[-6:]:
            print("    " + ln, flush=True)
        if proc.returncode != 0 or not os.path.exists(out):
            print("HEADLESS_FAILED step=%s exit=%d" % (kind, proc.returncode), flush=True)
            print(proc.stderr[-1500:], flush=True)
            return 1
        src = out
    print("DONE phase=done ok=True garment=%s class=%s output=%s" % (g, klass, opts.output), flush=True)
    return 0


def self_check():
    expect = {"White_Shirt": "shirt", "Singlet_Shirt": "shirt", "Camo_Pants": "pants", "Gym_Shorts": "pants",
              "Camo_boots": "boots", "Red_Joggers": "boots", "Rubber_Gloves": "gloves", "Camo_Hat": "cap",
              "Police_Hat": "cap", "Swat Helmet": "helmet", "Denim_Jacket": None, "Backpack": "backpack",
              "Swat Armour": "armour", "Police_Helmet": "helmet"}
    got = {g: garment_class(g) for g in expect}
    assert got == expect, got
    assert "--side-weights 0.25" in fit_args("Singlet_Shirt") and "--cuff-hug 3" in fit_args("Singlet_Shirt")
    assert "--knee-back-clearance 0.020" in fit_args("Camo_Pants")
    assert "--body-weights" not in fit_args("Hi_Vis_Pants") and PRESETS["pants"]["steps"][-1][0] == "fair"
    assert all(kind in SCRIPTS for steps in STEPS_EXTRA.values() for kind, _ in steps)
    print("SELF_CHECK ok=True", flush=True)
    return 0


def main():
    p = argparse.ArgumentParser(prog="headless_garment")
    p.add_argument("--garment")
    p.add_argument("--input", help="the extraction <g>_source.blend (object <g>)")
    p.add_argument("--output", help="stage-1 contract: <g> + <g>_source in this .blend")
    p.add_argument("--work", help="folder for the per-step blends")
    p.add_argument("--blender", default=r"C:\Program Files\Blender Foundation\Blender 5.1\blender.exe")
    p.add_argument("--fit-master", help="the base the extraction came from; the glove shell is built from its body "
                   "and <g>_M, then carried onto its <g>, so it lands in the extraction's frame")
    p.add_argument("--fit-args", metavar="GARMENT", help="print the probe flags for this garment and exit")
    p.add_argument("--self-check", action="store_true")
    opts = p.parse_args()
    if opts.self_check:
        return self_check()
    if opts.fit_args:
        if garment_class(opts.fit_args) is None:
            return 3
        print(fit_args(opts.fit_args))
        return 0
    if not (opts.garment and opts.input and opts.output and opts.work and opts.fit_master):
        p.error("--garment, --input, --output, --work and --fit-master are required")
    return run(opts)


if __name__ == "__main__":
    sys.exit(main())
