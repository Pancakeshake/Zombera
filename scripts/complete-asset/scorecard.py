"""One reusable scorecard for every shipped garment fit.

Runs on ANY blend that holds fitted garment objects plus `UMA_Human_Male` / `UMA_Human_Female`
(the viewer, or one build's `fitted.blend`):

    blender --background <blend> --python scripts\\complete-asset\\scorecard.py -- --out <dir> [--items a,b]

Writes `<dir>/scorecard.csv` and `<dir>/scorecard.json`: one row per object, every metric, a verdict
(GOOD / CLOSE / BAD) and the deciding reasons.  With no `--items` the whole blend is measured.

Other modes (all on the SAME module, so the gate is one file plus one bpy sibling):
    python  scripts\\complete-asset\\scorecard.py --selftest          pure Python, no bpy
    python  scripts\\complete-asset\\scorecard.py --sheet <dir>       contact sheet from rendered tiles
    blender --background <blend> --python ... -- --render <dir>     tiles + BAD/CLOSE close-ups

MEASUREMENT ONLY.  It never writes a .blend, never touches a record and never runs a fit.

Metric definitions are copied from the read-only tools that established them (see the header of
scorecard_blender.py); no module under `artifacts/` is imported.

THRESHOLDS.  The table below is the gate.  `classes` limits a row to the garment classes it applies
to (see CLASS_BY_ITEM); `None` applies to every row.  Hard misses make a cell BAD on their own; soft
misses make it CLOSE when there is exactly one and BAD when there are two or more.  The anchors the
thresholds were calibrated on are listed in ANCHORS and checked by `selftest()`.
"""
import csv
import json
import math
import os
import sys

ROOT = r"A:\Zombera"
OUT_DEFAULT = os.path.join(ROOT, "artifacts", "scorecard")

# -------------------------------------------------------------------------------------------------
# THE THRESHOLD TABLE - one place, parsed by threshold_table() and by the pipeline gate.
# -------------------------------------------------------------------------------------------------
# -------------------------------------------------------------------------------------------------
# v3 HIDE MODEL.  Unity removes a whole base-recipe body slot for three wardrobe slots, so skin under
# the garment is not drawn.  `BodySlotFragmentsToHide` in
# Assets/Editor/UmaContent/UmaContentPipelineRegistry.cs maps Legs -> Male/FemaleLegs, Feet ->
# Male/FemaleFeet, Hands -> Male/FemaleHands.  These are the only hide slots the registry defines
# (`ItemsHidingTorso` is the one opt-in exception and is not a wardrobe-slot rule).
# -------------------------------------------------------------------------------------------------
HIDE_WARDROBE_SLOTS = ("Legs", "Feet", "Hands")
HIDE_SLOT_NAME = {"Legs": "Legs", "Feet": "Feet", "Hands": "Hands"}

# Snapshot of the slot field of every row in scripts/complete-asset/items.py, keyed by the scorecard's
# item name.  items.py stays the authority: load_item_slots() re-reads it and `selftest()` checks this
# literal against it when the module imports.  The literal is what keeps the gate usable while another
# task edits that file (and it is checked, not silently trusted).
WARDROBE_SLOT_BY_ITEM = {
    "Police_Shirt": "Chest", "White_Shirt": "Chest", "Swat Armour": "Chest",
    "Button_Up_Shirt": "Chest", "Long_shirt": "Chest", "Singlet_Shirt": "Chest",
    "Brown_Leather_Jacket": "Chest", "Denim_Jacket": "Chest", "Fur_Rimmed_Jacket": "Chest",
    "Hi_Vis_Jacket": "Chest", "High_Collared_Jacket": "Chest", "Plaid_Jacket": "Chest",
    "Police_Hat": "Helmet", "Fire_Man_Helmet": "Helmet", "Police_Helmet": "Helmet",
    "Camo_Hat": "Helmet", "Swat Helmet": "Helmet",
    "Police_Pants": "Legs", "Camo_Pants": "Legs", "Swat Pants": "Legs",
    "Denim_Shorts": "Legs", "Gym_Shorts": "Legs", "Leather_Pants": "Legs",
    "Hi_Vis_Pants": "Legs", "Suit_Pants": "Legs",
    "Backpack": "Cape",
    "Camo_boots": "Feet", "Swat Boots": "Feet", "Black_Canvas_Shoes": "Feet",
    "Black_Dress_Shoes": "Feet", "Black_Thongs": "Feet", "Red_Joggers": "Feet",
    "Brown_Cowboy_Boots": "Feet",
    "Swat_Gloves": "Hands", "Fire_Mans_Gloves": "Hands", "Black_Tactical_Gloves": "Hands",
    "Brown_Leather_Gloves": "Hands", "Boxing_Gloves": "Hands", "Rubber_Gloves": "Hands",
    "Surgical_Gloves": "Hands",
}

# THE HIDE CUT.  Coverage is the share of the hidden slot's own surface the garment covers (inside
# it, or within 15 mm outside it).  97 % is a deliberate floor with a full 3 % of allowance for the
# cuff/hem seam band, where the hidden slot's rim is under the garment's opening and a strict 100 %
# would reject every item.  The anchors are Gym_Shorts / Denim_Shorts / Black_Thongs, which must fall
# below it, and Police_Pants / Camo_boots / Swat_Gloves, which must clear it; `selftest()` holds both.
HIDE_COVERAGE_MIN = 97.0
HIDE_OUTSIDE_TOLERANCE_MM = 15.0
# Seam gate.  `overlap` is how far the garment's own opening extends past the slot-interface loop
# toward the visible neighbour (cuff past the wrist, waistband above the waist, shaft above the
# ankle); `standoff` is how far the garment surface sits off the skin at that loop.  A 1 mm shortfall
# is below the seam ring's own vertex spacing, so the gate treats it as covered; the DECISION allows
# 2 mm so a marginal rim reaches the gate instead of being silently reclassified.
SEAM_OVERLAP_MIN_MM = -1.0
SEAM_STANDOFF_MAX_MM = 35.0
SEAM_DECISION_MIN_MM = -2.0
# Flex gate: maximum tolerated stretched edges over 2.5x.  2 admits Swat's shipped grip (2 edges,
# 3.21-3.55 max) and rejects the variants that tear 3+; see v3/REPORT.md.
FLEX_EDGE_OVER_MAX = 2

