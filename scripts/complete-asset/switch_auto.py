"""Pure decision rules for the per-row registry switches: a measurement dict in, values + reasons out.

NO bpy, no file IO, no registry access. `switch_table.py` supplies one measurement dict per garment
(`scripts/blender/switch_measure.py` plus the existing reports) and compares the result with the hand
value in `items.py`. Phase 1 is read-only: nothing here is wired into the pipeline.

Every threshold is a named constant; its comment names the measured rows it sits between. Where a
switch cannot be decided from geometry alone the rule returns `value=None` and `needs_run=True`
rather than guessing.
"""
import math

import switch_rules_extra as extra

# --- openings -----------------------------------------------------------------------------------
# Import rips: the equivalent radius `sqrt(area/pi)` at or below which a loop is an import tear.
# 10 mm is `garment_openings.RIP_EQ_RADIUS_M`: largest rip measured 8.55 mm (Police_Shirt), smallest
# real opening 34.00 mm (Long_shirt cuff) -> 3.98x margin.
RIP_EQ_RADIUS_M = 0.010
# A leg opening must sit at the bottom: real leg ends measured z_frac 0.023 (Leather_Pants), 0.036
# (Denim_Shorts), 0.048 (Gym_Shorts); the false 74 mm hip rim on Police_Pants sits at 0.313.
LEG_MAX_Z_FRAC = 0.15
# An open-front jacket: one loop that spans hem to collar. Denim 0.033..0.905, Plaid 0.033..0.923;
# the highest non-front central loop on the closed jackets starts at 0.585.
FRONT_SPAN_LO, FRONT_SPAN_HI = 0.20, 0.80
# A singlet's armholes are large and high: Singlet_Shirt 176/178 mm equivalent radius at z_frac 0.78;
# the short sleeves that classify as `armhole` on White_Shirt are 72 mm at the same height, and the
# jackets' armhole-labelled loops are 44-64 mm at z_frac 0.03-0.07 (low). 120 mm sits between.
SINGLET_ARMHOLE_MIN_RADIUS_M = 0.120
SINGLET_MIN_Z_FRAC = 0.55

# --- source_clean -------------------------------------------------------------------------------
# "all" is the fill-every-hole path for a ripped import. Police_Shirt is the only row measured with
# many rip loops: 3 rips (raw source: 17 loops, build218 `Police_Shirt_source.blend`). Every other
# row measured 0-2. Requires the authored opening set to be incomplete, which is what makes the
# rips-only clean leave the garment wrong.
SOURCE_CLEAN_RIP_MIN = 3

# --- size_from ----------------------------------------------------------------------------------
# Placer's bbox scales, from `EquipClothesOnUmaBody.place_shirt/place_pants` and the sizing report:
# shirt = 1.3 * 0.6393 / z_span; legwear = 0.9998 / z_span.
SHIRT_SPAN_TARGET_M = 0.6393
SHIRT_SCALE_GAIN = 1.3
PANTS_SPAN_TARGET_M = 0.9998
# Body sections measured on the male (artifacts/sizing/REPORT.md): waist 1.1503 m, neck 0.5705 m.
BODY_WAIST_M = 1.1503
BODY_NECK_M = 0.5705
# |bbox scale - opening scale| above which the box is demonstrably wrong. Measured: Button_Up_Shirt
# 0.263 (fits 19/20 at box scale, so no) vs Long_shirt 0.336 / Denim 0.451 / Gym 0.501 (all adopted).
# 0.30 sits between Button_Up 0.263 and Long_shirt 0.336.
SIZE_DIFF_MAX = 0.30

# --- sleeve_fit ---------------------------------------------------------------------------------
# A wrist-length sleeve on an A-posed source hangs to the garment's lower third: Long_shirt cuff
# z_frac 0.071, Hi_Vis 0.07, High_Collared 0.04, Plaid 0.02, Swat Armour 0.03. A short sleeve ends
# near the shoulder: White_Shirt cuff z_frac 0.78 (72 mm radius, 9 rings), Button_Up 0.53.
SLEEVE_CUFF_MAX_Z_FRAC = 0.35
# Below this surface walk it is not a sleeve. Long_shirt 0.516 m, White_Shirt 0.530 m (short, but its
# cuff z_frac rejects it); shortest accepted jacket side High_Collared 0.296 m.
SLEEVE_MIN_LEN_M = 0.25

