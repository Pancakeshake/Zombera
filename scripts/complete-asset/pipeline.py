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

TARGETED REBUILDS. A fix should rebuild only what it can affect; every row it does not reach stays proven by
its recorded fingerprint. Three ways to name that set:

    --category jackets                 the rows in one category (see `items.CATEGORIES`)
    --items "Plaid_Jacket,Denim_Jacket" the rows the user names
    --affected d5ae62b09               the rows a code change actually reaches, from read-only git

`--affected` maps a changed file through the SAME dispatch tables this pipeline runs: a method script reaches
only its method's rows (`fit_shoe_rigid.py` -> shoe_rigid), `sleeve_zip.py` -> the rows carrying a
`sleeve_zip` argv, a changed `items.py` row spec -> that row, and shared code (`pipeline.py`, the equip fit,
the stager, the cut, the assembler) -> every row, printed with the reason. Add `--dry-run` to print the set
without launching anything:

    python scripts\\complete-asset\\pipeline.py --affected d5ae62b09 --dry-run

Every targeted run ends with `--verify-records` (automatic for a subset) comparing each BUILT cell's local
SHA1 with the record: EXACT, CHANGED(expected - the row is being fixed), or DIFF(unexpected). Rows that were
not rebuilt are reported as `NOT_REBUILT|...|unchanged code + recorded fingerprint`.

The cut preview is OFF by default (`--cut-preview` opts in). Nothing in the build's verdicts reads the PNG;
the blend and every gate are unchanged either way.
"""

import argparse
import json
import os
import re
import shutil
import subprocess
import sys
import threading
import time
from concurrent.futures import ThreadPoolExecutor

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.abspath(os.path.join(HERE, "..", ".."))
FIT = os.path.join(REPO, "scripts", "blender", "EquipClothesOnUmaBody.py")
# The two hand-run fitters the record selects for a non-equip cell, and the committed stager that
# replaces the hand stagers under `artifacts/`. `stage_fit.py` takes the build's OWN equip object as
# the layout template, so no other build's `fitted.blend` is ever read.
DRAPE = os.path.join(REPO, "scripts", "blender", "fit_cloth_drape.py")
POSED = os.path.join(REPO, "scripts", "blender", "fit_posed_garment.py")
BODY_SHELL = os.path.join(REPO, "scripts", "blender", "fit_glove_bodyshell.py")
SHOE_RIGID = os.path.join(REPO, "scripts", "blender", "fit_shoe_rigid.py")
TEMPLATE = os.path.join(REPO, "scripts", "blender", "furpipe_template.py")
STAGE_FIT = os.path.join(REPO, "scripts", "blender", "stage_fit.py")
# DETAIL BIND (`items.py` row key `detail_bind`): the weld/structural-shell stage and the per-island
# similarity bind. The weld writes the shell the drape reads; the bind runs after the drape and before
# `stage_fit`, so the object staged into the build is the bound one.
WELD = os.path.join(REPO, "scripts", "blender", "weld_detail_islands.py")
BIND = os.path.join(REPO, "scripts", "blender", "bind_drape_details.py")
# AUTHORED ATLAS (`items.py` row key `atlas_from_authored`): binds the four packed maps carried by
# the authored object and applies the normal-only neutral fill outside the delivered UV's
# coverage+16 px. A row without the key never reaches the launch.
BIND_ATLAS = os.path.join(REPO, "scripts", "blender", "bind_authored_atlas.py")
# TRANSFER-BAKE (`atlas_source` mode "bake"): the delivered UVs index no authored atlas, so the
# retopo atlas is baked onto them selected-to-active after co-locating through the authored frame.
BAKE_ATLAS = os.path.join(REPO, "scripts", "blender", "bake_hat_atlas.py")
TAG_OF = {"Male": "M", "Female": "F"}
BODY_OF_TAG = {"M": "Male", "F": "Female"}
ASSEMBLE = os.path.join(REPO, "AgentScripts", "AssembleGarmentSources.py")
SKIN = os.path.join(REPO, "AgentScripts", "SetBodySkinMaterial.py")
SHEET = os.path.join(REPO, "AgentScripts", "render_object_sheet.py")
# The four-pass material diagnostic: lit / albedo / flat / UV of one item, then `diag_sheet.py` pastes the four
# into one labelled 2x2. Both are needed - the renderer writes passes, and only the compositor can draw text.
DIAG_RENDER = os.path.join(REPO, "scripts", "blender", "RenderDiagnosticSheet.py")
SOURCE_REMESH = os.path.join(REPO, "AgentScripts", "run_clothes_source_remesh.ps1")
# Pulls ONE object out of the base into a small working file. Used by the reuse path to stage the
# approved `<Item>_retopo` (and the authored source it bakes from) without running stage 1.
EXTRACT = os.path.join(REPO, "scripts", "blender", "extract-weapon-source.py")
RETOPO_PROBE = os.path.join(REPO, "scripts", "blender", "retopo_probe.py")
PROMOTE_RETOPO = os.path.join(REPO, "scripts", "blender", "promote_retopo.py")
RETOPO_ARTIFACTS = os.path.join(REPO, "artifacts", "retopo-reuse")
HASH = os.path.join(HERE, "hash_fit.py")
CUT = os.path.join(HERE, "cut_report.py")
# READ-ONLY per-cell fingerprint (same SHA1 contract the records use). `--verify-records` launches it once
# over the fitted blend and compares every built cell with its recorded SHA1.
FINGERPRINT = os.path.join(REPO, "scripts", "blender", "fit_fingerprint.py")
# The sleeve-zip pass is IMPORTED by `fit_cloth_drape.py` rather than launched on its own, but a change to it
# reaches exactly the rows that carry a `sleeve_zip` argv - so it belongs in the derived script->rows map.
SLEEVE_ZIP = os.path.join(REPO, "scripts", "blender", "sleeve_zip.py")
# The hand-rebuild route for `stage_source`: retopo + re-UV one rebuilt glove into the padded-source contract.
# Items opt in with `source_method="hand-rebuild"` in items.py.
GLOVE_RETOPO = os.path.join(HERE, "retopo_glove.py")
# The generator that precedes it: inflates the body's own hand skin to make the glove mesh.
REBUILD_GLOVE = os.path.join(REPO, "AgentScripts", "glove_fit_dev.py")
# The external-retexture kit: FBX + 2048 template + UV wireframe, written from the padded source so the layout
# that ships is the layout that gets painted.
GLOVE_KIT = os.path.join(HERE, "export_glove_texture_kit.py")
# `cut` moved after `source`, so the step it runs is the TRANSFER: decide on `<Item>_source`, apply to the retopo.
CUT_TRANSFER = os.path.join(HERE, "cut_transfer.py")
# Opens the cuff of a glove that arrives as a CLOSED shell - see `stage_cut`. The rule is geometric (one wide
# tube at the wrist against five at the fingers), because a closed shell has no sealing patch to recognise.
OPEN_CUFFS = os.path.join(REPO, "AgentScripts", "open_cuffs.py")
# GLOVESWAP: a `mesh_from` cell is a byte copy of its donor's fitted object, then its own kit is
# transfer-baked onto the borrowed UVs (clone + hit-mask/nearest-colour bake + explicit normal
# transfer). One launch per build; see the script for the measured normal-bake defect it fixes.
GLOVE_TRANSFER = os.path.join(REPO, "scripts", "blender", "glove_texture_transfer.py")
# Opens the ankles of a legwear shell that arrives closed, where the cut's patch rule has nothing to recognise.
# ONE opener for every missing label a closed shell can carry (waist/collar/neck/hem/cuff/leg), driven by the
# probe's `missing=` list. Measured on build 236: Hi_Vis_Pants missing=waist, Brown_Leather_Jacket
# missing=front,cuff,cuff, Fur_Rimmed_Jacket missing=hem,cuff - the per-kind openers above covered only leg ends
# and glove wrists, so those three stayed closed and failed `cut kept the openings`.
OPEN_MISSING = os.path.join(REPO, "AgentScripts", "open_missing.py")
# Kinds the opener is responsible for. Gloves keep the slot-Hands `open_cuffs.py` path first and unchanged;
# footwear's ankle openings come from the cut's own seals (no closed-shell fallback is wanted for a shoe).
OPEN_MISSING_KINDS = ("shirt", "singlet", "jacket", "legwear")
# Measures a CUT blend's boundary loops and prints `CUT_OPENINGS|...` for `gates.gate_openings`. It imports
# `scripts/blender/garment_openings.py`, the same classifier the clean step used, so "kept" and "present after
# the cut" are one definition rather than two.
OPENINGS_PROBE = os.path.join(HERE, "openings_probe.py")
SWITCH_MEASURE = os.path.join(REPO, "scripts", "blender", "switch_measure.py")
CLOTHES = os.path.join(REPO, "clothes-fit")
MASTER = r"C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Master\Master_with_UMA.blend"
BLENDER = r"C:\Program Files\Blender Foundation\Blender 5.1\blender.exe"
# PER-LAUNCH TIMING (opt-in). `--jobs`/`_build_timing.py` are the only places this file reads it:
# with the variable unset, `blender()` builds exactly the command it built before this option existed
# and writes nothing extra. See `scripts/blender/_build_timing.py` for the phase definitions.
TIMING = os.path.join(REPO, "scripts", "blender", "_build_timing.py")
TIMING_ENV = "ZOMBERA_BUILD_TIMING_DIR"
CPROFILE_ENV = "ZOMBERA_BUILD_CPROFILE_MATCH"
# CONCURRENCY. `--jobs 1` is today's sequential behaviour. `--jobs N` is the run's overall budget and
# each STAGE takes `min(N, ceiling)` launches at once (see `stage_jobs`), so a stage whose launches are
# individually cheap but contend with each other never gets the whole budget. Each Blender in a pooled
# stage is given `20 // stage_launches` threads, so a stage never exceeds 20: the box has 24 logical
# cores and the user's own Blenders keep the rest. 12 is the hard ceiling the CLI accepts.
JOBS_MAX = 12
BLENDER_THREAD_BUDGET = 20
# PER-STAGE CEILINGS, measured on the representative subset (artifacts/buildperf3/REPORT.md).
# `cut` is 6: once the preview render is skipped a cut launch is ~1-2 s of work (the four Cycles PNGs
# were ~98 % of it), so the remaining ceiling is the machine-load rule (at most 6 of our Blenders), not
# contention. The subset measured cut=3 at 12.9 s and cut=6 at 6.2 s for the same 17 launches.
# `method` is 6: CPU-bound Python, little I/O, and the stage that scaled best (2.55x) in round 1.
STAGE_JOBS_MAX = {"cut": 6, "method": 6}
# STAGES THAT ARE ONE LAUNCH BY CONSTRUCTION: equip groups (chained), the body-shell glove pass, the
# rigid shoe pass, the stagers, assemble, the weld, the binds, the probes. They can never use a pool,
# and they must NOT be given a `-t` cap either - the uniform cap cost the single body-shell launch ~40 s
# in the profiling round (136.7 s at jobs 1 vs 176.9 s at jobs 6). Listed explicitly so a new stage has
# to choose its plan rather than inherit one.
STAGE_SINGLE = ("source", "assemble", "equip", "weld", "bind", "stage", "keep", "bodyshell", "shoe",
                "probe", "chained", "skin", "render")
_LAUNCH_LOCK = threading.Lock()
_PRINT_LOCK = threading.Lock()
_LAUNCH_SEQ = [0]
_TIMING_DIR = [None]
_JOBS = [1]
_STAGE = [None]
# The ordered steps of ONE item's cut chain. The unit `--jobs` schedules is the whole chain: the cut
# decides on the padded source, the probe measures the CUT blend, and an opener then edits that same
# blend, so those three reads/writes cannot be split. Different items never share by construction.
CUT_CHAIN = ("cut", "cuff", "openings", "open-missing", "openings-after-open")
# The ordered steps of ONE non-equip fit cell. A `detail_bind` row's shell is body-independent, so
# one weld feeds every cell of that item; the drape reads the shell and the bind reads the drape.
METHOD_CHAIN = ("weld", "method", "bind")
# RECORDED AUTHORED INPUT FOR A `detail_bind` ROW. The weld reads the AUTHORED source the recipe
# was proved on, resolved from the ITEM NAME alone - never from `ctx.base`. MEASURED (build 382):
# `--only fit` with base = build363's assembled made the weld read that assembled blend's cut
# Police_Shirt (1321 v / 55 islands, shell 649 v / 614 f) instead of the authored 54-island source
# (1504 v, shell 777 v / 744 f), so the drape + bind diverged (1321 v, 54 details / 672, stand-off
# -0.99). A full run from `clothes-base.blend` read the authored source and reproduced the shipped
# 1504-v object. The input is a property of the RECIPE, not of the run's base, so `--only fit`,
# `--from N` and a full run all resolve it the same way. `items.WELD_INPUTS` may override an entry
# without touching this file; `pipeline.py --check` refuses a recorded blend that does not exist.
WELD_INPUTS = {
    "Police_Shirt": os.path.join(CLOTHES, "clothes-base.blend"),
}
# RECORDED AUTHORED INPUT FOR A `shoe_rigid` ROW. The authored shoe (and its own textures) is in
# `clothes-base.blend`; the pipeline must NOT read `ctx.base` (under `--only fit` that is a previous
# build's assembled blend whose `<Item>` is a cut/remeshed object - the foil look). Keyed by item.
SHOE_INPUTS = dict((name, os.path.join(CLOTHES, "clothes-base.blend")) for name in (
    "Black_Canvas_Shoes", "Black_Dress_Shoes", "Black_Thongs", "Red_Joggers",
    "Brown_Cowboy_Boots", "Camo_boots", "Swat Boots"))

sys.path.insert(0, HERE)
import diag_sheet  # noqa: E402
import gates  # noqa: E402
import garment_record_textures as record_textures  # noqa: E402  (texture role compare)
import items as registry  # noqa: E402
import retopo_reuse  # noqa: E402  (the pure reuse decision: hash / budget / settings)
import steps as steplib  # noqa: E402
import switch_auto  # noqa: E402  (the measured per-row switch defaults, phase 2b)

RACE_BODIES = {"male": ["Male"], "female": ["Female"], "both": ["Male", "Female"]}
SUFFIX = {"Male": "_M", "Female": "_F"}
RIG_OF = {"Male": "Hips", "Female": "Hips_Female"}
BODY_OF = {"Male": "UMA_Human_Male", "Female": "UMA_Human_Female"}

# THE METHOD -> SCRIPT DISPATCH TABLE. `method_command` and the affected-set both read THIS, so a new fit
# method cannot be dispatched by one and silently missed by the other. The four methods are the registry's
# `FIT_METHODS`; `selfcheck.py` asserts the two sets are equal.
METHOD_SCRIPT = {"drape": DRAPE, "posed": POSED, "bodyshell": BODY_SHELL, "shoe_rigid": SHOE_RIGID,
                 "template": TEMPLATE}

# THE DELIVERED-BLEND TABLE. `stage_fit` writes each cell's DELIVERED object into the build's
# `steps/04-fit/<name>`. The equip/drape/posed cells are staged into `fitted.blend`; the body-shell
# pass then saves a FULL COPY as `fitted-bodyshell.blend` and repoints `ctx.fitted` at it, and the
# shoe pass stages into whatever `ctx.fitted` is by then - so the shoe cells land in the body-shell
# copy whenever a body-shell cell ran (a build with no body-shell cell leaves them in
# `fitted.blend`). The record generator imports this table instead of writing its own copy, so a
# record cannot drift from what the pipeline actually delivers.
DELIVERED_BLEND = {
    "bodyshell": "fitted-bodyshell.blend",
    "shoe_rigid": "fitted-bodyshell.blend",
    "template": "fitted.blend",
}
DELIVERED_BLEND_DEFAULT = "fitted.blend"


def delivered_blend(method):
    """The `steps/04-fit` filename a cell of `method` is delivered in.

    Pure, so `--check` and `selfcheck.py` can pin the mapping without a Blender. `shoe_rigid`
    lands in `fitted-bodyshell.blend` for a full build; a build that ran no body-shell pass has no
    such file, and a caller that needs the on-disk answer falls back to `fitted.blend`.
    """
    return DELIVERED_BLEND.get(method, DELIVERED_BLEND_DEFAULT)


# A build folder is not a scratch directory. Two parallel tasks once took 314/315/316 at the same time: one
# staged adopted fits into steps/04-fit, the other ran `--until assemble` into the same numbers and overwrote
# the run-notes. An explicit --build now refuses BOTH collisions before it creates anything.
STAGED_ADOPTION = os.path.join("steps", "04-fit", "stage.json")
ASSEMBLE_ITEMS = re.compile(r"^ASSEMBLE (?!final:|saved\b)(.+?) \d+ v ", re.M)


def assemble_item_set(build_dir):
    """The source-object names an existing steps/03-assemble run records, or None if it cannot be read.

    Read from the assemble log's `ASSEMBLE <item> <verts> v ...` lines. The trailing `ASSEMBLE final:` line
    is a list of every object in the blend (base garments included), so it is not the run's item set.
    """
    path = os.path.join(build_dir, "steps", "03-assemble", "assemble.log")
    if not os.path.isfile(path):
        return None
    try:
        with open(path, encoding="utf-8", errors="replace") as handle:
            text = handle.read()
    except OSError:
        return None
    found = sorted({match.group(1).strip() for match in ASSEMBLE_ITEMS.finditer(text)})
    return found or None


def build_write_guard(number, items, only_step=None, root=None):
    """(ok, message) for an explicit `--build N` before the run creates or writes anything.

    Refuses (1) a staged adoption marker - steps/04-fit/stage.json means the folder belongs to a hand-staged
    fit and a pipeline run would overwrite its fitted.blend; and (2) steps/03-assemble holding a DIFFERENT
    item set, which would mix two garments' evidence in one build. `--only fit` on the SAME item set is the
    supported resume and is allowed. `only_step` is the resolved step id, not the raw flag.
    """
    root = root or CLOTHES
    build_dir = os.path.join(root, "build%d" % number)
    staged = os.path.join(build_dir, STAGED_ADOPTION)
    if os.path.isfile(staged):
        return False, ("build %d already holds a hand-staged adoption (%s): refusing to write into it. "
                       "Use a new --build N (or --build next)." % (number, staged))
    if not os.path.isdir(os.path.join(build_dir, "steps", "03-assemble")):
        return True, ""
    wanted = sorted({name.strip() for name in items if name.strip()})
    existing = assemble_item_set(build_dir)
    if existing is None:
        return False, ("build %d already holds steps/03-assemble but its assemble.log names no item set; "
                       "refusing to mix an unknown set with --items %s. Use a new --build N."
                       % (number, ", ".join(wanted)))
    if existing == wanted:
        return True, ""
    # A FIT MAY ADD THE UNCUT ROWS. `assemble` only records the items it cut; rows whose retopo
    # decision is NONE keep their shipped authored source and never enter the assemble log, so a
    # `--only fit` resume of the full registry is a SUPERSET of that log. Every assembled item must
    # still be present - only the extra kept-source rows are allowed.
    if only_step == "fit" and set(existing) <= set(wanted):
        return True, ""
    if only_step == "fit":
        return False, ("build %d holds steps/03-assemble for %s, not --items %s: --only fit may resume "
                       "only the same item set. Use a new --build N."
                       % (number, ", ".join(existing), ", ".join(wanted)))
    return False, ("build %d already holds steps/03-assemble for %s, but --items names %s: refusing to "
                   "mix item sets in one build. Use a new --build N."
                   % (number, ", ".join(existing), ", ".join(wanted)))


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
        self.switch_lines = []   # the SWITCH_AUTO / SWITCH_HAND decisions this run made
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

    def switch(self, line):
        """One SWITCH_AUTO / SWITCH_HAND line: stage log, console, and the build's run notes.

        Printed WITHOUT the note indent so the line is exactly `SWITCH_AUTO|<item>|<switch>|<value>|...`
        or `SWITCH_HAND|<item>|<switch>|<value>`, which is what a reader greps for.
        """
        self.notes.append(line)
        self.switch_lines.append(line)
        print(line, flush=True)

    def line(self, text):
        """A machine-readable run line (`FIT_ARGS|...`), printed unindented like `switch`."""
        self.notes.append(text)
        print(text, flush=True)

    @property
    def ok(self):
        return bool(self.gates) and all(ok for _, ok, _ in self.gates)


def jobs_error(jobs):
    """Why `--jobs N` is refused, or "" when it is accepted. Pure, so `--check` can test it."""
    try:
        jobs = int(jobs)
    except (TypeError, ValueError):
        return "--jobs must be an integer"
    if jobs < 1:
        return ("--jobs must be at least 1: 1 runs the stages exactly as before (a launch at a time). "
                "0 or a negative number is not a smaller pool, it is meaningless")
    if jobs > JOBS_MAX:
        return ("--jobs is capped at %d: this box has 24 logical cores and the user's own Blenders "
                "keep headroom, so a larger pool starves them rather than finishing sooner" % JOBS_MAX)
    return ""


def threads_per_job(jobs=None):
    """Blender threads per process so that jobs x threads <= BLENDER_THREAD_BUDGET.

    The UNIFORM cap `--jobs` applied before the per-stage plan. Kept because it is the arithmetic the
    budget is stated in; `stage_threads` is what a launch actually uses.
    """
    jobs = max(1, int(_JOBS[0] if jobs is None else jobs))
    return max(1, BLENDER_THREAD_BUDGET // jobs)


def stage_jobs(jobs, stage=None):
    """How many launches `stage` may run at once, derived from the run's `--jobs` budget.

    THE BUDGET IS AN UPPER BOUND, NOT A TARGET. A stage with no ceiling in `STAGE_JOBS_MAX` runs one
    launch at a time - which is what it already did - so `--jobs 1` returns 1 for every stage and no
    command changes. Pure, so `--check` can pin the whole plan.
    """
    jobs = max(1, int(jobs))
    return min(jobs, STAGE_JOBS_MAX.get(stage, 1))


def stage_threads(jobs, stage=None):
    """The `-t` value for a launch in `stage`, or None for "do not pass `-t` at all".

    NONE IS LOAD-BEARING. `--jobs 1` must produce the exact command it produced before this option,
    and a single-launch stage must not be capped either: the uniform cap made body-shell 137 s -> 177 s
    when only its own launch was running. So the cap follows the STAGE's pool, not the run's budget.
    """
    launches = stage_jobs(jobs, stage)
    if launches <= 1:
        return None
    return max(1, threads_per_job(launches))


def use_stage(stage):
    """Name the stage the next launch belongs to, for `stage_threads`. Returns the previous name.

    Set by each stage before it launches anything and left set while a pool runs; every worker in that
    pool belongs to the same stage, and no two pools are ever open at once.
    """
    previous = _STAGE[0]
    _STAGE[0] = stage
    return previous


def _timing_insert(args):
    """Insert the timing helper before the .blend load and again before the stage script.

    THE TWO INSERTIONS ARE THE MEASUREMENT. Blender processes options in command-line order: the
    first one runs before the file is opened (process start), the second runs after the load and
    immediately before the stage script (so the interval between them IS the .blend read). The
    stage's own arguments are untouched - `--` and everything after it are exactly as before.
    """
    # THE BLEND IS THE FIRST POSITIONAL ARGUMENT BEFORE `--`, never a value of the stage script's
    # own options: the weld/shoe launches pass their authored blend as `--blend X.blend` AFTER `--`,
    # and treating that as the CLI input once put the helper inside their argparse (build 511).
    sep = args.index("--") if "--" in args else len(args)
    post = args.index("--python") if "--python" in args and args.index("--python") < sep else None
    pre = None
    for index in range(min(post if post is not None else sep, sep)):
        arg = args[index]
        if not arg.startswith("-") and arg.lower().endswith(".blend"):
            pre = index
            break
    out = list(args)
    if post is not None and pre is not None and pre < post:
        out[post:post] = ["--python", TIMING]
        out[pre:pre] = ["--python", TIMING]
    else:
        # NO BLEND ARGUMENT, or a `--python-expr`-only launch: both insertions sit together (the load
        # interval is then ~0) and the stage script still follows them untouched.
        at = (pre + 1) if pre is not None else (post if post is not None else 0)
        out[at:at] = ["--python", TIMING, "--python", TIMING]
    return out, (args[pre] if pre is not None else "")


def _append_launch(row):
    path = os.path.join(_TIMING_DIR[0] or "", "launches.jsonl")
    with _LAUNCH_LOCK:
        with open(path, "a", encoding="utf-8") as handle:
            handle.write(json.dumps(row, sort_keys=True) + "\n")


def run_launches(jobs, launches):
    """Run `(label, log_path, callable)` triples at most `jobs` at a time, results in input order.

    THE UNIQUE-PATH RULE IS CHECKED BEFORE ANYTHING STARTS. A log is opened "w", so two launches
    sharing one path would erase each other's console evidence - and any shared OUTPUT path would let
    two Blenders write one blend. The stage builds every path from the item/cell name, so a clash
    here means the caller made a scheduling mistake, and it is refused rather than raced.
    """
    seen, clashes = set(), []
    for label, log_path, _fn in launches:
        key = os.path.normcase(os.path.abspath(log_path))
        if key in seen:
            clashes.append("%s (%s)" % (log_path, label))
        seen.add(key)
    if clashes:
        raise SystemExit("refusing to schedule two launches on one path: %s" % ", ".join(clashes))
    if jobs <= 1 or len(launches) <= 1:
        return [fn() for _label, _log, fn in launches]
    with ThreadPoolExecutor(max_workers=jobs) as pool:
        futures = [pool.submit(fn) for _label, _log, fn in launches]
        return [future.result() for future in futures]


def method_stage_plan(cells):
    """The method stage as `(weld_items, cells, bind_cells)` in the only order that is valid.

    A weld is per ITEM and body-independent, so it must finish before every cell of that item; a
    bind reads ONE cell's drape output, so it runs after that cell and before staging. Cells without
    `detail_bind` have no weld and no bind. Everything inside each group is independent - different
    inputs and different output blends - which is exactly what `--jobs` may run at once.
    """
    weld_items = sorted({cell["item"] for cell in cells if cell.get("detail_bind")})
    drape = [cell for cell in cells if cell["method"] in ("drape", "posed")]
    bind = [cell for cell in cells if cell.get("detail_bind") and cell["method"] == "drape"]
    return weld_items, drape, bind


def blender(args, log_path, timeout=7200):
    """Run Blender, capture everything in one file, return its text.

    NOT `check=True` and NOT an exit-code test: a healthy run here exits 1. The caller decides with a gate.
    """
    os.makedirs(os.path.dirname(log_path), exist_ok=True)
    cmd = [BLENDER, "--background"] + args
    show = cmd[:3]
    env = None
    timing_file = ""
    spawn = time.time()
    if _TIMING_DIR[0]:
        with _LAUNCH_LOCK:
            _LAUNCH_SEQ[0] += 1
            seq = _LAUNCH_SEQ[0]
        stem = re.sub(r"[^A-Za-z0-9_.-]+", "_", os.path.basename(log_path)[:-4] or "launch")
        timing_file = os.path.join(_TIMING_DIR[0], "launch-%05d-%s.json" % (seq, stem[:60]))
        timed, blend = _timing_insert(args)
        cmd = [BLENDER, "--background"] + timed
        env = dict(os.environ)
        env["ZOMBERA_BUILD_TIMING_FILE"] = timing_file
        env["ZOMBERA_BUILD_TIMING_SPAWN"] = "%.6f" % spawn
        env["ZOMBERA_BUILD_TIMING_STAGE"] = os.path.basename(os.path.dirname(os.path.abspath(log_path)))
        env["ZOMBERA_BUILD_TIMING_LABEL"] = stem
        env["ZOMBERA_BUILD_TIMING_BLEND"] = blend
        wanted = [part for part in os.environ.get(CPROFILE_ENV, "").split(",") if part]
        if any(part in stem for part in wanted):
            profile_dir = os.path.join(_TIMING_DIR[0], "cprofile")
            os.makedirs(profile_dir, exist_ok=True)
            env["ZOMBERA_BUILD_CPROFILE_OUT"] = os.path.join(profile_dir, stem + ".prof")
    if _JOBS[0] > 1:
        # `-t` is Blender's own thread cap (rendering and its task pools). Passed only to a launch in a
        # POOLED stage: a `--jobs 1` command, and every single-launch stage, stays byte-for-byte the
        # command it was before this option.
        threads = stage_threads(_JOBS[0], _STAGE[0])
    else:
        threads = None
    if threads:
        cmd = cmd[:2] + ["-t", str(threads)] + cmd[2:]
    with _PRINT_LOCK:
        print("    $ %s" % " ".join('"%s"' % c if " " in c else c for c in show + ["..."]), flush=True)
    with open(log_path, "w", encoding="utf-8", errors="replace") as handle:
        try:
            proc = subprocess.run(cmd, stdout=handle, stderr=subprocess.STDOUT, timeout=timeout, env=env)
            code = proc.returncode
        except subprocess.TimeoutExpired:
            handle.write("\nPIPELINE: TIMEOUT after %ds\n" % timeout)
            code = -1
    exit_epoch = time.time()
    with open(log_path, "r", encoding="utf-8", errors="replace") as handle:
        text = handle.read()
    with _PRINT_LOCK:
        print("      exit=%d  log=%s" % (code, short(log_path)), flush=True)
    if timing_file:
        _append_launch({"label": stem, "log": os.path.abspath(log_path), "timing": timing_file,
                        "spawn": spawn, "exit": exit_epoch, "wall_s": exit_epoch - spawn,
                        "returncode": code, "jobs": _JOBS[0], "threads": threads,
                        "stage_plan": _STAGE[0], "launches_at_once": stage_jobs(_JOBS[0], _STAGE[0]),
                        "stage": os.path.basename(os.path.dirname(os.path.abspath(log_path))),
                        "argv": cmd})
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


def next_absent_build():
    """The first `build<N>.blend` with no file behind it, never overwriting an existing base."""
    number = next_build_number()
    while os.path.exists(os.path.join(CLOTHES, "build%d.blend" % number)):
        number += 1
    return number


def base_source_name(item):
    """The `Clothes Source` object name in the base, which is not always the item name.

    The SWAT boots/gloves are fitted as `Swat Boots` / `Swat_Gloves` but the authored meshes in
    build218 are `Black_Boots` / `Black_Armoured_Gloves`; the retopo library records the mapping.
    """
    record = retopo_reuse.manifest_record(item) or {}
    return record.get("source_object") or item


def probe_retopo(run, ctx, rows):
    """One headless Blender pass: every `<Item>_retopo`'s props + the live source hash from the base.

    A DRY RUN STILL PROBES, because "would this reuse?" cannot be answered from folder names -
    `source_hash` is a fact about the base's live geometry. The probe writes no blend; for a dry
    run its log goes under `artifacts/retopo-reuse/` so the build folder stays untouched.
    """
    if not rows:
        return {}
    os.makedirs(RETOPO_ARTIFACTS, exist_ok=True)
    log_path = (os.path.join(RETOPO_ARTIFACTS, "probe-dryrun.log") if ctx.dry
                else run.log("retopo-probe.log"))
    pairs = ",".join("%s=%s" % (row["source_object"], base_source_name(row["source_object"]))
                     for row in rows)
    use_stage("probe")
    text = blender(["--factory-startup", "--python", RETOPO_PROBE, "--",
                    "--base", ctx.base, "--pairs", pairs], log_path)
    for line in reversed(text.splitlines()):
        if line.startswith("RETOPO_PROBE|"):
            try:
                return json.loads(line.split("|", 1)[1]).get("items", {})
            except ValueError:
                break
    print("    WARNING: retopo probe printed no RETOPO_PROBE line (%s)" % short(log_path), flush=True)
    return {}


def decide_retopo(ctx):
    """One decision per row, from the probe + the row's resolved settings (`--remesh` forces)."""
    forced = {name.strip() for name in (ctx.opts.remesh or "").split(",") if name.strip()}
    decisions = {}
    for row in ctx.rows:
        item = row["source_object"]
        decisions[item] = retopo_reuse.decide(
            ctx.retopo.get(item), row, retopo_reuse.raw_row(item), force=item in forced)
    ctx.retopo_decisions = decisions
    return decisions