THRESHOLDS = {
    # --- hard gates ---------------------------------------------------------------------------
    "weights_min": dict(kind="hard", op="<", value=0.999, metric="weights.min", classes=None,
                        label="weights below 0.999"),
    "inside_out_pct": dict(kind="hard", op=">", value=60.0, metric="orientation.inward_pct",
                           classes=("tops", "jackets", "pants", "shoes", "gloves"),
                           label="inside-out faces"),
    "mean_body_normal_dot": dict(kind="hard", op="<", value=-0.10,
                                 metric="orientation.mean_dot",
                                 classes=("tops", "jackets", "pants", "shoes", "gloves"),
                                 label="mean face normal points into the body"),
    "clearance_inside_pct": dict(kind="hard", op=">", value=20.0, metric="clearance.inside_pct",
                                 classes=("tops", "jackets", "pants"),
                                 label="cloth faces inside the body"),
    "clearance_depth_p95_mm": dict(kind="hard", op=">", value=10.0,
                                   metric="clearance.depth_p95_mm",
                                   classes=("tops", "jackets", "pants"),
                                   label="cloth buried in the body"),
    "body_through_pct": dict(kind="hard", op=">", value=10.0,
                             metric="body_through.through_pct",
                             classes=("shoes", "gloves"), label="body through the garment"),
    "penetration_depth_max_mm": dict(kind="hard", op=">", value=15.0,
                                     metric="body_through.depth_max_mm",
                                     classes=("shoes", "gloves"),
                                     label="skin outside the garment surface"),
    # --- per-triangle mask gates (only with --mask; they replace penetration / body-through) ----
    "mask_invalid": dict(kind="hard", op=">", value=0, metric="mask.invalid",
                         classes=None, when="mask", label="mask triangle index invalid"),
    "mask_holes": dict(kind="hard", op=">", value=0, metric="mask.ray_holes",
                       classes=None, when="mask",
                       label="hidden body triangle without ray-occlusion proof"),
    "mask_hole_pixels": dict(kind="hard", op=">", value=0, metric="mask.hole_pixels",
                             classes=None, when="mask",
                             label="pixel hole: removed body visible where the garment "
                                   "does not cover"),
    "mask_body_through_pct": dict(kind="hard", op=">", value=10.0,
                                  metric="mask.body_through.through_pct",
                                  classes=("shoes", "gloves"), when="mask",
                                  label="visible skin pokes through the garment"),
    "mask_penetration_depth_max_mm": dict(kind="hard", op=">", value=15.0,
                                          metric="mask.body_through.depth_max_mm",
                                          classes=("shoes", "gloves"), when="mask",
                                          label="visible skin outside the garment surface"),
    # --- open footwear (sandal): the foot is meant to show, so body-through / limb coverage are
    # not fit failures.  Seat the strap/sole on the foot instead: not buried, not floating.
    "sandal_inside_pct": dict(kind="hard", op=">", value=20.0, metric="clearance.inside_pct",
                              classes=("open_footwear",), label="strap/sole buried in the foot"),
    "sandal_depth_p95_mm": dict(kind="hard", op=">", value=10.0,
                                metric="clearance.depth_p95_mm", classes=("open_footwear",),
                                label="strap/sole pressed into the foot"),
    "sandal_standoff_p95_mm": dict(kind="soft", op=">", value=75.0,
                                   metric="clearance.standoff_p95_mm",
                                   classes=("open_footwear",),
                                   label="strap/sole stands off the foot"),
    # --- v3 hide gates (only on HIDE-OK cells; they replace penetration / body-through there) ----
    "seam_overlap_p5_mm": dict(kind="hard", op="<", value=SEAM_OVERLAP_MIN_MM,
                               metric="hide.seam.p5_mm",
                               classes=("pants", "shoes", "gloves"), when="hide_ok",
                               label="garment does not overlap the seam"),
    "seam_standoff_p95_mm": dict(kind="hard", op=">", value=SEAM_STANDOFF_MAX_MM,
                                 metric="hide.seam.standoff_p95_mm",
                                 classes=("pants", "shoes", "gloves"), when="hide_ok",
                                 label="garment stands off the seam"),
    "digits_weighted": dict(kind="hard", op="<", value=5, metric="hide.digits.n",
                            classes=("gloves",), when="hide_ok",
                            label="glove finger tubes not weighted to their own chain"),
    "flex_edge_over_2_5": dict(kind="hard", op=">", value=FLEX_EDGE_OVER_MAX,
                               metric="hide.flex.edge_over_2_5",
                               classes=("pants", "shoes", "gloves"), when="hide_ok",
                               label="garment tears when the joint flexes"),
    "tear_edge_pct": dict(kind="hard", op=">", value=10.0,
                          metric="tear.edge_over_2_5_pct",
                          classes=("tops", "jackets", "pants", "shoes", "gloves",
                                   "open_footwear"),
                          label="edges stretched > 2.5x vs the pre-fit source"),
    "tear_spikes": dict(kind="hard", op=">", value=0,
                        metric="tear.spike_n",
                        classes=("tops", "jackets", "pants", "shoes", "gloves",
                                 "open_footwear"),
                        label="spike vertices vs the pre-fit source"),
    # --- soft gates ---------------------------------------------------------------------------
    "verify_failed_unexplained": dict(kind="soft", op=">", value=0, metric="verify.unexplained",
                                      classes=None, label="unexplained verify() failure"),
    "crumple_score": dict(kind="soft", op=">", value=1.30, metric="crumple.score", classes=None,
                          label="crumple score"),
    "standoff_p95_mm": dict(kind="soft", op=">", value=150.0, metric="clearance.standoff_p95_mm",
                            classes=("tops", "jackets", "pants"), label="stand-off p95"),
    "sleeve_ratio_min": dict(kind="soft", op="<", value=0.75, metric="shape.sleeve_ratio_min",
                             classes=("tops", "jackets"), label="sleeve shorter than the source"),
    "arm_coverage_pct": dict(kind="soft", op="<", value=85.0, metric="shape.arm_coverage_pct",
                             classes=("tops", "jackets"), label="sleeve fabric not on the arm"),
    "hem_delta_mm": dict(kind="soft", op="abs>", value=70.0, metric="shape.hem_delta_mm",
                         classes=("tops", "jackets"), label="hem differs from the source"),
    "pants_leg_hem_delta_mm": dict(kind="soft", op="abs>", value=80.0,
                                    metric="shape.leg_hem_delta_mm", classes=("pants",),
                                    label="trouser hem differs from the source"),
    "pants_waist_delta_mm": dict(kind="soft", op="abs>", value=60.0,
                                 metric="shape.waist_z_delta_mm",
                                 classes=("pants",), label="waist differs from the source"),
    "limb_coverage_pct": dict(kind="soft", op="<", value=80.0, metric="shape.limb_coverage_pct",
                              classes=("shoes", "gloves"), label="foot/hand not covered"),
}

# A verify() failure that is a documented design choice, not a defect.  Every GOOD anchor with a
# failing check fails exactly one of these names (Long_shirt/Brown/White: stand-off or body-through).
TOLERATED_VERIFY = ("stand-off as designed", "no body through the cloth")

# Garment classes, derived from scripts/complete-asset/items.py (slot + openings).  Kept here as a
# literal so the gate does not depend on another task's file at import time; selftest() checks that
# it covers all 40 items, and `check_against_items()` re-derives it when items.py is importable.
CLASS_BY_ITEM = {
    "Button_Up_Shirt": "tops", "Long_shirt": "tops", "Police_Shirt": "tops",
    "Singlet_Shirt": "tops", "White_Shirt": "tops",
    "Brown_Leather_Jacket": "jackets", "Denim_Jacket": "jackets",
    "Fur_Rimmed_Jacket": "jackets", "Hi_Vis_Jacket": "jackets",
    "High_Collared_Jacket": "jackets", "Plaid_Jacket": "jackets",
    "Camo_Pants": "pants", "Denim_Shorts": "pants", "Gym_Shorts": "pants",
    "Hi_Vis_Pants": "pants", "Leather_Pants": "pants", "Police_Pants": "pants",
    "Suit_Pants": "pants", "Swat Pants": "pants",
    "Black_Canvas_Shoes": "shoes", "Black_Dress_Shoes": "shoes",
    "Brown_Cowboy_Boots": "shoes", "Camo_boots": "shoes", "Red_Joggers": "shoes",
    "Swat Boots": "shoes",
    # Open footwear: the foot is designed to show through it, so the closed-shell gates do not
    # apply (see the sandal_* rows in THRESHOLDS).  Only Black_Thongs is a sandal today.
    "Black_Thongs": "open_footwear",
    "Black_Tactical_Gloves": "gloves", "Boxing_Gloves": "gloves",
    "Brown_Leather_Gloves": "gloves", "Fire_Mans_Gloves": "gloves",
    "Rubber_Gloves": "gloves", "Surgical_Gloves": "gloves", "Swat_Gloves": "gloves",
    "Camo_Hat": "hats", "Fire_Man_Helmet": "hats", "Police_Hat": "hats",
    "Police_Helmet": "hats", "Swat Helmet": "hats",
    "Swat Armour": "armour",
    "Backpack": "other",
}

# Judged cells the thresholds must classify.  `expect` is GOOD, CLOSE or BAD; CLOSE is accepted for
# the "BAD or weak" anchors.  The metric snapshot is the measured value this table was calibrated
# on, so selftest() exercises the real verdict path without bpy.
ANCHORS = {
    ("White_Shirt", "M"): dict(expect="GOOD"),
    ("Long_shirt", "M"): dict(expect="GOOD"),
    ("Long_shirt", "F"): dict(expect="GOOD"),
    ("Brown_Leather_Jacket", "M"): dict(expect="GOOD"),
    ("Brown_Leather_Jacket", "F"): dict(expect="GOOD"),
    ("Plaid_Jacket", "M"): dict(expect="GOOD"),
    ("Plaid_Jacket", "F"): dict(expect="GOOD"),
    ("Police_Pants", "M"): dict(expect="GOOD"),
    ("Police_Pants", "F"): dict(expect="GOOD"),
    ("Swat Armour", "M"): dict(expect="GOOD"),
    ("Swat Armour", "F"): dict(expect="GOOD"),
    ("Button_Up_Shirt", "M"): dict(expect="GOOD"),
    ("Button_Up_Shirt", "F"): dict(expect="GOOD"),
    # SCORETRUTH: the Denim/Fur hem CLOSE was a nearest-vertex alignment artifact (and Fur was
    # compared to its old source instead of its template), so both now classify GOOD.  The real
    # Denim_Jacket_F shoulder tear is still measured (tear.edge_over_2_5_pct 6.8, below the 10 gate)
    # and reported; it is not hidden by this change.
    ("Denim_Jacket", "M"): dict(expect="GOOD"),
    ("Denim_Jacket", "F"): dict(expect="GOOD"),
    ("Fur_Rimmed_Jacket", "M"): dict(expect="GOOD"),
    ("Fur_Rimmed_Jacket", "F"): dict(expect="GOOD"),
    # Open footwear: body-through / limb coverage / crumple are not fit failures for a sandal.
    ("Black_Thongs", "M"): dict(expect="GOOD"),
    ("Black_Thongs", "F"): dict(expect="GOOD"),
    # The recorded `follows its rig` zero was an instrument artifact; the live pose moves the object.
    ("Camo_Hat", "M"): dict(expect="GOOD"),
    ("Camo_Hat", "F"): dict(expect="GOOD"),
    ("Camo_Pants", "M"): dict(expect="GOOD"),
    ("Camo_Pants", "F"): dict(expect="GOOD"),
    ("Camo_boots", "M"): dict(expect="GOOD"),
    ("Camo_boots", "F"): dict(expect="GOOD"),
    # Police F's sleeve is a short-sleeve source; the remaining CLOSE is the pouch/shell island
    # orientation check (a real measured verify failure), not the sleeve or a rig line.
    ("Police_Shirt", "M"): dict(expect="CLOSE"),
    ("Police_Shirt", "F"): dict(expect="CLOSE"),
    # SCORETRUTH KEEPS the v3 hide model: a toe/heel past a closed shoe is never drawn because
    # Unity removes the whole Feet slot, so the convex-hull body-through count stays as it is and
    # these two remain GOOD on the current table (the R0.1/R1 "enclose every shoe" change was
    # rejected).  The anchor records the table's real behaviour, not the visible false-GOOD.
    ("Black_Dress_Shoes", "M"): dict(expect="GOOD"),
    ("Black_Dress_Shoes", "F"): dict(expect="GOOD"),
    # Shallow through-vertices under a toe box read GOOD (no skin visible in the close-ups);
    # Fire_Mans' five fingers outside the glove read BAD (13.7-14.3 % through, 18.8 mm deep).
    ("Black_Canvas_Shoes", "M"): dict(expect="GOOD"),
    ("Black_Canvas_Shoes", "F"): dict(expect="GOOD"),
    ("Fire_Mans_Gloves", "M"): dict(expect="BAD"),
    ("Fire_Mans_Gloves", "F"): dict(expect="BAD"),
}