# --- jacket_point_clear -------------------------------------------------------------------------
# The fit gate counts face centres inside the body (< -2 mm). Sleeve-located inside centres measured
# on the committed path: Hi_Vis 6 M + 2 F (cuff/wrist), Brown 3 M + 6 F, Denim 8 M + 2 F. Zero on
# the torso-only remainder after the point clear (Denim 2 torso faces left, both shoulder-top).
JACKET_SLEEVE_INSIDE_MIN = 1

# --- remesh_split -------------------------------------------------------------------------------
# A pair is fused when the remesh has fewer mirror-pair islands than the source. Surgical_Gloves
# source 1 mirror pair -> fused remesh 0 pairs (one 751-v island + a 17-v centre scrap). The other
# gloves measure 1-3 pairs on both sides and are not fused.
REMESH_FUSED_MIN_LOSS = 1

# --- strip_fins ---------------------------------------------------------------------------------
# `strip_fins.py`'s joint gate: altitude < 1.5 mm AND aspect > 8 AND UV area < 1e-5. Measured fins
# 0.274-0.988 mm altitude; good faces p01 1.74 mm. Boundary-touching fins are skipped by that code.
FIN_ALT_M = 0.0015
FIN_ASPECT = 8.0
FIN_UV_AREA = 1e-5

# --- basecolor_guard ----------------------------------------------------------------------------
# Wrong-surface (cage-hit) share band. Hi_Vis_Pants 5.66% (measured here; 5.7% in the report) was
# refilled and helped; Denim_Shorts 7.80% was neutral and not shipped; Brown_Cowboy_Boots 30.57%
# smeared a pale patch and was rejected. Band = [5.0%, 6.5%].
BASECOLOR_MIN_SHARE = 0.05
BASECOLOR_MAX_SHARE = 0.065

# --- place_lift_m -------------------------------------------------------------------------------
# Measured waistband drop below the body's lower_back: Denim 13.5 mm (no lift, fits 20/20),
# Gym 98.3 mm (0.10 m adopted). 30 mm tolerance is the "within 3 cm" criterion in the Gym comment.
LIFT_TOL_M = 0.030
LIFT_ROUND_M = 0.010


def _ok(value, reason, inert=False):
    return {"value": value, "reason": reason, "needs_run": False, "inert": inert}


def _needs(reason):
    return {"value": None, "reason": reason, "needs_run": True}


def _loops(m):
    return m.get("source", {}).get("loops") or []


def _labels(m, kind):
    return [row.get("labels", {}).get(kind) for row in _loops(m)]


def _kind_of_loops(m, kind):
    return _labels(m, kind)


def _expected_missing(m, kind):
    """Missing labels of `kind`'s expected multiset, from the measured labels."""
    expected = {
        "shirt": ("hem", "collar", "cuff", "cuff"),
        "singlet": ("hem", "neck", "armhole", "armhole"),
        "legwear": ("waist", "leg", "leg"),
        "jacket": ("front", "cuff", "cuff"),
        "gloves": ("wrist", "wrist"),
        "footwear": ("ankle", "ankle"),
        "none": (),
    }.get(kind, ())
    labels = _kind_of_loops(m, kind)
    found = {}
    for label in labels:
        if label in ("rip", "other", None):
            continue
        found[label] = found.get(label, 0) + 1
    want = {}
    for label in expected:
        want[label] = want.get(label, 0) + 1
    missing = []
    for label, count in want.items():
        missing.extend([label] * max(0, count - found.get(label, 0)))
    return missing


def _front_loop(m):
    for row in _loops(m):
        if row.get("lateral_frac", 1.0) > 0.35:
            continue
        if row.get("z_lo", 1.0) <= FRONT_SPAN_LO and row.get("z_hi", 0.0) >= FRONT_SPAN_HI:
            return row
    return None