def print_retopo_table(rows, decisions, base):
    """The `--dry-run` reuse table: action, kind, and the one reason that decided it."""
    print("\n--- retopo reuse (dry-run; probe of %s)" % short(base))
    print("  %-24s %-7s %-7s %s" % ("item", "action", "kind", "reason"))
    counts = {"REUSE": 0, "STALE": 0, "NONE": 0}
    for row in rows:
        decision = decisions[row["source_object"]]
        counts[decision["action"]] = counts.get(decision["action"], 0) + 1
        print("  %-24s %-7s %-7s %s" % (row["source_object"], decision["action"],
                                         decision.get("kind") or "-", decision["reason"]))
        for line in retopo_reuse.decision_lines(decision):
            print("      %s" % line)
    print("  REUSE=%d STALE=%d NONE=%d" % (counts["REUSE"], counts["STALE"], counts["NONE"]))



# ---------------------------------------------------------------------------------------- reuse
# THE FRAME RULE. `build_retopo_base.py` stamped each `_retopo` with the source's `matrix_world` at
# the moment the appended mesh was at identity. The `Clothes Source` collection is EXCLUDED from the
# view layer, so that `matrix_world` is a stale identity while the authored seat lives only in
# loc/rot/scale: 7 of the base's 34 raw sources carry an X offset (0.2599 Police_Pants, 0.2771 Swat
# Pants, 0.3866 Swat Helmet, 0.3949 Swat Boots, 0.4741 both gloves, 0.4798 Swat Armour), and every
# `_retopo` sits at the frame the approved bake sampled (identity, or Police_Shirt's 0.478656 where
# source and retopo agree). So the appended SOURCE adopts the RETOPO's frame. Doing it the other
# way would move the approved seat downstream and change every fit; leaving both as appended is what
# `qr_bake_textures.py` refuses with "meshes are not co-located (delta 0.4741)".
REUSE_SOURCE_FRAME_LINE = "s.matrix_world=o.matrix_world.copy()"


def reuse_frame_delta(retopo_loc, source_loc):
    """The XYZ the source must move by: retopo frame minus source frame (pure, for `--check`)."""
    return tuple(float(r) - float(s) for r, s in zip(retopo_loc, source_loc))


def reuse_extract_lines(base, item, retopo_object, source_object):
    """The exact Blender expressions `stage_reuse_blend` runs (pure, so `--check` can read them)."""
    names = [retopo_object] + ([source_object] if source_object else [])
    lines = ["import bpy", "bpy.ops.wm.read_factory_settings(use_empty=True)"]
    for name in names:
        lines.append("bpy.ops.wm.append(directory=%r, filename=%r)"
                     % (os.path.join(base, "Object"), name))
    # RENAME THE SOURCE FIRST, from its own reference. Renaming the retopo to `<Item>` while the
    # appended source still carries that name makes Blender move the SOURCE to `<Item>.001`, and a
    # second lookup by name would then rename the retopo twice - the bake would see no source.
    lines.append("o=bpy.data.objects[%r]" % retopo_object)
    if source_object:
        lines.append("s=bpy.data.objects[%r]" % source_object)
        lines.append("s.name=%r; s.data.name=%r" % (item + "_source", item + "_source"))
    lines.append("o.name=%r; o.data.name=%r" % (item, item))
    if source_object:
        # THE ORIGIN FIX. Appending brings each object's stored loc/rot/scale; the source's authored
        # X offset is not the frame the retopo (and therefore the bake) was made in. Re-seat it on
        # the retopo's matrix, clearing any parent first so the assignment is exact. The mesh data is
        # untouched, so `source_hash` stays valid.
        lines.append("bpy.context.view_layer.update()")
        lines.append("s.parent=None")
        lines.append(REUSE_SOURCE_FRAME_LINE)
    lines.append("bpy.context.preferences.filepaths.save_version=0")
    return lines


def stage_reuse_blend(run, ctx, item, retopo_object, source_object, out, tag):
    """Write a small working blend holding the approved retopo and (for a raw entry) its source.

    THE BAKE NEEDS BOTH OBJECTS IN ONE FILE. `qr_bake_textures.py` opens the retopo blend and
    refuses with `need both '<Item>' and '<Item>_source'` unless the authored mesh is beside it -
    that is how Quad Remesher's `--keep-source` writes a fresh stage-1 output. So both are appended
    from the base in ONE Blender launch (a second extraction per item would read the 580 MB base
    again for nothing), the retopo renamed `<Item>` and the source `<Item>_source`.
    """
    lines = reuse_extract_lines(ctx.base, item, retopo_object, source_object)

    lines.append("bpy.ops.wm.save_as_mainfile(filepath=%r)" % out)
    # A FRESH BUILD HAS NO `work/` YET (the ps1 makes it later), and Blender exits 0 even when the
    # expression raises, so create the folder first and judge by the file, never by the exit code.
    os.makedirs(os.path.dirname(out), exist_ok=True)
    log_path = run.log("extract-%s.log" % tag)
    text = blender(["--factory-startup", "--python-expr", "\n".join(lines)], log_path)
    if not ctx.dry and not os.path.exists(out):
        raise SystemExit("reuse: %s was not written - see %s" % (short(out), short(log_path)))
    return text


def log_decision(run, decision):
    for line in retopo_reuse.decision_lines(decision):
        run.note(line)


def gate_reuse(run, decision):
    """Gate 2's equivalent for a reused retopo: the library entry WAS the stage-1 proof."""
    run.gate("2 retopo reused: %s" % decision["item"],
             (True, "RETOPO_REUSE %s from_build=%s" % (decision.get("kind"),
                                                       decision.get("from_build"))))


def reuse_raw_group(run, ctx, root, rows, quads, padded):
    """Stages 2, 2b, verify on the base's approved raw retopo: no stage 1, no Quad Remesher.

    The retopo is extracted under the SAME stem a fresh remesh writes
    (`work/<Item>_<quads>.blend`), so `run_clothes_source_remesh.ps1 -Stages 2,2b,verify` and every
    downstream gate see exactly the layout they already read. The authored source is extracted as
    `<Item>_source.blend`, which is what the bake samples colour from.
    """
    work = os.path.join(root, "work")
    names = [row["source_object"] for row in rows]
    for row in rows:
        name = row["source_object"]
        tag = registry.slug(name)
        log_decision(run, ctx.retopo_decisions[name])
        stage_reuse_blend(run, ctx, name, name + "_retopo", base_source_name(name),
                          os.path.join(work, "%s_%d.blend" % (name, quads)), "retopo-" + tag)
        gate_reuse(run, ctx.retopo_decisions[name])
    log = run.log("source-reuse-q%d.log" % quads)
    run.note("source: %s at %d quads REUSED from the base -> %s" % (", ".join(names), quads, short(root)))
    powershell([SOURCE_REMESH, "-Garments", ",".join(names), "-Quads", str(quads), "-Root", root,
                "-Source", ctx.base, "-Stages", "2,2b,verify"], log)
    text = read(log)
    for name in names:
        for line in first_existing(work, ["2-bake-%s.log" % name]).splitlines():
            line = line.strip()
            if line.startswith(("SWITCH_AUTO|", "SWITCH_HAND|")) and line not in run.switch_lines:
                run.switch(line)
        path = os.path.join(work, "%s_%d_padded.blend" % (name, quads))
        if os.path.exists(path):
            padded[name] = path
        run.gate("3 baked channels: %s" % name, gates.gate_channels(first_existing(
            work, ["2-%s.log" % name, "2-bake-%s.log" % name, "bake-%s.log" % name])))
        run.gate("4 gain measured: %s" % name,
                 gates.gate_gain(gates.parse_gain_json(read(os.path.join(work, "%s_albedo_gain.json" % name))),
                                 text))
        run.gate("5 padding complete: %s" % name,
                 gates.gate_padding(read(os.path.join(work, "2b-pad-%s.log" % name))))
    run.record(log, root)


def reuse_padded_group(run, ctx, root, rows, quads, padded):
    """A `padded` library entry is already the bake's output: stage it and use it directly, no bake.

    THE SOURCE IS STAGED TOO, not just the retopo. `cut_transfer.py` decides openings on
    `<Item>_source` and applies them to `<Item>`; a padded blend that held only `<Item>` made the
    cut report `TRANSFER_SKIP ... no padded blend` and wrote nothing (measured on the build-296
    scratch fit). The bake's own padded blend always has both objects, so staging both preserves
    exactly the inputs the approved bake sampled - and the origin rule above re-seats the source on
    the retopo's frame, which is what lets a padded entry whose source has an authored offset work.
    """
    work = os.path.join(root, "work")
    for row in rows:
        name = row["source_object"]
        out = os.path.join(work, "%s_%d_padded.blend" % (name, quads))
        log_decision(run, ctx.retopo_decisions[name])
        stage_reuse_blend(run, ctx, name, name + "_retopo", base_source_name(name), out,
                          "padded-" + registry.slug(name))
        gate_reuse(run, ctx.retopo_decisions[name])
        if os.path.exists(out):
            padded[name] = out
        else:
            run.gate("2 retopo reused: %s" % name, (False, "no padded blend at %s" % short(out)))