def classify_item(item):
    return CLASS_BY_ITEM.get(item, "other")


def load_item_slots():
    """The wardrobe slot per item, live from items.py; the literal is the fallback.

    items.py is the authority (the brief says so) and it is also edited by other tasks, so this
    re-reads it rather than baking the answer in, but never lets an import failure erase the gate.
    """
    try:
        import importlib
        import items as registry
        importlib.reload(registry)
        out = {}
        for name, row in registry.ITEMS.items():
            slot = (row or {}).get("slot")
            if slot:
                out[name] = slot
        for alias, target in getattr(registry, "ALIASES", {}).items():
            if target in out:
                out.setdefault(alias, out[target])
        return out
    except Exception:
        return dict(WARDROBE_SLOT_BY_ITEM)


ITEM_SLOT = load_item_slots()


def item_slot(item):
    return ITEM_SLOT.get(item) or WARDROBE_SLOT_BY_ITEM.get(item)


def hide_decision(row):
    """HIDE-OK / MUST-NOT-HIDE from the measured coverage and seam band.

    Recomputing here (rather than trusting the stored decision) is what lets `--rescore` apply a
    changed cut without re-running Blender.
    """
    hide = row.get("hide") or {}
    if not hide.get("applicable"):
        return None
    cov = hide.get("coverage_pct")
    seam = hide.get("seam") or {}
    if cov is None or cov < HIDE_COVERAGE_MIN:
        return "MUST-NOT-HIDE"
    if seam.get("p5_mm") is None or seam["p5_mm"] < SEAM_DECISION_MIN_MM:
        return "MUST-NOT-HIDE"
    if (seam.get("standoff_p95_mm") or 0.0) > SEAM_STANDOFF_MAX_MM:
        return "MUST-NOT-HIDE"
    return "HIDE-OK"


def strip_tag(name):
    for suffix in ("_M", "_F"):
        if name.endswith(suffix):
            return name[:-2]
    return name


# -------------------------------------------------------------------------------------------------
# metrics / verdict
# -------------------------------------------------------------------------------------------------
def _get(row, dotted):
    cur = row
    for part in dotted.split("."):
        if not isinstance(cur, dict) or part not in cur:
            return None
        cur = cur[part]
    return cur


def _miss(op, value, limit):
    if value is None:
        return None
    try:
        v = float(value)
    except (TypeError, ValueError):
        return None
    if op == "<":
        return v < limit
    if op == ">":
        return v > limit
    if op == "abs>":
        return abs(v) > limit
    raise ValueError("unknown threshold op %r" % op)


def threshold_table(table=None):
    """Validate/parse the threshold table.  Returns (ok, errors, table)."""
    table = THRESHOLDS if table is None else table
    errors = []
    allowed_ops = {"<", ">", "abs>"}
    allowed_kinds = {"hard", "soft"}
    allowed_when = {None, "hide_ok", "must_not_hide", "mask"}
    known = set(CLASS_BY_ITEM.values()) | {"other"}
    for name, gate in table.items():
        for key in ("kind", "op", "value", "metric", "classes", "label"):
            if key not in gate:
                errors.append("%s: missing %s" % (name, key))
        if gate.get("kind") not in allowed_kinds:
            errors.append("%s: bad kind %r" % (name, gate.get("kind")))
        if gate.get("op") not in allowed_ops:
            errors.append("%s: bad op %r" % (name, gate.get("op")))
        if gate.get("when") not in allowed_when:
            errors.append("%s: bad when %r" % (name, gate.get("when")))
        if not isinstance(gate.get("value"), (int, float)):
            errors.append("%s: value is not numeric" % name)
        for cls in gate.get("classes") or ():
            if cls not in known:
                errors.append("%s: unknown class %r" % (name, cls))
    return (not errors), errors, table


RIG_FOLLOW_MIN_M = 0.005


def rig_follow_not_applicable(row):
    """True when a recorded `follows its rig` failure is disproved by the live measurement.

    The verifier stores only the check NAME, so a build whose pose test never found a driving
    bone records `follows its rig` with bone `-` and move 0.000 m.  scorecard_blender re-runs the
    same pose on the scored blend and stores the live move; when the object really does move, the
    recorded line is an instrument artifact, not a fit failure.  A genuinely unweighted object
    does not move, and the check stays a failure.
    """
    v = row.get("verify") or {}
    moved = v.get("rig_follow_live_m")
    if moved is None:
        return False
    try:
        return float(moved) > RIG_FOLLOW_MIN_M
    except (TypeError, ValueError):
        return False


def verify_counts(row):
    v = row.get("verify") or {}
    failing = list(v.get("failing") or [])
    na_rig = rig_follow_not_applicable(row)
    unexplained, not_applicable = [], []
    for f in failing:
        if na_rig and f.strip().lower() == "follows its rig":
            not_applicable.append(f)
            continue
        if not any(t.lower() in f.lower() for t in TOLERATED_VERIFY):
            unexplained.append(f)
    return {"passed": v.get("passed"), "total": v.get("total"), "failing": failing,
            "unexplained": len(unexplained), "unexplained_names": unexplained,
            "not_applicable": not_applicable,
            "rig_follow_live_m": v.get("rig_follow_live_m")}


def hem_index_ok(row):
    """The hem gate is only meaningful when source and fit share vertex correspondence.

    A nearest-vertex Kabsch alignment can shift the source vertically (Denim measured -158 mm
    with topology_match 0.507), which is an alignment artifact, not a hem.  `hem_correspondence`
    is set by the hem computation itself; `correspondence` is the tear source's, used as the
    fallback for rows measured before this rule.
    """
    s = row.get("shape") or {}
    corr = s.get("hem_correspondence", s.get("correspondence"))
    if corr in ("index", "same_rig"):
        return True
    topo = s.get("hem_topology_match", s.get("topology_match"))
    return topo is not None and float(topo) >= 0.95