def _singlet_armholes(m):
    return [row for row in _loops(m)
            if row.get("lateral_frac", 0.0) >= 0.45
            and row.get("z_frac", 0.0) >= SINGLET_MIN_Z_FRAC
            and row.get("radius_mm", 0.0) >= 1000.0 * SINGLET_ARMHOLE_MIN_RADIUS_M]


def openings_kind(m):
    """The `openings` kind the source geometry supports (slot + boundary loops)."""
    slot = m.get("slot")
    loops = _loops(m)
    labels_jacket = _kind_of_loops(m, "jacket")
    labels_gloves = _kind_of_loops(m, "gloves")
    labels_feet = _kind_of_loops(m, "footwear")
    wrists = sum(1 for label in labels_gloves if label == "wrist")
    ankles = sum(1 for label in labels_feet if label == "ankle")
    if slot == "Hands":
        return _ok("gloves", "slot Hands; %d wrist loop(s) measured (0 = closed glove shell, the cut "
                            "opens the cuff)" % wrists)
    if slot == "Feet":
        if ankles >= 2:
            return _ok("footwear", "slot Feet; two ankle loops measured")
        return _ok("none", "slot Feet; %d ankle loop(s) measured - no foot aperture" % ankles)
    if slot == "Legs":
        legs = [row for row in loops if row.get("labels", {}).get("legwear") == "leg"]
        low = [row for row in legs if row.get("z_frac", 1.0) <= LEG_MAX_Z_FRAC]
        return _ok("legwear", "slot Legs; %d leg loop(s), %d at z_frac <= %.2f (a leg opening "
                              "sits at the bottom; a higher rim stays `other`)"
                   % (len(legs), len(low), LEG_MAX_Z_FRAC))
    if slot == "Chest":
        front = _front_loop(m)
        # A front-span loop is only a jacket when it REPLACES hem+collar. On Police_Shirt one
        # ragged panel slit also spans the full height, so a front label alone would call a shirt
        # a jacket; a real open-front jacket has no separate hem/collar loop.
        if front is not None and "hem" not in labels_jacket and "collar" not in labels_jacket:
            return _ok("jacket", "front loop spans z %.2f..%.2f and replaces the hem/collar loops "
                                 "-> open-front jacket"
                       % (front.get("z_lo"), front.get("z_hi")))
        if len(loops) == 1 and labels_jacket == ["collar"]:
            return _ok("jacket", "one collar loop, no hem and no cuffs -> jacket-like shell")
        armholes = _singlet_armholes(m)
        if len(armholes) >= 2:
            return _ok("singlet", "two lateral loops r>=%.0f mm at z>=%.2f -> singlet armholes"
                       % (1000.0 * SINGLET_ARMHOLE_MIN_RADIUS_M, SINGLET_MIN_Z_FRAC))
        if not loops:
            return _needs("closed shell (0 boundary loops): the loops cannot separate a closed "
                          "jacket from a shirt; both expected sets are identical")
        stand = extra.jacket_verdict(m)
        if stand is not None and stand[0] and "hem" in labels_jacket and "collar" in labels_jacket:
            return _ok("jacket", "closed jacket: %s" % stand[1])
        return _ok("shirt", "closed garment with %d boundary loop(s), no front span, no armhole "
                           "pair%s" % (len(loops), "" if stand is None else "; " + stand[1]))
    return _ok("none", "slot %r has no opening kind" % slot)