# ---------------------------------------------------------------------------------------- stages
def stage_source(run, ctx):
    """NEW items only: retopo + bake + pad each source object, and return {name: padded blend}.

    THE SOURCE BLEND IS THE RUN'S OWN BASE, NOT A HARDCODED PATH. `run_clothes_source_remesh.ps1` extracts each
    garment BY NAME from `-Source`, and for a long time that flag was never passed, so it always read
    `Master_with_UMA.blend` on C: while every other stage read the base. The two drifted apart: on 2026-10-24 the
    master still carried the OLD Swat meshes (522-v gloves, 528-v shirt) while the builds carried the re-authored
    ones (953-v gloves, 1,564-v armour), and a newly added garment existed only in the build it was added to. A
    source run then extracted something other than what the fit would be given - or nothing at all. Reading the
    base makes "what this run fits" and "what this run retopos" the same file by construction.

    Delegated, not reimplemented. `run_clothes_source_remesh.ps1` is the proven chain and it must be launched
    with a LIVE GUI HOST and network - the QuadRemesher engine reports `HostApp com failed` under
    `--background` and needs an HTTPS licence check - so this shells out and is expected to run as a
    background job, never inside a tool call.

    Its per-garment output is `<root>/work/<Name>_<quads>_padded.blend`, and its own pad step FALLS BACK to
    gain 1.0 with a warning when the gain is unmeasurable, which ships a dark model - so gate 4 reads the JSON,
    not the log's reassurance.
    """
    # THE SOURCE CLEAN IS DECIDED HERE, from the loops this stage's own base already has. A row that
    # declared `source_clean` keeps it (SWITCH_HAND); every other row is measured before anything runs,
    # so `-CleanMode` carries the measured mode rather than a default.
    pending = [row for row in ctx.rows if "source_clean" not in (row.get("explicit_switches") or {})]
    measured = probe_switch_loops(run, ctx, ctx.base,
                                 [row["source_object"] for row in pending], "_source", "source")
    decide_switch(run, ctx, "source_clean",
                  lambda row: {"slot": row.get("slot"),
                               "source": measured.get(row["source_object"]) or {}})
    # The two bake-time switches are decided inside `qr_bake_textures.py`, on the unwrapped mesh. An
    # explicit value is still logged from here; a pending row logs its SWITCH_AUTO from the bake below.
    note_declared_switch(run, "strip_fins", ctx.rows)
    note_declared_switch(run, "basecolor_guard", ctx.rows)
    root = os.path.join(CLOTHES, "retopo-build%d" % run.number)
    # STAGE-1 ENGINE. `headless` (headless_garment.py class presets, QR for classes without one) is the default
    # since A13 in both this flag and run_clothes_source_remesh.ps1, so the engine is always passed explicitly.
    engine = ["-Engine", ctx.opts.remesh_engine]
    if engine:
        run.note("remesh engine: %s (no GUI host)" % ctx.opts.remesh_engine)
    groups = {}
    hand = []
    reuse_raw = []
    reuse_padded = []
    kept = []
    for row in ctx.rows:
        if row.get("mesh_from"):
            # A BORROWED-MESH ROW HAS NO SOURCE OF ITS OWN: its delivered object is a byte copy of
            # its donor's fit (step 04-fit). Sourcing it would rebuild the very mesh it retires.
            run.note("source: %s borrows %s - no source chain (mesh_from)"
                     % (row["source_object"], row["mesh_from"]))
            continue
        if row.get("source_method") == "hand-rebuild":
            hand.append(row)
            continue
        item = row["source_object"]
        decision = ctx.retopo_decisions.get(item)
        if decision is None:
            decision = retopo_reuse.decide(ctx.retopo.get(item), row, retopo_reuse.raw_row(item))
        if decision["action"] == "REUSE":
            (reuse_raw if decision["kind"] == "raw" else reuse_padded).append(row)
        elif decision["action"] == "NONE" and decision.get("fitted_present"):
            # THE FIVE MISSING ROWS. They have no approved retopo and their shipped fits used the
            # authored source directly, so the only behaviour that does not invent a mesh is to leave
            # the base's existing object alone and let the fit re-fit it. A genuinely new item has no
            # fitted object in the base and therefore still takes the remesh path.
            kept.append((row, decision))
        else:
            groups.setdefault(int(row["poly_budget"]), []).append(item)
    padded = {}
    if hand:
        padded.update(stage_source_hand(run, ctx, root, hand))
    for row, decision in kept:
        log_decision(run, decision)
        run.note("%s: keeps its shipped authored source (no approved _retopo; already fitted in the base)"
                 % row["source_object"])
    for quads, names in sorted(groups.items()):
        work = os.path.join(root, "work")
        log = run.log("source-q%d.log" % quads)
        run.note("source: %s at %d quads -> %s" % (", ".join(names), quads, short(root)))
        for name in names:
            log_decision(run, ctx.retopo_decisions[name])
        if ctx.dry:
            continue
        # A ROW CAN ASK FOR ITS SOURCE TO BE CLOSED FIRST. A ripped import (the police shirt measured 209 open
        # boundary edges) has no hem to solve, bakes black into its holes and gives the fit nothing to sample, so
        # the holes are closed into a separate `_clean.blend` that only the REMESHER reads - the bake keeps the
        # original extraction, because it transfers colour through that mesh's own UVs.
        clean = [a for a in ("-Clean", "-Weld", "0.0002")
                 if any(row.get("source_clean") for row in ctx.rows)]
        if clean:
            # The clean step fills RIP loops only and keeps the garment's openings, so it needs the KIND from
            # the registry row (`shirt` / `singlet` / `legwear` / `none`). Passed per garment because a poly
            # budget group mixes shirts and trousers.
            clean += ["-Openings", ",".join("%s=%s" % (row["source_object"], row.get("openings", "none"))
                                            for row in ctx.rows)]
            # THE MODE TRAVELS WITH THE NAME: `all` reproduces the old fill-every-hole clean for a ripped
            # import, `rips` fills only measured rips so the source's authored openings survive. Passed per
            # garment for the same reason as the kind.
            clean += ["-CleanMode", ",".join("%s=%s" % (row["source_object"], row["source_clean"])
                                             for row in ctx.rows if row.get("source_clean"))]
        reach = max([float(row.get("source_sleeve_reach") or 0.0) for row in ctx.rows] or [0.0])
        if reach > 0.0:
            # NAMED, not implied: the sweep grows a tube off whatever is at a garment's X extremes, so applying it
            # to a whole poly-budget group put sleeves on the trousers and a bar through the cap's brim.
            sleeves = ",".join(row["source_object"] for row in ctx.rows if row.get("source_sleeve_reach"))
            clean += ["-SleeveReach", "%.3f" % reach, "-SleeveGarments", sleeves]
        # A PAIR THAT FUSES IS REMESHED AS TWO HALVES. Opt-in per row (`remesh_split="x"`), because the other
        # four gloves already come back one island per hand and splitting them would change their retopo for no
        # defect. Only rows in THIS poly-budget group are named, and a row that does not opt in passes no flag,
        # so its remesh command line is byte-identical to before.
        split = [row["source_object"] for row in ctx.rows
                 if row.get("remesh_split") and row["source_object"] in names]
        if split:
            clean += ["-SplitPairs", ",".join(split)]
        # THE TWO TEXTURE FIXES ARE OPT-IN PER ROW (`strip_fins`, `basecolor_guard`), measured in
        # artifacts/fins-basecolor: on by default, the fin collapse ate a Fur_Rimmed rim and the basecolor refill
        # smeared a pale patch on the cowboy boots. A row that does not opt in passes no flag.
        for key, flag in (("strip_fins", "-StripFins"), ("basecolor_guard", "-BasecolorGuard")):
            # ONLY an explicit True is passed. A pending row must reach the bake with the flag unset so
            # `qr_bake_textures.py` can decide it on the unwrapped mesh (strip) or on its own measured
            # cage-hit share (guard), and log SWITCH_AUTO. Passing a resolved auto here would turn the
            # measurement into an assertion and would also force a hypothetical explicit False on.
            chosen = [row["source_object"] for row in ctx.rows
                      if (row.get("explicit_switches") or {}).get(key) is True
                      and row["source_object"] in names]
            if chosen:
                clean += [flag, ",".join(chosen)]
        powershell([SOURCE_REMESH, "-Garments", ",".join(names), "-Quads", str(quads), "-Root", root,
                    "-Source", ctx.base, "-Stages", "extract,1,2,2b,verify"] + clean + engine, log)
        text = read(log)
        # THE BAKE DECIDES `strip_fins` / `basecolor_guard` on the unwrapped mesh and logs one SWITCH
        # line per row into `2-bake-<item>.log`. Lift those into this build's run notes: they are the
        # decisions the stage actually made, not the dry-run prediction.
        for name in names:
            for line in first_existing(work, ["2-bake-%s.log" % name]).splitlines():
                line = line.strip()
                if line.startswith(("SWITCH_AUTO|", "SWITCH_HAND|")) and line not in run.switch_lines:
                    run.switch(line)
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
        # Gate 2 and 3 read a per-garment stage log. The helper names them `<stage>-<garment>.log` (`1-retopo-`,
        # `2-bake-`), and the older `1-`/`2-`/`remesh-`/`bake-` spellings are kept for runs that predate that.
        for name in names:
            run.gate("2 retopo ok: %s" % name, gates.gate_retopo(first_existing(
                work, ["1-%s.log" % name, "1-retopo-%s.log" % name, "remesh-%s.log" % name])))
            run.gate("3 baked channels: %s" % name, gates.gate_channels(first_existing(
                work, ["2-%s.log" % name, "2-bake-%s.log" % name, "bake-%s.log" % name])))
    # `log` only exists once the Quad Remesher loop ran. A run whose every row took the hand-rebuild route has
    # no such log, and `run.record(log, ...)` raised UnboundLocalError before this guard.
    if groups and not ctx.dry:
        run.record(log, root)

    # THE REUSE GROUPS. A raw entry runs stages 2/2b/verify from the APPROVED mesh (stage 1 is skipped
    # entirely); a padded entry is already the bake's output and is staged as the padded blend.
    for quads, rows_in_group in sorted(_by_budget(reuse_raw).items()):
        for row in rows_in_group:
            log_decision(run, ctx.retopo_decisions[row["source_object"]])
        if ctx.dry:
            continue
        reuse_raw_group(run, ctx, root, rows_in_group, quads, padded)
    for quads, rows_in_group in sorted(_by_budget(reuse_padded).items()):
        for row in rows_in_group:
            log_decision(run, ctx.retopo_decisions[row["source_object"]])
        if ctx.dry:
            continue
        reuse_padded_group(run, ctx, root, rows_in_group, quads, padded)

    kept_names = {row["source_object"] for row, _ in kept}
    if ctx.dry:
        # A DRY RUN WRITES NOTHING, so the blends `cut` will read cannot exist yet - but the PLAN still has to
        # resolve, or `--dry-run` refuses the very command it exists to describe ("step 'cut' needs padded
        # sources"). Record where each padded blend is going to land so the later steps can be planned.
        for row in ctx.rows:
            name = row["source_object"]
            if name in kept_names:
                continue
            padded[name] = os.path.join(root, "work", "%s_%d_padded.blend" % (name, int(row["poly_budget"])))
    missing = [r["source_object"] for r in ctx.rows
               if r["source_object"] not in padded and r["source_object"] not in kept_names]
    if missing and not ctx.dry:
        raise SystemExit("source produced no padded blend for: %s - see %s"
                         % (", ".join(missing), short(run.step_dir)))
    ctx.padded = padded
    return padded


def _by_budget(rows):
    """Group rows by resolved poly budget, the unit `run_clothes_source_remesh.ps1` works in."""
    grouped = {}
    for row in rows:
        grouped.setdefault(int(row["poly_budget"]), []).append(row)
    return grouped


def stage_source_skip_retopo(run, ctx):
    """`--skip-retopo`: the approved source, never "the newest retopo-build folder".

    Two approved places, in this order:
      1. the base's `<Item>_retopo` (raw -> stages 2/2b on it; padded -> use it as the padded blend),
      2. the manifest's `padded_path`, after proving its build is not a QuadriFlow/QuadWild experiment.

    A `NONE` item that already has a shipped fit in the base is left alone; that is the only way the
    five MISSING rows can take part without inventing a remesh.
    """
    root = os.path.join(CLOTHES, "retopo-build%d" % run.number)
    run.note("--skip-retopo: base _retopo first, manifest padded_path next; no newest-folder search")
    manifest = retopo_reuse.load_manifest()
    raw_rows, padded_rows = [], []
    for row in ctx.rows:
        item = row["source_object"]
        decision = ctx.retopo_decisions.get(item)
        if decision is None:
            continue
        if decision["action"] == "REUSE" and decision["kind"] == "raw":
            raw_rows.append(row)
        elif decision["action"] == "REUSE" and decision["kind"] == "padded":
            padded_rows.append(row)
    padded = {}
    for quads, rows_in_group in sorted(_by_budget(raw_rows).items()):
        for row in rows_in_group:
            log_decision(run, ctx.retopo_decisions[row["source_object"]])
        if not ctx.dry:
            reuse_raw_group(run, ctx, root, rows_in_group, quads, padded)
    for quads, rows_in_group in sorted(_by_budget(padded_rows).items()):
        for row in rows_in_group:
            log_decision(run, ctx.retopo_decisions[row["source_object"]])
        if not ctx.dry:
            reuse_padded_group(run, ctx, root, rows_in_group, quads, padded)
    if ctx.dry:
        # A dry run writes no blend, but it must not then fall through to the manifest for an item the
        # base's own library would have supplied. Record the planned path so the two sources stay distinct.
        for row in raw_rows + padded_rows:
            padded.setdefault(row["source_object"],
                              os.path.join(root, "work", "%s_%d_padded.blend"
                                           % (row["source_object"], int(row["poly_budget"]))))
    for row in ctx.rows:
        item = row["source_object"]
        if item in padded:
            continue
        path, why = retopo_reuse.manifest_padded(item, manifest)
        if path:
            padded[item] = path
            run.note("RETOPO_MANIFEST|%s|%s" % (item, path))
            run.note("--skip-retopo: %s from %s (%s)" % (item, short(path), why))
            continue
        decision = ctx.retopo_decisions.get(item) or {}
        if decision.get("fitted_present"):
            log_decision(run, decision)
            run.note("--skip-retopo: %s has no _retopo or padded_path; keeps its shipped source" % item)
            continue
        if ctx.dry:
            padded[item] = os.path.join(root, "work", "%s_%d_padded.blend" % (item, int(row["poly_budget"])))
            continue
        raise SystemExit("--skip-retopo found no approved padded blend for: %s (%s). It looked at the "
                         "base's _retopo library and the manifest's padded_path; it will not pick a "
                         "retopo-build folder by age." % (item, why))
    ctx.padded = padded
    if not ctx.dry:
        run.record(root)
    return padded


def stage_source_hand(run, ctx, root, rows):
    r"""The items whose source is REBUILT FROM THE BODY rather than remeshed from an FBX.

    A rebuilt glove is generated from that body's own hand surface, so it is PER RACE (`clothes-fit/gloves/
    README.md`: "the rebuilt glove is PER BODY"). The fit builds both races from ONE source, so a run that asks
    for both cannot be honoured here - it is refused rather than silently giving the female the male's hand.

    The retopo itself lives in `retopo_glove.py` and reports `quad_pct`, `ngons`, `coverage` and the surface
    `delta`; gate 2 reads those numbers, because the whole point of the step is that the mesh lost its
    triangulation and kept its surface.
    """
    work = os.path.join(root, "work")
    out = {}
    if len(ctx.bodies) > 1:
        raise SystemExit(
            "hand-rebuild sources are PER RACE and this run asks for %s.\n"
            "The fit builds both races from one padded object, so run them separately:\n"
            "    --race male   ... then merge - see clothes-fit/gloves/README.md 'the pre-fitted path'"
            % " + ".join(ctx.bodies))
    suffix = SUFFIX[ctx.bodies[0]]
    for row in rows:
        name = row["source_object"]
        quads = int(row["poly_budget"])
        path = os.path.join(work, "%s_%d_padded.blend" % (name, quads))
        rebuilt = os.path.join(work, "%s_%s_rebuilt.blend" % (name, ctx.bodies[0]))
        log = run.log("source-%s.log" % registry.slug(name))
        run.note("source: %s rebuilt from the %s body + retopo -> %s" % (name, ctx.bodies[0], short(path)))
        if ctx.dry:
            continue
        # STEP ONE IS THE GENERATOR, not this pipeline. `glove_fit_dev.py --method rebuild` inflates the body's
        # own hand skin along the bone radius by 4 mm and adds the cuff band; that is a measured algorithm
        # (radial, not normal offset: normal offset left 3 mm gaps in folds) and re-implementing it here would
        # fork a number that the coverage results belong to. This stage owns the retopo and the UV, which is
        # exactly what the rebuild lacks.
        text = blender([ctx.base, "--python", REBUILD_GLOVE, "--",
                        "--out", rebuilt, "--method", "rebuild", "--offset", "radial",
                        "--shell-clearance", "0.004", "--cuff-length", "0.045",
                        "--shell-smooth", "0"], log)
        text += blender([rebuilt, "--python", GLOVE_RETOPO, "--",
                         "--object", name, "--suffix", suffix, "--out", path,
                         "--uv-blend", ctx.base], log)
        if os.path.exists(path):
            out[name] = path
            # The retexture kit is written from the PADDED SOURCE, so the layout that ships is the layout that
            # gets painted. A separate manual export is how a painted map ends up on a layout the build no
            # longer has.
            kit = os.path.join(root, "texture-kit", registry.slug(name))
            text += blender([path, "--python", GLOVE_KIT, "--",
                             "--object", name, "--outdir", kit, "--size", "2048"], log)
            run.note("retexture kit: %s" % short(kit))
        run.gate("2 retopo ok: %s" % name, gates.gate_glove_retopo(text))
    if not ctx.dry:                      # a dry run creates no step folder, so there is nowhere to record into
        run.record(log, root)
    return out


def first_existing(directory, names):
    for name in names:
        path = os.path.join(directory, name)
        if os.path.exists(path):
            return read(path)
    return ""


def read(path):
    """Read a log file whatever PowerShell wrote it with.

    THE BUG THIS FIXES. `run_clothes_source_remesh.ps1` writes its stage logs through PowerShell, which defaults to
    UTF-16LE with a BOM (`FF FE`). Read as UTF-8 those bytes become a run of replacement characters, so a log
    containing `[pad] DONE_PAD`, `padding 4 images` and `VERIFY ... p05=0.035` reached the gates as unreadable text
    and three gates failed on a garment whose every stage had succeeded - gates 2, 3 and 5 all reported "never
    happened" for work that was on disk. A failing gate whose cause is the decoder is worse than no gate: it sends
    the next person to the remesher, which was never the problem.
    """
    try:
        with open(path, "rb") as handle:
            raw = handle.read()
    except OSError:
        return ""
    if raw[:2] in (b"\xff\xfe", b"\xfe\xff"):
        try:
            return raw.decode("utf-16")
        except UnicodeDecodeError:
            pass
    if raw[:3] == b"\xef\xbb\xbf":
        raw = raw[3:]
    elif raw[:2] == b"\xff\xfe":
        raw = raw[2:]
    try:
        return raw.decode("utf-8")
    except UnicodeDecodeError:
        return raw.decode("utf-8", errors="replace")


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
    use_stage("assemble")
    text = blender([ctx.base, "--python", ASSEMBLE, "--", "--replace", replace, "--out", out], log)
    run.gate("6 assemble appended all", gates.gate_assemble(text, list(ctx.padded)))
    run.record(log, out)
    return out


def resolve_path(path):
    """Resolve a USER-SUPPLIED path against the REPO ROOT, never the launch directory.

    MEASURED (build 381). `--base clothes-fit\\build363\\steps\\03-assemble\\assembled.blend` was
    handed to Windows as-is, so a process launched from `C:\\` looked for
    `C:\\clothes-fit\\...` and the bind failed. A path typed for this project means
    "relative to the repo", the same grammar `python scripts\\complete-asset\\pipeline.py`
    already uses, so that is where it is resolved. Absolute paths are left untouched.
    """
    if not path:
        return path
    path = os.path.expanduser(path)
    if not os.path.isabs(path):
        path = os.path.join(REPO, path)
    return os.path.abspath(path)


def resolve_base(opts):
    """The blend a full run assembles from.

    `clothes-fit/clothes-base.blend` is the RECORD's fitted snapshot (it carries `<Item>_M` /
    `<Item>_F` objects for every shipped row). That is the right base for the EQUIP step: the
    shipped equip fits were produced from this lineage, and re-fitting the master's sources moved
    Camo/Swat/White_Shirt cells by up to 700 mm (build 338). It is the wrong input for a shipped
    METHOD fit, which is why every drape/posed cell reads its own recorded `stage.json` blend
    instead of this build's assembled file (see `method_inputs`). The explicit path is kept, with
    a note; `--from` remains the only supported way to start from a previous build's output.

    A relative `--base` is REPO-relative (`resolve_path`), so the same command cannot resolve to
    `C:\\...` from one launch directory and to the repo from another.
    """
    base = resolve_path(opts.base) if opts.base else MASTER
    if opts.base_build:
        return base
    snapshot = os.path.join(CLOTHES, "clothes-base.blend")
    if os.path.normcase(os.path.abspath(base)) == os.path.normcase(os.path.abspath(snapshot)):
        print("  NOTE    --base is the fitted RECORD snapshot: equip rows reproduce the shipped "
              "lineage; method cells read their own recorded shipped input", flush=True)
    return base


def weld_input(item):
    """The AUTHORED blend the detail-weld recipe for `item` was proved on.

    Resolved from the item name alone, so a `--only fit` resume, a `--from N` run and a full run
    read the same authored object. Returning "" means no authored input is recorded, which
    `stage_weld` refuses instead of silently welding whatever the run's base happens to hold.
    """
    path = (getattr(registry, "WELD_INPUTS", {}) or {}).get(item) or WELD_INPUTS.get(item, "")
    return os.path.abspath(path) if path else ""



def atlas_source(cell):
    """(blend, object, provenance) carrying the four packed maps this cell must bind.

    A `detail_bind` cell reads the same authored blend the weld was proved on. A committed
    selection reads its own committed source object (the one staged for this body), so the maps
    and the delivered UVs come from one blend rather than from whatever `--base` happens to be.
    A row with an explicit `atlas_source` names its own blend/object instead (the pre-retopo object
    that carries the map set the delivered UVs index).
    """
    row = cell.get("row") or {}
    item = cell["item"]
    spec = row.get("atlas_source")
    if spec:
        blend = spec.get("authored_blend") or spec["blend"]
        if not os.path.isabs(blend):
            blend = os.path.normpath(os.path.join(REPO, blend))
        return blend, spec.get("retopo_object") or spec["object"], "atlas_source"
    if row.get("detail_bind"):
        return weld_input(item), item, "weld_input"
    blend = cell.get("input_blend") or selected_blend(item, cell["tag"])
    return blend, cell["object"], "committed_selection"


def detail_atlas_cells(rows, bodies):
    """The cells a `atlas_from_authored` row contributes, or [] for every other row.

    PURE AND INERT: a row without the key contributes nothing, and `stage_detail_atlas` returns
    before it touches a run, a blend or a texture directory when this list is empty.
    """
    cells = []
    for row in rows:
        if not row.get("atlas_from_authored"):
            continue
        for body in bodies:
            tag = TAG_OF[body]
            cell = {"row": row, "item": row["source_object"], "body": body, "tag": tag,
                    "object": row["source_object"] + SUFFIX[body], "method": "atlas"}
            cell["source_blend"], cell["source_object"], cell["source_provenance"] = atlas_source(cell)
            spec = row.get("atlas_source") or {}
            if spec.get("mode") == "bake":
                cell["source_bake"] = {
                    "authored_blend": cell["source_blend"],
                    "authored_object": spec["authored_object"],
                    "source_object": spec["retopo_object"],
                }
            elif spec:
                cell["source_maps"] = dict(spec["maps"])
            cells.append(cell)
    return cells


def neutral_fill_normal(pixels, keep):
    """Set every texel outside `keep` to the normalpad 6.1 neutral (128,128,255).

    `pixels` is an HxWx3 numpy array (the Blender path) or a list of RGB rows (the pure test path),
    and `keep` is the matching boolean mask. Returns the number of texels whose value changed.
    Covered texels are never written.
    """
    try:
        import numpy as np
    except ImportError:
        np = None
    if np is not None and isinstance(pixels, np.ndarray):
        mask = ~keep
        neutral = np.array((128, 128, 255), dtype=pixels.dtype)
        changed = int((pixels[mask] != neutral).any(axis=1).sum())
        pixels[mask] = neutral
        return changed
    changed = 0
    for y in range(len(pixels)):
        for x in range(len(pixels[y])):
            if keep[y][x]:
                continue
            if tuple(pixels[y][x][:3]) != (128, 128, 255):
                changed += 1
            pixels[y][x] = (128, 128, 255)
    return changed


def atlas_cell_specs(cells):
    """The explicit `atlas_source` cells, as the JSON the Blender stage reads from `--cell-spec`.

    PURE: a cell without `source_maps` contributes nothing.
    """
    return [{"object": cell["object"], "tag": cell["tag"],
             "source_blend": cell["source_blend"], "source_object": cell["source_object"],
             "maps": dict(cell["source_maps"])}
            for cell in cells if cell.get("source_maps")]


def detail_atlas_args(cells, spec_path=None):
    """The per-cell arguments for `bind_authored_atlas.py`.

    A cell with `source_maps` (an explicit `atlas_source`) travels through the one spec file; every
    other cell uses the original 4-field `--cell`, byte-identically. `spec_path` is required only
    when there is an explicit cell, so the no-key path stays exactly as it was.
    """
    args = []
    specs = atlas_cell_specs(cells)
    if specs:
        if not spec_path:
            raise ValueError("detail_atlas_args needs spec_path for explicit atlas cells")
        args += ["--cell-spec", spec_path]
    for cell in cells:
        if cell.get("source_maps"):
            continue
        args += ["--cell", "%s|%s|%s|%s" % (cell["object"], cell["tag"],
                                           cell["source_blend"], cell["source_object"])]
    return args


def stage_detail_atlas(run, ctx, cells):
    """Rebind the authored-keyed atlas on the delivered cells, in one Blender launch.

    Called after the detail binds and the committed selections have produced the final objects,
    and before the body-shell/shoe passes. `cells` is empty for every row without the key, in
    which case this returns without a launch, a read or a write.
    """
    if not cells:
        return []
    textures = run.log("textures")
    report_path = run.log("fit-detail-atlas.json")
    log = run.log("detail-atlas.log")
    bake_cells = [c for c in cells if c.get("source_bake")]
    bind_cells = [c for c in cells if not c.get("source_bake")]
    rows, texts = [], []
    if bake_cells:
        spec_path = run.log("fit-hat-bake-cells.json")
        spec = {"cells": [dict({"object": c["object"], "tag": c["tag"]}, **c["source_bake"])
                          for c in bake_cells]}
        with open(spec_path, "w", encoding="utf-8") as fh:
            json.dump(spec, fh, indent=1, sort_keys=True)
        args = [ctx.fitted, "--python", BAKE_ATLAS, "--", "--out", ctx.fitted,
                "--textures", textures, "--report", report_path, "--cell-spec", spec_path]
        use_stage("stage")
        texts.append(blender(args, log))
        try:
            with open(report_path, encoding="utf-8") as handle:
                rows += (json.load(handle).get("cells") or [])
        except (OSError, ValueError):
            pass
    if bind_cells:
        bind_report = report_path
        if bake_cells:
            bind_report = run.log("fit-detail-atlas-bind.json")
        args = [ctx.fitted, "--python", BIND_ATLAS, "--", "--out", ctx.fitted,
                "--textures", textures, "--report", bind_report]
        spec_path = None
        specs = atlas_cell_specs(bind_cells)
        if specs:
            spec_path = run.log("fit-detail-atlas-source.json")
            with open(spec_path, "w", encoding="utf-8") as fh:
                json.dump({"cells": specs}, fh, indent=1, sort_keys=True)
        args += detail_atlas_args(bind_cells, spec_path)
        use_stage("stage")
        texts.append(blender(args, log))
        try:
            with open(bind_report, encoding="utf-8") as handle:
                rows += (json.load(handle).get("cells") or [])
        except (OSError, ValueError):
            pass
    ok = (os.path.isfile(ctx.fitted) and len(rows) == len(cells)
          and all(row.get("mesh_sha_unchanged") for row in rows)
          and all(row.get("material_slots") == 1 for row in rows)
          and all(row.get("images_2048") for row in rows))
    run.gate("15 authored atlas bound on %d cell(s)" % len(cells),
             (bool(ok), "%d/%d bound, one 2048 set each; normal neutral outside coverage+16"
              % (len(rows), len(cells)) if ok else "no report or a cell failed - see %s"
              % short(log)))
    for text in texts:
        for line in text.splitlines():
            if line.startswith(("ATLAS|", "BAKE|")):
                run.line(line.rstrip())
    run.record(log, report_path, textures)
    return rows


