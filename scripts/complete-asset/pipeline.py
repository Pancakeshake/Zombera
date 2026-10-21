#!/usr/bin/env python
"""Complete Asset Pipeline - drop in an item, fit it, prove it.

    python scripts\\complete-asset\\pipeline.py --items "Swat Helmet" --race both --build next

WHAT THIS REPLACES. Three PowerShell drivers and ~2,300 lines of near-duplicate stage code, each holding its
own hard-coded garment list, its own copy of the "which stage am I on" argument, and its own half-gate. The
three failures they shared, all measured:

  * a gate that read a number and never compared it (`run_swat_build.ps1:108-111` printed "N / N checks
    passed" under a comment saying the count IS the gate);
  * a stage that failed OPEN and saved anyway (`AssembleGarmentSources.py` prints `NOT IN` and `continue`s);
  * a per-garment decision that lived in a flag default naming two specific garments, so a new item silently
    skipped the pass that makes cloth lie on the body.

THE SEVEN GATES are in `gates.py`, as functions over text, with the real log lines quoted where they are
parsed. They are never exit codes: a healthy Blender run in this repo exits 1, because stderr
DeprecationWarnings become a terminating error under PowerShell's `Stop`.

STAGES, in order, each one skipped when it does not apply:

    source    retopo + bake + pad one or more source items   (only with --from-fbx, i.e. a NEW item)
    assemble  swap the padded objects into a copy of the base  (only after source)
    fit       EquipClothesOnUmaBody.py --spec                 (always)
    skin      repaint the female's UMA slots                  (only when Female is in play)
    render    one body-framed sheet per body                  (unless --no-render)
    publish   os.replace onto clothes-fit/build<N>.blend      (only when every gate passed)

INCREMENTAL RE-FIT is the point. `--from 24 --items NewThing` opens build 24, fits one more item into it, and
proves by four hashes per neighbour (verts, material slots, image bindings, rig pose) that nothing else moved.
Cost: ~40 s for one item against ~4 min for a full rebuild.
"""

import argparse
import json
import os
import re
import shutil
import subprocess
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.abspath(os.path.join(HERE, "..", ".."))
FIT = os.path.join(REPO, "scripts", "blender", "EquipClothesOnUmaBody.py")
ASSEMBLE = os.path.join(REPO, "AgentScripts", "AssembleGarmentSources.py")
SKIN = os.path.join(REPO, "AgentScripts", "SetBodySkinMaterial.py")
SHEET = os.path.join(REPO, "AgentScripts", "render_object_sheet.py")
SOURCE_REMESH = os.path.join(REPO, "AgentScripts", "run_clothes_source_remesh.ps1")
HASH = os.path.join(HERE, "hash_fit.py")
CUT = os.path.join(HERE, "cut_report.py")
# `cut` moved after `source`, so the step it runs is the TRANSFER: decide on `<Item>_source`, apply to the retopo.
CUT_TRANSFER = os.path.join(HERE, "cut_transfer.py")
CLOTHES = os.path.join(REPO, "clothes-fit")
MASTER = r"C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Master\Master_with_UMA.blend"
BLENDER = r"C:\Program Files\Blender Foundation\Blender 5.1\blender.exe"

sys.path.insert(0, HERE)
import gates  # noqa: E402
import items as registry  # noqa: E402
import steps as steplib  # noqa: E402

RACE_BODIES = {"male": ["Male"], "female": ["Female"], "both": ["Male", "Female"]}
SUFFIX = {"Male": "_M", "Female": "_F"}
RIG_OF = {"Male": "Hips", "Female": "Hips_Female"}
BODY_OF = {"Male": "UMA_Human_Male", "Female": "UMA_Human_Female"}


# ---------------------------------------------------------------------------------------- plumbing
class Run:
    """One build attempt: where it writes, what it has proved, and what it has not.

    Every step writes into its OWN numbered folder, `<run>/steps/05-fit/`, and nothing else. That is what makes
    one step iterable on its own: its log, its report and its images are together, and re-running it replaces
    them instead of appending to one shared log that no longer says which stage produced which line.
    """

    def __init__(self, number, items, bodies, dry=False):
        self.number = number
        self.items = items
        self.bodies = bodies
        self.dry = dry
        self.dir = os.path.join(CLOTHES, "build%d" % number)
        self.gates = []          # (name, ok, detail)
        self.notes = []
        self.started = time.time()
        self.step = None
        self.step_dir = self.dir
        self.artifacts = {}      # logical name -> absolute path, filled as steps produce them
        self.ran = []            # step ids, in the order they actually ran

    def enter(self, step):
        """Open a step's folder and make it the destination for every log this step writes.

        A DRY RUN CREATES NOTHING, including the folder. Creating them anyway left empty `steps/05-fit/`
        directories behind that the panel then listed as evidence for a run that wrote nothing - which is worse
        than showing no evidence, because it looks like the step ran.
        """
        self.step = step
        self.step_dir = steplib.step_dir(self.dir, step)
        if not self.dry:
            os.makedirs(self.step_dir, exist_ok=True)
        self.ran.append(step.id)
        print("\n--- %s  [%s]" % (step.label, step.id), flush=True)
        return self.step_dir

    def log(self, name):
        return os.path.join(self.step_dir, name)

    def record(self, *paths):
        """Write down what this step actually produced. Only paths that exist are recorded, so the panel's
        Open Folder cannot offer a folder the step never made."""
        keep = [os.path.abspath(p) for p in paths if p and os.path.exists(p)]
        if self.step_dir:
            with open(os.path.join(self.step_dir, "evidence.txt"), "w", encoding="utf-8") as handle:
                handle.write("\n".join(keep) + "\n")
        return keep

    def gate(self, name, result):
        ok, detail = result
        self.gates.append((name, ok, detail))
        print("  %-28s %-4s  %s" % (name, "OK" if ok else "FAIL", detail), flush=True)
        return ok

    def note(self, text):
        self.notes.append(text)
        print("  %s" % text, flush=True)

    @property
    def ok(self):
        return bool(self.gates) and all(ok for _, ok, _ in self.gates)