def source_clean(m):
    """False (no clean), "rips" (fill measured tears only) or "all" (the old fill-every-hole path)."""
    loops = _loops(m)
    # Recompute from the loop radii, so the rule carries the rip definition rather than trusting a
    # pre-counted field: a loop at or below 10 mm equivalent radius is a rip.
    rips = sum(1 for row in loops
               if row.get("radius_mm", 1e9) <= 1000.0 * RIP_EQ_RADIUS_M)
    if not loops:
        return _ok(False, "0 boundary loops: a rips/all clean has nothing to fill", inert=True)
    kind = openings_kind(m)["value"]
    if kind is None:
        return _needs("the source kind is undecidable, so the authored openings cannot be compared")
    missing = _expected_missing(m, kind)
    if rips >= SOURCE_CLEAN_RIP_MIN and missing:
        return _ok("all", "%d rip loops and the rips-only clean would still miss %s"
                   % (rips, ",".join(missing)))
    inert = rips == 0
    return _ok("rips", "%d rip loop(s); authored openings survive a rips-only clean%s%s"
               % (rips, "" if not missing else " (missing %s)" % ",".join(missing),
                  " - 0 rips means the rips clean is a no-op (inert vs False)"
                  if inert else ""), inert=inert)


def size_from(m):
    """\"openings\" when the placer's per-body opening scale and the bbox scale disagree by > 0.30."""
    kind = openings_kind(m)["value"]
    if kind not in ("shirt", "legwear"):
        return _ok("", "kind %r has no opening-vs-body basis (garment_sizing covers shirt and legwear)"
                   % kind)
    source = m.get("source", {})
    z_span = source.get("z_span_m")
    if not z_span:
        return _needs("no z span measured")
    basis = "waist" if kind == "legwear" else "collar"
    bbox_scale = (PANTS_SPAN_TARGET_M if kind == "legwear"
                  else SHIRT_SCALE_GAIN * SHIRT_SPAN_TARGET_M) / z_span
    perimeters = {}
    for row in _loops(m):
        # Equivalent-radius perimeter: order-independent on a ragged unwelded loop, and it
        # reproduces the sizing report's waist values (Denim 1.7194 m exactly).
        for label in ("waist", "collar", "neck"):
            if row.get("labels", {}).get(kind) == label and row.get("radius_mm"):
                equivalent = 2.0 * math.pi * row["radius_mm"] / 1000.0
                perimeters[label] = max(perimeters.get(label, 0.0), equivalent)
    measured = extra.size_verdict(m, bbox_scale, kind, perimeters)
    if measured is None:
        return _ok("", "no classified %s opening loop on the source" % basis)
    value, reason, needs = measured
    return _needs(reason) if needs else _ok(value, reason)


def _sleeves(m):
    return m.get("source", {}).get("sleeves") or []


def sleeve_fit(m):
    """jacket (open/closed jacket sleeve), rigid (armour), arm (long thin sleeve) or False."""
    if m.get("slot") != "Chest":
        return _ok(False, "slot %r does not run a sleeve pass" % m.get("slot"))
    kind = openings_kind(m)["value"]
    if kind is None:
        return _needs("the source kind is undecidable, so jacket-vs-shirt cannot be decided")
    if kind == "jacket":
        return _ok("jacket", "jacket kind -> the bounded jacket sleeve pass")
    long_sleeves = [row for row in _sleeves(m)
                    if row.get("cuff_z_frac", 1.0) <= SLEEVE_CUFF_MAX_Z_FRAC
                    and row.get("surface_len_m", 0.0) >= SLEEVE_MIN_LEN_M]
    if long_sleeves:
        row = min(long_sleeves, key=lambda item: item.get("cuff_z_frac", 1.0))
        return _ok("arm", "cuff z_frac %.2f and %.3f m of sleeve -> wrist-length; the arm path "
                          "(rigidity is not a geometric property, so `rigid` is not separated here)"
                   % (row.get("cuff_z_frac"), row.get("surface_len_m")))
    if _sleeves(m):
        return _ok(False, "cuff z_frac %.2f is above the %.2f long-sleeve band -> short sleeve"
                   % (min(row.get("cuff_z_frac", 1.0) for row in _sleeves(m)),
                      SLEEVE_CUFF_MAX_Z_FRAC))
    return _ok(False, "no cuff-sized lateral boundary loop measured")