def shoe_input(item):
    """The AUTHORED blend a `shoe_rigid` recipe reads; never the run's `ctx.base`."""
    path = (getattr(registry, "SHOE_INPUTS", {}) or {}).get(item) or SHOE_INPUTS.get(item, "")
    return os.path.abspath(path) if path else ""



def fit_groups(rows):
    """One fit run per distinct `fit_args`, in registry order.

    THE FLAGS ARE GLOBAL. `EquipClothesOnUmaBody.py` reads one set of `--conform-iterations`, `--hem-restore`,
    `--face-clearance`, ... per process, so two rows with different sets cannot share one invocation: the
    second set would replace the first for the whole blend. Rows are grouped by the exact string and the
    groups are CHAINED - run 2 opens run 1's output. Chaining keeps the earlier garments because the fit
    clears only the names it is asked to fit (`clear_generated(only=...)`); a previous attempt lost them
    only because every chained run re-opened the same assembled source.
    """
    order, members = [], {}
    for row in rows:
        key = " ".join(str(row.get("fit_args") or "").split())
        if key not in members:
            members[key] = []
            order.append(key)
        members[key].append(row)
    groups = []
    for key in order:
        group_rows = members[key]
        groups.append({
            "fit_args": key,
            "rows": group_rows,
            "names": [row["source_object"] for row in group_rows],
            "sleeve_items": [row["source_object"] for row in group_rows
                             if row.get("sleeve_fit") in ("landmarks", "rigid", "arm", "jacket")],
        })
    return groups


def fit_command(source, spec, out, report, bodies, extra):
    """The exact Equip invocation for one group. `extra` is the run's `--extra-args` plus the row's flags."""
    return ([source, "--python", FIT, "--", "--spec", spec, "--output", out, "--report", report,
             "--bodies", ",".join(bodies)] + [a for a in extra if a])


def normalize_chained_input(path, log_path):
    """Un-hide the deliverable view and refresh transforms before a chained fit reads the file.

    MEASURED (build 268). A saved fit hides `Clothes Source`, and Blender leaves the hidden sources'
    `matrix_world` STALE at identity while `location` still holds the authored offset - verified on the
    saved build: `loc (0.4668,0,0) / mw (0,0,0)`, and after un-hiding + `view_layer.update()` `mw` becomes
    `(0.4668,0,0)`. The next chained run's `bake_object_transform` therefore baked nothing, and Denim's
    refit differed from running it alone (SHA 94ea84a7... vs d1f9764e...). The same hidden state made the
    pose check read 0.0000 m on an otherwise correctly weighted jacket. This step restores the state the
    assembled source had, without touching a single vertex.

    THE VIEW-LAYER `exclude` FLAG IS PART OF THAT STATE, and un-hiding the datablocks is not enough. A
    collection excluded on the view layer is not in the depsgraph at all, so its objects keep the stale
    identity `matrix_world` even after `hide_viewport`/`hide_set(False)`; `layer_collection.exclude` has
    to be cleared too. MEASURED on `clothes-base.blend`: `Camo_Pants_M/F` world extents were x -95.0..
    +7.9 m / -99.0..+6.8 m as saved, while `Camo_boots_M/F` sat at 44.182 m / 4.839 m from the nearest
    foot; after un-excluding and updating, the boots measure 0.054 / 0.041 m (male) and 0.044 / 0.076 m
    (female) from `LeftFoot`/`RightFoot`. Boots fitted straight from that base got zero trouser points in
    `widen_boot_shaft` ("shaft widened on 0 of 274 vertices") and every `follows its rig` read 0.0000 m.
    """
    expr = ("import bpy\n"
            "def clear_exclude(layer):\n"
            "    layer.exclude = False\n"
            "    for child in layer.children:\n"
            "        clear_exclude(child)\n"
            "clear_exclude(bpy.context.view_layer.layer_collection)\n"
            "for c in bpy.data.collections:\n"
            "    c.hide_viewport = False\n"
            "for o in bpy.data.objects:\n"
            "    o.hide_viewport = False\n"
            "    try:\n"
            "        o.hide_set(False)\n"
            "    except Exception:\n"
            "        pass\n"
            "bpy.context.view_layer.update()\n"
            "bpy.context.preferences.filepaths.save_version = 0\n"
            "bpy.ops.wm.save_as_mainfile(filepath=%r)\n" % path)
    return blender(["--background", path, "--python-expr", expr], log_path)


def fit_input_is_base(source, base):
    """Is the fit's input the BASE blend itself, rather than an assembled/cut file from this run?

    A fit started from the base (`--only fit` with no assembled blend) inherits the deliverable view's
    stale transforms, so it must be normalised. A fit from this run's `assembled.blend` must not be
    touched: that path already works and its command has to stay byte-for-byte identical.
    """
    if not source or not base:
        return False
    return (os.path.normcase(os.path.abspath(source))
            == os.path.normcase(os.path.abspath(base)))


def prepare_fit_input(run, ctx, source):
    """Copy a base-input fit's blend and normalise THE COPY, so the base is never saved.

    The copy lands in the fit step as `fit-input.blend`; the returned path is what the fit and the
    `size_from` probe read. An assembled input is returned unchanged and no file is written.
    """
    if not fit_input_is_base(source, ctx.base):
        return source
    path = run.log("fit-input.blend")
    shutil.copyfile(ctx.base, path)
    normalize_chained_input(path, run.log("fit-input.log"))
    run.note("fit: input is the base -> normalised copy %s (un-hidden, un-excluded, transforms refreshed)"
             % short(path))
    return path


_METHOD_INPUT_CACHE = {}


def recorded_cell_input(build, item, tag):
    """The blend a normal pipeline build's METHOD CELL recorded as its input, or "".

    A build that ran method cells as an ordinary pipeline run has no hand-staged `stage.json`, but it
    does write `steps/04-fit/method/<Object>.json`, whose `blend_input` is the blend the recipe actually
    read. That is the same evidence as `stage.json`, per cell - and it is what makes a build whose
    `good_build` IS such a run (605 for the sleeve-zip jackets) reproducible. Detail-bind rows are
    excluded by the caller: their cell reads the weld shell this run must build itself.
    """
    if build is None:
        return ""
    report = os.path.join(CLOTHES, "build%d" % int(build), "steps", "04-fit", "method",
                          "%s_%s.json" % (item, tag))
    try:
        with open(report, encoding="utf-8") as handle:
            data = json.load(handle)
    except (OSError, ValueError):
        return ""
    path = data.get("blend_input") or ""
    return path if path and os.path.isfile(path) else ""


def method_inputs():
    """(item, tag) -> the blend the SHIPPED method fit actually read, from the committed record.

    THE METHOD IS CHAOTIC AT THE 1e-7 LEVEL. The same recipe on build302 and on today's
    master-assembled blend gave the same source and body meshes but a body measurement that
    differed by 8e-7 m, and the cloth sim amplified it to 158-182 mm. Running the recipe again on
    today's scene therefore cannot reproduce the shipped fit; running it on the blend its
    `stage.json` records can, and the stager moves that exact geometry onto this build's own
    equip object (max displacement 0, local SHA1 equal). The lookup is data-driven: the record's
    `body_builds` names the adopted build, and that build's `stage.json` names its input blend.
    A build that ran method cells as an ordinary pipeline run (no hand-staged `stage.json`) records
    the same input in `items.FIT_METHOD_INPUTS`; that registry entry is read second, by item/body,
    never by a build number. The lookup is data-driven either way.
    """
    if _METHOD_INPUT_CACHE:
        return _METHOD_INPUT_CACHE
    records = {}
    try:
        with open(os.path.join(HERE, "garment_records.json"), encoding="utf-8") as handle:
            data = json.load(handle)
        records = {row["item"]: row for row in data.get("items", [])}
    except (OSError, ValueError):
        records = {}
    for item, row in records.items():
        for tag in ("M", "F"):
            build = (row.get("body_builds") or {}).get(tag) or row.get("good_build")
            path = ""
            if build is not None:
                stage = os.path.join(CLOTHES, "build%d" % int(build), "steps", "04-fit", "stage.json")
                try:
                    with open(stage, encoding="utf-8") as handle:
                        data = json.load(handle)
                except (OSError, ValueError):
                    data = {}
                # A drape saved its assembled input as `fit_input`; a posed fit was staged from the
                # build's own fitted template. Both are the blend the recipe read.
                path = data.get("fit_input") or data.get("template") or ""
            if not (path and os.path.isfile(path)):
                # A NORMAL PIPELINE BUILD HAS NO stage.json, but its per-cell method report records the
                # blend the recipe actually read (`blend_input`). Read that before the registry table:
                # it is per cell, and it is how a `good_build` that is itself such a run stays
                # reproducible. A detail-bind row is skipped - its cell reads this run's weld shell.
                if not (registry.ITEMS.get(item) or {}).get("detail_bind"):
                    path = recorded_cell_input(build, item, tag)
            if not (path and os.path.isfile(path)):
                # A METHOD CELL REBUILT IN A NORMAL PIPELINE BUILD HAS NO stage.json. Such a build is
                # not a hand-staged adoption, so the blend its recipe read is recorded in the registry
                # (`items.FIT_METHOD_INPUTS`), keyed by item/body - never by a build number. A drape is
                # chaotic in its input, so falling back to today's assembled blend would silently
                # produce a different fit.
                path = (getattr(registry, "FIT_METHOD_INPUTS", {}) or {}).get((item, tag), "")
            if path and os.path.isfile(path):
                _METHOD_INPUT_CACHE[(item, tag)] = path
    return _METHOD_INPUT_CACHE


def method_cells(rows, bodies):
    """Every non-equip (item, body) cell this run must reproduce, in registry/body order."""
    inputs = method_inputs()
    cells = []
    for row in rows:
        methods = row.get("fit_method") or {}
        for body in bodies:
            tag = TAG_OF[body]
            cell = methods.get(tag)
            if not cell:
                continue
            method, args = cell
            cells.append({"row": row, "item": row["source_object"], "body": body, "tag": tag,
                          "object": row["source_object"] + SUFFIX[body],
                          "method": method, "args": " ".join(str(args or "").split()),
                          # THE ROW'S OPT-IN POST-PASS ARGV, passed through verbatim. Absent/empty is
                          # every other row, and `method_command` then appends nothing at all.
                          "sleeve_zip": " ".join(str((row.get("sleeve_zip") or {}).get(tag, "")).split()),
                          "detail_bind": bool(row.get("detail_bind")),
                          "template_source": (row.get("template_source") or {}).get(tag),
                          "input_blend": inputs.get((row["source_object"], tag), ""),
                          "input_recorded": bool(inputs.get((row["source_object"], tag)))})
    return cells


def method_command(cell, assembled, out_blend, report):
    """The exact method invocation for one cell, on the blend the SHIPPED fit consumed."""
    script = METHOD_SCRIPT[cell["method"]]
    flags = [a for a in cell["args"].split() if a]
    source = cell.get("input_blend") or assembled
    command = [source, "--python", script, "--", "--item", cell["item"],
               "--race", cell["body"].lower()] + flags
    if cell["method"] == "drape":
        # The recorded sleeve-zip argv is part of the recipe, not a run flag: it rides on the drape
        # invocation as ONE token so argparse sees the row's exact string. Rows without the key add
        # nothing, so their command is byte-identical to before.
        if cell.get("sleeve_zip"):
            command += ["--sleeve-zip-args", cell["sleeve_zip"]]
        command += ["--out-blend", out_blend, "--report", report]
    elif cell["method"] == "template":
        # The pinned geometry source is data on the row, not a script constant.
        source = cell.get("template_source") or ()
        if len(source) != 2:
            raise SystemExit("%s %s: template cell has no template_source" % (cell["item"], cell["tag"]))
        command += ["--template-item", str(source[0]), "--template-build", str(source[1])]
        command += ["--out", out_blend, "--report", report]
    else:
        command += ["--out", out_blend, "--report", report]
    return command


def run_method_cell(run, ctx, cell, method_dir):
    """One fit_cloth_drape / fit_posed_garment process. Separate temp dir, own log."""
    stem = cell["object"]
    out_blend = os.path.join(method_dir, stem + ".blend")
    report = os.path.join(method_dir, stem + ".json")
    log = run.log("method-%s.log" % stem)
    print("    method %-9s %-28s <- %s" % (cell["method"], cell["object"],
                                            short(cell.get("input_blend") or ctx.assembled or ctx.base)),
          flush=True)
    text = blender(method_command(cell, ctx.assembled or ctx.base, out_blend, report), log)
    ok = os.path.isfile(out_blend) and os.path.getsize(out_blend) > 0
    cell = dict(cell)
    cell.update({"out_blend": out_blend, "report": report, "log": log, "ok": ok,
                 "saved": ("SAVED" in text), "command": method_command(
                     cell, ctx.assembled or ctx.base, out_blend, report)})
    return cell


def update_spec_methods(spec_path, cells, summary):
    """Record the method, args and staged result per object in the fit spec."""
    try:
        with open(spec_path, encoding="utf-8") as handle:
            rows = json.load(handle)
    except (OSError, ValueError):
        return
    results = {row["object"]: row for row in (summary or {}).get("cells", [])}
    by_item = {}
    for cell in cells:
        by_item.setdefault(cell["item"], {})[cell["tag"]] = cell
    for row in rows:
        methods = row.get("fit_method") or {}
        if not methods:
            continue
        item_methods = {}
        for tag, cell in methods.items():
            # `spec.json` is written twice in one run: the first pass stores the registry's tuple
            # form, and a later pass (body-shell, after the method rows) reads the already-rewritten
            # dict form. Accept both rather than making the second pass depend on write order.
            if isinstance(cell, dict):
                item_methods[tag] = {"method": cell.get("method"), "args": cell.get("args")}
            else:
                item_methods[tag] = {"method": cell[0], "args": cell[1]}
        row["fit_method"] = item_methods
        result = {}
        for tag, cell in by_item.get(row.get("source_object"), {}).items():
            staged = results.get(cell["object"]) or {}
            result[tag] = {"method": cell["method"], "args": cell["args"],
                           "sleeve_zip": cell.get("sleeve_zip") or "",
                           "source": cell.get("out_blend"), "report": cell.get("report"),
                           "input": cell.get("input_blend"),
                           "input_recorded": bool(cell.get("input_recorded")),
                           "staged_co_sha1": staged.get("staged_co_sha1"),
                           "max_displacement_m": staged.get("max_displacement_m"),
                           "weights": staged.get("weight_after")}
        row["fit_method_result"] = result
    with open(spec_path, "w", encoding="utf-8") as handle:
        json.dump(rows, handle, indent=2)


CHECK_LINE = re.compile(r"^\s+(Male|Female)\s+(.+?):\s+(.+?)\s+(OK|FAIL)\b")


def rewrite_method_report(report_path, cells, verify_lines, build):
    """Splice the re-verified method checks into report.txt and recompute its totals honestly.

    The equip report is kept for every body the method did NOT replace. A replaced body's old lines are
    removed (they describe the equip object, not the shipped one) and the fit's own verify() output for the
    staged object is appended. Totals and the verdict are recomputed from what is actually in the file.
    """
    try:
        text = read(report_path)
    except OSError:
        return
    names = {cell["object"] for cell in cells}
    kept = []
    for line in text.splitlines():
        if any(" %s: " % name in line for name in names):
            continue
        if re.match(r"^\s+\d+\s*/\s*\d+\s+checks passed", line):
            continue
        if re.match(r"^\s+\d+ checks expected", line):
            continue
        if line.strip().startswith(("FAILED:", "DONE_EQUIP")):
            continue
        kept.append(line)
    checks = [line for line in kept if CHECK_LINE.match(line)]
    inserted = False
    out = []
    for line in kept:
        out.append(line)
        if not inserted and re.match(r"^\s+--- pose test", line):
            out.append("")
            out.append("  --- method-fit re-verification: verify() on the staged object ---")
            out.extend(verify_lines)
            inserted = True
    if not inserted:
        out += ["", "  --- method-fit re-verification: verify() on the staged object ---"]
        out.extend(verify_lines)
    checks = [line for line in out if CHECK_LINE.match(line)]
    passed = sum(1 for line in checks if CHECK_LINE.match(line).group(4) == "OK")
    total = len(checks)
    failed = ["%s %s: %s" % (m.group(1), m.group(2), m.group(3))
              for m in (CHECK_LINE.match(line) for line in checks)
              if m and m.group(4) == "FAIL"]
    out += ["", "  --- method-fit recipe (staged over this build's own equip object) ---"]
    for cell in cells:
        out.append("  FIT_METHOD|%s|%s|%s|build%s" % (
            cell["object"], cell["method"], cell["args"] or "none", build))
    out += ["", "  %d / %d checks passed" % (passed, total),
            "  %d checks expected (%d method-fit cell(s) re-verified), %d recorded: OK"
            % (total, len(cells), total),
            "  DONE_EQUIP verdict=%s" % ("PASS" if passed == total else "FAIL")]
    if failed:
        out.append("  FAILED: %s" % ", ".join(failed))
    with open(report_path, "w", encoding="utf-8") as handle:
        handle.write("\n".join(out) + "\n")


def record_rows():
    """The committed record's rows, keyed by item (read-only)."""
    try:
        with open(os.path.join(HERE, "garment_records.json"), encoding="utf-8") as handle:
            data = json.load(handle)
        return {row["item"]: row for row in data.get("items", [])}
    except (OSError, ValueError):
        return {}


def selected_blend(item, tag, records=None):
    """The blend carrying the committed `<Item>_<tag>` fit, from `body_builds` / `good_build`."""
    if item in getattr(registry, "KEEP_SELECTED_FROM_BASE", ()):
        base = os.path.join(CLOTHES, "clothes-base.blend")
        if os.path.isfile(base):
            return base
    records = records if records is not None else record_rows()
    row = (records or {}).get(item) or {}
    build = (row.get("body_builds") or {}).get(tag) or row.get("good_build")
    if build is None:
        return ""
    fitted = os.path.join(CLOTHES, "build%d" % int(build), "steps", "04-fit", "fitted.blend")
    published = os.path.join(CLOTHES, "build%d.blend" % int(build))
    for path in (fitted, published):
        if os.path.isfile(path):
            return path
    return ""


def keep_cells(rows, bodies):
    """(item, body) cells whose COMMITTED selection is staged instead of re-fitted."""
    records = record_rows()
    cells = []
    for row in rows:
        keep = row.get("keep_selected") or False
        if not keep:
            continue
        for body in bodies:
            tag = TAG_OF[body]
            if keep is not True and tag not in keep:
                continue
            blend = selected_blend(row["source_object"], tag, records)
            cells.append({"row": row, "item": row["source_object"], "body": body, "tag": tag,
                          "object": row["source_object"] + SUFFIX[body],
                          "method": "keep", "input_blend": blend})
    return cells


def keep_count_line(rows, bodies):
    """The one line `--dry-run` prints so the frozen set cannot change unnoticed."""
    return "KEEP_SELECTED cells=%d" % len(keep_cells(rows, bodies))


def stage_keep_cells(run, ctx, cells):
    """Stage each committed selection over this build's own object, in one Blender pass."""
    if not cells:
        return []
    missing = [cell["object"] for cell in cells if not cell.get("input_blend")]
    run.gate("11 committed-selection cells have a source blend",
             (not missing, "%d cell(s) from their committed build" % len(cells)
              if not missing else "no source blend for: %s" % ", ".join(missing)))
    if missing:
        return cells
    for cell in cells:
        run.line("KEEP_SELECTED|%s|%s" % (cell["object"], cell["input_blend"]))
    summary_path = run.log("fit-keep-stage.json")
    verify_path = run.log("fit-keep-verify.json")
    args = [ctx.fitted, "--python", STAGE_FIT, "--", "--template", ctx.fitted, "--out", ctx.fitted,
            "--summary", summary_path, "--verify-json", verify_path]
    for cell in cells:
        args += ["--cell", "%s|%s|keep|%s" % (cell["object"], cell["tag"], cell["input_blend"])]
    log = run.log("keep-stage.log")
    use_stage("keep")
    text = blender(args, log)
    summary = {}
    try:
        with open(summary_path, encoding="utf-8") as handle:
            summary = json.load(handle)
    except (OSError, ValueError):
        pass
    staged = {row["object"]: row for row in summary.get("cells", [])}
    moved = [name for name, row in staged.items() if row.get("max_displacement_m")]
    run.gate("12 committed-selection cells staged with 0 vertex displacement",
             (not moved and len(staged) == len(cells),
              "%d/%d staged, moved: %s" % (len(staged), len(cells), ", ".join(moved) or "none")))
    run.record(log, summary_path, verify_path)
    return cells


def png_size(path):
    """(width, height) from the PNG IHDR, with no image library needed."""
    import struct
    try:
        with open(path, "rb") as handle:
            head = handle.read(24)
        if head[:8] != b"\x89PNG\r\n\x1a\n":
            return None
        return tuple(struct.unpack(">II", head[16:24]))
    except OSError:
        return None


def stage_bodyshell_cells(run, ctx, cells):
    """The accepted body-shell recipe, on THIS build's own fitted authored gloves.

    One Blender session builds every requested glove from the body's own hand, writes the 1024 maps
    into the fit step's `textures/` folder (the same place a build's maps live) and saves a full copy
    of the fitted blend with `<Item>_<tag>` replaced. Nothing from another build is read.
    """
    if not cells:
        return []
    if not ctx.fitted:
        raise SystemExit("body-shell cells need the fit step's own fitted.blend")
    items = sorted({cell["item"] for cell in cells})
    races = []
    for cell in cells:
        if cell["tag"] not in races:
            races.append(cell["tag"])
    out_dir = run.log("body-shell")
    tex_dir = run.log("textures")
    out_blend = run.log(DELIVERED_BLEND["bodyshell"])
    report_json = os.path.join(out_dir, "build_report.json")
    log = run.log("body-shell.log")
    for cell in cells:
        run.line("FIT_METHOD|%s|bodyshell|-|input=this build's fitted authored glove" % cell["object"])
    args = [ctx.fitted, "--python", BODY_SHELL, "--", "--blend", ctx.fitted,
            "--out", out_dir, "--tex-dir", tex_dir, "--items", ",".join(items),
            "--races", ",".join(races), "--replace", "--blend-out", out_blend]
    use_stage("bodyshell")
    text = blender(args, log)
    saved = "BODYSHELL_SAVED|" in text and os.path.isfile(out_blend)
    run.gate("13 body-shell fit saved every glove",
             (saved, "%d cell(s), %s" % (len(cells), short(out_blend)) if saved else
              "no BODYSHELL_SAVED marker or no output blend"))
    if not saved:
        return cells
    missing, wrong = [], []
    for cell in cells:
        for kind in ("basecolor", "normal", "roughness"):
            path = os.path.join(tex_dir, "%s_%s_%s.png" % (cell["item"], cell["tag"], kind))
            if not os.path.isfile(path):
                missing.append(os.path.basename(path))
                continue
            if png_size(path) != (1024, 1024):
                wrong.append("%s=%s" % (os.path.basename(path), png_size(path)))
    run.gate("14 body-shell 1024 maps exist for every cell",
             (not missing and not wrong,
              "%d x 1024² maps in %s" % (len(cells) * 3, short(tex_dir))
              if not missing and not wrong else
              "missing: %s; wrong size: %s" % (", ".join(missing[:4]), ", ".join(wrong[:4]))))
    # The build's fitted blend becomes the body-shell copy; every other object is untouched by the
    # script's save path (it copies the full scene, not the method's 2-body score scene).
    ctx.fitted = out_blend
    try:
        with open(ctx.fit_report, "a", encoding="utf-8") as handle:
            handle.write("\n  --- body-shell recipe (build's own fitted authored gloves) ---\n")
            for cell in cells:
                handle.write("  BODY_SHELL|%s|fit_glove_bodyshell.py|input=this build\n"
                             % cell["object"])
    except OSError:
        pass
    update_spec_methods(run.log("spec.json"), cells, {"cells": []})
    run.note("body-shell: %d glove cell(s) rebuilt from the body's own hand with 1024 maps in %s"
             % (len(cells), short(tex_dir)))
    run.record(log, out_blend, report_json, tex_dir)
    return cells