def blender(args, log_path, timeout=7200):
    """Run Blender, capture everything in one file, return its text.

    NOT `check=True` and NOT an exit-code test: a healthy run here exits 1. The caller decides with a gate.
    """
    os.makedirs(os.path.dirname(log_path), exist_ok=True)
    cmd = [BLENDER, "--background"] + args
    print("    $ %s" % " ".join('"%s"' % c if " " in c else c for c in cmd[:3] + ["..."]), flush=True)
    with open(log_path, "w", encoding="utf-8", errors="replace") as handle:
        try:
            proc = subprocess.run(cmd, stdout=handle, stderr=subprocess.STDOUT, timeout=timeout)
            code = proc.returncode
        except subprocess.TimeoutExpired:
            handle.write("\nPIPELINE: TIMEOUT after %ds\n" % timeout)
            code = -1
    with open(log_path, "r", encoding="utf-8", errors="replace") as handle:
        text = handle.read()
    print("      exit=%d  log=%s" % (code, short(log_path)), flush=True)
    return text


def powershell(args, log_path, timeout=7200):
    os.makedirs(os.path.dirname(log_path), exist_ok=True)
    cmd = ["powershell", "-ExecutionPolicy", "Bypass", "-File"] + args
    print("    $ powershell -File %s" % short(args[0]), flush=True)
    with open(log_path, "w", encoding="utf-8", errors="replace") as handle:
        try:
            proc = subprocess.run(cmd, stdout=handle, stderr=subprocess.STDOUT, timeout=timeout)
            code = proc.returncode
        except subprocess.TimeoutExpired:
            handle.write("\nPIPELINE: TIMEOUT after %ds\n" % timeout)
            code = -1
    with open(log_path, "r", encoding="utf-8", errors="replace") as handle:
        text = handle.read()
    print("      exit=%d  log=%s" % (code, short(log_path)), flush=True)
    return text


def next_build_number():
    """Highest published build + 1. M and F share a number: one file holds both bodies, so two numbers would
    make a render pair look like two deliverables."""
    best = 0
    for name in os.listdir(CLOTHES) if os.path.isdir(CLOTHES) else []:
        m = re.match(r"^build(\d+)\.blend$", name)
        if m:
            best = max(best, int(m.group(1)))
    return best + 1


# ---------------------------------------------------------------------------------------- stages
def stage_source(run, ctx):
    """NEW items only: retopo + bake + pad each source object, and return {name: padded blend}.

    Delegated, not reimplemented. `run_clothes_source_remesh.ps1` is the proven chain and it must be launched
    with a LIVE GUI HOST and network - the QuadRemesher engine reports `HostApp com failed` under
    `--background` and needs an HTTPS licence check - so this shells out and is expected to run as a
    background job, never inside a tool call.

    Its per-garment output is `<root>/work/<Name>_<quads>_padded.blend`, and its own pad step FALLS BACK to
    gain 1.0 with a warning when the gain is unmeasurable, which ships a dark model - so gate 4 reads the JSON,
    not the log's reassurance.
    """
    root = os.path.join(CLOTHES, "retopo-build%d" % run.number)
    groups = {}
    for row in ctx.rows:
        groups.setdefault(int(row["poly_budget"]), []).append(row["source_object"])
    padded = {}
    for quads, names in sorted(groups.items()):
        work = os.path.join(root, "work")
        log = run.log("source-q%d.log" % quads)
        run.note("source: %s at %d quads -> %s" % (", ".join(names), quads, short(root)))
        if ctx.dry:
            continue
        powershell([SOURCE_REMESH, "-Garments", ",".join(names), "-Quads", str(quads), "-Root", root,
                    "-Stages", "extract,1,2,2b,verify"], log)
        text = read(log)
        for name in names:
            path = os.path.join(work, "%s_%d_padded.blend" % (name, quads))
            if os.path.exists(path):
                padded[name] = path
            run.gate("4 gain measured: %s" % name,
                     gates.gate_gain(gates.parse_gain_json(read(os.path.join(work, "%s_albedo_gain.json" % name))),
                                     text))
            run.gate("5 padding complete: %s" % name,
                     gates.gate_padding(read(os.path.join(work, "2b-pad-%s.log" % name))))
        # Gate 2 and 3 are per-garment artefacts of stages 1 and 2 whose logs are named by the same scheme.
        for name in names:
            run.gate("2 retopo ok: %s" % name, gates.gate_retopo(first_existing(
                work, ["1-%s.log" % name, "remesh-%s.log" % name])))
            run.gate("3 baked channels: %s" % name, gates.gate_channels(first_existing(
                work, ["2-%s.log" % name, "bake-%s.log" % name])))
    run.record(log, root)
    missing = [r["source_object"] for r in ctx.rows if r["source_object"] not in padded]
    if missing and not ctx.dry:
        raise SystemExit("source produced no padded blend for: %s - see %s"
                         % (", ".join(missing), short(run.step_dir)))
    ctx.padded = padded
    return padded