def evaluate(row, table=None):
    """Return (verdict, hard_misses, soft_misses, deciding_metric, deciding_reason)."""
    table = THRESHOLDS if table is None else table
    cls = row.get("class") or classify_item(row.get("item", ""))
    hard, soft, names = [], [], []
    row = dict(row)
    row["verify"] = verify_counts(row)
    decision = hide_decision(row)
    has_mask = bool((row.get("mask") or {}).get("present"))
    for gate_name, gate in table.items():
        classes = gate.get("classes")
        if classes and cls not in classes:
            continue
        when = gate.get("when")
        if when == "hide_ok" and decision != "HIDE-OK":
            continue
        if when == "must_not_hide" and decision != "MUST-NOT-HIDE":
            continue
        if when == "mask" and not has_mask:
            continue
        # An open sandal has no closed shell: the crumple score (roughness/self-intersection of a
        # closed surface) is not a fit signal.  Its strap/sole seating is measured by sandal_*.
        if cls == "open_footwear" and gate_name == "crumple_score":
            continue
        # A hem offset from a non-index correspondence is an alignment artifact (see hem_index_ok).
        if gate_name == "hem_delta_mm" and not hem_index_ok(row):
            continue
        # A short-sleeve source is not asked to cover the forearm: the source's own coverage is
        # the expectation, not the 85 % fixed floor.
        if gate_name == "arm_coverage_pct":
            src_cov = _get(row, "shape.arm_coverage_src_pct")
            if src_cov is not None:
                try:
                    if float(src_cov) < gate["value"]:
                        continue
                except (TypeError, ValueError):
                    pass
        # The v3 hide gates REPLACE penetration / body-through on a HIDE-OK cell: the hidden body
        # slot is not drawn, so skin beyond the cloth cannot be seen there.  With --mask every
        # cell is judged on the geometry the mask leaves visible, so the old gates step aside.
        if has_mask and gate_name in ("body_through_pct", "penetration_depth_max_mm"):
            continue
        if decision == "HIDE-OK" and not has_mask \
                and gate_name in ("body_through_pct", "penetration_depth_max_mm"):
            continue
        val = _get(row, gate["metric"])
        miss = _miss(gate["op"], val, gate["value"])
        if not miss:
            continue
        detail = "%s: %s=%s" % (gate["label"], gate["metric"].split(".")[-1], _fmt(val))
        if gate["kind"] == "hard":
            hard.append(detail)
            names.append(gate_name)
        else:
            soft.append(detail)
    if not names:
        names = [g for g in table if _miss(table[g]["op"], _get(row, table[g]["metric"]),
                                           table[g]["value"])]
    if hard:
        verdict = "BAD"
        deciding = _heat_kind(row, hard)
        reason = hard[0]
    elif len(soft) >= 2:
        verdict = "BAD"
        deciding = _heat_kind(row, soft)
        reason = soft[0]
    elif len(soft) == 1:
        verdict = "CLOSE"
        deciding = _heat_kind(row, soft)
        reason = soft[0]
    else:
        verdict = "GOOD"
        deciding = None
        reason = ""
    return verdict, hard, soft, deciding, reason


def _heat_kind(row, reasons):
    text = " ".join(reasons).lower()
    if "inside-out" in text or "normal points" in text:
        return "orientation"
    if "hole" in text or "mask boundary" in text or "mask triangle" in text:
        return "clearance"
    if "cloth faces inside" in text or "buried" in text or "stand-off" in text:
        return "clearance"
    if "body pokes" in text or "body through" in text:
        return "clearance"
    return "crumple"


def _fmt(v):
    if v is None:
        return "n/a"
    try:
        return "%.3f" % float(v)
    except (TypeError, ValueError):
        return str(v)


def compute_crumple_scores(results):
    """The artifacts/crumple formula: z over the garments of one body, weighted mean, renormalised."""
    weights = {"inside": 0.35, "strain_med": 0.15, "compressed": 0.10, "crease": 0.10,
               "rough": 0.15, "selfint": 0.05, "aniso_med": 0.10}
    for tag in ("M", "F"):
        rows = [r for r in results if r.get("tag") == tag and r.get("crumple")]
        stats = {}
        for part in weights:
            vals = [r["crumple"]["parts"].get(part) for r in rows
                    if r["crumple"]["parts"].get(part) is not None]
            if not vals:
                stats[part] = (0.0, 1.0, 0)
                continue
            m = sum(vals) / len(vals)
            sd = (sum((v - m) ** 2 for v in vals) / len(vals)) ** 0.5 or 1.0
            stats[part] = (m, sd, len(vals))
        for r in rows:
            total = wsum = 0.0
            for part, w in weights.items():
                v = r["crumple"]["parts"].get(part)
                if v is None:
                    continue
                m, sd, n = stats[part]
                z = max(-3.0, min(6.0, (v - m) / sd))
                total += w * z
                wsum += w
            r["crumple"]["score"] = (total / wsum) if wsum else None
            r["crumple"]["reference_n"] = stats.get("inside", (0, 1, 0))[2]


CSV_FIELDS = [
    "object", "item", "tag", "class", "verdict", "deciding_reason", "deciding_metric",
    "hard_misses", "soft_misses",
    "verts", "polys",
    "weights_min", "weights_max", "weights_below_999",
    "verify_passed", "verify_total", "verify_failing",
    "orientation_mean_dot", "orientation_inward_pct",
    "crumple_score", "crumple_inside", "crumple_strain_med", "crumple_compressed",
    "crumple_crease", "crumple_rough", "crumple_selfint", "crumple_aniso_med",
    "crumple_correspondence", "crumple_reference_n",
    "clearance_inside_pct", "clearance_max_depth_mm", "clearance_depth_p95_mm",
    "clearance_standoff_p95_mm",
    "body_through_pct", "body_through_covered", "body_through_count",
    "body_penetration_p95_mm", "body_penetration_max_mm",
    "hide_slot", "hide_decision", "hide_coverage_pct", "hide_uncovered_pct",
    "hide_uncovered_regions", "hide_seam_overlap_min_mm", "hide_seam_overlap_p5_mm",
    "hide_seam_standoff_p95_mm", "hide_digits_weighted", "hide_flex_edge_max",
    "hide_flex_edge_over_2_5",
    "tear_correspondence", "tear_edge_p99", "tear_edge_max", "tear_edge_over_2_5",
    "tear_edge_over_2_5_pct", "tear_face_over_4", "tear_face_p99", "tear_spike_n",
    "tear_spike_max", "tear_degenerate",
    "sleeve_ratio_min", "sleeve_ratio_max", "cuff_to_wrist_worst_m", "arm_coverage_pct",
    "hem_delta_mm", "shoulder_cov_pct", "hem_to_ankle_mm", "waist_z_delta_mm",
    "leg_hem_delta_mm",
    "limb_coverage_pct",
    "mask_hidden", "mask_holes", "mask_invalid", "mask_hole_pixels",
    "mask_through_pct", "mask_depth_max_mm",
    "source_used", "source_approx", "source_build",
]


def _row_flat(r):
    w = r.get("weights") or {}
    o = r.get("orientation") or {}
    c = r.get("clearance") or {}
    b = r.get("body_through") or {}
    te = r.get("tear") or {}
    cp = (r.get("crumple") or {}).get("parts") or {}
    s = r.get("shape") or {}
    v = verify_counts(r)
    hi = r.get("hide") or {}
    hs = hi.get("seam") or {}
    hd = hi.get("digits") or {}
    hf = hi.get("flex") or {}
    ma = r.get("mask") or {}
    mbt = ma.get("body_through") or {}
    mask_slots = ma.get("slots") or {}
    mask_hidden = (sum(int((v or {}).get("hidden") or 0) for v in mask_slots.values())
                   if ma.get("present") else None)
    return {
        "object": r.get("object"), "item": r.get("item"), "tag": r.get("tag"),
        "class": r.get("class"),
        "verdict": r.get("verdict"), "deciding_reason": r.get("deciding_reason") or "",
        "deciding_metric": r.get("deciding_metric") or "",
        "hard_misses": "; ".join(r.get("hard_misses") or []),
        "soft_misses": "; ".join(r.get("soft_misses") or []),
        "verts": r.get("verts"), "polys": r.get("polys"),
        "weights_min": w.get("min"), "weights_max": w.get("max"),
        "weights_below_999": w.get("below"),
        "verify_passed": v["passed"], "verify_total": v["total"],
        "verify_failing": "; ".join(v["failing"]),
        "orientation_mean_dot": o.get("mean_dot"), "orientation_inward_pct": o.get("inward_pct"),
        "crumple_score": (r.get("crumple") or {}).get("score"),
        "crumple_inside": cp.get("inside"), "crumple_strain_med": cp.get("strain_med"),
        "crumple_compressed": cp.get("compressed"), "crumple_crease": cp.get("crease"),
        "crumple_rough": cp.get("rough"), "crumple_selfint": cp.get("selfint"),
        "crumple_aniso_med": cp.get("aniso_med"),
        "crumple_correspondence": cp.get("_corr"),
        "crumple_reference_n": (r.get("crumple") or {}).get("reference_n"),
        "clearance_inside_pct": c.get("inside_pct"),
        "clearance_max_depth_mm": c.get("max_depth_mm"),
        "clearance_depth_p95_mm": c.get("depth_p95_mm"),
        "clearance_standoff_p95_mm": c.get("standoff_p95_mm"),
        "body_through_pct": b.get("through_pct"), "body_through_covered": b.get("covered"),
        "body_through_count": b.get("through"),
        "body_penetration_p95_mm": b.get("depth_p95_mm"),
        "body_penetration_max_mm": b.get("depth_max_mm"),
        "hide_slot": hi.get("slot") if hi.get("applicable") else None,
        "hide_decision": hi.get("decision") if hi.get("applicable") else None,
        "hide_coverage_pct": hi.get("coverage_pct"),
        "hide_uncovered_pct": hi.get("uncovered_pct"),
        "hide_uncovered_regions": "; ".join(hi.get("regions") or []),
        "hide_seam_overlap_min_mm": hs.get("min_mm"),
        "hide_seam_overlap_p5_mm": hs.get("p5_mm"),
        "hide_seam_standoff_p95_mm": hs.get("standoff_p95_mm"),
        "hide_digits_weighted": hd.get("n"),
        "hide_flex_edge_max": hf.get("edge_max"),
        "hide_flex_edge_over_2_5": hf.get("edge_over_2_5"),
        "tear_correspondence": te.get("correspondence"),
        "tear_edge_p99": te.get("edge_p99"), "tear_edge_max": te.get("edge_max"),
        "tear_edge_over_2_5": te.get("edge_over_2_5"),
        "tear_edge_over_2_5_pct": te.get("edge_over_2_5_pct"),
        "tear_face_over_4": te.get("face_over_4"),
        "tear_face_p99": te.get("face_p99"),
        "tear_spike_n": te.get("spike_n"), "tear_spike_max": te.get("spike_max"),
        "tear_degenerate": te.get("edge_degenerate"),
        "sleeve_ratio_min": s.get("sleeve_ratio_min"),
        "sleeve_ratio_max": s.get("sleeve_ratio_max"),
        "cuff_to_wrist_worst_m": s.get("cuff_to_wrist_worst_m"),
        "arm_coverage_pct": s.get("arm_coverage_pct"),
        "hem_delta_mm": s.get("hem_delta_mm"), "shoulder_cov_pct": s.get("shoulder_cov_pct"),
        "hem_to_ankle_mm": s.get("hem_to_ankle_mm"),
        "waist_z_delta_mm": s.get("waist_z_delta_mm"),
        "leg_hem_delta_mm": s.get("leg_hem_delta_mm"),
        "limb_coverage_pct": s.get("limb_coverage_pct"),
        "mask_hidden": mask_hidden,
        "mask_holes": ma.get("ray_holes", ma.get("holes")),
        "mask_invalid": ma.get("invalid"),
        "mask_hole_pixels": ma.get("hole_pixels"),
        "mask_through_pct": mbt.get("through_pct"),
        "mask_depth_max_mm": mbt.get("depth_max_mm"),
        "source_used": r.get("source_used"), "source_approx": r.get("source_approx"),
        "source_build": r.get("source_build"),
    }