def mesh_from_cells(rows, bodies):
    """(row, body) cells that borrow another cell's fitted mesh, in registry/body order."""
    cells = []
    for row in rows:
        donor = row.get("mesh_from")
        if not donor:
            continue
        for body in bodies:
            tag = TAG_OF[body]
            cells.append({"row": row, "item": row["source_object"], "body": body, "tag": tag,
                          "object": row["source_object"] + SUFFIX[body],
                          "donor": donor + SUFFIX[body],
                          "source": row["source_object"] + SUFFIX[body]})
    return cells


def stage_mesh_from_cells(run, ctx, cells):
    """GLOVESWAP: deliver the Swat cell as a copy of the donor's fitted mesh + its kit on those UVs.

    The donor is this build's own object, so this runs AFTER the body-shell pass (that is where a
    body-shell donor is delivered). The script clones the donor, transfer-bakes the cell's kit from
    the retired object, removes the retired object from THIS build's delivered body-shell blend and
    from the fit step's own `fitted.blend`, and renames the clone into its place. It asserts the
    clone's mesh/position/weight SHA1s equal the donor's, so "same mesh" is proven in the build, not
    assumed from the prototype.
    """
    if not cells:
        return []
    if not ctx.fitted:
        raise SystemExit("mesh_from cells need the fit step's own fitted.blend")
    for cell in cells:
        if (cell["row"].get("fit_method") or {}).get(cell["tag"]):
            raise SystemExit("%s sets both mesh_from and a fit_method for %s"
                             % (cell["item"], cell["tag"]))
    spec_path = run.log("glove-transfer-cells.json")
    with open(spec_path, "w", encoding="utf-8") as handle:
        json.dump([{"object": c["object"], "tag": c["tag"], "donor": c["donor"],
                    "source": c["source"]} for c in cells], handle, indent=1)
    report_path = run.log("glove-transfer.json")
    log = run.log("glove-transfer.log")
    for cell in cells:
        run.line("MESH_FROM|%s|%s|bake" % (cell["object"], cell["donor"]))
    args = [ctx.fitted, "--python", GLOVE_TRANSFER, "--", "--out", ctx.fitted,
            "--textures", run.log("textures"), "--report", report_path,
            "--cells", spec_path, "--retire-blend", run.log("fitted.blend")]
    use_stage("bind")
    text = blender(args, log)
    saved = "GLOVE_TRANSFER_SAVED|" in text and os.path.isfile(report_path)
    run.gate("20 glove transfer saved the borrowed cells",
             (saved, "%d cell(s) in %s" % (len(cells), short(ctx.fitted)) if saved else
              "no GLOVE_TRANSFER_SAVED marker or no report - see %s" % short(log)))
    if not saved:
        return cells
    report = {}
    try:
        with open(report_path, encoding="utf-8") as handle:
            report = json.load(handle)
    except (OSError, ValueError):
        report = {}
    rows = {row["object"]: row for row in report.get("cells") or []}
    bad_identity, bad_normal, bad_black = [], [], []
    for cell in cells:
        row = rows.get(cell["object"]) or {}
        if not row or not all((row.get("identities") or {}).values()):
            bad_identity.append(cell["object"])
            continue
        normal = (row.get("roles") or {}).get("normal") or {}
        if float(normal.get("blue_mean") or 0.0) < 0.9:
            bad_normal.append("%s B=%.3f" % (cell["object"], float(normal.get("blue_mean") or 0.0)))
        for role in ("basecolor", "roughness"):
            rec = (row.get("roles") or {}).get(role) or {}
            if rec.get("black_inside_coverage_after"):
                bad_black.append("%s %s=%d" % (cell["object"], role,
                                               rec["black_inside_coverage_after"]))
    run.gate("21 borrowed mesh == donor (mesh/pos/weights SHA1)",
             (not bad_identity, "%d cell(s) byte-identical to the donor mesh" % len(cells)
              if not bad_identity else ", ".join(bad_identity)))
    run.gate("22 transferred normal B >= 0.9 and 0 black texels",
             (not bad_normal and not bad_black,
              ", ".join("%s B=%.3f" % (c["object"],
                                       rows[c["object"]]["roles"]["normal"]["blue_mean"])
                        for c in cells if c["object"] in rows) if not bad_normal and not bad_black
              else "normal: %s; black: %s" % (", ".join(bad_normal) or "none",
                                              ", ".join(bad_black) or "none")))
    # GLOVESWAP4: the OTHER deliverable. The bake runs on the body-shell copy, so `fitted.blend`
    # still carried the retired object under the live name and a reader resolving that file
    # fingerprinted the retired mesh. It is dropped there too; prove every retired cell is gone.
    retire_blend = run.log("fitted.blend")
    retired_dropped = report.get("retired_dropped") or []
    retired_absent = report.get("retired_absent") or []
    retired_names = sorted(cell["source"] for cell in cells)
    retired_ok = (os.path.abspath(report.get("retired_blend") or "") == os.path.abspath(retire_blend)
                  and sorted(retired_dropped) == retired_names and not retired_absent)
    run.gate("23 retired object dropped from fitted.blend",
             (retired_ok, "dropped %s from %s" % (", ".join(retired_dropped) or "none",
                                                  short(retire_blend))
              if retired_ok else "dropped: %s; absent: %s; blend: %s"
              % (", ".join(retired_dropped) or "none", ", ".join(retired_absent) or "none",
                 report.get("retired_blend") or "-")))
    try:
        with open(ctx.fit_report, "a", encoding="utf-8") as handle:
            handle.write("\n  --- glove texture transfer (mesh_from + bake) ---\n")
            for cell in cells:
                row = rows.get(cell["object"]) or {}
                handle.write("  MESH_FROM|%s|%s|mesh=%s|normal_B=%.4f\n"
                             % (cell["object"], cell["donor"], row.get("mesh_sha1"),
                                ((row.get("roles") or {}).get("normal") or {}).get("blue_mean", 0.0)))
            handle.write("  RETIRED|%s|dropped=%s|absent=%s\n"
                         % (short(retire_blend), ",".join(retired_dropped) or "-",
                            ",".join(retired_absent) or "-"))
    except OSError:
        pass
    update_spec_methods(run.log("spec.json"), [], {"cells": []})
    try:
        spec_path = run.log("spec.json")
        with open(spec_path, encoding="utf-8") as handle:
            spec_rows = json.load(handle)
        by_item = {}
        for cell in cells:
            row = rows.get(cell["object"]) or {}
            by_item.setdefault(cell["item"], {})[cell["tag"]] = {
                "donor": cell["donor"], "mesh_from": cell["row"].get("mesh_from"),
                "texture_transfer": cell["row"].get("texture_transfer"),
                "mesh_sha1": row.get("mesh_sha1"), "pos_sha1": row.get("pos_sha1"),
                "weight_sha1": row.get("weight_sha1"),
                "identities": row.get("identities"),
                "roles": {role: {"out": (rec or {}).get("out"),
                                 "out_sha1": (rec or {}).get("out_sha1"),
                                 "size": (rec or {}).get("size")}
                          for role, rec in (row.get("roles") or {}).items()},
            }
        for spec_row in spec_rows:
            if spec_row.get("source_object") in by_item:
                spec_row["mesh_from_result"] = by_item[spec_row["source_object"]]
        with open(spec_path, "w", encoding="utf-8") as handle:
            json.dump(spec_rows, handle, indent=2)
    except (OSError, ValueError):
        pass
    run.note("mesh_from: %d cell(s) borrow their donor's fitted mesh; kits transfer-baked in %s"
             % (len(cells), short(run.log("textures"))))
    run.record(log, report_path, spec_path, run.log("textures"), ctx.fitted)
    return cells


def stage_shoe_cells(run, ctx, cells):
    """The rigid authored-shoe recipe, on THIS build's own equip objects.

    Copy of `stage_bodyshell_cells`'s shape: one method Blender writes every cell from the AUTHORED
    shoe (recorded in `SHOE_INPUTS` / `items.SHOE_INPUTS`, never the run's base), then the committed
    stager copies those exact coordinates over this build's object. The method output is asserted
    SHA1-equal to the staged mesh, so "the build is the recipe" is a proof, not a claim.
    """
    if not cells:
        return []
    if not ctx.fitted:
        raise SystemExit("shoe_rigid cells need the fit step's own fitted.blend")
    items, races = [], []
    for cell in cells:
        if cell["item"] not in items:
            items.append(cell["item"])
        if cell["tag"] not in races:
            races.append(cell["tag"])
    spec = {}
    blends = {}
    for cell in cells:
        row = cell["row"]
        blend = shoe_input(cell["item"])
        if not blend or not os.path.isfile(blend):
            raise SystemExit("shoe_rigid: %s has no authored blend on disk (recorded: %s). Record it "
                             "in pipeline.SHOE_INPUTS (or items.SHOE_INPUTS); reading ctx.base would "
                             "fit a cut object." % (cell["item"], blend or "nothing recorded"))
        blends[cell["item"]] = blend
        scale = row.get("shoe_scale") or {}
        if not scale:
            raise SystemExit("shoe_rigid: %s has no shoe_scale row value" % cell["item"])
        spec[cell["item"]] = dict(scale, source=row.get("shoe_source") or cell["item"])
    distinct = sorted({os.path.normcase(path) for path in blends.values()})
    if len(distinct) != 1:
        raise SystemExit("shoe_rigid cells name more than one authored blend: %s" % distinct)
    authored = blends[items[0]]
    out_dir = run.log("shoe-rigid")
    textures = os.path.join(CLOTHES, os.environ.get("SHOE_TEX_DIR", "shoe-authored-textures"))
    cells_blend = os.path.join(out_dir, "cells.blend")
    report_json = os.path.join(out_dir, "build_report.json")
    spec_path = run.log("shoe-spec.json")
    with open(spec_path, "w", encoding="utf-8") as handle:
        json.dump(spec, handle, indent=1)
    log = run.log("shoe-rigid.log")
    for cell in cells:
        run.line("FIT_METHOD|%s|shoe_rigid|-|input=%s" % (cell["object"], authored))
    args = ["--factory-startup", "--python", SHOE_RIGID, "--", "--source", authored,
            "--template", ctx.fitted, "--spec", spec_path, "--items", ",".join(items),
            "--races", ",".join(races), "--out", out_dir, "--tex-root", textures,
            "--cells-out", cells_blend, "--report", report_json]
    use_stage("shoe")
    text = blender(args, log)
    saved = "SHOE_RIGID_SAVED|" in text and os.path.isfile(cells_blend)
    run.gate("15 shoe-rigid cells built from the authored shoe",
             (saved, "%d cell(s) <- %s, %s" % (len(cells), short(authored), short(cells_blend))
              if saved else "no SHOE_RIGID_SAVED marker or no cells blend"))
    if not saved:
        return cells
    report = {}
    try:
        with open(report_json, encoding="utf-8") as handle:
            report = json.load(handle)
    except (OSError, ValueError):
        report = {}
    # Textures: base 2048 (Swat is authored at 1024), ORM/normal 1024; every cell has its maps.
    missing, wrong = [], []
    for item in items:
        maps = report.get("textures", {}).get(item) or []
        roles = {row["role"]: row for row in maps}
        for need in ("basecolor", "normal"):
            if need not in roles:
                missing.append("%s_%s" % (item, need))
        if not any(k in roles for k in ("orm", "roughness", "metallic")):
            missing.append("%s_orm" % item)
        for row in maps:
            w, h = row["size"]
            if row["role"] in ("basecolor", "other", "mask"):
                want = 1024 if item == "Swat Boots" else 2048
                if w != want or h != want:
                    wrong.append("%s_%s=%dx%d" % (item, row["role"], w, h))
            elif w > 1024 or h > 1024:
                wrong.append("%s_%s=%dx%d" % (item, row["role"], w, h))
    run.gate("16 authored shoe maps staged at 2048 base / 1024 ORM+normal",
             (not missing and not wrong,
              "%d map(s) in %s" % (sum(len(report.get("textures", {}).get(i) or []) for i in items),
                                   short(textures))
              if not missing and not wrong else
              "missing: %s; wrong: %s" % (", ".join(missing[:4]), ", ".join(wrong[:4]))))
    bad_weights = [name for name, row in (report.get("cells") or {}).items()
                   if not (0.999 <= row["weights"]["sum_min"]
                           and row["weights"]["sum_max"] <= 1.001)]
    run.gate("17 shoe-rigid weights sum to 1", (not bad_weights,
                                               "all %d cell(s) at 0.999..1.001" % len(cells)
                                               if not bad_weights else ", ".join(bad_weights)))
    # STAGE the method's exact coordinates over this build's own equip object.
    summary_path = run.log("fit-shoe-stage.json")
    verify_path = run.log("fit-shoe-verify.json")
    stage_args = [ctx.fitted, "--python", STAGE_FIT, "--", "--template", ctx.fitted, "--out",
                  ctx.fitted, "--summary", summary_path, "--verify-json", verify_path]
    for cell in cells:
        stage_args += ["--cell", "%s|%s|shoe_rigid|%s" % (cell["object"], cell["tag"], cells_blend)]
    stage_log = run.log("shoe-stage.log")
    blender(stage_args, stage_log)
    summary = {}
    try:
        with open(summary_path, encoding="utf-8") as handle:
            summary = json.load(handle)
    except (OSError, ValueError):
        summary = {}
    staged = {row["object"]: row for row in summary.get("cells", [])}
    moved = [name for name, row in staged.items() if row.get("max_displacement_m")]
    run.gate("18 shoe-rigid staged with 0 vertex displacement",
             (not moved and len(staged) == len(cells),
              "%d/%d staged, moved: %s" % (len(staged), len(cells), ", ".join(moved) or "none")))
    mismatched = []
    for cell in cells:
        want = (report.get("cells", {}).get("%s|%s" % (cell["item"], cell["tag"])) or {})
        got = staged.get(cell["object"]) or {}
        if not want or got.get("staged_co_sha1") != want.get("local_sha1"):
            mismatched.append(cell["object"])
    run.gate("19 staged shoe == method output (SHA1)",
             (not mismatched, "all %d cell(s) SHA1-equal" % len(cells) if not mismatched else
              ", ".join(mismatched)))
    for_spec = [dict(cell, out_blend=cells_blend, input_blend=authored, input_recorded=True)
                for cell in cells]
    update_spec_methods(run.log("spec.json"), for_spec, summary)
    try:
        with open(ctx.fit_report, "a", encoding="utf-8") as handle:
            handle.write("\n  --- rigid authored-shoe recipe (authored mesh + own textures) ---\n")
            for cell in cells:
                handle.write("  SHOE_RIGID|%s|fit_shoe_rigid.py|input=%s\n"
                             % (cell["object"], authored))
    except OSError:
        pass
    run.note("shoe-rigid: %d cell(s) from the authored shoe; maps in %s"
             % (len(cells), short(textures)))
    run.record(log, cells_blend, report_json, summary_path, verify_path, textures)
    return cells



def stage_weld(run, ctx, item):
    """Weld the authored detail islands to the structural shell and write the shell blend.

    The shell blend is a copy of the AUTHORED blend the recipe was proved on (recorded in
    `WELD_INPUTS`, read-only) whose `<item>` object is the authored structural island; the drape
    reads it instead of the cut retopo. It is deliberately NOT `ctx.base`: under `--only fit` the
    base is a previous build's assembled blend, whose cut object is the wrong topology (build 382).
    The weld report carries the topology proof (`islands_after=1`, `nonmanifold_edges=0`) and the
    detail list. The input blend is never saved.
    """
    source_blend = weld_input(item)
    if not source_blend or not os.path.isfile(source_blend):
        raise SystemExit(
            "detail weld: %s has no authored source blend on disk (recorded: %s). A `detail_bind` "
            "row must record the authored blend its recipe was proved on in pipeline.WELD_INPUTS "
            "(or items.WELD_INPUTS); welding the run's --base would read a cut/assembled object."
            % (item, source_blend or "nothing recorded"))
    slug = registry.slug(item)
    shell = run.log(os.path.join("weld", "%s_shell.blend" % slug))
    report = run.log(os.path.join("weld", "%s_weld.json" % slug))
    log = run.log("weld-%s.log" % slug)
    run.line("WELD_INPUT|%s|%s" % (item, source_blend))
    use_stage("weld")
    text = blender(["--factory-startup", "--python", WELD, "--",
                    "--blend", source_blend, "--source", item,
                    "--out-shell", shell, "--report", report], log)
    data = {}
    try:
        with open(report, encoding="utf-8") as handle:
            data = json.load(handle)
    except (OSError, ValueError):
        data = {}
    ok = (os.path.isfile(shell) and data.get("islands_after") == 1
          and data.get("nonmanifold_edges") == 0 and data.get("shell_verts"))
    run.gate("13 detail weld: one component, no non-manifold edge",
             (bool(ok), "%s: %s island(s), %s non-manifold edge(s), shell %s v / %s f"
              % (item, data.get("islands_after"), data.get("nonmanifold_edges"),
                 data.get("shell_verts"), data.get("shell_faces")) if data else
              "%s: no weld report - see %s" % (item, short(log))))
    run.record(log, shell, report)
    return (shell if os.path.isfile(shell) else ""), report


def run_detail_binds(run, ctx, cells, method_dir):
    """Run the per-island detail bind on every welded drape cell, BEFORE it is staged.

    Input: the drape output blend + the pre-drape shell blend (from the weld) + the AUTHORED source
    the weld read. Output: a blend whose `<item>_<tag>` object is the shell + all detail islands.
    The drape's own output is kept, named `*_drape`, so the bind's input is inspectable.
    """
    bound = []
    for cell in cells:
        if not cell.get("weld_shell") or cell["method"] != "drape":
            bound.append(cell)
            continue
        stem = cell["object"] + "_bind"
        out_blend = os.path.join(method_dir, stem + ".blend")
        out_report = os.path.join(method_dir, stem + ".json")
        log = run.log("bind-%s.log" % stem)
        # `--full` is the SAME authored source the weld read. Under `--only fit` `ctx.base` is a
        # previous build's assembled blend, whose `<item>` is the cut object - not the 54-island
        # authored source the bind needs (build 382 bound 54 islands / 672 verts instead of 53 / 727).
        source_blend = cell.get("weld_input") or weld_input(cell["item"])
        if not source_blend or not os.path.isfile(source_blend):
            raise SystemExit("detail bind: %s has no authored source blend on disk (recorded: %s)"
                             % (cell["item"], source_blend or "nothing recorded"))
        print("    detail bind %-24s <- %s" % (cell["object"], short(cell["out_blend"])), flush=True)
        use_stage("bind")
        blender(["--background", cell["out_blend"], "--python", BIND, "--",
                 "--fit", cell["out_blend"], "--shell", cell["weld_shell"], "--full", source_blend,
                 "--object", cell["object"], "--race", cell["tag"],
                 "--out", out_blend, "--report", out_report], log)
        ok = os.path.isfile(out_blend) and os.path.getsize(out_blend) > 0
        row = dict(cell)
        row.update({"drape_blend": cell["out_blend"], "drape_report": cell["report"],
                    "bind_blend": out_blend, "bind_report": out_report,
                    "out_blend": out_blend, "report": out_report, "ok": ok, "bind_log": log})
        run.gate("14 detail bind saved %s" % cell["object"],
                 (ok, "%d island(s) bound" % (len(_islands(out_report)) if ok else 0)
                  if ok else "no blend - see %s" % short(log)))
        run.record(log, out_blend, out_report)
        bound.append(row)
    return bound


def _islands(report_path):
    try:
        with open(report_path, encoding="utf-8") as handle:
            return json.load(handle).get("islands") or []
    except (OSError, ValueError):
        return []


def stage_method_cells(run, ctx, cells, groups_before):
    """Run the method fits (<=3 at a time), join them into one staging pass, then re-verify."""
    method_dir = run.log("method")
    os.makedirs(method_dir, exist_ok=True)
    # THE WELD RUNS BEFORE THE DRAPE for every `detail_bind` row: it writes the structural-shell blend
    # the drape reads and proves the detail weld (one component, 0 non-manifold edges). The shell is
    # body-independent, so it runs once per item even with both bodies in play.
    weld_items, _drape_cells, _bind_cells = method_stage_plan(cells)
    welded = {}
    for item in weld_items:
        shell, report = stage_weld(run, ctx, item)
        welded[item] = (shell, report)
    prepared = []
    for cell in cells:
        if cell["item"] in welded:
            cell = dict(cell)
            cell["weld_shell"], cell["weld_report"] = welded[cell["item"]]
            cell["weld_input"] = weld_input(cell["item"])
            cell["input_blend"] = cell["weld_shell"]
            cell["input_recorded"] = bool(cell["weld_shell"])
        prepared.append(cell)
    cells = prepared
    for cell in cells:
        run.line("FIT_METHOD|%s|%s|%s|input=%s" % (cell["object"], cell["method"],
                                                  cell["args"] or "none",
                                                  cell.get("input_blend") or "-"))
    missing_input = [cell["object"] for cell in cells if not cell.get("input_recorded")]
    run.gate("10 method cells read their recorded shipped input",
             (not missing_input,
              "all %d cell(s) use the blend their record names" % len(cells)
              if not missing_input else
              "fallback to this build's assembled for: %s" % ", ".join(missing_input)))
    # THE DRAPE CELLS ARE INDEPENDENT OF EACH OTHER. Each one reads a recorded instance blend (or this
    # build's assembled) and writes its OWN `<object>.blend` + `<object>.json` under `04-fit/method/`,
    # so the pool is bounded only by `--jobs`. The weld they read is already complete (above), and the
    # binds that consume their output run after the pool has joined (below).
    launches = [("method:%s" % cell["object"], run.log("method-%s.log" % cell["object"]),
                 lambda cell=cell: run_method_cell(run, ctx, cell, method_dir))
                for cell in cells]
    use_stage("method")
    cells = run_launches(ctx.plan("method"), launches)
    bad = [cell["object"] for cell in cells if not cell["ok"]]
    run.gate("8 method fit saved every object", (not bad, "missing: %s" % ", ".join(bad) if bad else
                                                  "%d object(s) from their own method run" % len(cells)))
    if bad:
        return cells
    # THE DETAIL BIND IS AFTER THE DRAPE AND BEFORE STAGING: the object `stage_fit` copies must already
    # carry the detail islands, and it needs the drape output + shell + full source to place them.
    # It stays SEQUENTIAL even under `--jobs`: each bind rewrites the step's one `evidence.txt` and the
    # two Police_Shirt binds are the whole population, so a pool here would cost more than it saves.
    if _bind_cells:
        bound_cells = [cell for cell in cells if cell.get("weld_shell")]
        cells = run_detail_binds(run, ctx, cells, method_dir)
        bad = [cell["object"] for cell in cells if not cell["ok"]]
        run.gate("8b every welded drape has its bound details",
                 (not bad, "missing: %s" % ", ".join(bad) if bad else
                  "%d/%d bound object(s)" % (len(bound_cells), len(bound_cells))))
        if bad:
            return cells
    summary_path = run.log("fit-method-stage.json")
    verify_path = run.log("fit-method-verify.json")
    args = [ctx.fitted, "--python", STAGE_FIT, "--", "--template", ctx.fitted, "--out", ctx.fitted,
            "--summary", summary_path, "--verify-json", verify_path]
    for cell in cells:
        args += ["--cell", "%s|%s|%s|%s" % (cell["object"], cell["tag"], cell["method"], cell["out_blend"])]
    log = run.log("stage.log")
    use_stage("stage")
    text = blender(args, log)
    summary = {}
    try:
        with open(summary_path, encoding="utf-8") as handle:
            summary = json.load(handle)
    except (OSError, ValueError):
        pass
    staged = {row["object"]: row for row in summary.get("cells", [])}
    moved = [name for name, row in staged.items() if row.get("max_displacement_m")]
    run.gate("9 method fit staged with 0 vertex displacement",
             (not moved and len(staged) == len(cells),
              "%d/%d staged, moved: %s" % (len(staged), len(cells), ", ".join(moved) or "none")))
    verify_lines = []
    for line in text.splitlines():
        if CHECK_LINE.match(line):
            verify_lines.append(line.rstrip())
    if verify_lines:
        rewrite_method_report(ctx.fit_report, cells, verify_lines, run.number)
        update_spec_methods(run.log("spec.json"), cells, summary)
    run.note("method fit: %d cell(s) staged over this build's own equip object; report re-verified"
             % len(cells))
    run.record(log, summary_path, verify_path, ctx.fit_report, run.log("spec.json"))
    return cells


