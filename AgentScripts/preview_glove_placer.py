"""THE PLACER PREVIEW LOOP: stop the fit at the placer and draw it, without running the rest of the chain.

Why it exists: judging the placement means looking at ONE pass, but a full fit pays for the conform (24 smoothing
passes plus the face rounds), the weights, the skinning and a 330 MB save every time - minutes per look, and none of
that changes the answer for a question about the placer. `--stop-after placer` ends the fit the moment that pass is
dumped and saves nothing; the pictures then come from the ASSEMBLED blend, whose body is the same body.

    python AgentScripts\\preview_glove_placer.py                 # newest build that has an assembled blend
    python AgentScripts\\preview_glove_placer.py --build 156

Reads:   clothes-fit/build<N>/steps/03-assemble/assembled.blend   (body + cut garment)
         clothes-fit/build<N>/steps/04-fit/spec.json              (the item's registry row)
Writes:  clothes-fit/build<N>/placer-preview/stages/*.json        (the placer's output, as points)
         clothes-fit/build<N>/placer-preview/shots/<hand>/front.png, top.png one camera per hand
"""
import argparse
import glob
import json
import os
import re
import shutil
import subprocess
import sys
import time

BLENDER = r"C:\Program Files\Blender Foundation\Blender 5.1\blender.exe"
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

argv = sys.argv[1:]
parser = argparse.ArgumentParser()
parser.add_argument("--build", type=int, default=0)
parser.add_argument("--body", default="UMA_Human_Male")
parser.add_argument("--res", type=int, default=900)
parser.add_argument("--views", default="front,top")
parser.add_argument("--no-render", action="store_true",
                    help="skip the PNGs and only refresh the editable blend - the fastest loop")
parser.add_argument("--check", action="store_true",
                    help="run nothing: report whether placer.blend is newer than every input that can change it "
                         "(exit 1 when stale). This is the 'did the last update actually reach the blend' check")
parser.add_argument("--refresh-spec", action="store_true",
                    help="re-apply the item's row from scripts/complete-asset/items.py to this build's spec.json "
                         "before fitting. The fit reads the FROZEN spec, so a registry edit (glove_reflect, "
                         "glove_swap, glove_standoff) is otherwise invisible until a full `--until fit`")
opt = parser.parse_args(argv)


def newest_build():
    best = 0
    for entry in os.listdir(os.path.join(ROOT, "clothes-fit")):
        hit = re.match(r"^build(\d+)$", entry)
        if not hit:
            continue
        if os.path.exists(os.path.join(ROOT, "clothes-fit", entry, "steps", "03-assemble", "assembled.blend")):
            best = max(best, int(hit.group(1)))
    return best


def run(args, watch):
    """Run a command, echo the lines that matter, and fail loudly on a traceback. Returns (code, kept lines)."""
    print("$ %s" % " ".join(os.path.basename(a) if a == BLENDER else a for a in args), flush=True)
    proc = subprocess.run(args, cwd=ROOT, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True,
                          errors="replace")
    keep = []
    for line in proc.stdout.splitlines():
        if any(key in line for key in watch):
            keep.append(line.rstrip())
    for line in keep:
        print("   " + line)
    for line in proc.stdout.splitlines():
        if "Traceback" in line or line.startswith("Error:"):
            print("   " + line.rstrip())
    return proc.returncode, keep


def mtime(path):
    """Seconds since the epoch, resolved from the REPO (this script's cwd is not guaranteed) - 0.0 if absent."""
    full = path if os.path.isabs(path) else os.path.join(ROOT, path)
    return os.path.getmtime(full) if os.path.exists(full) else 0.0


def stamp(path):
    when = mtime(path)
    return time.strftime("%Y-%m-%d %H:%M:%S", time.localtime(when)) if when else "MISSING"


# EVERYTHING THAT CAN CHANGE WHAT THE BLEND SHOWS. The blend is the artifact a human looks at, so a stale one is
# worse than none: it shows the PREVIOUS placement while carrying this run's name. `--check` compares the blend's
# mtime against these, which is the only freshness claim that can be made without re-running Blender.
FRESH_INPUTS = ["scripts\\blender\\EquipClothesOnUmaBody.py", "AgentScripts\\make_placer_blend.py"]
FRESH_BUILD_INPUTS = ["clothes-fit\\build%d\\steps\\03-assemble\\assembled.blend",
                      "clothes-fit\\build%d\\steps\\04-fit\\spec.json"]


