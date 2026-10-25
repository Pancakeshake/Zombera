"""The step catalogue: every stage the pipeline can run, in order, and whether it exists yet.

WHY THIS IS ITS OWN FILE. The panel's dropdown, the driver's `--until`/`--only`, the publish rule and the
per-step evidence folders all have to agree about the same ordered list. Two copies of that list is how a
dropdown entry silently runs nothing - so there is one, here, and both sides read it.

A STEP THAT IS NOT BUILT IS STILL LISTED. `cut` is the operation this project spent the longest on, and it is
the one somebody will reach for first. Hiding it makes the dropdown look complete while the thing they want is
missing; listing it with `implemented=False` and a reason turns that into one line of text they can act on.
Selecting an unbuilt step REFUSES with that reason - it never runs something else in its place.
"""

import os


class StepError(Exception):
    """An unknown, unavailable or unselectable step. Raised before any process starts."""


class Step:
    def __init__(self, id, label, number, reads, writes, implemented=True, only_ok=True,
                 why_not="", blurb="", evidence=()):
        self.id = id
        self.label = label
        self.number = number
        self.reads = reads
        self.writes = writes
        self.implemented = implemented
        self.only_ok = only_ok
        self.why_not = why_not
        self.blurb = blurb
        self.evidence = evidence      # what this step leaves behind, for the panel's Open Folder

    def __repr__(self):
        return "<Step %d %s%s>" % (self.number, self.id, "" if self.implemented else " (not built)")


# The order is the pipeline. SOURCE IS FIRST AND CUT IS SECOND - it used to be the other way round, and the reason
# it changed is a measurement rather than a preference:
#
#   * `cut` needs the retopo as its BASE. A quad field gives a boundary that follows the mesh flow; the authored
#     triangles give a ragged intersection. Cutting the retopo is what makes the edge look made.
#   * the retopo needs the AUTHORED mesh as its DECIDING SURFACE. Quad Remesher destroys the features the rules
#     read: measured on the same five garments, the boot's ankle disks fall from roundness 0.942 to 0.630, the
#     glove circles from 0.907 to 0.787, and the armour's neck fill stops being a separate piece at all. Cutting
#     after retopo with the same rules removes 64 faces instead of 169.
#
# So the two halves are split by which mesh is trustworthy for what: `source` produces the quad field, and `cut`
# decides on the authored mesh and transports that decision onto the quad field (`cut_transfer.py`). Neither step
# can do the other's job, which is why the order is a fact about the rules rather than a workflow preference.
#
# Everything downstream consumes the CUT retopo, so the openings the cut makes are the openings that ship.
#
# THERE IS NO `cap` STEP ANY MORE, because cap is a CUT - the word was being used for two opposite operations.
# A CLOSING PATCH is a flat surface sealing a tube (the boot's ankle disk); opening the boot is deleting it, which
# is a cut. Capping, in the other sense, means bridging two rims into one edge - which is the other DIRECTION of
# the same decision, made on the same mesh at the same moment, so it belongs inside `cut` and not after it:
#
#     cut --open  <patch ids>   delete a closing patch, or slice        (built)
#     cut --close <rim ids>     bridge two concentric rims into one     (not built)
#
# NUMBERS ARE RENUMBERED TO MATCH THE ORDER. A step's number is also its evidence folder name, so the folders on
# disk from earlier runs keep their old names and new runs write new ones - that is the cost of the order being
# visible in the folder list rather than something a reader has to know.
STEPS = [
    Step("source", "1 · Source — retopo, bake, pad", 1, reads="base", writes="padded blends",
         blurb="Two routes, chosen per item by items.py `source_method`. Default: Quad Remesher + bake + gain "
               "+ pad, one item at a time, needs --from-fbx and a GUI host. `hand-rebuild` (the gloves): the "
               "mesh already exists on the body, so retopo_glove.py recovers its quad flow, cuts loops at the "
               "finger joints and re-UVs it - the same padded contract, no remesher. That route is PER RACE, so "
               "a --race both source run is refused instead of silently sharing one hand.",
         evidence=("log",)),
    Step("cut", "2 · Cut — openings, decided on the SOURCE, applied to the RETOPO", 2, reads="padded",
         writes="cut retopo blends + report + images",
         blurb="The one place openings are decided, in both directions: --open removes a closing patch or the "
               "interior of a fill piece; --close bridges rims. The decision is measured on the authored mesh, "
               "where the features still exist, and transported onto each quad field by projection.",
         evidence=("log", "report", "images")),
    # ASSEMBLE READS THE CUT, NOT THE PADDED RETOPO. It used to read `padded`, and the fit falls back to the base
    # when assemble is skipped - which it was whenever no --from-fbx source arrived. The effect was a run that cut
    # every garment, wrote the cut blends into its own step folder, and then fitted the UN-CUT master: the cut was
    # evidence and never an input. Reading `cut` removes the fallback that silently meant "the base".
    Step("assemble", "3 · Assemble — swap CUT objects in", 3, reads="cut", writes="assembled.blend",
         blurb="Append the CUT retopo objects into a copy of the base. The fit reads this, not the base.",
         evidence=("log", "assembled.blend")),
    Step("fit", "4 · Fit — EquipClothesOnUmaBody", 4, reads="assembled", writes="fitted.blend",
         blurb="Place, clear, conform, weight and verify. The seven gates apply here.",
         evidence=("log", "fit report", "images")),
    Step("skin", "5 · Skin — female repaint", 5, reads="fitted", writes="fitted.blend (in place)",
         blurb="All seven female slots to Skin_Pink, so both bodies read the same in a render.",
         evidence=("log",)),
    Step("render", "6 · Render — proof sheets", 6, reads="fitted",
         writes="front/three_quarter/back PNG + a four-pass diag per item",
         blurb="One body-framed sheet per race. Framed on the BODY, so two builds are framed identically. Also "
               "one labelled 2x2 per item - lit / albedo only / flat grey / UV checker - which is the only way "
               "to tell a painted patch from a shading one from a UV one.",
         evidence=("log", "images")),
    Step("publish", "7 · Publish — take the deliverable name", 7, reads="fitted",
         writes="clothes-fit/build<N>.blend", only_ok=False,
         blurb="Atomic move onto build<N>. Only happens at the end of a FULL run, and only if every gate passed.",
         evidence=("log",)),
    Step("export", "8 · Export — FBX + texture set for Unity", 8, reads="fitted", writes="<Item>.fbx + maps",
         implemented=False, only_ok=False,
         why_not="not built. `export` is still done by scripts/blender/ExportShirtShellToBody.py and the "
                 "outfit-set manifest, which is why the manifest's FBX column reads PENDING. This step exists so "
                 "that gap is visible in the catalogue instead of being a note in the README.",
         evidence=("log",)),
]