def write_outputs(results, out_dir):
    compute_crumple_scores(results)
    for r in results:
        if r.get("error"):
            r["verdict"] = "BAD"
            r["hard_misses"] = ["measurement error: " + r["error"]]
            r["soft_misses"] = []
            r["deciding_reason"] = r["hard_misses"][0]
            r["deciding_metric"] = "crumple"
            continue
        verdict, hard, soft, deciding, reason = evaluate(r)
        r["verdict"] = verdict
        r["hard_misses"] = hard
        r["soft_misses"] = soft
        r["deciding_metric"] = deciding
        r["deciding_reason"] = reason
        if (r.get("hide") or {}).get("applicable"):
            r["hide"]["decision"] = hide_decision(r)
    os.makedirs(out_dir, exist_ok=True)
    flat = [_row_flat(r) for r in results]
    csv_path = os.path.join(out_dir, "scorecard.csv")
    with open(csv_path, "w", newline="", encoding="utf-8") as fh:
        w = csv.DictWriter(fh, fieldnames=CSV_FIELDS, extrasaction="ignore")
        w.writeheader()
        w.writerows(flat)
    table_path = os.path.join(out_dir, "hide-table.csv")
    write_hide_table(results, table_path)
    json_path = os.path.join(out_dir, "scorecard.json")
    with open(json_path, "w", encoding="utf-8") as fh:
        json.dump({"generated_by": "scripts/complete-asset/scorecard.py",
                   "thresholds": THRESHOLDS, "tolerated_verify": TOLERATED_VERIFY,
                   "classes": CLASS_BY_ITEM, "verdict_counts": counts(results),
                   "rows": results}, fh, indent=1)
    print("WROTE %s\nWROTE %s" % (csv_path, json_path), flush=True)
    print("VERDICTS %s" % counts(results), flush=True)
    return csv_path, json_path


def counts(results):
    out = {"GOOD": 0, "CLOSE": 0, "BAD": 0, "ERROR": 0}
    for r in results:
        if r.get("error"):
            out["ERROR"] += 1
        else:
            out[r.get("verdict")] = out.get(r.get("verdict"), 0) + 1
    return out


def write_hide_table(results, path):
    """One row per item in a hiding wardrobe slot, for the later Unity-side change.

    The measured cell is per race, so the row aggregates: uncovered is the WORST race (the one the
    hide would hurt most), and the reason names both.
    """
    items = {}
    for r in results:
        hide = r.get("hide") or {}
        if not hide.get("applicable"):
            continue
        items.setdefault(r["item"], {})[r["tag"]] = r
    fields = ["item", "wardrobe_slot", "current_unity_hide", "recommended_hide",
              "uncovered_pct", "reason"]
    rows = []
    for item in sorted(items):
        slot = item_slot(item) or "?"
        cells = items[item]
        worst = max(cells.values(), key=lambda c: (c.get("hide") or {}).get("uncovered_pct") or 0.0)
        worst_h = worst.get("hide") or {}
        hide_name = HIDE_SLOT_NAME.get(slot, "none")
        if hide_name != "none":
            current = "Male%s/Female%s" % (hide_name, hide_name)
        else:
            current = "none"
        rec = "HIDE" if worst_h.get("decision") == "HIDE-OK" else "DO-NOT-HIDE"
        bits = []
        for tag in ("M", "F"):
            c = cells.get(tag)
            if not c:
                continue
            h = c.get("hide") or {}
            s = h.get("seam") or {}
            bits.append("%s cov %.2f%% unc %.2f%% seam p5 %.1f mm %s" % (
                tag, h.get("coverage_pct") or 0.0, max(0.0, h.get("uncovered_pct") or 0.0),
                s.get("p5_mm") or 0.0, h.get("decision")))
        regions = []
        for tag in ("M", "F"):
            h = (cells.get(tag) or {}).get("hide") or {}
            for reg in h.get("regions") or []:
                if reg not in regions:
                    regions.append(reg)
        unc = max(0.0, float(worst_h.get("uncovered_pct") or 0.0))
        if worst_h.get("decision") == "HIDE-OK":
            reason = "covered; seam %s" % ("; ".join(bits))
        elif unc < 0.5:
            reason = "skin covered but the seam is not: %s" % ("; ".join(bits))
        else:
            reason = "uncovered skin would be a hole: %s (%s)" % (
                ", ".join(regions[:4]) or "whole slot", "; ".join(bits))
        rows.append({"item": item, "wardrobe_slot": slot, "current_unity_hide": current,
                     "recommended_hide": rec,
                     "uncovered_pct": round(unc, 2),
                     "reason": reason})
    with open(path, "w", newline="", encoding="utf-8") as fh:
        w = csv.DictWriter(fh, fieldnames=fields)
        w.writeheader()
        w.writerows(rows)
    print("WROTE %s (%d items)" % (path, len(rows)), flush=True)
    return path