def freshness(blend, build, verbose=True):
    """Is the blend newer than every input that can change it? `verbose` prints the comparison."""
    inputs = FRESH_INPUTS + [path % build for path in FRESH_BUILD_INPUTS]
    mine = mtime(blend)
    if not mine:
        if verbose:
            print("  no blend at %s - run without --check to write it" % blend)
        return False
    newer = [path for path in inputs if mtime(path) > mine + 1.0]
    if verbose:
        print("  blend    %s  %s" % (stamp(blend), blend))
        for path in inputs:
            print("  %-8s %s  %s" % ("NEWER" if path in newer else "older", stamp(path), path))
        if newer:
            print("  STALE: %s is newer than the blend, so the blend shows the PREVIOUS placement. Rerun without"
                  " --check." % newer[0])
        else:
            print("  FRESH: the blend is newer than every input that can change it.")
    return not newer


def spec_row_note():
    """A registry edit does not reach the fit by itself: `--spec` is a FROZEN dump written at fit time."""
    registry = "scripts\\complete-asset\\items.py"
    if mtime(registry) > mtime(spec) + 1.0:
        print("  NOTE: items.py is newer than this build's spec.json - the fit reads the FROZEN spec, so that row"
              " edit is NOT in this run. Add --refresh-spec to apply it.")


def refresh_spec(path):
    """Registry row -> this build's spec.json. `resolve` is the call the pipeline makes, so the preview runs the
    CURRENT row instead of build<N>'s frozen one; the changed keys are printed, so the run says what it used.

    The spec also carries PER-RUN flags, which the registry never knows: `pipeline.py` builds its row as
    `resolve(name, overrides={"skip_retopo": opts.skip_retopo})` then `row.setdefault("race", "Human")`. Those are
    carried over from the spec being refreshed, so a registry edit is the only thing that can change. Without
    that, a refresh silently rewrote `skip_retopo True -> False` and `race 'Human' -> None` - the build's own
    record of how it was made, which the fit can read.
    """
    sys.path.insert(0, os.path.join(ROOT, "scripts", "complete-asset"))
    import items as registry
    old = json.load(open(path, encoding="utf-8"))
    rows = []
    for previous in old:
        row = registry.resolve(previous["source_object"],
                               overrides={"skip_retopo": previous.get("skip_retopo", False)})
        row.setdefault("race", previous.get("race") or "Human")
        rows.append(row)
    changed = ["%s %r -> %r" % (key, a.get(key), b.get(key))
               for a, b in zip(old, rows) for key in sorted(set(a) | set(b)) if a.get(key) != b.get(key)]
    if not changed:
        # NO REWRITE WHEN NOTHING CHANGED: spec.json is this build's record of how it was made, so its mtime is
        # evidence. A no-op refresh must not make the file look fresher than the run that produced it.
        print("  spec refreshed from items.py: no change (file left untouched)")
        return
    with open(path, "w", encoding="utf-8") as handle:
        json.dump(rows, handle, indent=2)
    print("  spec refreshed from items.py: %s" % ", ".join(changed))


build = opt.build or newest_build()
if not build:
    raise SystemExit("no build with steps/03-assemble/assembled.blend - run the pipeline's assemble step first")
folder = os.path.join("clothes-fit", "build%d" % build)
assembled = os.path.join(folder, "steps", "03-assemble", "assembled.blend")
spec = os.path.join(folder, "steps", "04-fit", "spec.json")
for path in (assembled, spec):
    if not os.path.exists(path):
        raise SystemExit("missing %s" % path)
out = os.path.join(folder, "placer-preview")
blend_path = os.path.join(out, "placer.blend")

print("  build %d  (%s)" % (build, folder))
# Refresh BEFORE the note, so a `--refresh-spec` run does not warn about the edit it just applied.
if opt.refresh_spec:
    refresh_spec(spec)
spec_row_note()
if opt.check:
    raise SystemExit(0 if freshness(blend_path, build) else 1)

stages = os.path.join(out, "stages")
shots = os.path.join(out, "shots")
for path in (stages, shots):
    if os.path.isdir(path):
        shutil.rmtree(path, ignore_errors=True)
    os.makedirs(path, exist_ok=True)

started = time.time()
code, placer_lines = run([BLENDER, "-b", assembled, "--python", "scripts\\blender\\EquipClothesOnUmaBody.py", "--",
                          "--spec", spec, "--bodies", "Male", "--stage-dir", stages, "--stop-after", "placer"],
                         ("glove split", "glove pair", "auto roll", "glove L:", "glove R:", "STOPPED_AFTER",
                          "Traceback", "Error:"))
print("   placer pass: %.1f s" % (time.time() - started))
if code not in (0,):
    raise SystemExit("the fit failed before the placer - see the lines above")

files = sorted(glob.glob(os.path.join(stages, "*.json")))
if not files:
    raise SystemExit("the run wrote no stage files")