def first_existing(directory, names):
    for name in names:
        path = os.path.join(directory, name)
        if os.path.exists(path):
            return read(path)
    return ""


def read(path):
    try:
        with open(path, "r", encoding="utf-8", errors="replace") as handle:
            return handle.read()
    except OSError:
        return ""


def stage_assemble(run, ctx):
    """Put the padded objects into a copy of the base. Fail-open upstream, so gate 6 reads every item's line."""
    out = run.log("assembled.blend")
    ctx.assembled = out          # set BEFORE the dry branch: a dry run must still hand the path onward
    log = run.log("assemble.log")
    if not ctx.padded:
        raise SystemExit("assemble needs the cut blends: run the cut step, or pass --from-fbx for new items")
    replace = ",".join("%s:%s" % (name, path) for name, path in ctx.padded.items())
    if ctx.dry:
        run.note("(dry-run) would assemble %d cut object(s) into %s"
                 % (len(ctx.padded), short(out)))
        return out
    text = blender([ctx.base, "--python", ASSEMBLE, "--", "--replace", replace, "--out", out], log)
    run.gate("6 assemble appended all", gates.gate_assemble(text, list(ctx.padded)))
    run.record(log, out)
    return out


def stage_fit(run, ctx):
    """The fit, gated by 1 and 7. Writes `fitted.blend` and its report INTO the step folder."""
    names = [row["source_object"] for row in ctx.rows]
    source = ctx.assembled or ctx.base
    out = run.log("fitted.blend")
    ctx.fitted = out             # set BEFORE the dry branch, so a dry run still resolves its later steps
    report = run.log("report.txt")
    ctx.fit_report = report      # publish copies THIS, from this folder; it is the only place the report exists
    spec = run.log("spec.json")
    print("    reading %s" % short(source), flush=True)
    if ctx.dry:
        run.note("(dry-run) would fit %s and write %s" % (", ".join(names), short(out)))
        return out
    # The spec is written HERE, after the dry branch: `--dry-run` promises nothing is written, and a spec file
    # in a folder the run did not create is exactly the kind of leftover that reads as evidence.
    with open(spec, "w", encoding="utf-8") as handle:
        json.dump([dict(row) for row in ctx.rows], handle, indent=2)
    log = run.log("blender.log")
    args = [source, "--python", FIT, "--", "--spec", spec, "--output", out, "--report", report,
            "--bodies", ",".join(run.bodies)] + list(ctx.extra)
    text = blender(args, log)
    # Gate 1 on the fit's own resolution line, which lists what it actually found.
    resolved = []
    for line in text.splitlines():
        if line.startswith("sources :"):
            resolved = [n.strip() for n in line.split(":", 1)[1].split(",") if n.strip()]
    run.gate("1 requested == resolved", gates.gate_requested_resolved(names, resolved))
    # Gate 7 is the fit's verdict AND its count; freshness matters because the report is the only evidence.
    # `sleeve_items` moves the expected count: every landmark-sleeve garment records one extra check per body,
    # including when a side is refused - a refusal records FAILED rather than shrinking the set, so the gate
    # and the fit agree on the arithmetic without a special case.
    sleeve_items = [row["source_object"] for row in ctx.rows if row.get("sleeve_fit")]
    if os.path.exists(report) and os.path.getmtime(report) >= run.started:
        run.gate("7 fit verdict + full checks",
                 gates.gate_fit(read(report), names, run.bodies, sleeve_items))
    else:
        run.gate("7 fit verdict + full checks", (False, "report %s was not rewritten by this run"
                                                 % short(report)))
    run.record(log, out, report, spec)
    return out


def stage_skin(run, ctx):
    blend = ctx.fitted
    if not blend:
        raise SystemExit("skin needs a fitted blend: run the fit step first")
    log = run.log("skin.log")
    if ctx.dry:
        run.note("(dry-run) would repaint the female's slots")
        return blend
    text = blender([blend, "--python", SKIN, "--", "--body", BODY_OF["Female"], "--material", "Skin_Pink",
                    "--keep-slots", "none", "--out", blend], log)
    run.gate("female skin repainted", (("SKIN saved" in text),
                                       "all seven slots" if "SKIN saved" in text else "no 'SKIN saved' marker"))
    run.record(log, blend)
    return blend