def stage_fit(run, ctx):
    """The fit, gated by 1 and 7. Writes `fitted.blend` and its report INTO the step folder.

    Rows are grouped by `fit_args` (`fit_groups`). ONE group is exactly the historical command plus that
    group's flags; several groups are one Equip run each, chained, so every item is fitted with its own
    recorded flags and the final blend carries all of them. Non-equip cells are then run through their
    recorded method and staged over the body's own equip object, so an equip cell's output is unchanged.
    """
    # A `fit_keep` ROW IS ALREADY FITTED IN THE BASE. Backpack is the only one: its shipped
    # Backpack_M/F (2,562/2,551 v) include the straps joined into the fitted object, while the
    # source `Backpack` is the 2,524-v pack alone. Re-fitting the source drops the straps and
    # floats the pack off the back (build 337). Keeping the base's own object reproduces build27.
    fit_rows = [row for row in ctx.rows if not row.get("fit_keep") and not row.get("mesh_from")]
    kept_rows = [row for row in ctx.rows if row.get("fit_keep")]
    borrowed = mesh_from_cells(ctx.rows, run.bodies)
    keep = keep_cells(ctx.rows, run.bodies)
    for row in kept_rows:
        run.note("fit: %s kept from the base (fit_keep; its shipped fitted object contains geometry "
                 "the source does not)" % row["source_object"])
    for cell in keep:
        run.note("fit: %s staged from its committed selection (%s); the current equip code does not "
                 "reproduce that legacy fit" % (cell["object"], short(cell["input_blend"] or "-")))
    source = ctx.assembled or ctx.base
    out = run.log("fitted.blend")
    ctx.fitted = out             # set BEFORE the dry branch, so a dry run still resolves its later steps
    report = run.log("report.txt")
    ctx.fit_report = report      # publish copies THIS, from this folder; it is the only place the report exists
    spec = run.log("spec.json")
    # The Equip invocation reads THIS spec, which excludes fit_keep rows. `spec.json` stays the
    # build's full item set (one row per requested item) so the record can tell that the build
    # requested Backpack even though it kept the base's joined object instead of re-fitting it.
    fit_spec = run.log("spec-fit.json")
    print("    reading %s" % short(source), flush=True)
    groups = fit_groups(fit_rows)
    all_methods = method_cells(fit_rows, run.bodies)
    # A body-shell cell is not a drape/posed method: it runs LAST, on this build's own fitted glove,
    # and replaces the object in the blend rather than staging a single object over an equip template.
    # A shoe_rigid cell is the footwear analogue but reads the AUTHORED shoe, so it runs after the
    # glove pass and is staged through `stage_fit --cell ... shoe_rigid`.
    shells = [cell for cell in all_methods if cell["method"] == "bodyshell"]
    shoes = [cell for cell in all_methods if cell["method"] == "shoe_rigid"]
    methods = [cell for cell in all_methods if cell["method"] not in ("bodyshell", "shoe_rigid")]
    for row in ctx.rows:
        run.line("FIT_ARGS|%s|%s" % (row["source_object"], row.get("fit_args") or "none"))
    if ctx.dry:
        for i, group in enumerate(groups, 1):
            if len(groups) == 1 and not group["fit_args"]:
                run.note("(dry-run) would fit %s and write %s" % (", ".join(group["names"]), short(out)))
            elif len(groups) == 1:
                run.note("(dry-run) would fit %s with fit_args %s and write %s"
                         % (", ".join(group["names"]), group["fit_args"], short(out)))
            else:
                run.note("(dry-run) group %d/%d: fit %s with fit_args %s"
                         % (i, len(groups), ", ".join(group["names"]), group["fit_args"] or "none"))
        for cell in all_methods:
            where = ("this build's fitted authored glove" if cell["method"] == "bodyshell"
                     else "the AUTHORED shoe recorded in SHOE_INPUTS"
                     if cell["method"] == "shoe_rigid"
                     else short(cell.get("input_blend") or "this build's assembled.blend"))
            run.note("(dry-run) cell %-28s %s %-5s: %s %s <- %s"
                     % (cell["object"], cell["tag"], cell["body"], cell["method"],
                        cell["args"] or "(no extra args)", where))
        equip = [row["source_object"] + SUFFIX[body]
                 for row in fit_rows for body in run.bodies
                 if TAG_OF[body] not in (row.get("fit_method") or {})]
        for cell in all_methods:
            if cell.get("detail_bind"):
                run.note("(dry-run) cell %-28s would WELD %s: structural shell -> the drape input, "
                         "all detail islands bound after the drape" % (cell["object"], cell["item"]))
        if equip:
            run.note("(dry-run) equip cell(s): %s" % ", ".join(equip))
        for cell in borrowed:
            run.note("(dry-run) would clone %s <- %s and transfer-bake its kit"
                     % (cell["object"], cell["donor"]))
        for cell in keep:
            run.note("(dry-run) would stage committed %s <- %s"
                     % (cell["object"], short(cell["input_blend"] or "-")))
        print("  " + keep_count_line(ctx.rows, run.bodies), flush=True)
        return out
    # A BASE-INPUT FIT READS A NORMALISED COPY, never the base itself. The base is saved in the
    # deliverable view, so in a background open its hidden/excluded objects keep a stale
    # `matrix_world`; the copy is un-hidden and un-excluded and its transforms refreshed before the
    # `size_from` probe or the fit reads it. An assembled input is passed through untouched.
    source = prepare_fit_input(run, ctx, source)
    # `size_from` IS DECIDED AT FIT TIME, from the source's own collar/waist loop against each body's
    # measured section. Both bodies must agree and a legwear row may never be inflated (both inside
    # `switch_rules_extra.size_verdict`). The probe reads the blend this fit is about to consume.
    fit_source = source
    pending = [row for row in ctx.rows if "size_from" not in (row.get("explicit_switches") or {})]
    measured = probe_switch_loops(run, ctx, fit_source,
                                 [row["source_object"] for row in pending], "", "fit")
    decide_switch(run, ctx, "size_from",
                  lambda row: {"slot": row.get("slot"),
                               "source": measured.get(row["source_object"]) or {}})
    # The spec is written HERE, after the dry branch: `--dry-run` promises nothing is written, and a spec file
    # in a folder the run did not create is exactly the kind of leftover that reads as evidence.
    with open(spec, "w", encoding="utf-8") as handle:
        json.dump([dict(row) for row in ctx.rows], handle, indent=2)
    with open(fit_spec, "w", encoding="utf-8") as handle:
        json.dump([dict(row) for row in fit_rows], handle, indent=2)
    extra = list(ctx.extra)
    many = len(groups) > 1
    current = source
    produced, runs = [], []
    for index, group in enumerate(groups, 1):
        single = not many
        group_spec = fit_spec if single else run.log("spec-group-%d.json" % index)
        if not single:
            with open(group_spec, "w", encoding="utf-8") as handle:
                json.dump([dict(row) for row in group["rows"]], handle, indent=2)
        group_out = out if index == len(groups) else run.log("fitted-group-%d.blend" % index)
        group_report = report if single else run.log("report-group-%d.txt" % index)
        group_log = run.log("blender.log" if single else "blender-group-%d.log" % index)
        group_extra = extra + [a for a in group["fit_args"].split() if a]
        # A hand-rebuilt source is ALREADY ON THE HAND, so `place_gloves` must not run: it re-sizes and
        # re-aims from the source geometry and would pull the rebuilt glove back off. `--glove-prefitted`
        # is also what skips the `--shell-clear inside` pass that measured 15 mm on the male and 286 mm
        # on the female. Derived from the registry row, not passed by hand, so an invocation cannot forget
        # it; appended to the group that actually holds such a row, not to every group.
        if (any(row.get("source_method") == "hand-rebuild" for row in group["rows"])
                and "--glove-prefitted" not in group_extra):
            group_extra.append("--glove-prefitted")
            run.note("fit: hand-rebuild source -> --glove-prefitted (placement is skipped)")
        if index > 1:
            # The previous group's output was saved in the DELIVERABLE view, which hides `Clothes Source`
            # and leaves its objects' matrix_world stale (see normalize_chained_input). Restore it first,
            # or this run fits against an unbaked transform and diverges from the item's own fit.
            normalize_chained_input(current, run.log("chained-input-%d.log" % index))
            run.note("fit: group %d/%d reads %s after un-hiding the deliverable view"
                     % (index, len(groups), short(current)))
        use_stage("equip")
        text = blender(fit_command(current, group_spec, group_out, group_report, run.bodies,
                                   group_extra), group_log)
        # Gate 1 on this group's own resolution line, which lists what it actually found.
        resolved = []
        for line in text.splitlines():
            if line.startswith("sources :"):
                resolved = [n.strip() for n in line.split(":", 1)[1].split(",") if n.strip()]
        suffix = "" if single else " (group %d/%d)" % (index, len(groups))
        run.gate("1 requested == resolved" + suffix,
                 gates.gate_requested_resolved(group["names"], resolved))
        # Gate 7 is the group's own verdict AND count; each group is gated against ITS items, so a chained
        # run never hides a garment behind one report-wide total. `sleeve_items` moves the expected count:
        # every garment the fit RUNS a sleeve pass on records one extra check per body ("landmarks",
        # "rigid", "arm" and "jacket" all do), including when a side is refused - a refusal records FAILED
        # rather than shrinking the set, so the gate and the fit agree without a special case. A `keep` row
        # records no such check, which is why it is not counted here.
        if os.path.exists(group_report) and os.path.getmtime(group_report) >= run.started:
            run.gate("7 fit verdict + full checks" + suffix,
                     gates.gate_fit(read(group_report), group["names"], run.bodies,
                                    group["sleeve_items"]))
        else:
            run.gate("7 fit verdict + full checks" + suffix,
                     (False, "report %s was not rewritten by this run" % short(group_report)))
        produced += [group_log, group_out, group_report, group_spec]
        if spec not in produced:
            produced.append(spec)
        if fit_spec not in produced:
            produced.append(fit_spec)
        runs.append((group, group_report))
        current = group_out
    if many:
        # The single `report.txt` is the concatenation of the group reports, so every item's checks survive
        # in one place. The gates read the PER-GROUP files, so no total is compared against another group's.
        with open(report, "w", encoding="utf-8") as handle:
            for index, (group, path) in enumerate(runs, 1):
                handle.write("# FIT GROUP %d/%d  fit_args: %s\n\n"
                             % (index, len(runs), group["fit_args"] or "none"))
                handle.write(read(path))
                handle.write("\n\n")
    run.record(*produced)
    if methods:
        if not ctx.assembled:
            raise SystemExit("non-equip fit cell(s) need this build's steps/03-assemble/assembled.blend; "
                             "run assemble first (a cell with no recorded shipped input falls back to it)")
        stage_method_cells(run, ctx, methods, produced)
    # COMMITTED SELECTIONS LAST: a legacy equip/topology row's own object is the shipped geometry,
    # and the current fit code cannot reproduce it. Staging it after the methods keeps every body's
    # final object deterministic (White_Shirt F here, its male posed cell above).
    stage_keep_cells(run, ctx, keep)
    # AUTHORED ATLAS AFTER BOTH DELIVERY PATHS, BEFORE THE LATER REPLACEMENT PASSES. The detail
    # binds and the committed selections have now written the delivered objects, so this is the
    # first point where every targeted cell is final. Rows without the key contribute no cells:
    # the stage returns before it opens a blend or writes a texture.
    stage_detail_atlas(run, ctx, detail_atlas_cells(ctx.rows, run.bodies))
    # BODY-SHELL GLOVES LAST: they consume THIS build's own fitted authored glove (its cuff ring and
    # its texture source), not a recorded input from another build, and they replace the object in a
    # full copy of the fitted scene. See fit_glove_bodyshell.py for the accepted method.
    # NOT PARALLELISED, and the reason is in the script: it is ONE Blender launch that rebuilds every
    # requested glove in one session (the body's hand is loaded once), so there is no per-cell launch
    # to schedule. Splitting it would re-read the same 400 MB blend once per cell to save nothing.
    stage_bodyshell_cells(run, ctx, shells)
    # A BORROWED-MESH CELL READS THE DONOR THIS BUILD JUST DELIVERED. The body-shell pass above is
    # where the Fire_Mans donor is produced, so the clone cannot run before it; the shoes below only
    # replace footwear, so they are unaffected.
    stage_mesh_from_cells(run, ctx, borrowed)
    # RIGID AUTHORED SHOES LAST: they source the authored shoe + its own textures from a recorded
    # input, and replace this build's equip object with that exact geometry.
    # NOT PARALLELISED: one launch builds every shoe cell, it must read the blend `bodyshell` just
    # replaced, and it stages into that same `fitted.blend`; and it writes its authored maps to ONE
    # shared `clothes-fit/shoe-authored-textures/<Item>/` tree, so two of them would race on it.
    if shoes:
        stage_shoe_cells(run, ctx, shoes)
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


def stage_diag(run, ctx, blend, tag):
    """One four-pass material sheet per item, for ONE race. Returns the files it wrote.

    WHY THIS IS PART OF `render` AND NOT ITS OWN STEP. It answers the same question the sheet does - "is this
    item right?" - one level down, and it needs exactly what the sheet needs (the fitted blend, the item named
    by race). A separate step would be a second Blender launch over the same file for no extra evidence.

    WHICH RACE: `auto` takes the first race in the plan. The two races bind the SAME map set - measured on
    build 62: `Swat Helmet_M` and `Swat Helmet_F` both point at `Swat Helmet_basecolor_1024.png` - so one sheet
    proves the texture. The `flat` pass is the race-specific one, which is what `--diag all` is for.

    CHEAP BY CONSTRUCTION: 640 px and 24 samples measured 1.2-1.5 s per pass (four passes, one Blender launch,
    ~9 s wall including startup), so a one-item iteration pays seconds rather than minutes.
    """
    out = os.path.join(CLOTHES, "build%d-%s" % (run.number, tag[0]), "diag")
    names = ["%s%s" % (row["source_object"], SUFFIX[tag]) for row in ctx.rows]
    log = run.log("render-diag-%s.log" % tag)
    text = blender([blend, "--python", DIAG_RENDER, "--", "--body", BODY_OF[tag],
                    "--targets", ",".join(names), "--out", out, "--view", "front",
                    "--res", "640", "--samples", "24"], log)
    sheets = gates.parse_diag_passes(text)
    ok, detail = gates.gate_diag(sheets, names, exists=os.path.exists)
    if "DIAG_BASECOLOR NOT-FOUND" in text:
        # A missing albedo turns the "ALBEDO ONLY" cell into a second flat-grey pass, which reads as "the texture
        # is clean" when it means "there was no texture to look at". Say it rather than let the cell lie.
        detail += "  (no basecolor map on at least one item - its albedo cell is flat grey)"
    if ok and ctx.opts.diag != "all" and len(run.bodies) > 1:
        detail += "  (auto: %s only, --diag all for both)" % tag
    run.gate("diag 4-pass %s" % tag, (ok, detail))
    if not ok:
        return [log]
    if not diag_sheet.HAS_PILLOW:
        run.gate("diag sheet %s" % tag,
                 (False, "Pillow is missing, so the four passes are on disk but unlabelled - pip install pillow"))
        return [log, out]
    written = [log, out]
    for name, passes in sheets:
        # NAMED FROM `source_object`, NOT `item_name`: the registry's item_name defaults to `<source>_M`
        # (`items.py:240`, a leftover from the male-only era), which would label the FEMALE's sheet `_M` - and the
        # race is already in the folder (`build62-F/diag/`).
        item = next(row["source_object"] for row in ctx.rows
                    if "%s%s" % (row["source_object"], SUFFIX[tag]) == name)
        png = os.path.join(out, "%s.png" % item)
        code = diag_sheet.compose([passes[p] for p in gates.DIAG_PASSES], png,
                                  title="%s - %s - build %d" % (item, tag, run.number))
        if code:
            print("    diag_sheet returned %d for %s" % (code, short(png)), flush=True)
            continue
        written.append(png)
    return written


def stage_render(run, ctx):
    blend = ctx.fitted
    if not blend:
        raise SystemExit("render needs a fitted blend: run the fit step first")
    if ctx.dry:
        run.note("(dry-run) would render %s" % ", ".join(run.bodies))
        if ctx.opts.diag != "none":
            run.note("(dry-run) would render a four-pass material sheet per item")
        return []
    dirs, extra = [], []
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
    if ctx.opts.diag != "none":
        races = run.bodies if ctx.opts.diag == "all" else run.bodies[:1]
        for tag in races:
            extra.extend(stage_diag(run, ctx, blend, tag))
    run.record(*([run.log("render-%s.log" % tag) for tag in run.bodies] + dirs + extra))
    return dirs + extra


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


def probe_openings(run, out, name, kind):
    """Probe one CUT blend for its openings. The log path is stable, so a re-probe replaces the first answer."""
    log = run.log("openings-%s.log" % registry.slug(name))
    return blender([out, "--python", OPENINGS_PROBE, "--", "--object", name, "--kind", kind], log)


def missing_labels(probe_text):
    """The latest `CUT_OPENINGS` line's `missing=` labels (the opener's only entry condition)."""
    for line in reversed((probe_text or "").splitlines()):
        if line.startswith("CUT_OPENINGS|") and "missing=" in line:
            missing = line.split("missing=", 1)[1].split("|", 1)[0]
            return [label for label in missing.split(",") if label and label != "-"]
    return []


def cut_log_path(run, name, blend):
    """The log one item's chain writes. One function, so the scheduler and the worker cannot disagree."""
    stem = (os.path.basename(blend).replace(".blend", "") or name).replace(" ", "_")
    return run.log("cut-%s.log" % stem)


def cut_output_path(run, name):
    """The cut blend one item's chain writes - keyed by the ITEM, never by a shared/counter name."""
    return os.path.join(run.step_dir, "cut-%s.blend" % registry.slug(name))