# KEEP ONLY THE PLACER. The dump folder also holds `source` (what the placer was handed), which sits at the master's
# layout - far from the body - so leaving it in makes the strip two frames and forces the camera wide enough to
# include the layout. The source is still worth seeing, but at its own framing; this loop is about the placer.
placer_files = [f for f in files if "-placer" in os.path.basename(f)]
if not placer_files:
    raise SystemExit("the run produced no placer dump - it stopped or failed before the placer (see above)")
for path in files:
    if path not in placer_files:
        os.remove(path)
files = placer_files
points = json.load(open(files[-1], encoding="utf-8"))["points"]

# WHAT THIS RUN ACTUALLY PRINTED, kept beside the blend. `make_placer_blend.py` stamps these lines into the blend's
# HOW_TO_REPORT block, so the numbers in the file belong to the run that wrote it instead of being hand-copied and
# going stale (the note used to say "roll -150/+15, scale 0.3248" long after the placer had moved on).
json.dump({"build": build, "when": time.strftime("%Y-%m-%dT%H:%M:%S"), "render": not opt.no_render,
           "verts": len(points), "placer": placer_lines},
          open(os.path.join(out, "placer-run.json"), "w", encoding="utf-8"), indent=2)


def frame(sel, zoom):
    """Centre and ortho size for a set of points, so the shot is framed on the GLOVE and not on the body."""
    xs = [p[0] for p in sel]
    ys = [p[1] for p in sel]
    zs = [p[2] for p in sel]
    centre = ((min(xs) + max(xs)) / 2.0, (min(ys) + max(ys)) / 2.0, (min(zs) + max(zs)) / 2.0)
    span = max(max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs))
    return centre, zoom * span


groups = [("both", points, 1.15)]
# NAMED BY THE BODY'S OWN HANDS, not by the sign of X. On this rig `LeftHand` is at x = +0.546 and `RightHand` at
# x = -0.532 (measured on Civilian_Male_RetopoRig in the assembled blend), so a `x < 0 -> left` split labels every
# per-hand shot with the OTHER hand - the same mislabelling that made `render_fitted_glove.py`'s reports wrong
# (handoff §5.5). `Glove_Placer_L` in the blend uses this convention too, so the pictures and the blend agree.
left = [p for p in points if p[0] >= 0.0]
right = [p for p in points if p[0] < 0.0]
if left:
    groups.append(("left", left, 2.4))
if right:
    groups.append(("right", right, 2.4))

for tag, sel, zoom in groups if not opt.no_render else []:
    centre, size = frame(sel, zoom)
    run([BLENDER, "-b", assembled, "--python", "AgentScripts\\render_stage_dump.py", "--",
         "--stage-dir", stages, "--body", opt.body, "--out", os.path.join(shots, tag),
         "--views", opt.views, "--res", str(opt.res),
         "--centre", "%.4f,%.4f,%.4f" % centre, "--size", "%.4f" % size],
        ("STAGE_STRIP_DONE", "Traceback", "Error:"))

# `shots` is cleared even under --no-render: an old PNG beside a new blend is a picture of the previous placement.
print("images:")
for name in sorted(glob.glob(os.path.join(shots, "**", "*.png"), recursive=True)):
    print("  " + name)
if opt.no_render:
    print("  none (--no-render cleared them; the blend below is the current placement)")

# THE EDITABLE BLEND IS THE POINT OF THE LOOP. Every iteration refreshes it from the placer dump it just wrote, with
# one object per hand and each origin on its own geometry, so what gets inspected is always this run and never a
# stale file. `make_placer_blend.py` stays separately runnable for a build that was previewed earlier.
# A FAILED REBUILD IS FATAL: the loop exists to keep the blend current for a human looking at it, so leaving the
# previous run's file in place with a parenthetical warning is the one outcome this script must not produce.
blend_code, _ = run([sys.executable, "AgentScripts\\make_placer_blend.py", "--build", str(build)],
                    ("WROTE", "Traceback", "Error"))
if blend_code != 0 or not os.path.exists(blend_path):
    raise SystemExit("the blend was NOT rebuilt (exit %d) - the file on disk is STALE and shows the PREVIOUS"
                     " placement. The dumps and images above are from this run; fix the error and rerun."
                     % blend_code)
fresh = freshness(blend_path, build, verbose=False)
print("blend: %s  %s  %s" % (blend_path, stamp(blend_path), "fresh" if fresh else "STALE"))
if not fresh:
    raise SystemExit("the blend was written but is not newer than every input - do not trust it")
print("DONE_PLACER_PREVIEW %.1f s" % (time.time() - started))