def stage_render(run, ctx):
    blend = ctx.fitted
    if not blend:
        raise SystemExit("render needs a fitted blend: run the fit step first")
    if ctx.dry:
        run.note("(dry-run) would render %s" % ", ".join(run.bodies))
        return []
    dirs = []
    for tag in run.bodies:
        out = os.path.join(CLOTHES, "build%d-%s" % (run.number, tag[0]))
        keep = [BODY_OF[tag]] + ["%s%s" % (row["source_object"], SUFFIX[tag]) for row in ctx.rows]
        log = run.log("render-%s.log" % tag)
        text = blender([blend, "--python", SHEET, "--", "--body", BODY_OF[tag], "--keep", ",".join(keep),
                        "--frame", BODY_OF[tag], "--views", "front,three_quarter,back",
                        "--out", out, "--pad", "1.06", "--res", "900"], log)
        run.gate("render %s" % tag, (("DONE_SHEET" in text) and os.path.isdir(out),
                                     short(out) if "DONE_SHEET" in text else "no DONE_SHEET"))
        dirs.append(out)
    run.record(*([run.log("render-%s.log" % tag) for tag in run.bodies] + dirs))
    return dirs


def stage_publish(run, ctx):
    """Atomic move onto the deliverable name. Only reachable at the end of a full run that passed."""
    published = os.path.join(CLOTHES, "build%d.blend" % run.number)
    if ctx.dry:
        run.note("(dry-run) would publish %s" % short(published))
        return None
    if not ctx.fitted:
        raise SystemExit("publish needs a fitted blend")
    log = run.log("publish.log")
    lines = []
    # os.replace, not shutil.move: same volume, so it is atomic and the deliverable's name is never
    # half-written. A copy would leave build<N> holding a truncated blend if the run were interrupted.
    os.replace(ctx.fitted, published)
    lines.append("published %s" % published)
    # THE REPORT COMES FROM THE FIT'S OWN FOLDER. This used to copy `run.log("report.txt")`, which resolves inside
    # the PUBLISH step's folder - a file that has never existed - so every full run died here with FileNotFoundError
    # AFTER the blend had already been moved into place: the deliverable was correct and the run still reported
    # failure, with no build<N>.txt. Look where the fit actually wrote it.
    source = ctx.fit_report or os.path.join(steplib.step_dir(run.dir, steplib.by_id("fit")), "report.txt")
    if not os.path.exists(source):
        raise SystemExit("publish needs the fit's report and there is none at %s" % short(source))
    report = os.path.join(CLOTHES, "build%d.txt" % run.number)
    shutil.copyfile(source, report)
    lines.append("report %s" % report)
    print("PUBLISHED %s (%.1f MB)" % (short(published),
                                      os.path.getsize(published) / 1048576.0), flush=True)
    with open(log, "w", encoding="utf-8") as handle:
        handle.write("\n".join(lines) + "\n")
    run.record(log, published, report)
    return published


def authored_source(row):
    """The blend holding the asset BEFORE the retopo, and the object's name in it.

    `cut` is step 1, so it must not read the base blend: the base holds the RETOPO'S output, which is not the
    asset. Measured on the armour, `Swat Armour_source` has 8 boundary loops and its retopo has 10 - the two
    extra openings are the retopo's, so any cut made on the retopo'd mesh is a patch on somebody else's edges.

    Falls back to the base blend and the plain item name when no retopo work folder exists, which is the case for
    the hand-authored camo set: those live in the master's `Clothes Source` under their own names.
    """
    name = row["source_object"]
    slug = row.get("slug") or registry.slug(name)
    for kind in ("baked", "padded"):
        blend = os.path.join(CLOTHES, "swat-retopo", "%s-%s" % (kind, slug),
                             "%s_%s.blend" % (name, kind))
        if os.path.exists(blend):
            return blend, "%s_source" % name
    return None, name


def stage_cut(run, ctx):
    """Cut each item's RETOPO, deciding on its authored mesh. One Blender run per padded blend.

    WHY THE DECISION AND THE CUT ARE ON DIFFERENT MESHES. A quad field gives a boundary that follows the mesh flow;
    the authored triangles give a ragged intersection. But the retopo cannot be the deciding surface, because
    remeshing destroys the features the rules read - measured, the boot's ankle disks fall from roundness 0.942 to
    0.630, the glove circles from 0.907 to 0.787, and the armour's neck fill stops being a separate piece, so the
    same rules remove 64 faces after a retopo against 169 before one. `cut_transfer.py` therefore measures on
    `<Item>_source` and applies the result to `<Item>` by projection.

    It writes a cut blend per item, and those replace `ctx.padded` so `assemble` consumes the CUT retopo rather
    than the uncut one - otherwise the cut would be evidence and not an input.
    """
    if not ctx.padded:
        # A DRY RUN NEVER REACHES `resolve_read`'s `padded` branch - that function returns the plan early when
        # nothing is written - so discovery has to happen here too, or `--dry-run --only cut` refuses a plan whose
        # inputs are sitting on disk.
        ctx.padded = discover_padded(ctx.rows)
    if not ctx.padded:
        raise SystemExit("step 'cut' needs padded sources: run the source step first, or point --from at a "
                         "retopo-build folder that has them")

    logs, analysed, reports, cut = [], [], [], {}
    for name, blend in sorted(ctx.padded.items()):
        stem = (os.path.basename(blend).replace(".blend", "") or name).replace(" ", "_")
        log_path = run.log("cut-%s.log" % stem)
        out = os.path.join(run.step_dir, "cut-%s.blend" % registry.slug(name))
        print("    cutting %s  from %s" % (name, short(blend)), flush=True)
        if ctx.dry:
            run.note("(dry-run) would cut %s via %s" % (name, short(blend)))
            continue
        args = [blend, "--python", CUT_TRANSFER, "--", "--items", name,
                "--out", out, "--tag", registry.slug(name)]
        if ctx.opts.render:
            args += ["--render", os.path.join(run.step_dir, "cut-%s.png" % registry.slug(name))]
        text = blender(args, log_path)
        logs.append(log_path)
        analysed.append(name)
        reports.append(text)
        if os.path.exists(out):
            cut[name] = out
        else:
            run.gate("cut wrote a blend: %s" % name,
                     (False, "no blend at %s - the Blender run reported success without writing one" % out))

    if ctx.dry:
        return None

    combined = "\n".join(reports)
    run.gate("cut decided and applied for every item",
             gates.gate_transfer(combined, [registry.slug(name) for name in analysed]))
    run.record(*logs, *[path for path in cut.values()])
    ctx.padded = cut
    return cut