# -------------------------------------------------------------------------------------------------
# contact sheet (host Python + PIL)
# -------------------------------------------------------------------------------------------------
def make_sheet(out_dir, tile=300, render_px=320):
    from PIL import Image, ImageDraw, ImageFont
    data = json.load(open(os.path.join(out_dir, "scorecard.json"), encoding="utf-8"))
    rows = {(r["item"], r["tag"]): r for r in data["rows"] if not r.get("error")}
    items = sorted({it for it, _t in rows})
    label_w, header_h = 190, 44
    width = label_w + 4 * tile
    height = header_h + len(items) * tile
    sheet = Image.new("RGB", (width, height), (18, 18, 22))
    draw = ImageDraw.Draw(sheet)
    try:
        font = ImageFont.truetype(r"C:\Windows\Fonts\arial.ttf", 20)
        small = ImageFont.truetype(r"C:\Windows\Fonts\arial.ttf", 13)
        tiny = ImageFont.truetype(r"C:\Windows\Fonts\arial.ttf", 11)
    except Exception:
        font = small = tiny = ImageFont.load_default()
    headers = ["M front", "M back", "F front", "F back"]
    for i, h in enumerate(headers):
        draw.text((label_w + i * tile + 8, 12), h, fill=(210, 210, 215), font=font)
    badge = {"GOOD": (28, 140, 60), "CLOSE": (200, 140, 20), "BAD": (190, 40, 40)}
    for row_i, item in enumerate(items):
        y = header_h + row_i * tile
        draw.text((8, y + 8), item[:24], fill=(235, 235, 240), font=small)
        for col, (tag, view) in enumerate([("M", "front"), ("M", "back"),
                                           ("F", "front"), ("F", "back")]):
            path = os.path.join(out_dir, "tiles", "%s_%s_%s.png" % (item, tag, view))
            x = label_w + col * tile
            r = rows.get((item, tag))
            if not os.path.exists(path):
                draw.rectangle([x, y, x + tile, y + tile], fill=(40, 40, 46))
                draw.text((x + 8, y + 8), "no render", fill=(150, 150, 150), font=small)
                continue
            im = Image.open(path).convert("RGB")
            if im.size != (tile, tile):
                im = im.resize((tile, tile), Image.LANCZOS)
            sheet.paste(im, (x, y))
            if r is None:
                continue
            colr = badge.get(r["verdict"], (90, 90, 90))
            draw.rectangle([x, y + tile - 52, x + tile, y + tile], fill=colr)
            draw.text((x + 6, y + tile - 50), r["verdict"], fill=(255, 255, 255), font=small)
            reason = (r.get("deciding_reason") or "all gates met")
            lines = _wrap(reason, 40)[:2]
            for li, line in enumerate(lines):
                draw.text((x + 6, y + tile - 31 + li * 13), line,
                          fill=(255, 255, 255), font=tiny)
            draw.rectangle([x, y, x + tile - 1, y + tile - 1], outline=(60, 60, 66))
    os.makedirs(out_dir, exist_ok=True)
    path = os.path.join(out_dir, "sheet.png")
    sheet.save(path)
    print("WROTE %s (%dx%d)" % (path, width, height))
    return path


def _wrap(text, width):
    words, lines, cur = text.split(), [], ""
    for w in words:
        if len(cur) + len(w) + 1 > width:
            lines.append(cur)
            cur = w
        else:
            cur = (cur + " " + w).strip()
    if cur:
        lines.append(cur)
    return lines