_BY_ID = {step.id: step for step in STEPS}

MODES = ("all", "until", "only")


def by_id(step_id):
    step = _BY_ID.get(step_id)
    if step is None:
        raise StepError("no step %r. Steps are: %s" % (step_id, ", ".join(s.id for s in STEPS)))
    return step


def ids():
    return [step.id for step in STEPS]


def describe():
    """One line per step for `--list-steps` and the README."""
    out = []
    for step in STEPS:
        status = "ready" if step.implemented else "NOT BUILT"
        out.append("%-9s %-44s %-9s reads=%-9s -> %s"
                   % (step.id, step.label, status, step.reads, step.writes))
        if not step.implemented:
            out.append("          %s" % step.why_not)
    return "\n".join(out)


def select(mode, step_id=None):
    """The ordered steps to run. Raises StepError rather than returning a partial or substituted plan.

    `all`   - every implemented step
    `until` - from the first step THROUGH `step_id` inclusive
    `only`  - just `step_id`, for iterating one operation against a base that already exists

    POSITION IN THE LIST DECIDES, NOT THE NUMBER. A step's number is its evidence-folder name and is allowed to
    disagree with the run order (it does not today, but tying "up to X" to a folder name would make a renumbering
    silently change which steps run). So `until` takes the HEAD SLICE up to the step's index.

    A step that is not built stops the selection, in every mode, instead of being skipped: `--until export` and
    `--only export` both refuse, because "run the pipeline up to export" must not quietly mean "run up to publish
    and pretend that was the export".
    """
    if mode not in MODES:
        raise StepError("mode %r; must be one of %s" % (mode, ", ".join(MODES)))
    if mode == "all":
        return [step for step in STEPS if step.implemented]

    if not step_id:
        raise StepError("--%s needs a step. Steps are: %s" % (mode, ", ".join(ids())))
    step = by_id(step_id)
    if not step.implemented:
        raise StepError("step %r is not available: %s" % (step.id, step.why_not))
    if mode == "until":
        return [candidate for candidate in STEPS[:STEPS.index(step) + 1] if candidate.implemented]
    if not step.only_ok:
        raise StepError("step %r cannot be run on its own: it is the end of a full run, not an operation. "
                        "Use --until %s instead" % (step.id, step.id))
    return [step]


def run_dir(root, number):
    return os.path.join(root, "steps")


def step_dir(run_root, step):
    """`<run>/steps/05-fit/` - stable, numbered, and the only place a step's evidence lives."""
    return os.path.join(run_root, "steps", "%02d-%s" % (step.number, step.id))