STAGE = {"source": stage_source, "assemble": stage_assemble, "cut": stage_cut, "fit": stage_fit,
         "skin": stage_skin, "render": stage_render, "publish": stage_publish}


def discover_padded(rows):
    """Padded blends already on disk, so `--only cut` iterates without re-running the retopo.

    A FALLBACK FOR ITERATION, not a substitute for `source`. This is the one place that knows the SWAT retopo
    layout (`clothes-fit/swat-retopo/padded-<slug>/`); a run that needs a fresh retopo still runs `source`, which
    writes into `<root>/work/` and sets `ctx.padded` itself.
    """
    root = os.path.join(CLOTHES, "swat-retopo")
    found = {}
    for row in rows:
        name = row["source_object"]
        path = os.path.join(root, "padded-%s" % registry.slug(name), "%s_padded.blend" % name)
        if os.path.exists(path):
            found[name] = path
    return found


def discover_cut(run, rows):
    """The cut step's blends already in this build's `02-cut` folder, if that step has run.

    `assemble` reads THESE and not the padded retopo: the cut is the input the fit must see, and one stage's
    artifact being silently replaced by its predecessor's is how a run ships a sealed neck while every folder in the
    build looks populated.
    """
    folder = steplib.step_dir(run.dir, steplib.by_id("cut"))
    found = {}
    for row in rows:
        path = os.path.join(folder, "cut-%s.blend" % registry.slug(row["source_object"]))
        if os.path.exists(path):
            found[row["source_object"]] = path
    return found


def short(path):
    """A path relative to the repo, or the path itself when it lives on another drive.

    THE MASTER BLEND IS ON `C:` AND THE REPO IS ON `A:`, so a plain `os.path.relpath(master, REPO)` raises
    ValueError - which took out `--only cut` entirely once that step no longer required a `--from` build to supply
    a base on the same drive. A log line is not worth a crash; print the absolute path and carry on.
    """
    try:
        return os.path.relpath(path, REPO)
    except ValueError:
        return path


def resolve_read(step, run, ctx):
    """Point the context at the blend a step reads, for a run that starts part-way through.

    EACH LOGICAL NAME HAS ONE RULE, and it ASSIGNS as well as returning, because the stages read the context
    rather than their own arguments. `assembled` and `fitted` are looked for in this build's own step folders
    first, then in the published build, then in the base - so `--only fit` against a build that already holds
    an assembled blend iterates the fit, and `--only render` re-renders the fitted blend a previous `--only fit`
    left behind instead of demanding that the whole pipeline run again.
    """
    if ctx.dry:
        # A DRY RUN HAS NO ARTIFACTS ON DISK by design - the whole point is that nothing was written - so
        # requiring one would make `--dry-run` fail at the second step of every run. The context is the plan;
        # take it as it stands.
        if step.reads == "fitted" and not ctx.fitted:
            raise SystemExit("step %r needs a fitted blend: name a build with --from so the plan has one"
                             % step.id)
        return ctx.fitted or ctx.assembled or ctx.base
    if step.reads in ("assembled",):
        for candidate in (ctx.assembled,
                          os.path.join(run.dir, "steps", "03-assemble", "assembled.blend"),
                          os.path.join(CLOTHES, "build%d.blend" % run.number),
                          ctx.base):
            if candidate and os.path.exists(candidate):
                ctx.assembled = candidate
                return candidate
        ctx.assembled = ctx.base
        return ctx.base
    if step.reads == "fitted":
        for candidate in (ctx.fitted,
                          os.path.join(run.dir, "steps", "04-fit", "fitted.blend"),
                          os.path.join(CLOTHES, "build%d.blend" % run.number)):
            if candidate and os.path.exists(candidate):
                ctx.fitted = candidate
                return candidate
        raise SystemExit("step %r needs a fitted blend and there is none: run the fit step first, or name a "
                         "build with --from" % step.id)
    if step.reads == "cut":
        # NO FALLBACK. If the cut blends are not there, assembling the uncut retopo is precisely the failure this
        # resolver exists to make impossible - it looks like a working pipeline and ships a garment with its neck
        # still sealed.
        found = discover_cut(run, ctx.rows)
        if not found:
            raise SystemExit("step %r needs the cut blends and there are none in %s: run the cut step first"
                             % (step.id, short(steplib.step_dir(run.dir, steplib.by_id("cut")))))
        ctx.padded = found
        return found
    if step.reads == "padded":
        if not ctx.padded:
            ctx.padded = discover_padded(ctx.rows)
        if not ctx.padded:
            raise SystemExit("step %r needs padded sources: run the source step first, or point --from at a "
                             "retopo-build folder that holds them" % step.id)
        return ctx.padded
    # "base" and anything unrecognised fall through to the base blend.
    return ctx.base