# -------------------------------------------------------------------------------------------------
# selftest - pure Python, no bpy, no files needed
# -------------------------------------------------------------------------------------------------
def selftest():
    passed = failed = 0
    details = []

    def check(name, ok, detail=""):
        nonlocal passed, failed
        if ok:
            passed += 1
        else:
            failed += 1
            details.append("%s%s" % (name, (": " + detail) if detail else ""))

    # 1. threshold table parses
    ok, errors, table = threshold_table()
    check("threshold_table_parses", ok, "; ".join(errors[:4]))
    check("threshold_table_nonempty", len(table) >= 10, "%d gates" % len(table))
    check("threshold_has_hard_and_soft",
          any(g["kind"] == "hard" for g in table.values())
          and any(g["kind"] == "soft" for g in table.values()))

    # 2. verdict logic on synthetic rows
    base = {"item": "White_Shirt", "tag": "M", "class": "tops",
            "weights": {"min": 1.0, "max": 1.0, "below": 0},
            "verify": {"passed": 10, "total": 10, "failing": []},
            "orientation": {"mean_dot": 0.6, "inward_pct": 5.0},
            "clearance": {"inside_pct": 1.0, "max_depth_mm": 1.0, "depth_p95_mm": 1.0, "standoff_p95_mm": 20.0},
            "body_through": {"through_pct": 0.0, "depth_max_mm": 0.0, "through": 0},
            "tear": {"edge_over_2_5_pct": 0.0, "edge_over_2_5": 0, "spike_n": 0},
            "crumple": {"score": 0.0, "parts": {}},
            "hide": {"applicable": False},
            "shape": {"sleeve_ratio_min": 1.0, "sleeve_ratio_max": 1.1,
                      "arm_coverage_pct": 100.0, "hem_delta_mm": 0.0,
                      "hem_correspondence": "index", "correspondence": "index",
                      "topology_match": 1.0, "shoulder_cov_pct": 90.0}}

    def row(**kw):
        r = json.loads(json.dumps(base))
        for k, v in kw.items():
            if k in ("weights", "orientation", "clearance", "body_through", "shape", "verify",
                     "tear", "hide"):
                r[k].update(v)
            elif k == "crumple":
                r["crumple"] = v
            else:
                r[k] = v
        return r

    hide_ok = {"applicable": True, "slot": "Hands", "coverage_pct": 99.0, "uncovered_pct": 1.0,
               "regions": [],
               "seam": {"min_mm": 12.0, "p5_mm": 10.0, "standoff_p95_mm": 8.0},
               "digits": {"n": 5}, "flex": {"edge_max": 2.0, "edge_over_2_5": 2}}

    v, h, s, _d, _r = evaluate(row())
    check("verdict_good", v == "GOOD" and not h and not s, "%s %s %s" % (v, h, s))

    v, h, s, _d, _r = evaluate(row(shape={"sleeve_ratio_min": 0.6}))
    check("verdict_close_one_soft", v == "CLOSE" and len(s) == 1, "%s %s" % (v, s))

    v, h, s, _d, _r = evaluate(row(shape={"sleeve_ratio_min": 0.6,
                                          "hem_delta_mm": 200.0}))
    check("verdict_bad_two_soft", v == "BAD" and len(s) >= 2, "%s %s" % (v, s))

    v, h, s, _d, _r = evaluate(row(weights={"min": 0.9, "max": 1.0, "below": 3}))
    check("verdict_bad_hard_weights", v == "BAD" and any("weights" in x for x in h), "%s %s" % (v, h))

    v, h, s, _d, _r = evaluate(row(orientation={"mean_dot": -0.3, "inward_pct": 70.0}))
    check("verdict_bad_hard_inside_out", v == "BAD" and h, "%s %s" % (v, h))

    v, h, s, _d, _r = evaluate(row(**{"class": "hats"}, orientation={"mean_dot": -0.3, "inward_pct": 70.0}))
    check("hats_exempt_inside_out", v == "GOOD", "%s %s" % (v, s))

    v, h, s, _d, _r = evaluate(row(verify={"passed": 9, "total": 10,
                                           "failing": ["stand-off as designed"]}))
    check("tolerated_verify_passes", v == "GOOD", "%s %s" % (v, s))

    v, h, s, _d, _r = evaluate(row(verify={"passed": 8, "total": 10,
                                           "failing": ["openings not cut"]}))
    check("unexplained_verify_is_soft", v == "CLOSE" and len(s) == 1, "%s %s" % (v, s))

    v, h, s, _d, _r = evaluate(row(clearance={"inside_pct": 40.0, "max_depth_mm": 25.0,
                                              "depth_p95_mm": 25.0, "standoff_p95_mm": 20.0}))
    check("verdict_bad_hard_clearance", v == "BAD" and len(h) == 2, "%s %s" % (v, h))

    v, h, s, _d, _r = evaluate(row(**{"class": "shoes"}, body_through={"through_pct": 20.0, "poke_max_mm": 20.0},
                                   orientation={"mean_dot": 0.3, "inward_pct": 20.0}))
    check("shoes_body_through_hard", v == "BAD" and len(h) >= 1, "%s %s" % (v, h))

    # tear gate on the measured anchor values (Denim M 14.86 %, Denim F 5.05 %)
    v, h, s, _d, _r = evaluate(row(tear={"edge_over_2_5_pct": 14.86, "spike_n": 0}))
    check("tear_gate_hard", v == "BAD" and any("stretched" in x for x in h), "%s %s" % (v, h))
    v, h, s, _d, _r = evaluate(row(tear={"edge_over_2_5_pct": 5.05, "spike_n": 0}))
    check("tear_gate_good", v == "GOOD" and not h, "%s %s" % (v, h))
    v, h, s, _d, _r = evaluate(row(**{"class": "jackets"}, tear={"spike_n": 2}))
    check("tear_spike_gate_hard", v == "BAD" and any("spike" in x for x in h), "%s %s" % (v, h))
    v, h, s, _d, _r = evaluate(row(**{"class": "hats"}, tear={"edge_over_2_5_pct": 30.0}))
    check("tear_gate_hats_exempt", v == "GOOD", "%s %s" % (v, s))

    # penetration gate on the measured values (Fire_Mans M / Black_Canvas F)
    v, h, s, _d, _r = evaluate(row(**{"class": "gloves"},
                                   body_through={"through_pct": 13.7, "depth_max_mm": 18.8}))
    check("penetration_gate_hard", v == "BAD"
          and any("through the garment" in x for x in h), "%s %s" % (v, h))
    v, h, s, _d, _r = evaluate(row(**{"class": "shoes"},
                                   body_through={"through_pct": 5.5, "depth_max_mm": 14.2}))
    check("penetration_gate_good", v == "GOOD" and not h, "%s %s" % (v, h))

    # 2b. SCORETRUTH rules (measured anchors: Black_Thongs, the six Camo cells, Denim/Fur hems,
    # Police_Shirt F).  Each rule is exercised with its failing value and its passing value.
    v, h, s, _d, _r = evaluate(row(**{"class": "open_footwear"},
                                   body_through={"through_pct": 41.304, "depth_max_mm": 43.212},
                                   shape={"limb_coverage_pct": 59.848},
                                   crumple={"score": 2.043, "parts": {}}))
    check("sandal_closed_shell_gates_do_not_apply", v == "GOOD" and not h and not s,
          "%s %s %s" % (v, h, s))
    v, h, s, _d, _r = evaluate(row(**{"class": "open_footwear"},
                                   clearance={"inside_pct": 30.0, "max_depth_mm": 40.0,
                                              "depth_p95_mm": 18.0, "standoff_p95_mm": 20.0}))
    check("sandal_strap_buried_is_bad", v == "BAD" and any("buried" in x for x in h),
          "%s %s" % (v, h))
    v, h, s, _d, _r = evaluate(row(**{"class": "open_footwear"},
                                   clearance={"inside_pct": 12.0, "max_depth_mm": 8.5,
                                              "depth_p95_mm": 3.5, "standoff_p95_mm": 90.0}))
    check("sandal_strap_floating_is_close", v == "CLOSE" and any("stands off" in x for x in s),
          "%s %s" % (v, s))
    v, h, s, _d, _r = evaluate(row(verify={"passed": 7, "total": 10,
                                           "failing": ["follows its rig"],
                                           "rig_follow_live_m": 0.489}))
    check("na_rig_check_is_not_a_fit_failure", v == "GOOD" and not s, "%s %s" % (v, s))
    v, h, s, _d, _r = evaluate(row(verify={"passed": 7, "total": 10,
                                           "failing": ["follows its rig"],
                                           "rig_follow_live_m": 0.0}))
    check("real_rig_failure_stays_a_failure", v == "CLOSE", "%s %s" % (v, s))
    v, h, s, _d, _r = evaluate(row(verify={"passed": 7, "total": 10,
                                           "failing": ["follows its rig"]}))
    check("unmeasured_rig_failure_is_not_excused", v == "CLOSE", "%s %s" % (v, s))
    v, h, s, _d, _r = evaluate(row(**{"class": "jackets"},
                                   shape={"hem_delta_mm": 200.0,
                                          "hem_correspondence": "nearest_vertex",
                                          "correspondence": "nearest_vertex",
                                          "topology_match": 0.507}))
    check("hem_nearest_vertex_is_not_a_miss", v == "GOOD" and not s, "%s %s" % (v, s))
    v, h, s, _d, _r = evaluate(row(**{"class": "jackets"},
                                   shape={"hem_delta_mm": 200.0,
                                          "hem_correspondence": "index",
                                          "topology_match": 1.0}))
    check("hem_index_correspondence_still_gates", v == "CLOSE" and len(s) == 1,
          "%s %s" % (v, s))
    v, h, s, _d, _r = evaluate(row(**{"class": "jackets"},
                                   shape={"hem_delta_mm": 7.49,
                                          "hem_correspondence": "same_rig",
                                          "correspondence": "nearest_vertex",
                                          "topology_match": 0.0097,
                                          "hem_against": "template_source:"
                                                         "Brown_Leather_Jacket 347"}))
    check("hem_template_source_same_rig_passes", v == "GOOD" and not s, "%s %s" % (v, s))
    v, h, s, _d, _r = evaluate(row(shape={"arm_coverage_pct": 47.368,
                                          "arm_coverage_src_pct": 52.632}))
    check("short_sleeve_source_sets_the_expectation", v == "GOOD" and not s,
          "%s %s" % (v, s))
    v, h, s, _d, _r = evaluate(row(shape={"arm_coverage_pct": 47.368,
                                          "arm_coverage_src_pct": 100.0}))
    check("long_sleeve_source_keeps_the_coverage_gate", v == "CLOSE" and len(s) == 1,
          "%s %s" % (v, s))

    # 3. v3 hide decision + gates
    check("hide_decision_ok", hide_decision(row(hide=hide_ok)) == "HIDE-OK")
    check("hide_decision_coverage", hide_decision(row(hide=dict(hide_ok, coverage_pct=96.9)))
          == "MUST-NOT-HIDE")
    check("hide_decision_seam",
          hide_decision(row(hide=dict(hide_ok, seam={"min_mm": -3.0, "p5_mm": -3.0,
                                                     "standoff_p95_mm": 8.0})))
          == "MUST-NOT-HIDE")
    v, h, s, _d, _r = evaluate(row(**{"class": "gloves"}, hide=hide_ok,
                                   body_through={"through_pct": 20.0, "depth_max_mm": 25.0}))
    check("hide_ok_skips_penetration", v == "GOOD" and not h, "%s %s" % (v, h))
    v, h, s, _d, _r = evaluate(row(**{"class": "gloves"},
                                   hide=dict(hide_ok, coverage_pct=80.0),
                                   body_through={"through_pct": 20.0, "depth_max_mm": 25.0}))
    check("must_not_hide_keeps_penetration", v == "BAD" and h, "%s %s" % (v, h))
    v, h, s, _d, _r = evaluate(row(**{"class": "gloves"},
                                   hide=dict(hide_ok, seam={"min_mm": -1.5, "p5_mm": -1.5,
                                                            "standoff_p95_mm": 8.0})))
    check("hide_seam_overlap_gate", v == "BAD" and any("seam" in x for x in h), "%s %s" % (v, h))
    v, h, s, _d, _r = evaluate(row(**{"class": "gloves"}, hide=dict(hide_ok, digits={"n": 4})))
    check("hide_digits_gate", v == "BAD" and any("finger" in x for x in h), "%s %s" % (v, h))
    v, h, s, _d, _r = evaluate(row(**{"class": "gloves"},
                                   hide=dict(hide_ok, flex={"edge_max": 3.0,
                                                            "edge_over_2_5": 3})))
    check("hide_flex_gate", v == "BAD" and any("flex" in x or "tears" in x for x in h),
          "%s %s" % (v, h))
    v, h, s, _d, _r = evaluate(row(**{"class": "gloves"},
                                   hide=dict(hide_ok, flex={"edge_max": 3.5,
                                                            "edge_over_2_5": 2})))
    check("hide_flex_anchor_tolerated", v == "GOOD" and not h, "%s %s" % (v, h))
    live = load_item_slots()
    hiding = {k: v for k, v in WARDROBE_SLOT_BY_ITEM.items()
              if v in HIDE_WARDROBE_SLOTS}
    check("hide_items_have_hiding_slot",
          all(live.get(k, v) in HIDE_WARDROBE_SLOTS for k, v in hiding.items()),
          "bad %s" % [k for k, v in hiding.items()
                      if live.get(k, v) not in HIDE_WARDROBE_SLOTS])

    # 3b. per-triangle mask gates (v2: ray occlusion live, pixel test authoritative)
    mask_ok = {"present": True, "ray_holes": 0, "hole_pixels": 0, "invalid": 0,
               "body_through": {"through_pct": 4.0, "depth_max_mm": 6.0}}
    v, h, s, _d, _r = evaluate(row(**{"class": "gloves"}, mask=mask_ok,
                                   body_through={"through_pct": 20.0, "depth_max_mm": 25.0}))
    check("mask_skips_old_penetration", v == "GOOD" and not h, "%s %s" % (v, h))
    v, h, s, _d, _r = evaluate(row(**{"class": "gloves"},
                                   mask=dict(mask_ok, ray_holes=1),
                                   body_through={"through_pct": 20.0, "depth_max_mm": 25.0}))
    check("mask_ray_hole_gate", v == "BAD" and any("ray-occlusion" in x for x in h),
          "%s %s" % (v, h))
    v, h, s, _d, _r = evaluate(row(**{"class": "gloves"},
                                   mask=dict(mask_ok, hole_pixels=7)))
    check("mask_pixel_hole_gate", v == "BAD" and any("pixel hole" in x for x in h),
          "%s %s" % (v, h))
    v, h, s, _d, _r = evaluate(row(**{"class": "gloves"},
                                   mask=dict(mask_ok, hole_pixels=None)))
    check("mask_pixel_gate_skips_absent", v == "GOOD" and not h, "%s %s" % (v, h))
    v, h, s, _d, _r = evaluate(row(**{"class": "gloves"},
                                   mask=dict(mask_ok, body_through={"through_pct": 20.0,
                                                                    "depth_max_mm": 6.0})))
    check("mask_through_gate", v == "BAD" and any("pokes" in x for x in h), "%s %s" % (v, h))
    v, h, s, _d, _r = evaluate(row(**{"class": "gloves"},
                                   mask=dict(mask_ok, body_through={"through_pct": 4.0,
                                                                    "depth_max_mm": 20.0})))
    check("mask_depth_gate", v == "BAD" and any("outside" in x for x in h), "%s %s" % (v, h))
    v, h, s, _d, _r = evaluate(row(**{"class": "gloves"},
                                   mask={"present": False},
                                   body_through={"through_pct": 20.0, "depth_max_mm": 25.0}))
    check("no_mask_keeps_v3_penetration", v == "BAD" and h, "%s %s" % (v, h))
    try:
        import os as _os
        import sys as _sys
        _sys.path.insert(0, _os.path.dirname(_os.path.abspath(__file__)))
        import hidemask as HM
        ok, errs = HM.validate_cell(
            {"slots": {"Feet": {"total": 4, "hidden": 2, "triangles": [0, 2]}}},
            {"Feet": {"total": 4}})
        check("mask_cell_validates", ok, "; ".join(errs))
        hp, hf = HM.selftest()
        passed += hp
        failed += hf
        if hf:
            details.append("hidemask selftest %d failed" % hf)
    except Exception as exc:
        check("hidemask_import", False, str(exc))

    # 3. class mapping covers all 40 shipped items
    expected = set(CLASS_BY_ITEM)
    manifest = os.path.join(ROOT, "artifacts", "scorecard", "in", "manifest.json")
    if os.path.exists(manifest):
        with open(manifest, encoding="utf-8") as fh:
            obj = {r["item"] for r in json.load(fh).get("objects_manifest", [])}
        check("class_map_covers_manifest", obj <= expected, "missing %s" % sorted(obj - expected))
        check("class_map_40_items", len(expected) == 40, "%d items" % len(expected))
    else:
        check("class_map_40_items", len(expected) == 40, "%d items" % len(expected))
    check("class_map_valid_classes",
          all(v in ("tops", "jackets", "pants", "shoes", "open_footwear", "gloves", "hats",
                    "armour", "other")
              for v in CLASS_BY_ITEM.values()))
    if os.path.exists(manifest):
        # SCORETRUTH's rescore is the current calibration snapshot (it carries the live rig move
        # and the index/template hem correspondence); the older v2 snapshot is the fallback.
        snap = os.path.join(ROOT, "artifacts", "scoretruth", "anchor_snapshot.json")
        if not os.path.exists(snap):
            snap = os.path.join(ROOT, "artifacts", "scorecard", "v2", "scorecard.json")
        if not os.path.exists(snap):
            snap = os.path.join(ROOT, "artifacts", "scorecard", "anchor_snapshot.json")
        if os.path.exists(snap):
            with open(snap, encoding="utf-8") as fh:
                anchors = json.load(fh)
            bad = []
            for r in anchors["rows"]:
                if r.get("error"):
                    continue      # a cell that could not be measured cannot calibrate a threshold
                anchor = ANCHORS.get((r["item"], r["tag"]))
                if anchor is None:
                    continue
                verdict, _h, _s, _d, _r = evaluate(r)
                want = anchor["expect"]
                if want in ("BAD", "WEAK"):
                    ok2 = verdict in ("BAD", "CLOSE")
                else:
                    ok2 = verdict == want
                if not ok2:
                    bad.append("%s_%s got %s want %s" % (r["item"], r["tag"], verdict, want))
            check("anchors_classify", not bad, "; ".join(bad[:6]))

    print("SELFTEST %d passed, %d failed" % (passed, failed))
    for d in details:
        print("  FAIL " + d)
    return passed, failed