def jacket_point_clear(m):
    """\"normal\" when the committed fit leaves inside face centres on sleeve faces."""
    inside = m.get("jacket_inside")
    if m.get("slot") != "Chest":
        return _ok(None, "not a Chest row")
    if inside and inside.get("sleeve_faces") is not None:
        sleeve = inside["sleeve_faces"]
        if sleeve >= JACKET_SLEEVE_INSIDE_MIN:
            return _ok("normal", "%d inside face centre(s) measured on sleeve faces (%s)"
                       % (sleeve, inside.get("where", "")))
        return _ok(None, "committed fit measured %d inside face centre(s) on sleeve faces" % sleeve)
    kind = openings_kind(m)["value"]
    if kind in ("jacket", None):
        return _needs("no per-region inside-face measurement for this jacket; the fit gate "
                      "reports a count but not whether the centres are on sleeve faces")
    return _ok(None, "not a jacket row")


def remesh_split(m):
    """\"x\" when the remesh has fewer mirror-pair islands than the source (a fused pair)."""
    remesh = m.get("remesh")
    if not remesh:
        return _needs("no remesh artifact for this row")
    if m.get("slot") not in ("Hands", "Feet"):
        return _ok(False, "slot %r is not a paired hands/feet garment" % m.get("slot"))
    source_pairs = m.get("source", {}).get("mirror_pair_islands", 0)
    remesh_pairs = remesh.get("mirror_pair_islands", 0)
    if source_pairs >= 1 and remesh_pairs <= source_pairs - REMESH_FUSED_MIN_LOSS:
        return _ok("x", "source has %d mirror-pair island(s), remesh %d -> the pair was fused"
                   % (source_pairs, remesh_pairs))
    return _ok(False, "source %d mirror-pair island(s), remesh %d -> not fused"
               % (source_pairs, remesh_pairs))


def strip_fins(m):
    fins = m.get("fins")
    if fins is None:
        fins = (m.get("remesh") or {}).get("fins")
    if fins is None:
        return _needs("no remesh artifact / fin measurement for this row")
    value, reason, needs = extra.fin_verdict(fins)
    if needs:
        return _needs(reason)
    # A gate that matches no face cannot change the bake, so hand True / auto False is inert.
    return _ok(value, reason, inert=not (fins.get("candidates") or 0))


def basecolor_guard(m):
    """True only when the wrong-surface hit share is in the refill band."""
    base = (m.get("remesh") or {}).get("basecolor") or m.get("basecolor")
    if not base or base.get("bad_share") is None:
        return _needs("no basecolor cage-hit measurement for this row")
    share = base["bad_share"]
    if BASECOLOR_MIN_SHARE <= share <= BASECOLOR_MAX_SHARE:
        return _ok(True, "wrong-surface hit share %.2f%% in the refill band [%.0f%%, %.1f%%]"
                   % (100.0 * share, 100.0 * BASECOLOR_MIN_SHARE, 100.0 * BASECOLOR_MAX_SHARE))
    return _ok(False, "wrong-surface hit share %.2f%% outside the refill band [%.0f%%, %.1f%%]"
               % (100.0 * share, 100.0 * BASECOLOR_MIN_SHARE, 100.0 * BASECOLOR_MAX_SHARE))


def place_lift_m(m):
    """The measured waistband drop below the body waist, rounded; 0 within tolerance."""
    if m.get("slot") != "Legs":
        return _ok(0.0, "not a legwear row")
    waist = m.get("waist")
    if not waist or waist.get("needed_lift_m") is None:
        return _needs("no usable fitted-blend waist measurement (the stored armature modifier "
                      "evaluates to a 30x span on this artifact)")
    needed = waist["needed_lift_m"]
    if abs(needed) <= LIFT_TOL_M:
        return _ok(0.0, "waistband %.1f mm below the waist, within the %.0f mm tolerance"
                   % (1000.0 * needed, 1000.0 * LIFT_TOL_M))
    rounded = round(needed / LIFT_ROUND_M) * LIFT_ROUND_M
    return _ok(round(rounded, 3), "waistband %.1f mm below the waist -> %.2f m lift"
               % (1000.0 * needed, rounded))