def stage_hashes(run, blend, phase, except_items):
    """Hash everything the fit was not asked to touch, plus each rig's pose."""
    log = run.log("hash-%s.log" % phase)
    text = blender([blend, "--python", HASH, "--", "--rigs", ",".join(RIG_OF[t] for t in run.bodies),
                    "--except", ",".join(except_items)], log)
    return gates.parse_hash_lines(text), gates.parse_pose_lines(text)


def stage_incremental(run, before_blend, after_blend, except_items):
    """The three-hash + pose proof that an incremental re-fit moved nothing else."""
    before_v, before_p = stage_hashes(run, before_blend, "before", except_items)
    after_v, after_p = stage_hashes(run, after_blend, "after", except_items)
    neighbours = sorted(set(before_v) - set(except_items))
    run.gate("untouched neighbours identical", gates.gate_untouched(before_v, after_v, neighbours))
    run.gate("rigs left at their pose", gates.gate_rig_pose(before_p, after_p,
                                                            [RIG_OF[t] for t in run.bodies]))


# ---------------------------------------------------------------------------------------- publishing
def write_manifest(run, out_path, texture_dir):
    """The rows `UmaOutfitSetRunner` reads: item|wardrobeSlot|sourceRace|absolutePathToFbx|textureDirectory.

    WRITTEN BESIDE THE RUN, never appended to `AgentScripts/outfits.txt`: `ExportOutfitSet.ps1:120`
    overwrites that file wholesale with `Set-Content`, so an append would survive only until somebody
    re-exported the default set.

    A row with no FBX says `PENDING`, not an empty field. An empty field is a valid-looking absolute path that
    the runner will fail to open; `PENDING` cannot be mistaken for one. Exporting the FBX is not part of this
    driver yet - `scripts/blender/ExportShirtShellToBody.py` does it - so the column is filled by whatever the
    registry row declares, and every other row is visibly unfinished.
    """
    lines = ["# build%d  %s" % (run.number, time.strftime("%Y-%m-%d %H:%M")),
             "# item | wardrobe slot | source race | fbx | textures"]
    pending = 0
    for row in run.items:
        fbx = row.get("fbx") or "PENDING"
        pending += 0 if row.get("fbx") else 1
        lines.append("%s|%s|%s|%s|%s" % (row["item_name"], row["slot"], row.get("race", "Human"),
                                         fbx, texture_dir))
    with open(out_path, "w", encoding="utf-8") as handle:
        handle.write("\n".join(lines) + "\n")
    print("  manifest: %s%s" % (short(out_path),
                                "  (%d row(s) still PENDING an FBX export)" % pending if pending else ""),
          flush=True)


def retain(keep, current, protect=()):
    """Delete published builds older than the last `keep`, floor 2, never the current one or a protected one.

    `protect` matters more than it looks: `build24.blend` is the pinned reference every incremental run is
    measured against, and a blanket "keep 2" would delete it along with seventeen others the first time it
    ran. The build named by `--from` is protected automatically.
    """
    keep = max(2, int(keep))
    protected = {int(current)} | {int(p) for p in protect if p}
    published = sorted((int(m.group(1)), name) for name in os.listdir(CLOTHES)
                       for m in [re.match(r"^build(\d+)\.blend$", name)] if m)
    doomed = [n for n, _ in published[:-keep] if n not in protected]
    for number in doomed:
        for suffix in (".blend", ".txt", ".blend1"):
            path = os.path.join(CLOTHES, "build%d%s" % (number, suffix))
            if os.path.exists(path) and not os.path.isdir(path):
                os.remove(path)
                print("  retained %d builds; removed %s" % (keep, os.path.basename(path)), flush=True)
    if not doomed:
        print("  retention: nothing to remove (protecting %s)"
              % ", ".join("build%d" % n for n in sorted(protected)), flush=True)


# ---------------------------------------------------------------------------------------- command line
def parse_args(argv):
    p = argparse.ArgumentParser(prog="complete-asset",
                                description="Drop in an item, fit it to a UMA race, prove it with seven gates.")
    p.add_argument("--items", default="", help="comma list of SOURCE OBJECT names; each needs a registry row")
    p.add_argument("--race", default="", choices=["", "male", "female", "both"],
                   help="which race to fit. Required for a fit: the two rigs sit 1.8 m apart and have separate "
                        "frames, so a default here would silently pick one")
    p.add_argument("--from-fbx", default="", help="source objects that are NEW to the base: run the retopo/"
                                                  "bake/pad stage first, then assemble them in")
    p.add_argument("--base", default="", help="base blend (default: the master, read-only)")
    p.add_argument("--from", dest="base_build", type=int, default=0, metavar="BUILD",
                   help="incremental: use clothes-fit/buildBUILD.blend as the base and prove the neighbours "
                        "did not move")
    p.add_argument("--build", default="next", help="build number, or 'next' (default)")
    p.add_argument("--until", default="", metavar="STEP",
                   help="run from the first step THROUGH this one, then stop. Refuses a step that is not built "
                        "rather than running the ones before it and calling that success")
    p.add_argument("--only", default="", metavar="STEP",
                   help="run exactly this one step, against whatever artefacts already exist. This is the "
                        "iteration loop: its log and images land in build<N>/steps/NN-<step>/")
    p.add_argument("--list-steps", action="store_true", help="print the step catalogue and exit")
    p.add_argument("--skip-retopo", action="store_true", help="the padded source already exists")
    p.add_argument("--no-render", dest="render", action="store_false")
    p.add_argument("--dry-run", action="store_true", help="print the plan and the gates that would run")
    p.add_argument("--force", action="store_true", help="publish even if a gate failed, and say so loudly")
    p.add_argument("--keep-builds", type=int, default=0,
                   help="delete published builds older than the last N (floor 2). 0 leaves everything alone")
    p.add_argument("--export", action="store_true",
                   help="also write the Unity manifest for this build (rows written beside the run)")
    p.add_argument("--extra-args", default="", help="extra flags passed straight to EquipClothesOnUmaBody.py")
    p.add_argument("--list", action="store_true", help="print the registry and exit")
    p.add_argument("--check", action="store_true", help="run the self-checks and exit")
    return p.parse_args(argv)