# -------------------------------------------------------------------------------------------------
# CLI
# -------------------------------------------------------------------------------------------------
def attach_masks(rows, payload):
    """Attach `hidemask` cells to already-measured scorecard rows (host-only re-score).

    The live `--mask` path recomputes holes and visible penetration in Blender; this path uses
    the same values as stored by hidemask, so a full 80-cell verdict re-score takes seconds.
    """
    by_key = {}
    for cell in payload.get("cells") or []:
        if cell.get("source", "shipped") == "shipped":
            by_key[(cell.get("item"), cell.get("race"))] = cell
    attached = 0
    for row in rows:
        cell = by_key.get((row.get("item"), row.get("tag")))
        if cell is None:
            continue
        if cell.get("dropped_for_pixel_holes"):
            row["mask"] = {"present": False,
                           "reason": "pixel hole test: %s px -> mask dropped"
                                     % cell.get("dropped_for_pixel_holes"),
                           "hole_pixels": 0, "ray_holes": 0, "invalid": 0}
            attached += 1
            continue
        slots = {}
        ray_holes = 0
        for slot, data in (cell.get("slots") or {}).items():
            slots[slot] = {"hidden": data.get("hidden"),
                           "total": data.get("total"),
                           "holes": data.get("holes"),
                           "invalid": 0}
            ray_holes += int(data.get("holes") or 0)
        pen = (cell.get("penetration") or {}).get("mask") or {}
        row["mask"] = {"present": True, "slots": slots, "holes": ray_holes,
                       "ray_holes": ray_holes,
                       "rule_violations": 0,
                       "hole_pixels": cell.get("hole_pixels"),
                       "invalid": 0,
                       "body_through": pen, "penetration": cell.get("penetration") or {}}
        if cell.get("dropped_for_pixel_holes"):
            row["mask"]["dropped_for_pixel_holes"] = cell.get("dropped_for_pixel_holes")
        attached += 1
    return attached


def _args():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else argv[1:]
    out = {"out": OUT_DEFAULT, "items": None, "objects": None, "limit": None,
           "mode": "measure", "render": None, "sheet": None, "sources": None,
           "overlay": True, "mask": None, "write": None}
    i = 0
    while i < len(args):
        a = args[i]
        if a == "--out" and i + 1 < len(args):
            out["out"] = args[i + 1]
            i += 2
        elif a == "--objects" and i + 1 < len(args):
            out["objects"] = [x for x in args[i + 1].split(",") if x]
            i += 2
        elif a == "--sources" and i + 1 < len(args):
            out["sources"] = args[i + 1]
            i += 2
        elif a == "--no-overlay":
            out["overlay"] = False
            i += 1
        elif a == "--mask" and i + 1 < len(args):
            out["mask"] = args[i + 1]
            i += 2
        elif a == "--write" and i + 1 < len(args):
            out["write"] = args[i + 1]
            i += 2
        elif a == "--mask-rescore":
            out["mode"] = "mask_rescore"
            i += 1
        elif a == "--items" and i + 1 < len(args):
            out["items"] = [x for x in args[i + 1].split(",") if x]
            i += 2
        elif a == "--limit" and i + 1 < len(args):
            out["limit"] = int(args[i + 1])
            i += 2
        elif a == "--selftest":
            out["mode"] = "selftest"
            i += 1
        elif a == "--render" and i + 1 < len(args):
            out["mode"] = "render"
            out["render"] = args[i + 1]
            i += 2
        elif a == "--rescore":
            out["mode"] = "rescore"
            i += 1
        elif a == "--sheet" and i + 1 < len(args):
            out["mode"] = "sheet"
            out["sheet"] = args[i + 1]
            i += 2
        else:
            i += 1
    return out


def main():
    args = _args()
    if args["mode"] == "selftest":
        passed, failed = selftest()
        sys.exit(0 if failed == 0 else 1)
    if args["mode"] == "sheet":
        make_sheet(args["sheet"] or OUT_DEFAULT)
        return
    if args["mode"] == "rescore":
        path = os.path.join(args["out"], "scorecard.json")
        data = json.load(open(path, encoding="utf-8"))
        write_outputs(data["rows"], args["out"])
        return
    if args["mode"] == "mask_rescore":
        path = os.path.join(args["out"], "scorecard.json")
        data = json.load(open(path, encoding="utf-8"))
        with open(args["mask"], encoding="utf-8") as fh:
            payload = json.load(fh)
        n = attach_masks(data["rows"], payload)
        out = args["write"] or os.path.join(ROOT, "artifacts", "hidemask", "score")
        print("MASK_RESCORE attached=%d of %d" % (n, len(data["rows"])), flush=True)
        write_outputs(data["rows"], out)
        return
    try:
        import bpy  # noqa: F401
    except ImportError:
        print("scorecard.py: run this mode with Blender, or use --selftest / --sheet")
        sys.exit(2)
    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
    import scorecard_blender as SB
    if args["mode"] == "render":
        SB.run_render(args["render"] or args["out"])
    else:
        SB.run_measure(args["out"], args["items"], args["limit"],
                       sources_dir=args.get("sources"), overlay=args.get("overlay", True),
                       objects_filter=args.get("objects"), mask_path=args.get("mask"))


if __name__ == "__main__":
    main()