def drop_invented(m):
    """True when the cut's own detector reports invented faces; never on legwear.

    Decided at CUT time, not from a stored log: on any non-legwear row the drop only acts on faces
    the cut detected as invented, so a row with none is a no-op and the value stays True. Legwear
    is False unconditionally - Police_Pants' build-229 cut dropped thigh panels (61 invented faces).
    24 phase-1 rows were hand True against auto False on 0 measured faces; this is the rule the
    brief fixes to True-unless-legwear.
    """
    cut = m.get("cut") or {}
    faces = cut.get("faces")
    if m.get("slot") == "Legs":
        return _ok(False, "legwear: never drop (Police_Pants build 229 lost thigh panels); cut "
                          "measured %s invented face(s)" % faces)
    if faces:
        return _ok(True, "cut measured %d invented face(s), removed=%d (build %s)"
                   % (faces, cut.get("removed", 0), cut.get("build")))
    return _ok(True, "cut measured %s invented face(s) (build %s); the non-legwear drop is "
                     "decided at cut time and is a no-op when there are none"
               % (faces, cut.get("build")))


SWITCHES = (
    ("openings", openings_kind),
    ("source_clean", source_clean),
    ("size_from", size_from),
    ("sleeve_fit", sleeve_fit),
    ("jacket_point_clear", jacket_point_clear),
    ("remesh_split", remesh_split),
    ("strip_fins", strip_fins),
    ("basecolor_guard", basecolor_guard),
    ("place_lift_m", place_lift_m),
    ("drop_invented", drop_invented),
)


def decide(m):
    """{switch: {value, reason, needs_run}} for one garment measurement."""
    return {name: rule(m) for name, rule in SWITCHES}


# ==================================================================================================
# WIRING (phase 2b): the measured value becomes the DEFAULT only where a row declared nothing.
# ==================================================================================================
# The five switches that get an auto default now, and the stage that decides each one. Decided there
# from data the stage already has - the cut knows the slot, the source knows its own loops, the fit
# knows the source's opening span, the bake holds the unwrapped mesh and its own cage-hit count. No
# extra remesh and no extra fit pass.
WIRED = ("drop_invented", "source_clean", "size_from", "strip_fins", "basecolor_guard")
STAGE_OF = {"drop_invented": "cut", "source_clean": "source", "size_from": "fit",
            "strip_fins": "bake", "basecolor_guard": "bake"}
# The value every one of these rows has today when it declares nothing. Kept when the measured rule
# would be INERT (it cannot change the mesh) - a wired default must not spend a behavioural change on
# a measurement that says "nothing to do" - and when the stage has no measurement for the row.
OLD_DEFAULT = {"drop_invented": False, "source_clean": False, "size_from": "",
               "strip_fins": False, "basecolor_guard": False}
RULE_OF = dict(SWITCHES)


def _rule_measurement(switch, m):
    """Run the committed rule; None when the stage has no measurement for this switch."""
    if not m:
        return None
    result = RULE_OF[switch](m)
    return result


def resolve_switch(switch, row, measurement):
    """Resolve ONE wired switch for one row: explicit wins, else the measured default.

    Returns {switch, value, explicit, auto, reason, needs_run}. `auto` is the rule's own value even
    when `value` keeps today's default, so the resolution table can show both and say why.
    """
    if switch not in WIRED:
        raise KeyError("%r is not a wired switch; wired are %s" % (switch, ", ".join(WIRED)))
    explicit = (row.get("explicit_switches") or {})
    if switch in explicit:
        value = explicit[switch]
        if switch == "source_clean" and value is True:
            value = "rips"                     # the pre-mode spelling means "rips"
        return {"switch": switch, "value": value, "explicit": True, "auto": None,
                "reason": "explicit row value", "needs_run": False}
    result = _rule_measurement(switch, measurement)
    if result is None or result.get("needs_run") or result.get("value") is None:
        reason = (result or {}).get("reason") or "no measurement at %s time" % STAGE_OF[switch]
        return {"switch": switch, "value": OLD_DEFAULT[switch], "explicit": False, "auto": None,
                "reason": "%s -> keep today's default %r" % (reason, OLD_DEFAULT[switch]),
                "needs_run": True}
    auto = result["value"]
    if result.get("inert"):
        # The rule measures a no-op. Wire today's default so the effective value does not move.
        return {"switch": switch, "value": OLD_DEFAULT[switch], "explicit": False, "auto": auto,
                "reason": "%s - inert: it cannot change the mesh, so today's default %r is kept"
                          % (result.get("reason", ""), OLD_DEFAULT[switch]),
                "needs_run": False}
    return {"switch": switch, "value": auto, "explicit": False, "auto": auto,
            "reason": result.get("reason", ""), "needs_run": False}