def cmd_list():
    for name in sorted(registry.ITEMS):
        row = registry.resolve(name)
        print("%-12s %-8s placer=%-9s %-5s stand-off %.3f m  budget %-5d  %s"
              % (name, row["slot"], row["placer"], row["acceptance"], row["median_allowed_m"],
                 row["poly_budget"],
                 " ".join(k for k in ("conform", "shell-clear", "rotate-z", "route-sleeves", "sleeve-fit",
                                      "shaped", "pants")
                          if row.get(k)) or "-"))


def cmd_check():
    sys.path.insert(0, HERE)
    import selfcheck
    return selfcheck.main()


class Ctx:
    """What the steps share. Artifacts live here, so a step can hand its output to the next one without the
    driver threading a dozen locals through every signature."""

    def __init__(self, opts, rows, bodies, base, extra):
        self.opts = opts
        self.rows = rows
        self.bodies = bodies
        self.base = base
        self.extra = extra
        self.dry = opts.dry_run
        self.padded = {}
        self.assembled = None
        self.fitted = None
        self.fit_report = None


def main(argv):
    opts = parse_args(argv)
    if opts.list:
        cmd_list()
        return 0
    if opts.list_steps:
        print(steplib.describe())
        return 0
    if opts.check:
        return cmd_check()

    names = [n.strip() for n in opts.items.split(",") if n.strip()]
    if not names:
        raise SystemExit("--items is required (or --list / --list-steps / --check). Known items: %s"
                         % ", ".join(sorted(registry.ITEMS)))
    if not opts.race:
        raise SystemExit("--race is required: male, female or both. The two rigs need separate frames, so "
                         "there is no safe default")
    bodies = RACE_BODIES[opts.race]

    # ---- the step plan is resolved FIRST. A step that cannot run must refuse before anything else costs time.
    if opts.only and opts.until:
        raise SystemExit("--only and --until are exclusive: one runs a step alone, the other runs up to it")
    mode = "only" if opts.only else ("until" if opts.until else "all")
    try:
        plan = steplib.select(mode, opts.only or opts.until or None)
    except steplib.StepError as exc:
        raise SystemExit(str(exc))
    plan_ids = [step.id for step in plan]
    full_run = plan_ids and plan_ids[-1] == "publish"

    # ---- resolve everything before any work starts. This is gate 1's precondition, and the cheapest refusal.
    rows, problems = [], []
    for name in names:
        try:
            row = registry.resolve(name, overrides={"skip_retopo": opts.skip_retopo})
        except registry.ItemError as exc:
            problems.append(str(exc))
            continue
        row.setdefault("race", "Human")
        rows.append(row)
    if problems:
        raise SystemExit("\n".join(problems))

    # ---- build number. An --only run ITERATES IN PLACE on the build named by --from: its evidence belongs
    # beside the build it is iterating, not in a new number that would look like a new deliverable.
    if str(opts.build) != "next":
        number = int(opts.build)
    elif mode == "only" and opts.base_build:
        number = opts.base_build
    else:
        number = next_build_number()
    run = Run(number, rows, bodies, dry=opts.dry_run)
    if not opts.dry_run:
        os.makedirs(run.dir, exist_ok=True)

    base = opts.base or MASTER
    if opts.base_build:
        base = os.path.join(CLOTHES, "build%d.blend" % opts.base_build)
        if not os.path.exists(base):
            raise SystemExit("--from %d: %s does not exist" % (opts.base_build, base))
    if not os.path.exists(base):
        raise SystemExit("base blend not found: %s" % base)

    extra = [a for a in opts.extra_args.split() if a]
    ctx = Ctx(opts, rows, bodies, base, extra)

    print("=" * 96, flush=True)
    print("COMPLETE ASSET PIPELINE  build %d   %s   %s   %s"
          % (number, opts.race, mode if mode == "all" else "%s %s" % (mode, plan_ids[-1]),
             time.strftime("%H:%M:%S")), flush=True)
    print("=" * 96, flush=True)
    for row in rows:
        print("  %-12s -> %-8s  %-5s  stand-off %.3f m"
              % (row["source_object"], row["slot"], row["acceptance"], row["median_allowed_m"]), flush=True)
    print("  base    : %s (%.1f MB)" % (short(base),
                                        os.path.getsize(base) / 1048576.0), flush=True)
    print("  steps   : %s" % " -> ".join(plan_ids), flush=True)
    print("  workdir : %s" % short(run.dir), flush=True)

    # ---- the loop. A step whose precondition does not apply is SKIPPED AND SAID SO, never silently turned into
    # the previous step's output - "run to render" on a run with no new sources must not re-assemble anything.
    named_fbx = {n.strip() for n in opts.from_fbx.split(",") if n.strip()}
    new_rows = [r for r in rows if r["source_object"] in named_fbx]
    for step in plan:
        reason = None
        if step.id == "source" and not new_rows:
            reason = "no --from-fbx item needs a new source"
        elif step.id == "assemble" and not ctx.padded and not discover_cut(run, ctx.rows):
            # ASSEMBLE IS NOT A RETOPO STEP. It is the one that puts the CUT objects into a copy of the base, and
            # tying it to `new_rows` meant `--skip-retopo` runs cut every garment and then fitted the un-cut master.
            reason = "nothing to assemble: no cut blends in this build and no --from-fbx source"
        elif step.id == "skin" and "Female" not in bodies:
            reason = "race is male only"
        elif step.id == "render" and not opts.render:
            reason = "--no-render"
        if reason is None and mode == "only" and step.id == "source" and not new_rows:
            reason = "step %r needs --from-fbx naming the new item" % step.id
        if step.id == "publish":
            # PUBLISH IS NOT DISPATCHED HERE. It is the end-of-run move, and whether it is allowed depends on
            # the tally of every gate - which does not exist until this loop has finished. Dispatching it as a
            # step as well as handling it below published the build twice: the second move failed because the
            # first had already taken the file.
            continue
        if reason:
            print("\n--- skipped %s: %s" % (step.id, reason), flush=True)
            continue

        run.enter(step)
        if step.id == "source" and opts.skip_retopo:
            root = os.path.join(CLOTHES, "retopo-build%d" % run.number)
            run.note("--skip-retopo: taking the padded blends already on disk under %s"
                     % short(root))
            ctx.padded = {r["source_object"]: os.path.join(root, "work", "%s_%d_padded.blend"
                                                          % (r["source_object"], r["poly_budget"]))
                          for r in new_rows}
            run.record(root)
        else:
            # Resolve the input FIRST. A step that starts part-way through has to find its predecessor's
            # artifact on disk, and refusing here is cheaper than discovering it inside Blender.
            resolve_read(step, run, ctx)
            STAGE[step.id](run, ctx)

        # The incremental proof is a gate on the FIT, not a step: it compares the base against what the fit
        # produced, so it has to run while the fit's folder is still the current one.
        if step.id == "fit" and opts.base_build and not ctx.dry and ctx.fitted:
            if os.path.exists(ctx.fitted):
                print("\n--- incremental proof", flush=True)
                touched = ["%s%s" % (r["source_object"], SUFFIX[t]) for r in rows for t in bodies]
                stage_incremental(run, base, ctx.fitted, touched)

    # ---- the tally. A blend that failed a gate never takes the deliverable's name.
    print("\n--- gates", flush=True)
    total = len(run.gates)
    passed = sum(1 for _, ok, _ in run.gates if ok)
    if total:
        print("  %d / %d gates passed" % (passed, total), flush=True)
    else:
        print("  no gates ran (nothing to judge in this step set)", flush=True)
    for name, ok, detail in run.gates:
        if not ok:
            print("  FAILED %s: %s" % (name, detail), flush=True)

    if opts.dry_run:
        print("\nDRY RUN - nothing written", flush=True)
        print("DONE_ASSET verdict=DRY steps=%d" % len(plan_ids), flush=True)
        return 0

    if run.gates and not run.ok and not opts.force:
        print("\nSTOPPED: %d gate(s) failed. Work is in %s"
              % (total - passed, short(run.dir)), flush=True)
        print("DONE_ASSET verdict=FAIL steps=%d keep=%d/%d" % (len(plan_ids), passed, total), flush=True)
        return 1

    if full_run:
        # Now, and only now, publish - with its own step folder, after every gate has been tallied.
        publish_step = steplib.by_id("publish")
        run.enter(publish_step)
        stage_publish(run, ctx)
        if opts.export:
            write_manifest(run, os.path.join(CLOTHES, "build%d.manifest.txt" % number),
                           os.path.join(CLOTHES, "retopo-build%d" % number))
        if opts.keep_builds:
            retain(opts.keep_builds, number, protect={opts.base_build} if opts.base_build else set())
        print("DONE_ASSET verdict=PASS keep=%d/%d" % (passed, total), flush=True)
        return 0

    # A PARTIAL RUN IS NOT A PASS. The steps passed, but nothing was published and the build on disk is
    # unchanged - which is exactly the distinction that matters when iterating one operation.
    print("\npartial run: %s. Nothing published; %s is unchanged."
          % (" -> ".join(plan_ids), "build%d.blend" % number if os.path.exists(base) else "the base"), flush=True)
    print("  evidence: %s" % short(run.dir), flush=True)
    print("DONE_ASSET verdict=PARTIAL steps=%d keep=%d/%d" % (len(plan_ids), passed, total), flush=True)
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