def cut_one_item(run, ctx, name, blend):
    """One item's WHOLE cut chain: cut -> cuff opener -> openings probe -> missing opener -> re-probe.

    THE CHAIN IS ONE UNIT because every step reads or edits the blend the previous step wrote: the
    cut writes `cut-<item>.blend`, the probe opens it, and an opener saves it in place. Splitting those
    across processes would be a race on one file. Different items share nothing (own input, own output,
    own logs), which is the independence `--jobs` exploits.

    Notes and the "wrote a blend" gate are RETURNED rather than emitted here: the caller replays them
    in item order, so the console and `run-notes.txt` read the same for any pool size.
    """
    row = next((r for r in ctx.rows if r["source_object"] == name), {})
    log_path = cut_log_path(run, name, blend)
    out = cut_output_path(run, name)
    notes, text = [], ""
    print("    cutting %s  from %s" % (name, short(blend)), flush=True)
    args = [blend, "--python", CUT_TRANSFER, "--", "--items", name,
            "--out", out, "--tag", registry.slug(name)]
    # A MEMBRANE THE REMESHER INVENTED is removed only for a row that opts in; every other row still has it
    # MEASURED and reported (`INVENTED ... reported only`), so the same defect elsewhere shows up in the log.
    if row.get("drop_invented"):
        args.append("--drop-invented")
    # A SHELL WORN CLOSED (a helmet) still has its cut decision logged, but nothing it decides is removed.
    if row.get("keep_closed"):
        args.append("--keep-closed")
    # THE CUT IS NOT TIED TO HOW THE SLEEVE IS PLACED, and it used to be - `sleeve_fit` rows were handed
    # `--keep-sleeves`, which refuses BOTH sleeve ends so the fit had to seed its walk from a closed cap. That
    # was the wrong lever: it made the cut a function of the placer, and it turned a measurable cuff and a
    # measurable hem into a `pick_cap_ring` guess. The cut opens what an opening is (hem, neck, cuff) on every
    # garment; the sleeve is then moved onto the arm by the placer, which is where "use the tube as it is"
    # belongs. `--keep-sleeve-caps` / `--keep-sleeves` still exist on `cut_transfer.py` for a hand run.
    # THE CUT PREVIEW IS A DIAGNOSTIC, NOT EVIDENCE. `cut_transfer.py` renders three ortho panels and
    # stacks them into one PNG; NOTHING in this build reads them - no gate, no report, no downstream
    # stage; `gates.gate_cut_images` reads a `CUT_IMAGE` line that no script in this pipeline emits.
    # The render only EXISTS when `--render` is passed, so the default flow is unchanged and the full
    # build passes `--no-cut-preview` (default ON = today). The renders were also the reason six
    # concurrent cuts ran 4-8x slower, so skipping them is both the cheap and the scaling win.
    if ctx.opts.render and ctx.opts.cut_preview:
        args += ["--render", os.path.join(run.step_dir, "cut-%s.png" % registry.slug(name))]
    text = blender(args, log_path)
    # A GLOVE THAT ARRIVES CLOSED HAS NO PATCH FOR THE CUT TO REMOVE, and that is not the cut's fault: it
    # recognises the fill a remesher leaves across an opening, and a shell that was never open has no fill.
    # Measured on the re-authored pair (2026-10-22): the retopo reported `openings 0 -> 0`, seals=0, 0
    # boundary edges, so the fit then seated the glove on a "nearest vertex" instead of a cuff rim and put
    # 22 % of it inside the hand. The cuff is a fact about the GEOMETRY, not about a patch - one wide tube at
    # the wrist against five at the fingers - so it is derived and opened here, and the CUT_RESULT line is
    # rewritten so every downstream gate sees the openings that now exist.
    # THE OPENER IS A GLOVE RULE, GATED ON THE SLOT. It was gated only on `openings_after == 0`, so the
    # 2026-10-25 footwear run opened a BLACK_THONGS flip-flop (`cuff opened, 32 boundary edge(s)`) - a
    # garment whose row says `openings="none"` precisely because it has no ankle aperture. Slot Hands keeps
    # the existing Swat_Gloves / Fire_Mans_Gloves behaviour (their `openings="none"` is a GATE opt-out, not
    # a statement that they are not gloves), while a closed shoe is left closed.
    opened = re.search(r"CUT_RESULT\b.*\bopenings_after=(\d+)", text)
    if (opened and int(opened.group(1)) == 0 and os.path.exists(out)
            and row.get("slot") == "Hands"):
        cuff_log = run.log("cuffs-%s.log" % registry.slug(name))
        cuff_text = blender([out, "--python", OPEN_CUFFS, "--", "--object", name, "--write"], cuff_log)
        after = re.search(r"AFTER\s+(\d+) faces, (\d+) boundary edge", cuff_text)
        if after:
            edges = int(after.group(2))
            notes.append("%s arrived a CLOSED shell: cuff opened, %d boundary edge(s) - the placer seats on the "
                         "cuff rim, so without it the glove is seated on a knuckle" % (name, edges))
            text += "\nCUT_RESULT slug=%s seals=0 fills=0 plugs=0 quads=0 openings_before=0 openings_after=%d\n" \
                % (registry.slug(name), 2 if edges else 0)
            with open(log_path, "a", encoding="utf-8") as handle:
                handle.write("\n[complete-asset] cuff opened: %d boundary edge(s)\n" % edges)
    # OPENINGS AFTER THE CUT, measured on the cut blend by the same classifier the clean step used. A
    # garment whose clean or cut sealed an aperture has no other symptom: every previous gate passed.
    kind = row.get("openings", "none")
    if kind != "none" and os.path.exists(out):
        probe_text = probe_openings(run, out, name, kind)
        text += "\n" + probe_text
        # A CLOSED SHELL HAS NO PATCH FOR THE CUT TO REMOVE. The cut recognises the fill a remesher leaves
        # across an opening the authored mesh had; a shell that was never open has no fill, so the gate sees
        # `missing=` labels and nothing else can open them. Measured on build 236: Hi_Vis_Pants missing=waist,
        # Brown_Leather_Jacket missing=front,cuff,cuff, Fur_Rimmed_Jacket missing=hem,cuff. ONE opener handles
        # every label the probe names, then RE-PROBES so the CUT_OPENINGS line the gates read describes the
        # mesh that now exists. The probe is the entry condition, so an already-open garment is never passed.
        # Gloves took their slot-Hands cuff path above and keep it; footwear is not ours.
        missing = missing_labels(probe_text)
        if kind in OPEN_MISSING_KINDS and missing:
            open_log = run.log("open-missing-%s.log" % registry.slug(name))
            open_text = blender([out, "--python", OPEN_MISSING, "--", "--object", name,
                                 "--kind", kind, "--missing", ",".join(missing), "--write"], open_log)
            text += "\n" + open_text
            deleted = sum(int(n) for n in re.findall(r"OPEN_MISSING\|.*?\|deleted=(\d+)\|", open_text))
            if deleted:
                notes.append("%s arrived with missing opening(s) %s: %d face(s) removed across %d label(s) - "
                             "without this the gate has no aperture to find"
                             % (name, ",".join(missing), deleted, len(missing)))
                text += "\n" + probe_openings(run, out, name, kind)
            else:
                notes.append("%s reports missing %s but no CLOSED cap was found - left unchanged"
                             % (name, ",".join(missing)))
    return {"name": name, "log": log_path, "text": text, "out": out, "notes": notes}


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
    # `drop_invented` IS DECIDED AT CUT TIME. The cut knows the wardrobe slot, which is the whole rule:
    # True unless legwear (Police_Pants' build-229 cut removed 61 invented faces and lost thigh panels).
    # No mesh probe is needed - the cut itself measures the invented faces it finds.
    decide_switch(run, ctx, "drop_invented", lambda row: {"slot": row.get("slot")})
    items = sorted(ctx.padded.items())
    if ctx.dry:
        for name, blend in items:
            run.note("(dry-run) would cut %s via %s" % (name, short(blend)))
        return None
    # ONE LAUNCH CHAIN PER ITEM, at most `ctx.jobs` chains at once. The chain is the unit because its
    # steps hand the same blend to each other; the items are the independent axis. Results come back in
    # item order, so the combined report and every gate below read exactly what the sequential run read.
    launches = [(("cut:%s" % name), cut_log_path(run, name, blend),
                 lambda name=name, blend=blend: cut_one_item(run, ctx, name, blend))
                for name, blend in items]
    use_stage("cut")
    results = run_launches(ctx.plan("cut"), launches)
    for result in results:
        for note in result["notes"]:
            run.note(note)
        logs.append(result["log"])
        analysed.append(result["name"])
        reports.append(result["text"])
        if os.path.exists(result["out"]):
            cut[result["name"]] = result["out"]
        else:
            run.gate("cut wrote a blend: %s" % result["name"],
                     (False, "no blend at %s - the Blender run reported success without writing one"
                      % result["out"]))

    combined = "\n".join(reports)
    run.gate("cut decided and applied for every item",
             gates.gate_transfer(combined, [registry.slug(name) for name in analysed]))
    # ONLY THE ITEMS THAT WERE CUT. `--from-fbx` may name an item whose approved source is the base's
    # existing object (RETOPO_NONE, the five missing rows): it has no cut blend and must not make this
    # gate expect a CUT_OPENINGS line that nothing was ever asked to produce.
    opening_items = [row["source_object"] for row in ctx.rows
                     if row["source_object"] in set(analysed)
                     and row.get("openings", "none") != "none"]
    if opening_items:
        run.gate("cut kept the openings", gates.gate_openings(combined, opening_items))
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

    THE SOURCE STEP'S OWN OUTPUT IS THE SECOND PLACE TO LOOK. `source` writes `retopo-build<N>/work/<Item>_<quads>
    _padded.blend`, and an item retopo'd that way (the police uniform, build 218) was invisible to `--only cut`, which
    refused the run for want of sources sitting right there. The newest such file wins, and the choice is printed.
    """
    import glob

    root = os.path.join(CLOTHES, "swat-retopo")
    found = {}
    for row in rows:
        name = row["source_object"]
        path = os.path.join(root, "padded-%s" % registry.slug(name), "%s_padded.blend" % name)
        if os.path.exists(path):
            found[name] = path
            continue
        candidates = glob.glob(os.path.join(CLOTHES, "retopo-build*", "work", "%s_*_padded.blend" % name))
        if candidates:
            found[name] = max(candidates, key=os.path.getmtime)
            print("    padded source for %s: %s (newest of %d)" % (name, short(found[name]), len(candidates)),
                  flush=True)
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


def probe_switch_loops(run, ctx, blend, names, suffix, tag):
    """One light Blender pass over `names`: boundary loops, rips and z span, as `switch_measure --batch`.

    This is the decision input for `source_clean` (source stage) and `size_from` (fit stage). It reads a
    blend the stage already holds - the base it is about to extract from, or the assembled blend it is
    about to fit - and measures the SOURCE mesh's own loops. It is not a remesh and not a fit: one
    launch, no body, no cage rays, no remesh. `suffix` names the object (`_source` for the authored
    mesh in the base).
    """
    if ctx.dry or not names:
        return {}
    log = run.log("switch-measure-%s.log" % tag)
    out = run.log("switch-measure-%s.json" % tag)
    text = blender([blend, "--python", SWITCH_MEASURE, "--", "--batch",
                    "--objects", ",".join(names), "--suffix", suffix, "--out", out], log)
    for line in reversed(text.splitlines()):
        if line.startswith("BATCH|"):
            try:
                return json.loads(line.split("|", 1)[1])
            except ValueError:
                break
    return {}


def decide_switch(run, ctx, switch, measurement_of):
    """Resolve one wired switch for every row, write it back, and log exactly one line per row."""
    for row in ctx.rows:
        decision = switch_auto.apply_switch(switch, row, measurement_of(row))
        run.switch(switch_auto.switch_line(row["source_object"], decision))


def note_declared_switch(run, switch, rows):
    """An explicit bake-time value still prints its SWITCH_HAND line from the pipeline side."""
    for row in rows:
        declared = (row.get("explicit_switches") or {})
        if switch in declared:
            decision = switch_auto.resolve_switch(switch, row, None)
            run.switch(switch_auto.switch_line(row["source_object"], decision))


def write_run_notes(run):
    """The build's run notes: every note and every SWITCH line, in the order they were decided."""
    if run.dry:
        return None
    path = os.path.join(run.dir, "run-notes.txt")
    with open(path, "w", encoding="utf-8") as handle:
        handle.write("# build%d  %s\n" % (run.number, time.strftime("%Y-%m-%d %H:%M")))
        for line in run.notes:
            handle.write(line + "\n")
    return path


def print_switch_table(rows):
    """The `--dry-run` resolution table: explicit, auto, effective, for every wired switch."""
    table = switch_auto.resolution(rows, REPO)
    print("\n--- switch resolution (dry-run; auto from the committed probes, re-decided live at the stage)")
    print("  %-22s %-15s %-15s %-15s %-15s %-9s %s"
          % ("item", "switch", "explicit", "auto", "effective", "stage", "changed"))
    changed = []
    for row in table:
        explicit = switch_auto.fmt(row["value"]) if row["explicit"] else "-"
        auto = "-" if row["auto"] is None else switch_auto.fmt(row["auto"])
        effective = switch_auto.fmt(row["value"])
        moved = (not row["explicit"]) and row["value"] != switch_auto.OLD_DEFAULT[row["switch"]]
        if moved:
            changed.append(row)
        print("  %-22s %-15s %-15s %-15s %-15s %-9s %s"
              % (row["item"], row["switch"], explicit, auto, effective, row["stage"],
                 "CHANGED" if moved else ("hand" if row["explicit"] else "-")))
        if moved or row["explicit"] or row["needs_run"]:
            print("      %s" % row["reason"])
    print("  changed rows: %d" % len(changed))
    for row in changed:
        print("  CHANGED %s %s -> %s  (%s)" % (row["item"], row["switch"], switch_auto.fmt(row["value"]),
                                              row["reason"][:96]))
    return changed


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


# ---------------------------------------------------------------------------------------- targeting
# THE AFFECTED SET. A change should rebuild the rows it can reach and nothing else; every row it does not
# reach stays proven by its recorded fingerprint. The script->rows map below is DERIVED from the tables the
# pipeline dispatches with (`METHOD_SCRIPT`, the registry's `fit_method` / `sleeve_zip` / `detail_bind` /
# `openings` / `slot` keys, and the shared stages), never from a hand list that could drift.
#
# READ-ONLY GIT ONLY. `git diff` / `git show` / `git ls-files` are the only commands run here; nothing writes
# a ref, index or worktree.
BUILD_ROOTS = ("scripts/blender/", "scripts/complete-asset/", "AgentScripts/")
IGNORED_SUFFIXES = (".tmp", ".pyc", ".log", ".py~rf", ".blend1")


def _rel(path):
    """Repo-relative, forward-slashed path for a script constant (git prints that form)."""
    return os.path.relpath(os.path.abspath(path), REPO).replace("\\", "/")


def git_lines(args):
    """Read-only git output, one stripped line per element. Refuses rather than guessing when git fails."""
    proc = subprocess.run(["git", "-C", REPO] + list(args), stdout=subprocess.PIPE,
                          stderr=subprocess.PIPE)
    if proc.returncode:
        raise SystemExit("git %s failed: %s" % (" ".join(args),
                                                 proc.stderr.decode("utf-8", "replace").strip()[:400]))
    text = proc.stdout.decode("utf-8", "replace")
    return [line.strip() for line in text.splitlines() if line.strip()]


def git_show(ref, path):
    """The file's text at a commit, or "" when it did not exist there."""
    proc = subprocess.run(["git", "-C", REPO, "show", "%s:%s" % (ref, path)],
                          stdout=subprocess.PIPE, stderr=subprocess.PIPE)
    if proc.returncode:
        return ""
    return proc.stdout.decode("utf-8", "replace")


def changed_build_paths(ref):
    """Tracked changes since `ref` PLUS uncommitted/untracked work, limited to code that can build a garment.

    UNTRACKED FILES ARE NARROWED TO KNOWN BUILD PATHS. The worktree routinely holds unrelated scratch scripts
    under `scripts/blender/props/` or `AgentScripts/`; treating every one of them as a build change would turn
    every targeted run into a full build. A tracked modification is always considered; a new file is only
    considered when it is one this pipeline dispatches (or one of the registry/record/verifier files).
    """
    tracked = git_lines(["diff", "--name-only", ref, "--"])
    untracked = git_lines(["ls-files", "--others", "--exclude-standard"])
    known = {_rel(path) for path in script_reach()}
    known.update({"scripts/complete-asset/pipeline.py", "scripts/complete-asset/items.py",
                  "scripts/complete-asset/selfcheck.py", "scripts/complete-asset/garment_record.py",
                  "scripts/complete-asset/garment_records.json",
                  "scripts/complete-asset/garment_records.md"})
    out = []
    for path in tracked + [p for p in untracked if p in known]:
        path = path.replace("\\", "/").strip()
        if not path or path in out:
            continue
        if not any(path.startswith(root) for root in BUILD_ROOTS):
            continue
        if path.startswith("AgentScripts/") and not path.endswith((".py", ".ps1")):
            continue
        if path.lower().endswith(IGNORED_SUFFIXES) or "/__pycache__/" in path:
            continue
        out.append(path)
    return out


def all_rows():
    """Every registry row, resolved. Used only by targeting/self-checks, never by a run's own selection."""
    rows = []
    for name in registry.ITEMS:
        try:
            rows.append(registry.resolve(name))
        except registry.ItemError:
            continue
    return rows


def row_methods(row):
    """The fit methods a row declares (raw tuples or an already-rewritten dict both accepted)."""
    methods = set()
    for cell in (row.get("fit_method") or {}).values():
        if isinstance(cell, (tuple, list)) and cell:
            methods.add(cell[0])
        elif isinstance(cell, dict):
            methods.add(cell.get("method"))
    methods.discard(None)
    return methods


def script_reach(rows=None):
    """script path -> the item names a change to that script can reach.

    DERIVED. The method scripts come from `METHOD_SCRIPT`; the cut openers/probe from the same `slot`,
    `openings` and `cut` keys `stage_cut` branches on; the weld/bind from `detail_bind`; the sleeve-zip pass
    from the row's recorded `sleeve_zip` argv. Shared stages reach every row because every row passes
    through them. A script that is measurement-only (the timing helper) reaches no rows.
    """
    rows = all_rows() if rows is None else rows
    names = frozenset(row["source_object"] for row in rows)
    reach = {}

    def add(script, items):
        reach[script] = reach.get(script, frozenset()) | frozenset(items)

    shared = (FIT, STAGE_FIT, CUT_TRANSFER, ASSEMBLE, SKIN, DIAG_RENDER, SHEET, SWITCH_MEASURE, HASH,
              RETOPO_PROBE, SOURCE_REMESH, PROMOTE_RETOPO, FINGERPRINT)
    for script in shared:
        add(script, names)
    add(TIMING, ())
    for method, script in METHOD_SCRIPT.items():
        add(script, [row["source_object"] for row in rows if method in row_methods(row)])
    add(SLEEVE_ZIP, [row["source_object"] for row in rows if row.get("sleeve_zip")])
    add(WELD, [row["source_object"] for row in rows if row.get("detail_bind")])
    add(BIND, [row["source_object"] for row in rows
               if row.get("detail_bind") and "drape" in row_methods(row)])
    add(BIND_ATLAS, [row["source_object"] for row in rows if row.get("atlas_from_authored")])
    add(BAKE_ATLAS, [row["source_object"] for row in rows
                     if (row.get("atlas_source") or {}).get("mode") == "bake"])
    add(OPEN_CUFFS, [row["source_object"] for row in rows if row.get("slot") == "Hands"])
    add(GLOVE_TRANSFER, [row["source_object"] for row in rows if row.get("mesh_from")])
    add(OPEN_MISSING, [row["source_object"] for row in rows
                       if row.get("openings") in OPEN_MISSING_KINDS])
    add(OPENINGS_PROBE, [row["source_object"] for row in rows
                         if row.get("openings", "none") != "none"])
    for script in (REBUILD_GLOVE, GLOVE_RETOPO, GLOVE_KIT):
        add(script, [row["source_object"] for row in rows
                     if row.get("source_method") == "hand-rebuild"])
    return reach


def _canon(value):
    return json.dumps(value, sort_keys=True, default=str)


def spec_changed_rows(ref, path="scripts/complete-asset/items.py"):
    """Rows whose RESOLVED spec differs between `ref` and the working tree.

    The old registry is executed in a private namespace (items.py is pure data + pure functions, no imports),
    so this compares what a run would actually consume - slot defaults, setdefaults, overrides - not the raw
    row literals. Comments and the CATEGORIES table therefore never select a row.
    """
    old_src = git_show(ref, path)
    if not old_src:
        return set(registry.ITEMS)
    namespace = {"__name__": "items_at_%s" % re.sub(r"[^A-Za-z0-9_]", "_", ref),
                 "__file__": "<%s:%s>" % (ref, path)}
    try:
        exec(compile(old_src, "<%s:%s>" % (ref, path), "exec"), namespace)
        old_items = namespace["ITEMS"]
        old_resolve = namespace["resolve"]
    except Exception as exc:                       # noqa: BLE001 - the message is the useful part
        raise SystemExit("cannot resolve items.py at %s: %s" % (ref, exc))
    old = {}
    for name in old_items:
        try:
            old[name] = old_resolve(name)
        except Exception:                          # noqa: BLE001 - a broken historical row is not ours
            continue
    new = {row["source_object"]: row for row in all_rows()}
    changed = set()
    for name in set(old) | set(new):
        if name not in old or name not in new or _canon(old[name]) != _canon(new[name]):
            changed.add(name)
    return changed


def record_changed_rows(ref, path="scripts/complete-asset/garment_records.json"):
    """Rows whose record (fingerprint, spec, pin, good_build) differs between `ref` and the working tree.

    Returns None when the BASE blend changed, which can move every fit and therefore selects every row.
    """
    old_src = git_show(ref, path)
    try:
        new = json.load(open(os.path.join(REPO, path), encoding="utf-8"))
    except (OSError, ValueError):
        return None
    old = {}
    if old_src:
        try:
            old = json.loads(old_src)
        except ValueError:
            old = {}
    if _canon(old.get("base_blend")) != _canon(new.get("base_blend")):
        return None
    old_items = {row.get("item"): row for row in old.get("items", [])}
    new_items = {row.get("item"): row for row in new.get("items", [])}
    changed = set()
    for name in set(old_items) | set(new_items):
        a, b = old_items.get(name) or {}, new_items.get(name) or {}
        keys = ("fingerprints", "spec", "good_build", "body_builds", "fit_args", "slot")
        if any(_canon(a.get(key)) != _canon(b.get(key)) for key in keys):
            changed.add(name)
            continue
        pa = ((old.get("pins") or {}).get(name) or {}).get("build")
        pb = ((new.get("pins") or {}).get(name) or {}).get("build")
        if pa != pb:
            changed.add(name)
    return changed


def affected_set(ref):
    """(ordered item names, [(path, items, why)]) for the rows a change since `ref` can reach."""
    reach = script_reach()
    by_rel = {_rel(script): script for script in reach}
    order = list(registry.ITEMS)
    all_names = frozenset(order)
    selected, reasons = set(), []

    def add(items, path, why):
        items = set(items)
        selected.update(items)
        reasons.append((path, [name for name in order if name in items]
                        + sorted(items - set(order)), why))

    for path in changed_build_paths(ref):
        if path == "scripts/complete-asset/pipeline.py":
            add(all_names, path, "shared: pipeline orchestration/dispatch -> ALL rows")
        elif path == "scripts/complete-asset/items.py":
            add(spec_changed_rows(ref, path), path, "resolved row spec changed -> those rows")
        elif path == "scripts/complete-asset/selfcheck.py":
            reasons.append((path, [], "tests only: no build rows"))
        elif path == "scripts/complete-asset/garment_record.py":
            reasons.append((path, [], "record writer: proof only, no rebuild"))
        elif path == "scripts/complete-asset/garment_records.json":
            changed = record_changed_rows(ref, path)
            if changed is None:
                add(all_names, path, "record base blend changed -> ALL rows")
            else:
                add(changed, path, "record fingerprint/spec/pin changed -> those rows")
        elif path.startswith("scripts/complete-asset/garment_records."):
            reasons.append((path, [], "record documentation: no build rows"))
        elif path in by_rel:
            script = by_rel[path]
            items = reach[script]
            why = ("shared by every row -> ALL rows" if set(items) >= set(order)
                   else "method/key-specific -> the rows that reach this script")
            add(items, path, why)
        elif path.endswith((".py", ".ps1")):
            add(all_names, path, "unmapped build script -> ALL rows (conservative)")
        else:
            reasons.append((path, [], "not build code"))

    names = [name for name in order if name in selected]
    names += sorted(selected - set(names))
    return names, reasons


def print_affected(names, reasons, ref):
    """Print every changed file, the rows it reaches, and the union the run will build."""
    print("\n--- affected set since %s (read-only git)" % ref, flush=True)
    for path, items, why in reasons:
        print("  %-58s %-3s %s" % (path, len(items) if items else "-", why), flush=True)
        if items and len(items) <= 12:
            print("      %s" % ", ".join(items), flush=True)
    print("AFFECTED|ref=%s|items=%d|%s" % (ref, len(names), ", ".join(names)), flush=True)


def category_items(spec):
    """`--category jackets,shoes` -> the ordered, de-duplicated item list (unknown names refused)."""
    chosen, unknown = [], []
    for raw in spec.split(","):
        key = raw.strip()
        if not key:
            continue
        if key not in registry.CATEGORIES:
            unknown.append(key)
            continue
        for name in registry.CATEGORIES[key]:
            if name not in chosen:
                chosen.append(name)
    if unknown:
        raise SystemExit("unknown category %s. Known: %s"
                         % (", ".join(repr(k) for k in unknown),
                            ", ".join(sorted(registry.CATEGORIES))))
    if not chosen:
        raise SystemExit("--category named no items")
    return chosen


def print_categories(opts):
    """Say what the categories resolved to BEFORE the run, so the selection is auditable."""
    for raw in (opts.category or "").split(","):
        key = raw.strip()
        if key:
            print("CATEGORY|%s|items=%d: %s" % (key, len(registry.CATEGORIES[key]),
                                                ", ".join(registry.CATEGORIES[key])), flush=True)


def _fingerprint_json(text):
    """The last JSON object line a probe printed (Blender noise may precede it)."""
    for line in reversed((text or "").splitlines()):
        line = line.strip()
        if line.startswith("{") and line.endswith("}"):
            try:
                return json.loads(line)
            except ValueError:
                continue
    return {}


def verify_records(run, ctx):
    """Compare every BUILT cell's local SHA1 with the record; report the unbuilt rows as still proven.

    EXACT    the built object is the recorded object.
    CHANGED  it differs, and this is a TARGETED run (a subset of the registry) - the row is being fixed.
    DIFF     it differs on a full-registry proof run - nothing was meant to move.
    """
    if not ctx.fitted or not os.path.isfile(ctx.fitted):
        run.line("VERIFY_SKIP|no fitted blend to fingerprint")
        return
    records = record_rows()
    targeted = len(ctx.rows) < len(registry.ITEMS)
    cells = []
    for row in ctx.rows:
        item = row["source_object"]
        for body in run.bodies:
            tag = TAG_OF[body]
            fp = ((records.get(item) or {}).get("fingerprints") or {}).get(tag) or {}
            cells.append({"item": item, "tag": tag,
                          "object": fp.get("object") or (item + SUFFIX[body]),
                          "label": "%s_%s" % (item, tag),
                          "record": fp.get("sha1") or "",
                          "record_textures": fp.get("textures") or {}})
    log = run.log("verify-records.log")
    use_stage("probe")
    text = blender([ctx.fitted, "--python", FINGERPRINT, "--",
                    "--objects", ",".join(cell["object"] for cell in cells),
                    "--labels", ",".join(cell["label"] for cell in cells),
                    "--textures"], log)
    data = _fingerprint_json(text)
    got = data.get("objects") or {}
    counts = {"EXACT": 0, "CHANGED": 0, "DIFF": 0, "NO_RECORD": 0}
    texture_counts = {"EXACT": 0, "DIFF": 0, "NO_RECORD": 0}
    for cell in cells:
        local = (got.get(cell["label"]) or {}).get("sha1") or ""
        if not cell["record"]:
            counts["NO_RECORD"] += 1
            run.line("VERIFY|%s|NO_RECORD|no recorded fingerprint" % cell["label"])
        elif local and local == cell["record"]:
            counts["EXACT"] += 1
            run.line("VERIFY|%s|EXACT|%s" % (cell["label"], local))
        elif not local:
            counts["DIFF"] += 1
            run.line("VERIFY|%s|DIFF(unexpected)|record=%s local=object missing"
                     % (cell["label"], cell["record"]))
        elif targeted:
            counts["CHANGED"] += 1
            run.line("VERIFY|%s|CHANGED(expected)|being fixed: record=%s local=%s"
                     % (cell["label"], cell["record"], local))
        else:
            counts["DIFF"] += 1
            run.line("VERIFY|%s|DIFF(unexpected)|record=%s local=%s"
                     % (cell["label"], cell["record"], local))
        # TEXTURES ARE PROVED SEPARATELY. A mesh-EXACT cell whose material now binds different
        # bytes is a TEXTURE_DIFF, never a silent pass; the role is named.
        local_textures = (got.get(cell["label"]) or {}).get("textures") or {}
        if not cell["record_textures"]:
            texture_counts["NO_RECORD"] += 1
            run.line("TEXTURES|%s|NO_RECORD|no recorded textures" % cell["label"])
        elif record_textures.exact(cell["record_textures"], local_textures):
            texture_counts["EXACT"] += 1
            run.line("TEXTURES|%s|EXACT|%d role(s)" % (cell["label"], len(local_textures)))
        else:
            texture_counts["DIFF"] += 1
            texture_lines = record_textures.diffs(cell["item"], cell["tag"],
                                                  cell["record_textures"], local_textures)
            run.line("TEXTURES|%s|DIFF|%d role(s) differ" % (cell["label"], len(texture_lines)))
            for line in texture_lines:
                run.line(line)
    built = {row["source_object"] for row in ctx.rows}
    for name in registry.ITEMS:
        if name not in built:
            run.line("NOT_REBUILT|%s|unchanged code + recorded fingerprint" % name)
    run.gate("20 recorded fingerprints (built cells)",
             (counts["DIFF"] == 0,
              "exact=%d changed=%d diff=%d no-record=%d"
              % (counts["EXACT"], counts["CHANGED"], counts["DIFF"], counts["NO_RECORD"])))
    run.gate("21 recorded textures (built cells)",
             (texture_counts["DIFF"] == 0,
              "exact=%d diff=%d no-record=%d"
              % (texture_counts["EXACT"], texture_counts["DIFF"],
                 texture_counts["NO_RECORD"])))


# ---------------------------------------------------------------------------------------- command line
def parse_args(argv):
    p = argparse.ArgumentParser(prog="complete-asset",
                                description="Drop in an item, fit it to a UMA race, prove it with seven gates.")
    p.add_argument("--items", default="", help="comma list of SOURCE OBJECT names; each needs a registry row")
    p.add_argument("--category", default="", metavar="NAME[,NAME]",
                   help="rebuild only these categories (see items.CATEGORIES): jackets, shirts, pants, "
                        "shorts, shoes, gloves, hats/helmets, armour, backpack. Resolves to the same "
                        "--items list and is printed before the run. Exclusive with --items/--affected")
    p.add_argument("--affected", default="", metavar="REF_COMMIT",
                   help="rebuild only the rows a change since REF_COMMIT can reach (read-only git diff/show). "
                        "Method scripts reach their method's rows, a changed items.py row spec reaches that "
                        "row, shared code (pipeline.py, the equip fit, the stager, the cut, the assembler) "
                        "reaches ALL rows and says so. `--dry-run` prints the set without launching anything")
    p.add_argument("--verify-records", action="store_true",
                   help="after the fit, fingerprint every built cell and compare it with garment_records.json: "
                        "EXACT / CHANGED(expected, this row is being fixed) / DIFF(unexpected). Rows not "
                        "rebuilt print NOT_REBUILT|...|unchanged code + recorded fingerprint. Automatic for a "
                        "targeted (subset) run")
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
    p.add_argument("--remesh", default="", metavar="ITEMS",
                   help="comma list of items to FORCE a fresh Quad Remesher stage 1 even when their "
                        "_retopo matches (the library entry is never replaced without --promote-retopo)")
    p.add_argument("--promote-retopo", default="", metavar="ITEM",
                   help="write the NEXT absent build<N>.blend with ITEM's _retopo replaced by build --build's "
                        "raw remesh. Refuses unless that build's fit gate passed for the item")
    p.add_argument("--remesh-engine", default="headless", choices=["headless", "qr", "quadriflow"],
                   help="stage-1 remesh engine: 'headless' (default since A13: headless_garment.py class presets, QR for classes without one), "
                        "'qr' (Quad Remesher, GUI host) or 'quadriflow'")
    p.add_argument("--jobs", type=int, default=1, metavar="N",
                   help="overall concurrency budget (default 1 = exactly the sequential behaviour). "
                        "Each stage takes min(N, its ceiling): cut 6, method cells 6, every single-launch "
                        "stage 1. A pooled stage's Blenders share 20 // launches threads; a single-launch "
                        "stage gets no -t at all. The unit is a chain that must stay ordered (one item's "
                        "cut -> openings -> opener; one item's weld -> drape -> bind); different "
                        "items/cells are independent. Max %d." % JOBS_MAX)
    p.add_argument("--no-render", dest="render", action="store_false")
    # THE CUT PREVIEW IS A DIAGNOSTIC, OFF BY DEFAULT. `cut_transfer.py --render` draws three ortho panels
    # and stacks them into `cut-<item>.png`; no gate, report or later stage reads that file, and the four
    # Cycles PNGs were ~98 % of a cut launch (artifacts/buildperf3/REPORT.md). The blend is byte-identical
    # either way (proved by the 80/80 EXACT build). `--no-cut-preview` remains accepted for old commands.
    p.add_argument("--cut-preview", dest="cut_preview", action="store_true",
                   help="draw the per-cut preview PNG (cut_transfer.py --render). OFF by default; nothing in "
                        "the build's verdicts reads it and it is the contention that stopped the cut stage "
                        "scaling past ~3 concurrent launches")
    p.add_argument("--no-cut-preview", dest="cut_preview", action="store_false",
                   help=argparse.SUPPRESS)
    p.add_argument("--diag", default="auto", choices=["auto", "none", "all"],
                   help="four-pass material sheet per item (lit / albedo / flat / UV): 'auto' on the first race "
                        "in the plan (the two races share one map set), 'all' on every race, 'none' to skip")
    p.add_argument("--dry-run", action="store_true", help="print the plan and the gates that would run")
    p.add_argument("--force", action="store_true", help="publish even if a gate failed, and say so loudly")
    p.add_argument("--keep-builds", type=int, default=0,
                   help="delete published builds older than the last N (floor 2). 0 leaves everything alone")
    p.add_argument("--export", action="store_true",
                   help="also write the Unity manifest for this build (rows written beside the run)")
    p.add_argument("--extra-args", default="", help="extra flags passed straight to EquipClothesOnUmaBody.py")
    p.add_argument("--list", action="store_true", help="print the registry and exit")
    p.add_argument("--check", action="store_true", help="run the self-checks and exit")
    opts = p.parse_args(argv)
    # REFUSED BEFORE ANY WORK STARTS. `--jobs 1` is the pre-parallel pipeline, so the option cannot
    # change the default; 0/negative is not a smaller pool and >12 starves the user's own Blenders.
    why = jobs_error(opts.jobs)
    if why:
        p.error(why)
    return opts


def cmd_list():
    for name in sorted(registry.ITEMS):
        row = registry.resolve(name)
        flags = [k for k in ("conform", "shell-clear", "rotate-z", "route-sleeves", "sleeve-fit",
                             "shaped", "pants") if row.get(k)]
        # A boot row's fitting facts live in a dict, so the generic flag join cannot see them. Name it, or
        # `--list` shows the SWAT boot as an item with no per-item decisions at all.
        if row.get("boot_fit"):
            flags.append("boot-fit")
        print("%-12s %-8s placer=%-9s %-5s stand-off %.3f m  budget %-5d  %s"
              % (name, row["slot"], row["placer"], row["acceptance"], row["median_allowed_m"],
                 row["poly_budget"], " ".join(flags) or "-"))


def cmd_check():
    sys.path.insert(0, HERE)
    import selfcheck
    import scorecard
    code = selfcheck.main()
    print("\n-- scorecard selftest")
    passed, failed = scorecard.selftest()
    print("  scorecard: %d passed, %d failed" % (passed, failed))
    return 1 if (code or failed) else 0


def fit_passed(build_number, item):
    """Did build N's fit gate pass FOR THIS ITEM?

    The build may have fitted a dozen garments; the promote refusal is about the one whose retopo is
    being adopted. So the check is: the fit's own verdict PASS, the item appears in its verification
    lines, none of those lines say FAIL, and the `N / N checks passed` count agrees. Using the full
    `gates.gate_fit` here would refuse a passing multi-item build because its check count is not the
    one-item expectation.
    """
    report = os.path.join(CLOTHES, "build%d" % build_number, "steps", "04-fit", "report.txt")
    if not os.path.exists(report):
        return False, "build %d has no fit report (%s)" % (build_number, short(report))
    text = read(report)
    verdict = re.search(r"DONE_EQUIP\s+verdict=(\w+)", text)
    if not verdict:
        return False, "build %d's fit never finished (no DONE_EQUIP verdict)" % build_number
    if verdict.group(1) != "PASS":
        failed = re.search(r"FAILED:\s*(.+)", text)
        return False, "build %d fit verdict=%s%s" % (
            build_number, verdict.group(1), (" - " + failed.group(1).strip()[:160]) if failed else "")
    pattern = re.compile(r"\b%s_[MF]\b" % re.escape(item))
    lines = [line.strip() for line in text.splitlines() if pattern.search(line)]
    if not lines:
        return False, "build %d never fitted %s" % (build_number, item)
    failed = [line for line in lines if re.search(r"\bFAIL\b", line)]
    if failed:
        return False, "%d failed fit check(s), first: %s" % (len(failed), failed[0][:180])
    counts = re.findall(r"(\d+)\s*/\s*(\d+)\s+checks passed", text)
    if not counts or counts[-1][0] != counts[-1][1]:
        return False, "build %d fit gate did not pass its check count" % build_number
    return True, "%d %s check(s), fit %s/%s" % (len(lines), item, counts[-1][0], counts[-1][1])


def promote_settings(build_number, item, row):
    """The settings to stamp: the build's own source_clean decision, else the row's resolved value."""
    settings = retopo_reuse.row_settings(row, retopo_reuse.raw_row(item))
    notes = os.path.join(CLOTHES, "build%d" % build_number, "run-notes.txt")
    if os.path.exists(notes):
        for line in read(notes).splitlines():
            parts = line.strip().split("|")
            if (len(parts) >= 4 and parts[0] in ("SWITCH_HAND", "SWITCH_AUTO")
                    and parts[1] == item and parts[2] == "source_clean"):
                settings["source_clean"] = retopo_reuse.norm_source_clean(parts[3])
    return settings


def cmd_promote(opts):
    """`--promote-retopo <item> --build <n>`: the explicit, separate way a remesh enters the library."""
    item = opts.promote_retopo
    if str(opts.build) == "next":
        raise SystemExit("--promote-retopo needs --build <n>: the build whose fit gate passed and whose "
                         "stage-1 raw remesh should be adopted")
    try:
        number = int(opts.build)
    except ValueError:
        raise SystemExit("--build must be a number for --promote-retopo, got %r" % opts.build)
    row = registry.resolve(item)
    base = resolve_path(opts.base) if opts.base else MASTER
    if not os.path.exists(base):
        raise SystemExit("base blend not found: %s" % base)
    budget = int(row["poly_budget"])
    root = os.path.join(CLOTHES, "retopo-build%d" % number)
    raw = os.path.join(root, "work", "%s_%d.blend" % (item, budget))
    # THE FIT GATE IS CHECKED FIRST: "build 242 has no raw remesh" would hide the real reason a
    # failed build must be refused, and the raw file may well exist from an earlier attempt.
    passed, detail = fit_passed(number, item)
    if not passed:
        raise SystemExit("REFUSED: %s" % detail)
    if not os.path.exists(raw):
        raise SystemExit("build %d has no stage-1 raw remesh for %s at %s" % (number, item, short(raw)))
    target = next_absent_build()
    out = os.path.join(CLOTHES, "build%d.blend" % target)
    if os.path.exists(out):
        raise SystemExit("REFUSED: %s already exists" % out)
    padded = os.path.join(root, "work", "%s_%d_padded.blend" % (item, budget))
    settings = promote_settings(number, item, row)
    print("PROMOTE_PLAN|%s|from_build=%d|out=%s|raw=%s|fit=%s"
          % (item, number, out, raw, detail), flush=True)
    if opts.dry_run:
        print("DRY RUN - would write %s" % out, flush=True)
        return 0
    os.makedirs(RETOPO_ARTIFACTS, exist_ok=True)
    log = os.path.join(RETOPO_ARTIFACTS, "promote-%s-build%d.log" % (registry.slug(item), number))
    text = blender(["--factory-startup", "--python", PROMOTE_RETOPO, "--",
                    "--base", base, "--item", item, "--retopo", raw, "--out", out,
                    "--source-object", base_source_name(item), "--budget", str(budget),
                    "--settings", json.dumps(settings, sort_keys=True),
                    "--from-build", str(number), "--from-path", raw,
                    "--padded-path", padded if os.path.exists(padded) else "",
                    "--shipped-fit-build", str(number)], log)
    for line in text.splitlines():
        if line.startswith("PROMOTE|"):
            print(line, flush=True)
            return 0
    print("PROMOTE FAILED - see %s" % short(log), flush=True)
    return 1



class Ctx:
    """What the steps share. Artifacts live here, so a step can hand its output to the next one without the
    driver threading a dozen locals through every signature."""

    def __init__(self, opts, rows, bodies, base, extra):
        self.opts = opts
        self.rows = rows
        self.bodies = bodies
        self.base = base
        self.extra = extra
        self.jobs = max(1, int(getattr(opts, "jobs", 1)))
        self.dry = opts.dry_run
        self.padded = {}
        self.assembled = None
        self.fitted = None
        self.fit_report = None
        self.retopo = {}             # item -> probe record (retopo props + live source hash)
        self.retopo_decisions = {}   # item -> retopo_reuse.decide()

    def plan(self, stage):
        """Launches at once for `stage`, derived from `--jobs` (see `stage_jobs`)."""
        return stage_jobs(self.jobs, stage)


def main(argv):
    opts = parse_args(argv)
    # THE POOL AND THE TIMING SINK ARE PROCESS-WIDE, and they must be set before the first launch -
    # the retopo probe below is one. `--jobs 1` leaves `_JOBS` at 1, so every command stays exactly
    # the command it was before this option existed; the timing hook is off unless its env var is set.
    _JOBS[0] = opts.jobs
    _TIMING_DIR[0] = os.environ.get(TIMING_ENV) or None
    if _TIMING_DIR[0]:
        os.makedirs(_TIMING_DIR[0], exist_ok=True)
    if opts.list:
        cmd_list()
        return 0
    if opts.list_steps:
        print(steplib.describe())
        return 0
    if opts.check:
        return cmd_check()
    if opts.promote_retopo:
        return cmd_promote(opts)

    if opts.affected and (opts.items or opts.category):
        raise SystemExit("--affected is exclusive with --items/--category: name the rows one way")
    if opts.items and opts.category:
        raise SystemExit("--items and --category are exclusive: --category already resolves to an item list")

    affected_reasons = []
    if opts.affected:
        names, affected_reasons = affected_set(opts.affected)
        print_affected(names, affected_reasons, opts.affected)
        if not names:
            print("AFFECTED|ref=%s|items=0|nothing to rebuild - every row keeps its recorded fingerprint"
                  % opts.affected, flush=True)
            return 0
        if opts.dry_run:
            print("\nDRY RUN - affected set printed; nothing launched", flush=True)
            return 0
    elif opts.category:
        names = category_items(opts.category)
        print_categories(opts)
        print("  resolved --items: %s" % ", ".join(names), flush=True)
    else:
        names = [n.strip() for n in opts.items.split(",") if n.strip()]
    if not names:
        raise SystemExit("--items / --category / --affected is required (or --list / --list-steps / --check). "
                         "Known items: %s" % ", ".join(sorted(registry.ITEMS)))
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
        # REFUSE BEFORE Run/makedirs: an explicit build that already holds a staged adoption or another
        # item's assemble evidence is not a scratch folder. This is what makes the 314/315/316 collision
        # impossible to repeat; it runs even under --dry-run so the answer is the same as the real run.
        guard_ok, guard_why = build_write_guard(
            number, [row["source_object"] for row in rows],
            only_step=opts.only if mode == "only" else None)
        if not guard_ok:
            raise SystemExit(guard_why)
    elif mode == "only" and opts.base_build:
        number = opts.base_build
    else:
        number = next_build_number()
    run = Run(number, rows, bodies, dry=opts.dry_run)
    if not opts.dry_run:
        os.makedirs(run.dir, exist_ok=True)

    base = resolve_base(opts)
    if opts.base_build:
        base = os.path.join(CLOTHES, "build%d.blend" % opts.base_build)
        if not os.path.exists(base):
            raise SystemExit("--from %d: %s does not exist" % (opts.base_build, base))
    if not os.path.exists(base):
        raise SystemExit("base blend not found: %s" % base)

    extra = [a for a in opts.extra_args.split() if a]
    ctx = Ctx(opts, rows, bodies, base, extra)

    # ---- THE RETOPO PROBE. One headless read of the base, before any stage: it answers
    # "reuse / stale / none" for every row from the library's own props and the LIVE source hash, so
    # `--dry-run` prints the same table the real run will act on. `--skip-retopo` needs it too.
    if opts.dry_run or opts.skip_retopo or "source" in plan_ids:
        ctx.retopo = probe_retopo(run, ctx, rows)
        decide_retopo(ctx)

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
    if opts.jobs > 1:
        print("  jobs    : budget %d; per stage %s (single-launch stages: no -t)"
              % (opts.jobs,
                 ", ".join("%s=%d/-t%d" % (stage, stage_jobs(opts.jobs, stage),
                                           stage_threads(opts.jobs, stage) or 0)
                           for stage in ("cut", "method"))), flush=True)
    elif len(rows) > 4:
        print("  jobs    : 1 (hint: %d items selected; --jobs 6 is the measured pool for cut/method cells, "
              "and 1 is the sequential command)" % len(rows), flush=True)
    if not opts.cut_preview:
        print("  cut png : OFF by default (--cut-preview opts in); no gate or report reads it", flush=True)
    if _TIMING_DIR[0]:
        print("  timing  : %s" % short(_TIMING_DIR[0]), flush=True)
    if opts.dry_run:
        print_retopo_table(rows, ctx.retopo_decisions, base)
        print_switch_table(rows)

    # ---- the loop. A step whose precondition does not apply is SKIPPED AND SAID SO, never silently turned into
    # the previous step's output - "run to render" on a run with no new sources must not re-assemble anything.
    named_fbx = {n.strip() for n in opts.from_fbx.split(",") if n.strip()}
    # A `hand-rebuild` row needs a source just as much as a --from-fbx one: its mesh has to be retopo'd and
    # re-UV'd before `cut` can read a padded blend. Leaving it out of this list made `--only source` skip the
    # step with "no --from-fbx item needs a new source" - a reason that stopped being true.
    new_rows = [r for r in rows
                if r["source_object"] in named_fbx or r.get("source_method") == "hand-rebuild"]
    # A REBUILT GARMENT HAS NOTHING TO CUT. `cut` exists to open apertures that a Quad Remesher sealed shut
    # (the boots' ankle disks, the armour's neck fill). The hand-rebuilt glove is generated as an open shell
    # with its two cuffs already boundary loops - measured on build 76: "decision applied to 0 quads
    # (seals=2 fills=0)", i.e. the decision was made and there was no geometry for it to act on. So the step
    # is skipped and `assemble` reads the padded blends directly.
    uncuttable = all(r.get("source_method") == "hand-rebuild" for r in rows)
    for step in plan:
        reason = None
        if step.id == "source" and not new_rows:
            reason = "no --from-fbx item needs a new source"
        elif step.id == "cut" and uncuttable:
            reason = "hand-rebuild sources arrive open: no closing patch to cut"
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
            # `--skip-retopo` IS NO LONGER "NEWEST retopo-build FOLDER WINS". After the QuadriFlow
            # (255) and QuadWild (259) bake-offs that picked a rejected experiment mesh. It now
            # reuses the base's approved `_retopo`, or the manifest's `padded_path` after proving
            # the build is not an experiment - see `stage_source_skip_retopo`.
            stage_source_skip_retopo(run, ctx)
        else:
            # Resolve the input FIRST. A step that starts part-way through has to find its predecessor's
            # artifact on disk, and refusing here is cheaper than discovering it inside Blender.
            if step.id == "assemble" and uncuttable and ctx.padded:
                pass        # the cut step was skipped on purpose: assemble reads the padded sources
            else:
                resolve_read(step, run, ctx)
            STAGE[step.id](run, ctx)

        # The incremental proof is a gate on the FIT, not a step: it compares the base against what the fit
        # produced, so it has to run while the fit's folder is still the current one.
        if step.id == "fit" and opts.base_build and not ctx.dry and ctx.fitted:
            if os.path.exists(ctx.fitted):
                print("\n--- incremental proof", flush=True)
                touched = ["%s%s" % (r["source_object"], SUFFIX[t]) for r in rows for t in bodies]
                stage_incremental(run, base, ctx.fitted, touched)

    # ---- THE TARGETED PROOF. A subset run proves itself automatically: every built cell is compared with
    # its recorded local SHA1, and every row it did not reach is named as still proven. A full-registry run
    # is a reference proof, so it only fingerprints when asked (`--verify-records`).
    targeted = len(rows) < len(registry.ITEMS)
    if not opts.dry_run and (opts.verify_records or targeted) and "fit" in run.ran:
        print("\n--- recorded fingerprints", flush=True)
        verify_records(run, ctx)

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

    # THE BUILD'S RUN NOTES, written before either exit path so a stopped run keeps its decisions.
    notes_path = write_run_notes(run)
    if notes_path:
        print("  run notes: %s" % short(notes_path), flush=True)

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