def fmt(value):
    """The value as the SWITCH log spells it: True/False/'rips'/'openings'/0.03, never Python repr."""
    if value is True:
        return "True"
    if value is False:
        return "False"
    if value is None:
        return "-"
    return str(value)


def apply_switch(switch, row, measurement):
    """Resolve and WRITE the value back onto the row (an explicit value is already there)."""
    decision = resolve_switch(switch, row, measurement)
    if not decision["explicit"]:
        row[switch] = decision["value"]
    return decision


def switch_line(item, decision):
    """The one log line a decision prints, to the stage log and the run notes."""
    if decision["explicit"]:
        return "SWITCH_HAND|%s|%s|%s" % (item, decision["switch"], fmt(decision["value"]))
    return "SWITCH_AUTO|%s|%s|%s|%s" % (item, decision["switch"], fmt(decision["value"]),
                                        decision["reason"])


# --- the resolution table (`--dry-run`) -----------------------------------------------------------
def _cache_tag(name):
    return name.replace(" ", "_")


def load_measurement(root, name):
    """The committed probe for one row, or {} - the table's `auto` column before a stage runs.

    `--dry-run` writes nothing and runs no Blender, so it reads the probes phase 2b already produced:
    `artifacts/switch-auto-2/measure` (source) and `artifacts/switch-auto-3/remesh` (pre-strip remesh:
    fins + basecolor cage-hit share). Every entry is labelled in the table as CACHED, and the stage
    re-decides live when it runs.
    """
    import json
    import os
    tag = _cache_tag(name)
    out = {}
    for relative in (("artifacts", "switch-auto-2", "measure"), ("artifacts", "switch-auto-3", "measure")):
        path = os.path.join(root, *relative, tag + ".json")
        if os.path.exists(path):
            try:
                with open(path, "r", encoding="utf-8") as handle:
                    out.update(json.load(handle))
            except (OSError, ValueError):
                pass
    remesh_path = os.path.join(root, "artifacts", "switch-auto-3", "remesh", tag + ".json")
    if os.path.exists(remesh_path):
        try:
            with open(remesh_path, "r", encoding="utf-8") as handle:
                probe = json.load(handle)
        except (OSError, ValueError):
            probe = {}
        if isinstance(probe, dict):
            # The remesh probe is a full measurement-shaped dict (`source` + `remesh`), not a bare
            # fins record: merge its two halves where the rules look for them.
            if isinstance(probe.get("source"), dict):
                out["source"] = probe["source"]
            if isinstance(probe.get("remesh"), dict):
                out["remesh"] = probe["remesh"]
                if probe["remesh"].get("fins") is not None:
                    out["fins"] = probe["remesh"]["fins"]
                if probe["remesh"].get("basecolor") is not None:
                    out["basecolor"] = probe["remesh"]["basecolor"]
            for key, value in probe.items():
                if key not in ("source", "remesh"):
                    out.setdefault(key, value)
    return out


def resolution(rows, root):
    """Per row and wired switch: explicit / auto / effective, for the `--dry-run` table."""
    table = []
    for row in rows:
        name = row["source_object"]
        measurement = load_measurement(root, name)
        # A row's slot and its explicit keys always come from the registry, never from the probe.
        measurement.setdefault("slot", row.get("slot"))
        for switch in WIRED:
            decision = resolve_switch(switch, row, measurement)
            table.append(dict(decision, item=name, slot=row.get("slot"),
                              cached=bool(measurement), stage=STAGE_OF[switch]))
    return table

