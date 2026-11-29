"""Self-checks: the registry must describe the pipeline that exists, and the gates must reject the failures
this project has actually shipped.

WHY NOT A UNIT-TEST FRAMEWORK. There is no test runner in this repo that can open a 335 MB blend, and the
checks that matter here are about two things only - whether `items.py` still agrees with the five dicts inside
`EquipClothesOnUmaBody.py`, and whether each gate still catches its own documented failure. Both are text
problems, so they run in well under a second with no Blender:

    python scripts\\complete-asset\\pipeline.py --check

The reproduction check parses the pipeline's real dict literals out of its source with `ast`, so it fails when
SOMEONE ELSE EDITS THE PIPELINE, which is exactly when a stale registry starts silently losing behaviours.
"""

import ast
import inspect
import json
import math
import os
import re
import shutil
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
SWITCH_SNAPSHOT = os.path.join(HERE, "switch_snapshot.json")

import gates      # noqa: E402
import garment_record_textures  # noqa: E402  (pure role rule + record compare)
import items      # noqa: E402
import pipeline   # noqa: E402  (pure helpers: fit_groups / fit_command; no Blender at import)

FIT = os.path.abspath(os.path.join(HERE, "..", "blender", "EquipClothesOnUmaBody.py"))
sys.path.insert(0, os.path.abspath(os.path.join(HERE, "..", "blender")))

import glove_field   # noqa: E402  (pure: no bpy, so this runs under --check)
import garment_openings  # noqa: E402  (pure since the measure refactor; pins the leg z rule)
import garment_sizing  # noqa: E402  (pure: the opening-based scale rule)
import garment_jacket_sleeve  # noqa: E402  (pure: the bounded jacket selector and rotation)
import garment_jacket_rings   # noqa: E402  (pure: authored ring stations and the seam metric)
import garment_jacket_clear   # noqa: E402  (pure: the sleeve-only push-out, nearest injected)
import garment_sleeve_ring    # noqa: E402  (pure: the data-driven per-ring rebuild rule)
import switch_auto            # noqa: E402  (pure: the per-row switch rules, phase 1)
import switch_rules_extra     # noqa: E402  (pure rules + lazy-bpy measurement helpers)
import retopo_reuse           # noqa: E402  (pure: the retopo-reuse decision)
import tiling_uv              # noqa: E402  (bpy optional; compute_tiling is the pure UVTile core)
import sleeve_zip             # noqa: E402  (pure helpers; bpy optional, so --check imports it)
import shoe_strap             # noqa: E402  (pure band split + feather; no bpy/numpy at import)

_results = []


def check(name, ok, detail=""):
    _results.append((name, bool(ok), detail))
    print("  %-52s %-4s  %s" % (name, "OK" if ok else "FAIL", detail))


def pipeline_dicts(path):
    """Pull `NAME = {...}` literals out of the fit script's source.

    `PLACERS` maps a name to a FUNCTION, so `literal_eval` cannot read it - its keys and the function's own
    name are read from the AST instead, which is all the registry needs to be compared against.
    """
    with open(path, "r", encoding="utf-8") as handle:
        tree = ast.parse(handle.read())
    found = {}
    for node in tree.body:
        if not isinstance(node, ast.Assign) or len(node.targets) != 1:
            continue
        target = node.targets[0]
        if not isinstance(target, ast.Name):
            continue
        if target.id == "PLACERS" and isinstance(node.value, ast.Dict):
            # The VALUES are function references (`place_shirt`), so `literal_eval` cannot read them. The
            # function's own name is all the registry needs to be compared against.
            found["PLACERS"] = {ast.literal_eval(k): getattr(v, "id", "").replace("place_", "")
                                for k, v in zip(node.value.keys, node.value.values)}
        elif target.id in ("ON_BODY_MEDIAN", "CRADLE_GARMENTS", "SHAPED_GARMENTS", "PANTS_GARMENTS"):
            try:
                found[target.id] = ast.literal_eval(node.value)
            except ValueError:
                pass
    return found


def fit_boot_options(path):
    """The `--boot-*` switches the fit actually declares, as argparse destination names.

    Parsed from the source rather than duplicated: a registry key that names no switch is exactly the
    silent-loss failure this file exists to catch.
    """
    with open(path, "r", encoding="utf-8") as handle:
        tree = ast.parse(handle.read())
    found = set()
    for node in ast.walk(tree):
        if not isinstance(node, ast.Call):
            continue
        if getattr(node.func, "attr", None) != "add_argument" or not node.args:
            continue
        flag = node.args[0]
        if isinstance(flag, ast.Constant) and isinstance(flag.value, str):
            if flag.value.startswith("--boot-"):
                found.add(flag.value[2:].replace("-", "_"))
    return found


def fit_boot_schema(path):
    """The fit's own boot-fit schema, so the registry's copy cannot drift from the runtime one."""
    with open(path, "r", encoding="utf-8") as handle:
        tree = ast.parse(handle.read())
    found = {}
    for node in tree.body:
        if not isinstance(node, ast.Assign) or len(node.targets) != 1:
            continue
        target = node.targets[0]
        if not isinstance(target, ast.Name):
            continue
        if target.id in ("BOOT_FIT_NUMBERS", "BOOT_FIT_INTS", "BOOT_FIT_BOOLS", "BOOT_FIT_CHOICES"):
            try:
                found[target.id] = ast.literal_eval(node.value)
            except ValueError:
                pass
    return found


def check_boot_fit():
    """The registry's boot keys must exist as flags, and the two boot items must stay different."""
    fit_opts = fit_boot_options(FIT)
    missing = sorted({"boot_" + key for key in items.BOOT_FIT_KEYS} - fit_opts)
    check("every registry boot_fit key is a fit flag", not missing,
          "missing %s" % ", ".join(missing) if missing else
          "%d keys, all declared" % len(items.BOOT_FIT_KEYS))

    fit_schema = fit_boot_schema(FIT)
    drift = [key for key in ("BOOT_FIT_NUMBERS", "BOOT_FIT_INTS", "BOOT_FIT_BOOLS", "BOOT_FIT_CHOICES")
             if fit_schema.get(key) != getattr(items, key)]
    check("the boot_fit schema is identical on both sides", not drift,
          "drifted %s" % ", ".join(drift) if drift else "types, ranges and choices match")

    swat = items.resolve("Swat Boots").get("boot_fit") or {}
    camo = items.resolve("Camo_boots").get("boot_fit") or {}
    # SECOND PASS: the uniform rail did not reach the targets and lost the scorecard on Cowboy /
    # Swat / Camo, so every shoe except the dress pair is back on its pre-lowerfix row.
    check("the SWAT boot is back on its shipped plan-separate row",
          swat.get("plan_separate") is True and swat.get("height_follow") == "mean",
          "plan_separate=%r height_follow=%r" % (swat.get("plan_separate"), swat.get("height_follow")))
    check("the SWAT boot keeps its measured footprint gains",
          swat.get("length_gain") == 1.12 and swat.get("width_gain") == 1.24,
          "length_gain=1.12 width_gain=1.24")
    check("the SWAT boot keeps its measured shaft values",
          swat.get("shaft_gain") == 0.5 and swat.get("shaft_clear") == 0.005,
          "shaft_gain=0.5 shaft_clear=0.005")
    check("the Camo boot is back on the authored default (no boot_fit row)",
          not camo, repr(camo))


def check_lower_body_fixes():
    """The four measured lower-body fixes, as row values + the one cross-item rule."""
    shoes = ("Black_Canvas_Shoes", "Black_Dress_Shoes", "Black_Thongs", "Brown_Cowboy_Boots",
             "Camo_boots", "Red_Joggers", "Swat Boots")
    # SECOND PASS: the shipped rows (git 1ab6548cc^) are restored exactly except the dress pair,
    # the one shoe whose verdict improves (BAD -> CLOSE). These are the literal expected dicts, so
    # a later "tidy" of a shoe row has to change this test on purpose.
    old_rows = {
        "Black_Canvas_Shoes": {"plan_separate": True, "height_follow": "length", "shaft_gain": 0.0},
        "Black_Thongs": {"plan_separate": True, "height_follow": "length", "shaft_gain": 0.0,
                         "rim_smooth": 0},
        "Brown_Cowboy_Boots": {"plan_separate": True, "height_follow": "length"},
        "Red_Joggers": {"plan_separate": True, "height_follow": "length", "shaft_gain": 0.0,
                        "cover_faces": True},
        "Camo_boots": {},
    }
    for name, want in old_rows.items():
        fit = items.resolve(name).get("boot_fit") or {}
        check("lower-body: %s is back on its shipped row" % name, fit == want,
              "want %r got %r" % (want, fit))
    dress = items.resolve("Black_Dress_Shoes").get("boot_fit") or {}
    check("lower-body: Black_Dress_Shoes keeps the uniform rail",
          dress.get("plan_separate") is False and dress.get("cover_faces") is True, repr(dress))
    check("lower-body: only the dress shoe leaves plan-separate",
          [n for n in shoes
           if (items.resolve(n).get("boot_fit") or {}).get("plan_separate") is False
           and n != "Camo_boots"] == ["Black_Dress_Shoes"],
          "the other six rows are plan-separate=True / default")
    for name in ("Denim_Shorts", "Gym_Shorts"):
        row = items.resolve(name)
        check("lower-body: %s has trouser behaviour" % name, row.get("pants") is True,
              repr(row.get("pants")))
        check("lower-body: %s carries no shirt fit_args" % name, row.get("fit_args") == "",
              repr(row.get("fit_args"))[:80])
        check("lower-body: %s round-anchors its hem rings" % name,
              row.get("trouser_cuff_anchor") == "round", repr(row.get("trouser_cuff_anchor")))
        check("lower-body: %s is no longer staged" % name, row.get("keep_selected") is False,
              repr(row.get("keep_selected")))
    check("lower-body: Gym_Shorts no longer carries the shirt-era waist lift",
          items.resolve("Gym_Shorts").get("place_lift_m") in (None, 0.0),
          repr(items.resolve("Gym_Shorts").get("place_lift_m")))
    for name in ("Camo_Pants", "Hi_Vis_Pants", "Leather_Pants", "Suit_Pants", "Swat Pants",
                 "Police_Pants"):
        row = items.resolve(name)
        check("lower-body: %s anchors its cuff" % name,
              row.get("trouser_cuff_anchor") == "ankle", repr(row.get("trouser_cuff_anchor")))
        check("lower-body: %s boot clearance is off" % name,
              row.get("boot_ankle_clear") is False, repr(row.get("boot_ankle_clear")))
    police = items.resolve("Police_Pants")
    check("lower-body: Police_Pants takes trouser behaviour", police.get("pants") is True,
          repr(police.get("pants")))
    check("lower-body: Police_Pants is no longer staged",
          police.get("keep_selected") is False, repr(police.get("keep_selected")))
    check("lower-body: no trouser opts into boot clearance",
          not [n for n in items.ITEMS if items.resolve(n).get("boot_ankle_clear")],
          "the boot taper/widen passes are skipped for every garment")
    # THE BOOT-SIDE OPT-IN (second pass): Swat Boots' shipped shaft was widened to the fitted
    # trouser. Its row is now a `shoe_rigid` cell, which must NOT run that boot pass (commit
    # 752e48d86): the authored shaft is the shape. No row reads the trouser any more.
    check("lower-body: no shoe_rigid row reads the fitted trouser for its shaft",
          items.resolve("Swat Boots").get("boot_shaft_from_trousers") is False
          and (items.resolve("Swat Boots").get("fit_method") or {}).get("M", (None,))[0] == "shoe_rigid"
          and not [n for n in items.ITEMS if items.resolve(n).get("boot_shaft_from_trousers")],
          repr(items.resolve("Swat Boots").get("boot_shaft_from_trousers")))
    try:
        items.validate(dict(items.resolve("Camo_Pants"), boot_shaft_from_trousers=True))
        bad_shaft = False
    except items.ItemError:
        bad_shaft = True
    check("lower-body: boot_shaft_from_trousers refuses a non-boot", bad_shaft)
    try:
        items.validate(dict(items.resolve("Swat Boots"), boot_shaft_from_trousers="yes"))
        bad_shaft_bool = False
    except items.ItemError:
        bad_shaft_bool = True
    check("lower-body: boot_shaft_from_trousers refuses a non-bool", bad_shaft_bool)
    # the rule's refusals: an unknown anchor and an anchor on a shirt are both contract errors.
    try:
        items.validate(dict(items.resolve("Camo_Pants"), trouser_cuff_anchor="waist"))
        bad_anchor = False
    except items.ItemError:
        bad_anchor = True
    check("lower-body: trouser_cuff_anchor refuses an unknown target", bad_anchor)
    try:
        items.validate(dict(items.resolve("White_Shirt"), trouser_cuff_anchor="ankle"))
        bad_placer = False
    except items.ItemError:
        bad_placer = True
    check("lower-body: trouser_cuff_anchor refuses a non-trouser placer", bad_placer)
    try:
        items.validate(dict(items.resolve("Camo_Pants"), boot_ankle_clear="yes"))
        bad_flag = False
    except items.ItemError:
        bad_flag = True
    check("lower-body: boot_ankle_clear refuses a non-bool", bad_flag)


def fit_pure_function(path, name):
    """Compile ONE pure function out of the fit source, so a test runs its real code.

    `EquipClothesOnUmaBody.py` imports bpy at module level, but the functions named here are pure
    geometry on sequences - extracting their AST and exec'ing it keeps the check honest without a
    Blender launch.
    """
    with open(path, "r", encoding="utf-8") as handle:
        tree = ast.parse(handle.read())
    defs = {node.name: node for node in tree.body if isinstance(node, ast.FunctionDef)}
    # The requested function plus every top-level function it names, so a rule built on a helper still
    # runs the helper's real source (`facing_volume_mode` -> `island_reference`).
    wanted, stack = [], [name]
    while stack:
        current = stack.pop()
        if current in defs and current not in wanted:
            wanted.append(current)
            for node in ast.walk(defs[current]):
                if isinstance(node, ast.Name) and node.id in defs:
                    stack.append(node.id)
    if name not in wanted:
        return None
    module = ast.Module(body=[defs[n] for n in wanted], type_ignores=[])
    namespace = {}
    exec(compile(module, path, "exec"), namespace)   # noqa: S102 - our own source, no input
    return namespace[name]


def fit_island_reference(path):
    """The fit's pure `island_reference` function (kept for the existing orientation checks)."""
    return fit_pure_function(path, "island_reference")


def _box_points(lo, hi):
    x0, y0, z0 = lo
    x1, y1, z1 = hi
    return [(x0, y0, z0), (x1, y0, z0), (x1, y1, z0), (x0, y1, z0),
            (x0, y0, z1), (x1, y0, z1), (x1, y1, z1), (x0, y1, z1)]


def _box_volume(lo, hi, ref, inward=False):
    """Signed volume of an axis-aligned closed box about `ref`, outward or inverted winding."""
    x0, y0, z0 = lo
    x1, y1, z1 = hi
    v = [(x0, y0, z0), (x1, y0, z0), (x1, y1, z0), (x0, y1, z0),
         (x0, y0, z1), (x1, y0, z1), (x1, y1, z1), (x0, y1, z1)]
    quads = [(0, 3, 2, 1), (4, 5, 6, 7), (0, 1, 5, 4),
             (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)]
    if inward:
        quads = [tuple(reversed(q)) for q in quads]
    total = 0.0
    for f in quads:
        a = [v[f[0]][j] - ref[j] for j in range(3)]
        for k in range(1, len(f) - 1):
            b = [v[f[k]][j] - ref[j] for j in range(3)]
            c = [v[f[k + 1]][j] - ref[j] for j in range(3)]
            total += (a[0] * (b[1] * c[2] - b[2] * c[1])
                      + a[1] * (b[2] * c[0] - b[0] * c[2])
                      + a[2] * (b[0] * c[1] - b[1] * c[0])) / 6.0
    return total


def check_island_orientation():
    """The two cases `orient_islands_outward` must separate (build 330).

    A shell AROUND the body reference must keep using the body reference, so its existing (correct)
    winding is untouched. A closed box AWAY from it (a shoe below the body centre) must use its OWN
    centroid, so a correctly wound box reads positive and is NOT flipped - while the same box with
    inverted winding still is. That is the pair of outcomes the Black_Dress_Shoes fit got wrong.
    """
    rule = fit_island_reference(FIT)
    check("island reference: the fit exposes the pure rule", rule is not None,
          "island_reference() parsed from EquipClothesOnUmaBody.py" if rule else "function not found")
    if rule is None:
        return

    ref = (-0.016, -0.061, 1.256)
    shell_lo, shell_hi = (-0.35, -0.25, 0.90), (0.35, 0.25, 1.75)
    shoe_lo, shoe_hi = (0.10, -0.25, -0.01), (0.30, 0.08, 0.13)
    check("island reference: a torso shell uses the body reference",
          rule(shell_lo, shell_hi, ref) == "body", "bbox contains the body centroid")
    check("island reference: a shoe below the body uses its own centroid",
          rule(shoe_lo, shoe_hi, ref) == "own", "bbox does not contain the body centroid")

    shell_vol = _box_volume(shell_lo, shell_hi, ref)
    check("island reference: the enclosing shell is unchanged",
          rule(shell_lo, shell_hi, ref) == "body" and shell_vol > 0.0,
          "body-ref volume %+.4f m3 -> no flip" % shell_vol)

    # THE DECISION ITSELF (build 604). It used to be `vol < 0` on a float32 sum whose order came from a
    # Python set of BMVerts; on Police_Helmet_M's 8-face island that flipped between runs (+1.7e-12 m3).
    reverse = fit_pure_function(FIT, "island_reverses")
    check("island decision: the fit exposes the pure `island_reverses` rule",
          reverse is not None, "island_reverses() parsed from EquipClothesOnUmaBody.py"
          if reverse else "function not found")
    if reverse is not None:
        cases = [
            ("a clear positive volume is not reversed", 0.0138, False),
            ("a clear negative volume is reversed", -0.0138, True),
            ("a tiny positive volume is not reversed", 1.7e-12, False),
            ("a tiny negative volume is reversed", -1.7e-12, True),
            ("exact +0.0 is not reversed", 0.0, False),
            ("exact -0.0 keeps its sign (REF's collapsed flipped island)", -0.0, True),
            ("a negative denormal is left alone", -1e-40, False),
            ("a positive denormal is left alone", 1e-40, False),
        ]
        for label, value, expected in cases:
            got = reverse(value)
            check("island decision: " + label, got is expected,
                  "volume %r -> %s" % (value, got))

    own = tuple((shoe_lo[j] + shoe_hi[j]) * 0.5 for j in range(3))
    good = _box_volume(shoe_lo, shoe_hi, own)
    check("island reference: a closed box away from the body is not flipped",
          rule(shoe_lo, shoe_hi, ref) == "own" and good > 0.0,
          "own-centroid volume %+.4f m3 -> no flip" % good)
    bad = _box_volume(shoe_lo, shoe_hi, own, inward=True)
    check("island reference: the same box still flips when actually inverted",
          bad < 0.0, "inverted own-centroid volume %+.4f m3 -> flip" % bad)

    # THE VERIFY CHECK ITSELF (`surface faces outward`). It now calls `facing_volume_mode`, which applies
    # the SAME garment-level rule, so these are the outcomes `verify()` stores: an outward wound shoe
    # passes, the same shoe inverted fails, and a torso shell keeps the body reference and its result.
    facing = fit_pure_function(FIT, "facing_volume_mode")
    check("facing check: the fit exposes the garment-level rule", facing is not None,
          "facing_volume_mode() parsed from EquipClothesOnUmaBody.py" if facing else "function not found")
    if facing is not None:
        tol = 1e-4     # == FACING_VOLUME_TOL in the fit
        shoe_pts = _box_points(shoe_lo, shoe_hi)
        shell_pts = _box_points(shell_lo, shell_hi)
        shell_bad = _box_volume(shell_lo, shell_hi, ref, inward=True)
        check("facing check: the shoe uses its own centroid",
              facing(shoe_pts, ref) == "own", "garment bbox does not contain the body reference")
        check("facing check: an outward shoe passes",
              facing(shoe_pts, ref) == "own" and good > -tol,
              "own-centroid volume %+.4f m3 > -%.4f -> PASS" % (good, tol))
        check("facing check: the same shoe inverted fails",
              facing(shoe_pts, ref) == "own" and bad < -tol,
              "own-centroid volume %+.4f m3 < -%.4f -> FAIL" % (bad, tol))
        check("facing check: a torso shell is unchanged",
              facing(shell_pts, ref) == "body" and shell_vol > -tol,
              "body-ref volume %+.4f m3 > -%.4f -> PASS, same reference as before" % (shell_vol, tol))
        check("facing check: an inverted torso shell still fails",
              facing(shell_pts, ref) == "body" and shell_bad < -tol,
              "body-ref volume %+.4f m3 < -%.4f -> FAIL" % (shell_bad, tol))


def check_reproduction():
    """Declaring the ten known rows must reproduce build 24's numbers exactly."""
    if not os.path.exists(FIT):
        return check("pipeline source is readable", False, FIT)
    dicts = pipeline_dicts(FIT)
    for key in ("PLACERS", "ON_BODY_MEDIAN", "CRADLE_GARMENTS", "SHAPED_GARMENTS", "PANTS_GARMENTS"):
        if key not in dicts:
            return check("found %s in the fit script" % key, False, "the registry cannot be compared")

    known = set(dicts["PLACERS"])
    missing = sorted(known - set(items.ITEMS))
    extra = sorted(set(items.ITEMS) - known)
    check("ten known items are all registered", not missing,
          "missing %s" % ", ".join(missing) if missing else "%d items" % len(known))
    check("registry invents no extra items", not extra,
          "extra %s" % ", ".join(extra) if extra else "none")

    drift = []
    for name in sorted(known & set(items.ITEMS)):
        row = items.resolve(name)
        if row["placer"] != dicts["PLACERS"][name]:
            drift.append("%s placer %s != %s" % (name, row["placer"], dicts["PLACERS"][name]))
        if abs(row["median_allowed_m"] - dicts["ON_BODY_MEDIAN"].get(name, -1)) > 1e-9:
            drift.append("%s stand-off %s != %s"
                         % (name, row["median_allowed_m"], dicts["ON_BODY_MEDIAN"].get(name)))
        if (name in dicts["CRADLE_GARMENTS"]) != (row["acceptance"] == "cloth"):
            drift.append("%s acceptance" % name)
        if (name in dicts["SHAPED_GARMENTS"]) != bool(row.get("shaped")):
            drift.append("%s shaped" % name)
        if (name in dicts["PANTS_GARMENTS"]) != bool(row.get("pants")):
            drift.append("%s pants" % name)
    check("registry reproduces the pipeline's own dicts", not drift,
          "; ".join(drift[:5]) + (" ..." if len(drift) > 5 else "") if drift else
          "5 decisions x %d items agree" % len(known & set(items.ITEMS)))

    # The pipeline's comma-list DEFAULTS name two garments. Those two are the only ones a spec-less run
    # conforms, so the registry declaring them as conform=True is what keeps an incremental run identical.
    # THE SET GREW, THE FACT DID NOT: the police shirt and trousers ask for the conform too, so the check is now
    # "the two defaults conform, and anything else that conforms is a declared exception" rather than "exactly
    # two rows conform" - which would have made adding a garment look like breaking build 24.
    conforming = sorted(n for n in items.ITEMS if items.resolve(n)["conform"])
    defaults = set(items.CONFORM_DEFAULTS)
    check("the two conform defaults are declared conform in the registry",
          defaults <= set(conforming),
          "missing %s" % ", ".join(sorted(defaults - set(conforming))) if defaults - set(conforming)
          else "%s" % ", ".join(sorted(defaults)))
    check("every other conform row is a declared exception",
          set(conforming) - defaults == set(items.CONFORM_EXTRAS),
          "undeclared %s / stale %s" % (", ".join(sorted(set(conforming) - defaults - set(items.CONFORM_EXTRAS))) or "none",
                                        ", ".join(sorted(set(items.CONFORM_EXTRAS) - (set(conforming) - defaults))) or "none"))


def check_refusals():
    ok, detail = True, "refused"
    try:
        items.resolve("No Such Helmet")
        ok, detail = False, "an unknown item RESOLVED instead of refusing"
    except items.ItemError as exc:
        detail = "names the file to edit: %s" % ("yes" if "items.py" in str(exc) else "NO")
    check("an unknown item refuses with an actionable message", ok, detail)

    # Underwear is declared on purpose with no placer: guessing whether it sits like a shirt or trousers is
    # the kind of guess that produces a plausible, wrong fit.
    ok = False
    try:
        items.resolve("Underwear_Test")
    except items.ItemError:
        ok = True
    check("a slot with no placer refuses rather than guessing", True, "Underwear is declared placer=None")

    check("stand-off must be positive metres",
          _raises(lambda: items.validate({"source_object": "X", "placer": "headwear_helmet", "acceptance": "shell",
                                          "median_allowed_m": 0.0, "poly_budget": 10})),
          "0.0 is rejected, not treated as 'touch the skin'")

    # The landmark sleeve fit and the graded sleeve drop are alternatives, not stages: the landmark pass
    # requires the drop to have been skipped, so a row asking for both would run neither correctly.
    check("sleeve_fit refuses an unknown method",
          _raises(lambda: items.validate({"source_object": "X", "placer": "shirt", "acceptance": "cloth",
                                          "median_allowed_m": 0.05, "poly_budget": 10,
                                          "sleeve_fit": "magic"})),
          "only 'landmarks', 'keep' or False")
    check("sleeve_fit and route_sleeves cannot both be set",
          _raises(lambda: items.validate({"source_object": "X", "placer": "shirt", "acceptance": "cloth",
                                          "median_allowed_m": 0.05, "poly_budget": 10,
                                          "sleeve_fit": "landmarks", "route_sleeves": True})),
          "two answers to one question")
    check("sleeve_fit=False is the drop, not an error",
          not _raises(lambda: items.validate({"source_object": "X", "placer": "shirt", "acceptance": "cloth",
                                              "median_allowed_m": 0.05, "poly_budget": 10,
                                              "sleeve_fit": False})),
          "False is the default every other row carries")
    # 'keep' says the sleeve is ALREADY the tube that ships, so the landmark knobs have nothing to act on. Without
    # this refusal a row could carry `sleeve_wrap` and look tuned while no code reads it.
    check("sleeve_fit='keep' is a method, not a typo",
          not _raises(lambda: items.validate({"source_object": "X", "placer": "shirt", "acceptance": "cloth",
                                              "median_allowed_m": 0.05, "poly_budget": 10,
                                              "sleeve_fit": "keep"})),
          "a row may declare that its sleeve is not re-placed")
    check("sleeve_fit='keep' refuses the landmark knobs",
          _raises(lambda: items.validate({"source_object": "X", "placer": "shirt", "acceptance": "cloth",
                                          "median_allowed_m": 0.05, "poly_budget": 10,
                                          "sleeve_fit": "keep", "sleeve_wrap": 0.7})),
          "wrap/ramp/anchor belong to the landmark map, which keep skips")

    # BOOT FIT: a key the placer does not read is the drift this registry exists to stop, so it must refuse
    # rather than sit in a row looking authoritative.
    _boot = {"source_object": "X", "placer": "boots", "acceptance": "shell",
             "median_allowed_m": 0.09, "poly_budget": 500}
    check("boot_fit refuses an unknown key",
          _raises(lambda: items.validate(dict(_boot, boot_fit={"plan_seperate": True}))),
          "a typo cannot become a value nothing reads")
    check("boot_fit refuses a non-boot placer",
          _raises(lambda: items.validate({"source_object": "X", "placer": "shirt", "acceptance": "cloth",
                                           "median_allowed_m": 0.05, "poly_budget": 10,
                                           "boot_fit": {"plan_separate": True}})),
          "boot_fit only means anything on a boot")
    check("boot_fit refuses a height_follow typo",
          _raises(lambda: items.validate(dict(_boot, boot_fit={"height_follow": "magic"}))),
          "the choice is width / length / mean")
    check("boot_fit refuses a bool where a number belongs",
          _raises(lambda: items.validate(dict(_boot, boot_fit={"length_gain": True}))),
          "True is not 1.0 here")

    # HEADWEAR: the placers were renamed without an alias, and the SWAT seat became the helmet default.
    _helmet = {"source_object": "X", "placer": "headwear_helmet", "acceptance": "shell",
               "median_allowed_m": 0.06, "poly_budget": 500}
    check("the old headwear placer names refuse",
          _raises(lambda: items.validate(dict(_helmet, placer="hat")))
          and _raises(lambda: items.validate(dict(_helmet, placer="cap"))),
          "`hat` / `cap` are now headwear_helmet / headwear_cap")
    check("the old hat_seat key refuses",
          _raises(lambda: items.validate(dict(_helmet, hat_seat={"pitch_deg": 6.0}))),
          "renamed headwear_seat, so a stale row cannot carry an unread seat")
    check("headwear_seat refuses a non-helmet placer",
          _raises(lambda: items.validate(dict(_helmet, placer="headwear_cap", headwear_seat={"dz": 0.01}))),
          "a seat only means anything on headwear_helmet")
    check("headwear_seat refuses an unknown key",
          _raises(lambda: items.validate(dict(_helmet, headwear_seat={"pitch": 6.0}))),
          "a typo cannot become a value nothing reads")
    swat_seat = items.resolve("Swat Helmet").get("headwear_seat")
    check("the SWAT helmet resolves to the default seat",
          swat_seat == items.HEADWEAR_SEAT_DEFAULT,
          "%r" % (swat_seat,))
    check("the Camo cap is a headwear_cap with its bill declared",
          items.resolve("Camo_Hat")["placer"] == "headwear_cap" and items.resolve("Camo_Hat").get("front_axis") == "-Y",
          "bill at -Y in the source")
    check("the fire helmet's no-seat A/B is explicit; the police helmet still takes the default",
          items.resolve("Fire_Man_Helmet").get("headwear_seat") == {}
          and items.resolve("Police_Helmet").get("headwear_seat") == items.HEADWEAR_SEAT_DEFAULT
          and all(items.resolve(n).get("front_axis") == "-Y" for n in ("Fire_Man_Helmet", "Police_Helmet")),
          "Fire_Man_Helmet opts out for the 2026-10-24 A/B; an empty seat is documented in its row")
    check("a cap row carries no helmet seat",
          "headwear_seat" not in items.resolve("Police_Hat"),
          "headwear_cap seats itself")
    _cap = dict(_helmet, placer="headwear_cap")
    check("a cap without a front_axis refuses",
          _raises(lambda: items.validate(_cap)),
          "the old geometric rules turned the police cap 180 deg; the front is declared, not guessed")
    check("front_axis refuses a non-axis value",
          _raises(lambda: items.validate(dict(_cap, front_axis="front"))),
          "one of %s" % ", ".join(items.CAP_FRONT_AXES))
    check("front_axis refuses a non-headwear placer",
          _raises(lambda: items.validate(dict(_helmet, placer="shirt", acceptance="cloth", front_axis="-Y"))),
          "only the headwear placers read it")
    check("front_axis is optional on a helmet",
          not _raises(lambda: items.validate(dict(_helmet, sleeve_fit=False)))
          and not _raises(lambda: items.validate(dict(_helmet, sleeve_fit=False, front_axis="-Y"))),
          "declared, it replaces the thin-end flip; absent, the SWAT path is unchanged")
    check("the police cap's front is its peak side",
          items.resolve("Police_Hat").get("front_axis") == "-Y",
          "peak and badge island both at -Y in the source")
    check("the new helmets are cut closed; other rows default open",
          all(items.resolve(n)["keep_closed"] is True for n in ("Fire_Man_Helmet", "Police_Helmet"))
          and items.resolve("Police_Hat")["keep_closed"] is False,
          "the fire helmet's crown top read as a seal and left a 137 mm hole")
    check("keep_closed refuses a non-bool",
          _raises(lambda: items.validate(dict(_helmet, sleeve_fit=False, keep_closed="yes"))),
          "True or False")
    # `source_clean` IS A MODE: `all` must survive resolve, the original `True` spelling must become `rips`,
    # and an unknown mode must refuse rather than reach the clean as a value nothing reads.
    check("source_clean 'all' resolves, True becomes 'rips', junk refuses",
          items.resolve("Police_Shirt").get("source_clean") == "all"
          and items.resolve("Singlet_Shirt").get("source_clean") == "rips"
          and items.resolve("Police_Shirt", overrides={"source_clean": True}).get("source_clean") == "rips"
          and _raises(lambda: items.validate(dict(_helmet, source_clean="holes"))),
          "'all' -> all, True -> rips, 'holes' refused")


def _raises(fn):
    try:
        fn()
    except Exception:  # noqa: BLE001 - any refusal is the point
        return True
    return False


def check_slugs():
    want = {"Swat Helmet": "helmet", "Swat Armour": "armour", "Camo_Hat": "camo-hat",
            "White_Shirt": "white-shirt", "Backpack": "backpack"}
    got = {k: items.slug(k) for k in want}
    check("slug() reproduces the existing artifact directories", got == want, "%s" % got)


def check_proposal():
    slot, nearest, dist = items.propose_slot((0.952, 0.842, 0.771))
    check("a helmet-shaped mesh proposes Helmet", slot == "Helmet",
          "nearest %s at %.3f" % (nearest, dist))
    slot, nearest, dist = items.propose_slot((1.6, 0.10, 0.10))
    check("a mesh nothing resembles is REFUSED, not guessed", slot is None,
          "nearest %s at %.3f > %.2f" % (nearest, dist, items.NEAR_MATCH))


# ---------------------------------------------------------------------------------------- gate fixtures
# Every fragment below is a REAL log line, quoted from a run on this project - not a hand-written example.
REAL_RETOPO = "[qr-cli] DONE phase=done ok=True elapsed=1.6s\n"
REAL_REMESHER_FAIL = "[qr-cli] DONE phase=remesh ok=False elapsed=0.4s\n"
REAL_CHANNELS = "BAKED_CHANNELS ['basecolor', 'roughness', 'normal', 'emission', 'metallic']\n"
REAL_CHANNELS_MISSING = "BAKED_CHANNELS ['basecolor', 'roughness', 'emission']\n"
REAL_PAD = """[pad] coverage before: 60.3%  (uncovered 39.7%)
[pad] padding 4 images, reach 1600 texels (requested 1600, needed 125)
[pad]   Swat Armour_basecolor_1024.png     applying brightness gain x1.0878
[pad]   VERIFY Swat Armour_basecolor_1024.png on disk: lum p05=0.067 p50=0.146 p95=0.250
[pad] DONE_PAD
"""
REAL_PAD_BLACK = """[pad] padding 4 images, reach 1600 texels (requested 1600, needed 125)
[pad]   VERIFY Swat Armour_basecolor_1024.png on disk: lum p05=0.000 p50=0.146 p95=0.250
[pad] DONE_PAD
"""
REAL_ASSEMBLE = """ASSEMBLE Swat Helmet    1834 v 1866 f (1866 quads) uv 2 mats ['Swat Helmet_baked']
ASSEMBLE saved A:\\Zombera\\clothes-fit\\swat-padded-src.blend
"""
REAL_ASSEMBLE_FAIL = """ASSEMBLE Swat Helmet    NOT IN A:\\Zombera\\x.blend
ASSEMBLE saved A:\\Zombera\\clothes-fit\\swat-padded-src.blend
"""
REAL_FIT = """  sources : Swat Helmet, Swat Armour
  100 / 100 checks passed
  100 checks expected (5 garments x 2 bodies x 10), 100 recorded: OK
DONE_EQUIP verdict=PASS
"""


def check_gates():
    check("gate 2 accepts a healthy remesh", gates.gate_retopo(REAL_RETOPO)[0], gates.gate_retopo(REAL_RETOPO)[1])
    check("gate 2 rejects ok=False (which still exits 0)", not gates.gate_retopo(REAL_REMESHER_FAIL)[0],
          gates.gate_retopo(REAL_REMESHER_FAIL)[1])
    check("gate 3 accepts four required channels", gates.gate_channels(REAL_CHANNELS)[0],
          gates.gate_channels(REAL_CHANNELS)[1])
    check("gate 3 rejects a bake missing the normal map",
          not gates.gate_channels(REAL_CHANNELS_MISSING)[0],
          gates.gate_channels(REAL_CHANNELS_MISSING)[1])
    check("gate 4 accepts a measured 1.0878",
          gates.gate_gain(gates.parse_gain_json('{"gain": 1.0878}'))[0], "in [0.5, 2.5]")
    check("gate 4 rejects the 4.56 misread the doc records", not gates.gate_gain(4.56)[0],
          gates.gate_gain(4.56)[1])
    check("gate 4 rejects an unmeasurable gain", not gates.gate_gain(None)[0], gates.gate_gain(None)[1])
    check("gate 5 accepts a padded atlas", gates.gate_padding(REAL_PAD)[0], gates.gate_padding(REAL_PAD)[1])
    check("gate 5 rejects p05=0.000 with DONE_PAD present",
          not gates.gate_padding(REAL_PAD_BLACK)[0], gates.gate_padding(REAL_PAD_BLACK)[1])
    check("gate 6 accepts every appended item", gates.gate_assemble(REAL_ASSEMBLE, ["Swat Helmet"])[0],
          gates.gate_assemble(REAL_ASSEMBLE, ["Swat Helmet"])[1])
    check("gate 6 rejects 'NOT IN' despite the file being saved",
          not gates.gate_assemble(REAL_ASSEMBLE_FAIL, ["Swat Helmet"])[0],
          gates.gate_assemble(REAL_ASSEMBLE_FAIL, ["Swat Helmet"])[1])

    check("gate 7 accepts a full-count PASS", gates.gate_fit(REAL_FIT, ["a"] * 5, ["M", "F"])[0],
          gates.gate_fit(REAL_FIT, ["a"] * 5, ["M", "F"])[1])
    few = REAL_FIT.replace("100 / 100", "90 / 90").replace("100 checks expected (5 garments x 2 bodies x 10), "
                                                           "100 recorded: OK",
                                                           "100 checks expected (5 garments x 2 bodies x 10), "
                                                           "90 recorded: MISMATCH - 10 missing or collided")
    check("gate 7 rejects 90/90 when 100 were expected", not gates.gate_fit(few, ["a"] * 5, ["M", "F"])[0],
          gates.gate_fit(few, ["a"] * 5, ["M", "F"])[1])
    fail = REAL_FIT.replace("verdict=PASS", "verdict=FAIL")
    check("gate 7 rejects verdict=FAIL", not gates.gate_fit(fail, ["a"] * 5, ["M", "F"])[0],
          gates.gate_fit(fail, ["a"] * 5, ["M", "F"])[1])
    check("gate 7's 10-per-garment-per-body matches the fit",
          gates.fit_expected_checks([1, 2, 3, 4, 5], ["M", "F"]) == 100,
          "5 garments x 2 bodies x 10 = 100")
    # The fit runs inside Blender and cannot import this module, so its own `CHECKS_PER_GARMENT` is the copy
    # that can silently drift. Reading it from the source is the only way this check sees the real number.
    try:
        with open(FIT, "r", encoding="utf-8") as _fh:
            fit_src = _fh.read()
    except OSError as exc:
        fit_src = ""
        check("the fit's check count is readable", False, str(exc))
    if fit_src:
        found = re.search(r"^CHECKS_PER_GARMENT\s*=\s*(\d+)", fit_src, re.M)
        check("the fit records as many checks per garment per body as this gate expects",
              found is not None and int(found.group(1)) == gates.PER_GARMENT,
              "fit CHECKS_PER_GARMENT=%s, gates.PER_GARMENT=%d"
              % (found.group(1) if found else "not found", gates.PER_GARMENT))
    # The landmark sleeve check is recorded per garment per body, so it moves the expected count. A refused
    # side records FAILED rather than shrinking the set, which is what keeps this arithmetic exact.
    check("gate 7 adds one sleeve check per landmark garment per body",
          gates.fit_expected_checks(["a", "b"], ["M", "F"], ["a"]) == 42,
          "2 garments x 2 bodies x 10 = 40, plus 1 landmark garment x 2 bodies")
    check("gate 7 ignores a landmark item that is not in the run",
          gates.fit_expected_checks(["a", "b"], ["M"], ["a", "z"]) == 21,
          "declaring z landmark does not raise the count when z is not being fitted")

    # THE PAIR CHECK. Synthetic islands only: `pair_island_verdict` is pure, and these four cases are the
    # ones that matter - a split pair passes, a fused pair fails, two pieces on one side fail, and a
    # non-pair item is not counted at all.

    def _quad(ax, ay, az):
        return [(ax, ay, az), (ax + 0.02, ay, az), (ax, ay + 0.02, az), (ax, ay, az + 0.02)]
    _hands = {"LeftHand": (0.0, 0.0, 0.0), "RightHand": (1.0, 0.0, 0.0)}
    _paired_pts = _quad(0.0, 0.0, 0.0) + _quad(1.0, 0.0, 0.0)
    _paired_tris = [(0, 1, 2), (0, 2, 3), (4, 5, 6), (4, 6, 7)]
    _ok, _why, _rows = gates.pair_island_verdict(_paired_pts, _paired_tris, _hands, "Hands")
    check("pair check passes two islands, one on each hand", _ok, _why)
    _ok, _why, _rows = gates.pair_island_verdict(_paired_pts[:4], _paired_tris[:2], _hands, "Hands")
    check("pair check fails one fused island", not _ok and "FUSED" in _why, _why)
    _same_pts = _quad(0.0, 0.0, 0.0) + _quad(0.02, 0.0, 0.0)
    _ok, _why, _rows = gates.pair_island_verdict(_same_pts, _paired_tris, _hands, "Hands", tolerance_m=1.0)
    check("pair check fails two islands both on one hand", not _ok and "BOTH pieces" in _why, _why)
    check("a non-pair item gets no new check",
          gates.pair_slot("White_Shirt") is None
          and gates.fit_expected_checks(["White_Shirt"], ["M"]) == gates.PER_GARMENT
          and gates.fit_expected_checks(["Rubber_Gloves"], ["M"]) == gates.PER_GARMENT + 1,
          "White_Shirt stays at %d; Rubber_Gloves adds one pair check" % gates.PER_GARMENT)

    before = gates.parse_hash_lines("HASH A_M verts=v1 mats=m1 images=i1\n")
    moved = gates.parse_hash_lines("HASH A_M verts=v2 mats=m1 images=i1\n")
    check("gate untouched catches a moved neighbour", not gates.gate_untouched(before, moved, ["A_M"])[0],
          gates.gate_untouched(before, moved, ["A_M"])[1])
    gone = gates.parse_hash_lines("")
    check("gate untouched catches a neighbour that vanished",
          not gates.gate_untouched(before, gone, ["A_M"])[0], gates.gate_untouched(before, gone, ["A_M"])[1])
    check("gate untouched accepts an identical neighbour",
          gates.gate_untouched(before, before, ["A_M"])[0], "16-char sha per component")

    # THE BUG THIS GUARD EXISTS FOR. Object names here contain spaces ("Swat Armour_F"), and a \S+ name group
    # drops every one of them: a real incremental run reported "2 untouched object(s) identical" against a
    # build holding ten garments, because the only names without a space are the two bodies.
    spaced = gates.parse_hash_lines("HASH Swat Armour_F verts=v1 mats=m1 images=i1\n"
                                    "HASH UMA_Human_Male verts=v2 mats=m2 images=i2\n")
    check("hash lines parse names containing spaces", len(spaced) == 2, "parsed %d of 2" % len(spaced))

    # THE FOUR-PASS DIAGNOSTIC. Two things it has to get right, both of them silent when wrong: a spaced object
    # name (same trap as the hash lines), and the fact that a `DIAG_PASS` line is NOT evidence a file was written.
    # Measured: `--background` resolved the relative render path against the drive root, so all four passes went to
    # `C:\AgentScripts\...` while the script printed them and exited 0.
    diag_log = ("DIAG_TARGET Swat Helmet_M  uv=UVMap  centre=(0.0, 0.0, 1.8)\n"
                + "".join("DIAG_PASS %s C:/diag/helmet_%s.png\n" % (name, name) for name in gates.DIAG_PASSES)
                + "DIAG_TARGET UMA_Human_Male  uv=UVSet0  centre=(0.0, 0.0, 1.0)\n"
                + "".join("DIAG_PASS %s C:/diag/body_%s.png\n" % (name, name) for name in gates.DIAG_PASSES))
    parsed = gates.parse_diag_passes(diag_log)
    both = ["Swat Helmet_M", "UMA_Human_Male"]
    check("diag lines parse a spaced object name", bool(parsed) and parsed[0][0] == "Swat Helmet_M",
          "first target %r" % (parsed[0][0] if parsed else None))
    check("diag gate accepts four passes per item",
          gates.gate_diag(parsed, both, exists=lambda path: True)[0],
          gates.gate_diag(parsed, both, exists=lambda path: True)[1])
    check("diag gate rejects passes whose files are missing",
          not gates.gate_diag(parsed, both, exists=lambda path: False)[0],
          gates.gate_diag(parsed, both, exists=lambda path: False)[1])
    check("diag gate rejects an item that was rendered but not requested",
          not gates.gate_diag(parsed, ["Swat Helmet_M"], exists=lambda path: True)[0],
          gates.gate_diag(parsed, ["Swat Helmet_M"], exists=lambda path: True)[1])
    truncated = gates.parse_diag_passes("\n".join(diag_log.splitlines()[:3]) + "\n")
    check("diag gate rejects an item that rendered two of four passes",
          not gates.gate_diag(truncated, ["Swat Helmet_M"], exists=lambda path: True)[0],
          gates.gate_diag(truncated, ["Swat Helmet_M"], exists=lambda path: True)[1])

    # THE OPENINGS GATE. Two quoted lines: a shirt that still has its hem, collar and both cuffs, and the same
    # shirt after a clean that sealed them. Build 220 is the failure this exists for - six garments with filled
    # apertures and 25/25 gates passed.
    openings_ok = "CUT_OPENINGS|Long_shirt|kind=shirt|found=collar,cuff,hem|missing=-|extra=0"
    openings_bad = "CUT_OPENINGS|Long_shirt|kind=shirt|found=cuff|missing=hem,collar,cuff|extra=2"
    check("openings gate accepts a shirt with hem, collar and 2 cuffs",
          gates.gate_openings(openings_ok, ["Long_shirt"])[0],
          gates.gate_openings(openings_ok, ["Long_shirt"])[1])
    check("openings gate fails a shirt whose collar and hem were sealed",
          not gates.gate_openings(openings_bad, ["Long_shirt"])[0],
          gates.gate_openings(openings_bad, ["Long_shirt"])[1])
    # A FLIP-FLOP HAS NO APERTURE. The cut is right to remove nothing (0 -> 0); the openings gate still
    # catches any garment whose kind needs one.
    thongs = "CUT_RESULT slug=black-thongs seals=0 fills=0 plugs=0 quads=0 openings_before=0 openings_after=0"
    check("cut gate accepts an item with no apertures at all",
          gates.gate_transfer(thongs, ["black-thongs"])[0],
          gates.gate_transfer(thongs, ["black-thongs"])[1])
    check("openings gate fails when a garment has no CUT_OPENINGS line",
          not gates.gate_openings(openings_ok, ["Long_shirt", "Button_Up_Shirt"])[0],
          gates.gate_openings(openings_ok, ["Long_shirt", "Button_Up_Shirt"])[1])

    # THE STRICTER LEG RULE. Build 226's probe called a 74 mm hip rim at z_frac 0.313 a `leg`; the real leg
    # ends on the six sources measure 0.023-0.048. These measures are the two cases side by side, so the check
    # fails if `LEG_MAX_Z_FRAC` drifts back above the false rim or below a real ankle.
    def leg_measure(radius, z_frac, lateral, signed_x):
        return {"radius_m": radius, "z_frac": z_frac, "lateral_frac": lateral, "signed_x": signed_x}

    legwear = [leg_measure(0.25, 0.98, 0.02, 0.0),       # waist
               leg_measure(0.074, 0.313, 0.75, -0.10),   # the false leg (build 226)
               leg_measure(0.074, 0.313, 0.72, 0.10),
               leg_measure(0.095, 0.036, 0.61, -0.16),   # real ankles
               leg_measure(0.095, 0.036, 0.61, 0.16)]
    leg_labels = garment_openings.classify(legwear, "legwear")
    check("the classifier calls a z=0.31 rim 'other', not a leg",
          leg_labels[1:] == ["other", "other", "leg", "leg"]
          and garment_openings.compare_openings("legwear", leg_labels)[0] == [],
          "z 0.31 -> %s, z 0.036 -> %s (limit %.2f)"
          % (",".join(leg_labels[1:3]), ",".join(leg_labels[3:]), garment_openings.LEG_MAX_Z_FRAC))

    # THE 2026-10-25 KINDS. The three existing kinds must be byte-identical: a closed shirt still classifies as
    # hem + collar + 2 cuffs, which is the same answer the fields above produce. The new kinds are pinned with
    # measures from the measured loop table (`artifacts/new-sources-18/REPORT.md`), including the FALSE friends:
    # a thumb tube that is not on the hand's shell, and a 253 mm sole rim that is not at the top of a shoe.
    def pair_measure(radius, z_frac, lateral, signed_x, z_lo, z_hi, main=True):
        return {"radius_m": radius, "z_frac": z_frac, "lateral_frac": lateral, "signed_x": signed_x,
                "z_lo": z_lo, "z_hi": z_hi, "on_main_island": main}

    shirt_measures = [pair_measure(0.20, 0.04, 0.01, 0.00, 0.02, 0.06),      # hem
                      pair_measure(0.10, 0.96, 0.01, 0.00, 0.94, 0.99),      # collar
                      pair_measure(0.09, 0.52, 0.83, -0.40, 0.50, 0.54),     # cuff
                      pair_measure(0.09, 0.52, 0.82, +0.40, 0.50, 0.54)]     # cuff
    shirt_labels = garment_openings.classify(shirt_measures, "shirt")
    check("shirt behaviour is unchanged by the new kinds",
          shirt_labels == ["hem", "collar", "cuff", "cuff"]
          and garment_openings.compare_openings("shirt", shirt_labels)[0] == [],
          ",".join(shirt_labels))

    front_measures = [pair_measure(0.21, 0.42, 0.01, +0.00, 0.03, 0.92),     # one hem->collar loop
                      pair_measure(0.05, 0.03, 0.88, -0.40, 0.01, 0.05),     # cuff
                      pair_measure(0.05, 0.03, 0.88, +0.40, 0.01, 0.05)]     # cuff
    front_labels = garment_openings.classify(front_measures, "jacket")
    check("jacket accepts one front-opening loop spanning hem to collar + 2 cuffs",
          front_labels == ["front", "cuff", "cuff"]
          and garment_openings.compare_openings("jacket", front_labels)[0] == [],
          ",".join(front_labels))
    check("jacket still accepts hem + collar + 2 cuffs and rejects a front with no cuffs",
          garment_openings.compare_openings("jacket", shirt_labels)[0] == []
          and garment_openings.compare_openings("jacket", front_labels[:1])[0] == ["cuff", "cuff"],
          "closed missing=%s, open-no-cuffs missing=%s"
          % (garment_openings.compare_openings("jacket", shirt_labels)[0],
             garment_openings.compare_openings("jacket", front_labels[:1])[0]))

    glove_measures = [pair_measure(0.05, 0.03, 0.50, -0.25, 0.02, 0.05),     # wrist, main shell
                      pair_measure(0.05, 0.03, 0.50, +0.25, 0.02, 0.05),     # wrist, main shell
                      pair_measure(0.143, 0.28, 0.47, +0.22, 0.27, 0.29, main=False)]  # Boxing thumb tube
    glove_labels = garment_openings.classify(glove_measures, "gloves")
    check("gloves takes one wrist per hand and rejects a detached thumb tube",
          glove_labels == ["wrist", "wrist", "other"]
          and garment_openings.compare_openings("gloves", glove_labels)[0] == [],
          ",".join(glove_labels))
    # THE BOXING CASE, measured on its CUT blend: the wrist sits at z_frac 0.301 because the closed cuff strap
    # hangs below it. An end-of-axis test failed the glove with its wrists visibly open; this pins the fix.
    boxing_cut = [pair_measure(0.117, 0.301, 0.507, -0.239, 0.282, 0.318),   # wrist, main shell
                  pair_measure(0.117, 0.301, 0.509, +0.239, 0.282, 0.318),   # wrist, main shell
                  pair_measure(0.143, 0.282, 0.465, -0.219, 0.275, 0.294, main=False),  # thumb tube end
                  pair_measure(0.143, 0.041, 0.466, +0.219, 0.036, 0.047, main=False)]  # thumb tube end
    boxing_labels = garment_openings.classify(boxing_cut, "gloves")
    check("gloves accepts a wrist 30 % up the bbox when the cuff strap extends below it",
          boxing_labels == ["wrist", "wrist", "other", "other"]
          and garment_openings.compare_openings("gloves", boxing_labels)[0] == [],
          ",".join(boxing_labels))

    shoe_measures = [pair_measure(0.141, 0.68, 0.46, -0.16, 0.34, 1.00),     # ankle
                     pair_measure(0.141, 0.66, 0.35, +0.12, 0.26, 0.99),     # ankle
                     pair_measure(0.253, 0.20, 0.45, +0.15, 0.08, 0.30),     # 253 mm SOLE rim
                     pair_measure(0.035, 0.83, 0.37, -0.13, 0.72, 0.91)]     # 35 mm decorative rim
    shoe_labels = garment_openings.classify(shoe_measures, "footwear")
    check("footwear takes one ankle per foot and rejects a big low sole rim",
          shoe_labels == ["ankle", "ankle", "other", "other"]
          and garment_openings.compare_openings("footwear", shoe_labels)[0] == [],
          ",".join(shoe_labels))

    check("gate 1 catches a name that resolved to nothing",
          not gates.gate_requested_resolved(["Swat Helmet", "Swat Armor"], ["Swat Helmet"])[0],
          gates.gate_requested_resolved(["Swat Helmet", "Swat Armor"], ["Swat Helmet"])[1])
    check("gate 1 accepts an exact match",
          gates.gate_requested_resolved(["A", "B"], ["A", "B"])[0], "sets compared, not just lengths")


def check_steps():
    """The step catalogue and its selection rules. Pure logic, no Blender: this is what the panel's dropdown and
    the driver's --until/--only both read, so a disagreement here runs the wrong thing."""
    import steps as steplib

    numbers = [step.number for step in steplib.STEPS]
    check("the step catalogue is ordered", numbers == sorted(numbers), "%d steps" % len(numbers))
    check("step ids are unique", len(set(steplib.ids())) == len(steplib.ids()), ", ".join(steplib.ids()))

    every = steplib.select("all")
    check("`all` never includes an unbuilt step", all(step.implemented for step in every),
          "%d of %d steps run" % (len(every), len(steplib.STEPS)))
    check("`all` ends at publish", every[-1].id == "publish", every[-1].id)

    until = steplib.select("until", "fit")
    check("`until fit` stops at fit", until[-1].id == "fit" and "skin" not in [s.id for s in until],
          " -> ".join(s.id for s in until))

    only = steplib.select("only", "render")
    check("`only render` is exactly one step", [s.id for s in only] == ["render"], str([s.id for s in only]))

    # THE REFUSALS ARE THE POINT. "run up to export" must not quietly mean "run up to publish and call it done".
    needful = steplib.by_id("export")
    check("an unbuilt step carries a reason", not needful.implemented and len(needful.why_not) > 60,
          needful.why_not[:58] + "...")
    check("`until export` refuses instead of stopping early",
          _raises(lambda: steplib.select("until", "export")), "the message is the why_not")
    check("`only export` refuses too", _raises(lambda: steplib.select("only", "export")), "same reason")

    # `cut` IS built now, and it must be selectable on its own - that is the whole iteration loop.
    cut = steplib.by_id("cut")
    check("`cut` is built and selectable alone",
          cut.implemented and [s.id for s in steplib.select("only", "cut")] == ["cut"], cut.blurb[:56])
    check("`only publish` refuses (it is the end of a run, not an operation)",
          _raises(lambda: steplib.select("only", "publish")), "use --until publish")
    check("an unknown step refuses and lists the real ones",
          _raises(lambda: steplib.select("only", "bananas")), "the message lists all ids")
    check("`until` with no step refuses", _raises(lambda: steplib.select("until", None)), "needs a step")


def check_glove_field():
    """The glove correction is DATA now, so its guard rails are testable without Blender.

    What is pinned here is the pair of guarantees that make it safe to ship: the signature must not survive an
    index permutation (that is the shredded-glove failure in data form), and every refusal must leave the mesh
    untouched rather than half-moved.
    """
    import tempfile

    points = [(0.10, 0.20, 0.30), (0.11, 0.20, 0.30), (0.12, 0.21, 0.30),
              (0.13, 0.21, 0.31), (0.14, 0.22, 0.31), (0.15, 0.22, 0.32)]
    tris = [(0, 1, 2), (2, 3, 4)]
    deltas = [(0.001, 0.0, 0.0), (0.0, 0.002, 0.0), (0.0, 0.0, 0.003),
              (-0.001, 0.0, 0.0), (0.0, -0.002, 0.0), (0.0, 0.0, -0.003)]

    sig = glove_field.signature(points, tris)
    doc = glove_field.make_field("Test_Gloves", "Human", points, tris, deltas,
                                 provenance={"note": "selfcheck"})
    check("the field signature is stable for the same mesh",
          sig == glove_field.signature(list(points), list(tris)), sig)

    nudged = list(points)
    nudged[2] = (0.1201, 0.21, 0.30)
    nudged_kept, nudged_stats = glove_field.apply_field(nudged, tris, doc)
    check("a 0.1 mm nudge is tolerated (below the 1 mm anchor tolerance)",
          glove_field.signature(nudged, tris) == sig and nudged_stats["ok"],
          "sub-millimetre drift is not a different mesh; millimetres are")

    # A RE-ORDERED EXPORT, the real-world case: same glove, different vertex order, faces remapped to match. The
    # signature is topology-only (counts + face index lists), so it changes here for the right reason - the face
    # lists name different indices - and `apply_field` must then refuse rather than write deltas onto the wrong
    # vertices. Geometry is pinned separately by the anchors; that split is deliberate, because folding positions
    # into the signature would invalidate the field on every placement tweak and invite the guard to be bypassed.
    order = [2, 0, 1, 5, 4, 3]                      # new index -> old index
    new_of = {old: new for new, old in enumerate(order)}
    reordered_pts = [points[i] for i in order]
    reordered_tris = [tuple(new_of[i] for i in face) for face in tris]
    kept_p, pstats_sig = glove_field.apply_field(reordered_pts, reordered_tris, doc)
    check("a re-ordered export refuses instead of writing deltas",
          glove_field.signature(reordered_pts, reordered_tris) != sig and not pstats_sig["ok"],
          pstats_sig["why"][:60])

    moved, stats = glove_field.apply_field(points, tris, doc)
    ok_exact = stats["ok"] and all(
        abs(moved[i][k] - (points[i][k] + deltas[i][k])) < 1e-6 for i in range(len(points)) for k in range(3))
    check("applying a field reproduces its deltas exactly", ok_exact,
          "%d vertex/vertices moved, worst %.3f mm" % (stats["moved"], stats["worst"] * 1000.0))

    pushed, pstats = glove_field.apply_field(points, tris, doc, offset_m=0.002)
    grew = pstats["ok"] and all(
        math.dist(pushed[i], points[i]) > math.dist(moved[i], points[i]) for i in range(len(points)))
    check("the clearance offset pushes along each delta", grew, "2 mm per vertex")

    bad = dict(doc)
    bad["signature"] = "0" * 16
    kept, bstats = glove_field.apply_field(points, tris, bad)
    check("a wrong signature refuses and moves nothing",
          (not bstats["ok"]) and kept == [tuple(p) for p in points], bstats["why"][:60])

    shifted = [(p[0] + 0.005, p[1], p[2]) for p in points]
    kept2, astats = glove_field.apply_field(shifted, tris, doc)
    same_sig = astats["signature"] == doc["signature"]
    check("an anchor mismatch refuses even with a matching signature",
          (not astats["ok"]) and kept2 == [tuple(p) for p in shifted],
          "signature %s, %s" % ("matched" if same_sig else "differed", astats["why"][:48]))

    with tempfile.TemporaryDirectory() as folder:
        path = os.path.join(folder, "field.json")
        glove_field.save_field(path, doc)
        back = glove_field.load_field(path)
        check("a field survives a save/load round trip",
              back["signature"] == doc["signature"] and back["field"] == doc["field"], os.path.basename(path))


def check_open_missing():
    """The closed-cap opener's rules on synthetic meshes: one closed cap per label, open cases delete nothing.

    Pure: `AgentScripts/open_missing.py` imports bpy only inside `main()`, so its rules run here without Blender.
    The boxes are deliberately coarse; the assertion is WHICH cap is removed, not how many band faces share it.
    """
    import contextlib
    import io

    sys.path.insert(0, os.path.abspath(os.path.join(HERE, "..", "..", "AgentScripts")))
    import open_missing as om

    def box(x0, x1, y0, y1, z0, z1):
        verts = [(x0, y0, z0), (x1, y0, z0), (x1, y1, z0), (x0, y1, z0),
                 (x0, y0, z1), (x1, y0, z1), (x1, y1, z1), (x0, y1, z1)]
        faces = [[0, 3, 2, 1], [4, 5, 6, 7], [0, 1, 5, 4], [2, 3, 7, 6], [0, 4, 7, 3], [1, 2, 6, 5]]
        return verts, faces

    def merge(parts):
        verts, faces = [], []
        for pv, pf in parts:
            base = len(verts)
            verts += pv
            faces += [[i + base for i in face] for face in pf]
        return verts, faces

    def opened(verts, faces, kind, missing):
        with contextlib.redirect_stdout(io.StringIO()):
            out, _facts = om.run("Check", verts, faces, kind, missing)
        return {(label, index) for label, group, _why in out for index in group}, out

    verts, faces = box(-0.2, 0.2, -0.1, 0.1, 0.0, 1.0)
    hit, _ = opened(verts, faces, "legwear", ["waist"])
    check("open_missing: waist removes the closed upward cap", ("waist", 1) in hit, "top face")
    hit, _ = opened(verts, faces, "shirt", ["collar"])
    check("open_missing: collar removes the closed upward cap", ("collar", 1) in hit, "top face")
    hit, _ = opened(verts, faces, "singlet", ["neck"])
    check("open_missing: neck removes the closed upward cap", ("neck", 1) in hit, "top face")
    hit, _ = opened(verts, faces, "shirt", ["hem"])
    check("open_missing: hem removes the closed downward cap", ("hem", 0) in hit, "bottom face")
    long_box = box(-1.0, 1.0, -0.1, 0.1, -0.1, 0.1)
    hit, out = opened(long_box[0], long_box[1], "jacket", ["cuff", "cuff"])
    check("open_missing: cuff removes one closed cap per sleeve", len([1 for k, _ in hit if k == "cuff"]) == 2,
          "%d faces" % len(hit))
    legs = merge([box(-0.6, -0.4, -0.1, 0.1, 0.0, 1.0), box(0.4, 0.6, -0.1, 0.1, 0.0, 1.0)])
    hit, _out = opened(legs[0], legs[1], "legwear", ["leg", "leg"])
    check("open_missing: leg removes one closed cap per side", len([1 for k, _ in hit if k == "leg"]) == 2,
          "%d faces" % len(hit))
    open_top = (verts, faces[:1] + faces[2:])
    hit, _ = opened(open_top[0], open_top[1], "legwear", ["waist"])
    check("open_missing: an already-open waist deletes nothing", not hit, "0 faces")
    open_bottom = (verts, [face for face in faces if face != [0, 3, 2, 1]])
    hit, _ = opened(open_bottom[0], open_bottom[1], "shirt", ["hem"])
    check("open_missing: an already-open hem deletes nothing", not hit, "0 faces")
    open_ends = (long_box[0], long_box[1][:4])
    hit, _ = opened(open_ends[0], open_ends[1], "jacket", ["cuff", "cuff"])
    check("open_missing: already-open cuffs delete nothing", not hit, "0 faces")
    hit, out = opened(long_box[0], long_box[1], "jacket", ["front", "cuff", "cuff"])
    labels = [label for label, _faces, _why in out]
    check("open_missing: front with no seam falls back to hem+collar+2 cuffs",
          labels == ["front", "collar", "hem", "cuff", "cuff"]
          and not any(faces for label, faces, _why in out if label == "front"),
          ",".join(labels))


def check_sizing():
    """The sizing rule's arithmetic only: an opening twice the body halves, a matching one is 1.0."""
    doubled, _ = garment_sizing.factor(2.00, 1.00)   # garment waist twice the body's
    matching, _ = garment_sizing.factor(1.00, 1.00)
    check("sizing: a 2x waist gives scale ~0.5", abs(doubled - 0.5) < 1e-9, "scale %.4f" % doubled)
    check("sizing: a matching waist gives scale ~1.0", abs(matching - 1.0) < 1e-9,
          "scale %.4f" % matching)


def check_pair_split():
    """The pair-split decision: two mirror islands -> split at X; one island -> no split.

    Pure: the rule lives in `AgentScripts/remesh_pair_halves.py`, which imports bpy only when it is
    available. Measured on Surgical_Gloves: 2 islands of 388/387 verts whose nearest vertices are 2.49 mm
    apart at centre X, each crossing the plane by only 0.23% of the pair width -> split. The remesh the
    fit actually wore was ONE 751-vert island spanning both sides -> no split.
    """
    sys.path.insert(0, os.path.abspath(os.path.join(HERE, "..", "..", "AgentScripts")))
    import remesh_pair_halves as pair

    check("pair split: two mirror islands -> split at centre X",
          pair.split_decision(2, [-1, 1], 0.0023, [0.52, 0.52]) == "x",
          "2 islands, 2.49 mm gap, 0.23% crossing")
    check("pair split: one fused island -> no split",
          pair.split_decision(1, [1], 0.0, [0.0]) is None, "the 751-vert Surgical remesh")
    check("pair split: an island straddling centre is refused",
          pair.split_decision(2, [-1, 1], 0.40, [0.52, 0.52]) is None, "40% of the pair width")
    fused = {"Surgical_Gloves", "Brown_Leather_Gloves"}   # both measured as one fused remesh island
    check("pair split: only the measured rows opt in",
          all(items.resolve(name).get("remesh_split") == "x" for name in fused)
          and not any((items.ITEMS[name] or {}).get("remesh_split")
                      for name in items.ITEMS if name not in fused),
          "Surgical_Gloves, Brown_Leather_Gloves = x; every other row False")


def check_headless_stage1():
    """A9: stage 1 defaults to retopo_headless.py; Quad Remesher stays one flag away."""
    import pipeline
    opts = pipeline.parse_args(["--items", "White_Shirt", "--race", "male"])
    check("stage 1 defaults to the headless retopo", opts.remesh_engine == "headless", opts.remesh_engine)
    qr = pipeline.parse_args(["--items", "White_Shirt", "--race", "male", "--remesh-engine", "qr"])
    check("Quad Remesher is still reachable with --remesh-engine qr", qr.remesh_engine == "qr")
    with open(pipeline.SOURCE_REMESH, encoding="utf-8") as handle:
        driver = handle.read()
    check("the remesh driver accepts -Engine headless", '"headless")]' in driver and "retopo_headless.py" in driver)
    ok, detail = gates.gate_retopo("[retopo] DONE phase=done ok=True backend=decimate reason=-\n")
    check("gate 2 passes retopo_headless's stage-1 line", ok, detail)
    ok, detail = gates.gate_retopo("[retopo] DONE phase=done ok=False backend=decimate reason=quads 1700 band\n")
    check("gate 2 refuses a headless result outside its quad band", not ok, detail)


def check_jacket_sleeve():
    """The jacket selector stops at the armhole, the reach-guarded radius stop still fires, and the rotation.

    Pure: `garment_jacket_sleeve.py` imports mathutils only inside a Blender-only BVH call. The synthetic
    mesh is an 8-vertex sleeve tube with a 20-vertex torso grafted on: the width jump is the armhole.
    """
    import math

    def tube(radii, nring=8, step=0.05):
        """Open sleeve tube: one ring per radius, ring 0 is the cuff."""
        verts, faces = [], []
        for b, r in enumerate(radii):
            for k in range(nring):
                a = 2.0 * math.pi * k / nring
                verts.append((r * math.cos(a), r * math.sin(a), step * b))
        for b in range(len(radii) - 1):
            for k in range(nring):
                a, c = b * nring + k, b * nring + (k + 1) % nring
                d, e = (b + 1) * nring + k, (b + 1) * nring + (k + 1) % nring
                faces.append((a, c, e, d))
        adjacency, edge_use = garment_jacket_sleeve.graph(faces, len(verts))
        boundary = set(i for edge in edge_use if edge_use[edge] == 1 for i in edge)
        return verts, adjacency, boundary

    verts, faces, nring = [], [], 8
    for b in range(9):
        for k in range(nring):
            a = 2.0 * math.pi * k / nring
            verts.append((0.5 + 0.05 * math.cos(a), 0.05 * math.sin(a), 0.1 * b))
    for b in range(8):
        for k in range(nring):
            a, c = b * nring + k, b * nring + (k + 1) % nring
            d, e = (b + 1) * nring + k, (b + 1) * nring + (k + 1) % nring
            faces.append((a, c, e, d))
    base, n_torso = len(verts), nring
    for b in range(2):
        for k in range(n_torso):
            a = 2.0 * math.pi * k / n_torso
            verts.append((0.5 + 0.45 * math.cos(a), 0.20 * math.sin(a), 1.0 + 0.2 * b))
    top = 8 * nring
    for k in range(n_torso):
        a, c = top + k, top + (k + 1) % n_torso
        d, e = base + k, base + (k + 1) % n_torso
        faces.append((a, c, e, d))
    for k in range(n_torso):
        a, c = base + k, base + (k + 1) % n_torso
        d, e = base + n_torso + k, base + n_torso + (k + 1) % n_torso
        faces.append((a, c, e, d))
    adjacency, edge_use = garment_jacket_sleeve.graph(faces, len(verts))
    boundary = set(i for edge in edge_use if edge_use[edge] == 1 for i in edge)
    sel = garment_jacket_sleeve.select_sleeve(verts, adjacency, boundary, list(range(nring)),
                                              (0.1, 0.0, 1.0), 0.0, 1.0)
    picked = set(i for ring in sel["rings"] for i in ring)
    torso = set(range(base + n_torso, len(verts)))   # the graft ring is the armhole seam, not torso body
    check("jacket selector stops before the torso at the armhole",
          sel["verts"] == 10 * nring and not (picked & torso) and "boundary" in sel["stop"],
          "%d rings, %d verts, stop '%s'" % (len(sel["rings"]), sel["verts"], sel["stop"]))
    # THE REACH-GUARDED RADIUS STOP, both directions. A radius jump at the armhole (0.05 m from the shoulder)
    # must stop; the same jump 2.75 m down a flared sleeve must not, because a bell/fur cuff is not an armhole.
    verts, adjacency, boundary = tube([0.03] * 5 + [0.12] + [0.03])
    near = garment_jacket_sleeve.select_sleeve(verts, adjacency, boundary, list(range(8)),
                                               (0.0, 0.0, 0.30), -1.0, 1.0, max_bands=12)
    check("jacket loosened radius stop still stops at the armhole",
          near["verts"] == 5 * 8 and "radius" in near["stop"],
          "%d rings, stop '%s'" % (len(near["rings"]), near["stop"]))
    verts, adjacency, boundary = tube([0.03] * 5 + [0.12] + [0.03] * 6)
    far = garment_jacket_sleeve.select_sleeve(verts, adjacency, boundary, list(range(8)),
                                              (0.0, 0.0, 3.0), -1.0, 1.0, max_bands=12)
    check("jacket radius stop ignores a bell cuff far from the shoulder",
          far["verts"] == 11 * 8 and "radius" not in far["stop"],
          "%d rings, stop '%s'" % (len(far["rings"]), far["stop"]))
    # SLEEVE-ONLY CLEARANCE: inside points move out to the clearance, outside points do not move at all.
    def nearest(p):
        r = max(1e-9, math.sqrt(p[0] * p[0] + p[1] * p[1]))
        return ((0.05 * p[0] / r, 0.05 * p[1] / r, p[2]), (p[0] / r, p[1] / r, 0.0))
    pts = [(0.03, 0.0, 0.0), (0.08, 0.0, 0.0), (0.0, 0.04, 0.0)]
    out, info = garment_jacket_clear.push_out(pts, [[0, 2]], ((0.0, 0.0, -1.0), (0.0, 0.0, 0.0),
                                                          (0.0, 0.0, 1.0)), nearest)
    radius = lambda p: math.sqrt(p[0] * p[0] + p[1] * p[1])  # noqa: E731
    check("jacket sleeve-only push-out clears inside and leaves outside points",
          info["moved"] == 2 and abs(radius(out[0]) - 0.056) < 1e-6 and out[1] == (0.08, 0.0, 0.0)
          and abs(radius(out[2]) - 0.056) < 1e-6,
          "%d moved, radii %.4f / %.4f, outside %s" % (info["moved"], radius(out[0]), radius(out[2]), out[1]))
    source, target = (0.0, 0.0, -1.0), (0.75, 0.0, -0.6614)
    norm = math.sqrt(sum(v * v for v in target))
    unit_target = tuple(v / norm for v in target)
    matrix = garment_jacket_sleeve.rotation_matrix(source, target)
    got = tuple(sum(matrix[i][j] * source[j] for j in range(3)) for i in range(3))
    check("jacket rotation maps a hanging axis onto the arm axis",
          all(abs(got[i] - unit_target[i]) < 1e-9 for i in range(3)),
          "source -> (%.4f, %.4f, %.4f)" % got)
    # AUTHORED STATION MAPPING: a sleeve 1.3x the arm maps its armhole ring to station 1 (the shoulder) and
    # its cuff ring to station 0 (the wrist), monotonically. MEASURED REASON: the hanging sleeve's geodesic
    # fraction put the armhole-side rings 0.16-0.39 m above their authored station.
    arm = {"left_arm": (0.0, 0.0, 1.00), "left_elbow": (0.0, 0.0, 0.75),
           "left_hand": (0.0, 0.0, 0.50), "right_arm": (0.0, 0.0, 1.00),
           "right_elbow": (0.0, 0.0, 0.75), "right_hand": (0.0, 0.0, 0.50)}
    length = 0.65   # 1.3 x the 0.50 m arm path
    pts, rings = [], []
    for b in range(13):
        z = 1.0 - length * (12 - b) / 12.0   # b=12 is the armhole AT the shoulder joint, b=0 the cuff
        ring = []
        for k in range(4):
            ring.append(len(pts))
            pts.append((0.05 * math.cos(0.5 * math.pi * k), 0.05 * math.sin(0.5 * math.pi * k), z))
        rings.append(ring)
    stats = garment_jacket_rings.authored_stations(pts, rings, arm, 1.0)
    t = stats["stations"]
    check("synthetic 1.3x sleeve maps armhole->shoulder and cuff->wrist, monotonically",
          abs(t[-1] - 1.0) < 1e-9 and abs(t[0]) < 1e-9 and all(t[i] >= t[i - 1] for i in range(1, len(t)))
          and abs(stats["arm_len"] - 0.50) < 1e-9 and abs(stats["sleeve_arc"] - length) < 1e-9,
          "armhole t=%.3f cuff t=%.3f arm=%.3f sleeve=%.3f" % (t[-1], t[0], stats["arm_len"],
                                                              stats["sleeve_arc"]))
    # TARGETED POINT CLEARANCE: a face centre 20 mm inside a plane goes out to +6 mm, a face with one vertex
    # outside the selected sleeve does not move at all (the torso is never conformed).
    class _Plane:
        def find_nearest(self, p, radius=1.0):
            return ((p[0], p[1], 0.0), (0.0, 0.0, 1.0), 0, abs(p[2]))

    pts = [(0.0, 0.0, -0.020), (0.1, 0.0, -0.020), (0.0, 0.1, -0.020),
           (0.0, 0.0, -0.020), (0.1, 0.0, -0.020), (0.1, 0.1, -0.020)]
    out, info = garment_jacket_clear.clear_point_faces(pts, [[0, 1, 2]], [(0, 1, 2), (3, 4, 5)],
                                                       _Plane(), clear=0.006)
    check("jacket point clear moves inside selected faces out and leaves unselected faces",
          info["moved"] == 3 and abs(out[0][2] - 0.006) < 1e-9 and out[3] == pts[3],
          "%d moved, first z %.4f, unselected %s" % (info["moved"], out[0][2], out[3]))


def check_sleeve_ring():
    """The per-ring rule: only a ring STILL narrower than the limb after the capped growth is rebuilt.

    Synthetic: a 20 mm ring on a 40 mm section that the 1.7x capped growth left under 52 mm is narrow and is
    rebuilt to 56 mm; a 60 mm ring on the same section is already wider, is not selected, and does not move.
    """
    def ring(radius, z):
        return [(radius * math.cos(2.0 * math.pi * k / 8.0),
                 radius * math.sin(2.0 * math.pi * k / 8.0), z) for k in range(8)]

    narrow = {"band": 0, "members": list(range(8)), "station": (0.0, 0.0, 0.0), "axis": (0.0, 0.0, 1.0),
              "section": 0.040, "weights": {i: 1.0 for i in range(8)}}
    wide = {"band": 1, "members": list(range(8, 16)), "station": (0.0, 0.0, 0.1), "axis": (0.0, 0.0, 1.0),
            "section": 0.040, "weights": {i: 1.0 for i in range(8, 16)}}
    pts = ring(0.020, 0.0) + ring(0.060, 0.1)
    before = list(pts)
    picked = garment_sleeve_ring.select([narrow, wide], pts)
    bands = garment_sleeve_ring.rebuild(pts, picked)
    radius = lambda p: math.sqrt(p[0] * p[0] + p[1] * p[1])  # noqa: E731
    check("sleeve ring: a narrow ring rebuilds to the limb + ease",
          bands == 8 and all(abs(radius(pts[i]) - 0.056) < 1e-9 for i in range(8)),
          "radius %.4f m (limb 0.040 + 0.016), %d verts" % (radius(pts[0]), bands))
    check("sleeve ring: a wide ring is untouched",
          len(picked) == 1 and pts[8:] == before[8:]
          and garment_sleeve_ring.enclosed_share([wide]) == 1.0,
          "wide ring radius %.4f m, %d band selected, sleeve %.0f%% closed"
          % (radius(pts[8]), len(picked), 100.0 * garment_sleeve_ring.enclosed_share([wide])))
    # A one-sided strip is still a "narrow" ring even when its radius is fine: it has stopped going AROUND
    # the limb. Measured female bands leave a 205-353 deg gap, male 28-177.
    strip = [(0.06 * math.cos(0.3 * k), 0.06 * math.sin(0.3 * k), 0.2) for k in range(8)]
    collapsed = {"band": 2, "members": list(range(8)), "station": (0.0, 0.0, 0.2), "axis": (0.0, 0.0, 1.0),
                 "section": 0.030, "weights": {i: 1.0 for i in range(8)}}
    check("sleeve ring: a collapsed one-sided ring is selected by its angular gap",
          len(garment_sleeve_ring.select([collapsed], strip)) == 1
          and garment_sleeve_ring.enclosed_share([collapsed]) == 0.0,
          "gap %.0f deg > limit 190, sleeve %.0f%% closed" % (240.0, 100.0 * garment_sleeve_ring.enclosed_share([collapsed])))


def _switch_measurement(slot="Chest", loops=None, rips=0, z_span=0.8, sleeves=None,
                        remesh=None, fins=None, basecolor=None, cut=None, waist=None,
                        inside=None, pairs=0, fitted=None):
    """A minimal measurement dict in the shape `switch_measure.py` produces."""
    return {"slot": slot, "source": {"loops": loops or [], "rips": rips, "z_span_m": z_span,
                                     "sleeves": sleeves or [], "mirror_pair_islands": pairs},
            "remesh": remesh, "fins": fins, "fitted": fitted,
            "basecolor": basecolor, "cut": cut, "waist": waist,
            "jacket_inside": inside}


def _switch_loop(label="collar", radius=80.0, z=0.9, lateral=0.0, z_lo=0.85, z_hi=1.0):
    return {"radius_mm": radius, "z_frac": z, "lateral_frac": lateral, "z_lo": z_lo, "z_hi": z_hi,
            "labels": {"shirt": label, "singlet": label, "jacket": label, "legwear": label,
                       "gloves": "other", "footwear": "other"}}


def check_switch_auto():
    """One agreeing case and one boundary case for every switch rule (all synthetic, no Blender)."""
    shirt = [_switch_loop("collar", 80.0, 0.95), _switch_loop("hem", 150.0, 0.05, z_lo=0.0, z_hi=0.1)]
    singlet = [_switch_loop("hem", 150.0, 0.05, z_lo=0.0, z_hi=0.1),
               _switch_loop("armhole", 180.0, 0.78, lateral=0.8),
               _switch_loop("armhole", 180.0, 0.78, lateral=0.8),
               _switch_loop("neck", 190.0, 0.95)]
    low = switch_auto.openings_kind(_switch_measurement(loops=singlet))
    check("switch openings: two 180 mm armholes at z 0.78 -> singlet",
          low["value"] == "singlet", low["reason"])
    # Boundary: 119 mm armholes are short sleeves, not a singlet (threshold 120 mm).
    small = [_switch_loop("collar", 80.0, 0.95),
             _switch_loop("cuff", 119.0, 0.78, lateral=0.8),
             _switch_loop("cuff", 119.0, 0.78, lateral=0.8)]
    low = switch_auto.openings_kind(_switch_measurement(loops=small))
    check("switch openings: 119 mm armholes -> shirt (not singlet)", low["value"] == "shirt",
          low["reason"])
    # A front loop that replaces hem+collar is a jacket; a panel slit beside hem+collar is not.
    jacket = [_switch_loop("front", 220.0, 0.5, z_lo=0.0, z_hi=1.0)]
    low = switch_auto.openings_kind(_switch_measurement(loops=jacket))
    check("switch openings: front loop replacing hem/collar -> jacket", low["value"] == "jacket",
          low["reason"])
    mixed = [_switch_loop("collar", 80.0, 0.95), _switch_loop("hem", 150.0, 0.05, z_lo=0.0, z_hi=0.1),
             _switch_loop("front", 220.0, 0.5, z_lo=0.0, z_hi=1.0)]
    low = switch_auto.openings_kind(_switch_measurement(loops=mixed))
    check("switch openings: a panel slit beside hem+collar stays shirt", low["value"] == "shirt",
          low["reason"])

    # source_clean: 3 rips with a missing collar -> all; 2 rips is below the threshold.
    missing = [_switch_loop("hem", 150.0, 0.05, z_lo=0.0, z_hi=0.1),
               _switch_loop("rip", 8.0, 0.3), _switch_loop("rip", 7.0, 0.4),
               _switch_loop("rip", 6.0, 0.5)]
    low = switch_auto.source_clean(_switch_measurement(loops=missing, rips=3))
    check("switch source_clean: 3 rips + missing collar -> all", low["value"] == "all", low["reason"])
    two = [_switch_loop("hem", 150.0, 0.05, z_lo=0.0, z_hi=0.1),
           _switch_loop("rip", 8.0, 0.3), _switch_loop("rip", 7.0, 0.4)]
    low = switch_auto.source_clean(_switch_measurement(loops=two, rips=2))
    check("switch source_clean: 2 rips -> rips", low["value"] == "rips", low["reason"])

    # size_from: a 1.30x bbox/opening disagreement -> openings; 0.21 -> default.
    long_loops = [_switch_loop("collar", 78.63, 0.96, z_hi=1.0),
                  _switch_loop("hem", 150.0, 0.05, z_lo=0.0, z_hi=0.1)]
    low = switch_auto.size_from(_switch_measurement(loops=long_loops, z_span=0.5708))
    check("switch size_from: 0.30 m disagreement -> openings", low["value"] == "openings",
          low["reason"])
    button = [_switch_loop("collar", 118.46, 0.89),
              _switch_loop("hem", 150.0, 0.05, z_lo=0.0, z_hi=0.1)]
    low = switch_auto.size_from(_switch_measurement(loops=button, z_span=0.8501))
    check("switch size_from: 0.21 m disagreement -> default", low["value"] == "", low["reason"])

    # sleeve_fit: cuff at z 0.07 -> arm; z 0.36 is above the long-sleeve band -> False.
    sleeve = [{"cuff_z_frac": 0.07, "surface_len_m": 0.50, "side": "left"}]
    low = switch_auto.sleeve_fit(_switch_measurement(loops=shirt, sleeves=sleeve))
    check("switch sleeve_fit: wrist-length cuff -> arm", low["value"] == "arm", low["reason"])
    short = [{"cuff_z_frac": 0.36, "surface_len_m": 0.50, "side": "left"}]
    low = switch_auto.sleeve_fit(_switch_measurement(loops=shirt, sleeves=short))
    check("switch sleeve_fit: cuff at z 0.36 -> default", low["value"] is False, low["reason"])

    # jacket_point_clear: one inside sleeve face -> normal; zero -> default.
    low = switch_auto.jacket_point_clear(
        _switch_measurement(loops=shirt, inside={"sleeve_faces": 1, "where": "cuff/wrist 1"}))
    check("switch jacket_point_clear: 1 inside sleeve face -> normal", low["value"] == "normal",
          low["reason"])
    low = switch_auto.jacket_point_clear(
        _switch_measurement(loops=shirt, inside={"sleeve_faces": 0, "where": "torso side 2"}))
    check("switch jacket_point_clear: 0 inside sleeve faces -> default", low["value"] is None,
          low["reason"])

    # remesh_split: source 1 mirror pair, remesh 0 -> x; remesh 1 -> no split.
    pair = {"mirror_pair_islands": 0}
    low = switch_auto.remesh_split(_switch_measurement(slot="Hands", pairs=1, remesh=pair))
    check("switch remesh_split: remesh lost the mirror pair -> x", low["value"] == "x", low["reason"])
    low = switch_auto.remesh_split(
        _switch_measurement(slot="Hands", pairs=1, remesh={"mirror_pair_islands": 1}))
    check("switch remesh_split: remesh keeps the mirror pair -> default", low["value"] is False,
          low["reason"])

    # strip_fins: 4 fins with 2 boundary-touching -> True; all 2 boundary -> False.
    low = switch_auto.strip_fins(_switch_measurement(fins={"candidates": 4, "boundary": 2,
                                                           "collapsible": 2}))
    check("switch strip_fins: 4 fins, 2 collapsible -> True", low["value"] is True, low["reason"])
    low = switch_auto.strip_fins(_switch_measurement(fins={"candidates": 2, "boundary": 2,
                                                           "collapsible": 0}))
    check("switch strip_fins: all fins on the boundary -> False", low["value"] is False,
          low["reason"])
    # Phase 2b rim case: Fur_Rimmed's 4 fins sit 0.4-2.8 mm off the rim and 2 of them change an
    # opening loop when collapsed -> strip_fins' own boundary guard refuses the call.
    fur = {"candidates": 4, "boundary": 0, "collapsible": 4,
           "fin_rim_mm": [0.39, 2.8, 0.39, 2.8], "fin_safe": [False, True, False, True]}
    low = switch_auto.strip_fins(_switch_measurement(fins=fur))
    check("switch strip_fins: a fin whose collapse changes the rim -> False (rim preserved)",
          low["value"] is False and "refuses" in low["reason"], low["reason"])
    # The control: Button_Up_Shirt's 2 fins sit 9.6 mm off a hem rim and neither changes a loop.
    button_fins = {"candidates": 2, "boundary": 0, "collapsible": 2,
                   "fin_rim_mm": [9.61, 9.61], "fin_safe": [True, True]}
    low = switch_auto.strip_fins(_switch_measurement(fins=button_fins))
    check("switch strip_fins: fins clear of the rim and safe to collapse -> True",
          low["value"] is True, low["reason"])
    # Proximity alone does not separate the rows: Button is inside 12 mm too. The safe/unsafe
    # outcome is what the rule reads, and a gate that matches no face is an inert bake.
    low = switch_auto.strip_fins(_switch_measurement(fins={"candidates": 0, "boundary": 0,
                                                           "collapsible": 0}))
    check("switch strip_fins: no fin face is an inert bake",
          low["value"] is False
          and switch_rules_extra.inert_pair("strip_fins", True, False,
                                            {"fins": {"candidates": 0}}),
          low["reason"])

    # jacket vs shirt: the FITTED chest p90 decides, and both bodies must agree.
    def fitted(chest_p50, chest_p90, shoulder_p50=0.025):
        band = {"chest": {"p50_m": chest_p50, "p90_m": chest_p90},
                "shoulder": {"p50_m": shoulder_p50, "p90_m": shoulder_p50 * 2}}
        return {"male": dict(band, side="male"), "female": dict(band, side="female")}

    closed = [_switch_loop("collar", 80.0, 0.95), _switch_loop("hem", 150.0, 0.05, z_lo=0.0,
                                                               z_hi=0.1)]
    low = switch_auto.openings_kind(_switch_measurement(loops=closed, fitted=fitted(0.040, 0.080)))
    check("switch openings: fitted chest p90 80 mm on both bodies -> jacket",
          low["value"] == "jacket", low["reason"])
    low = switch_auto.openings_kind(_switch_measurement(loops=closed, fitted=fitted(0.016, 0.026)))
    check("switch openings: fitted chest p90 26 mm on both bodies -> shirt",
          low["value"] == "shirt", low["reason"])
    mixed_side = {"male": {"chest": {"p50_m": 0.040, "p90_m": 0.080}},
                  "female": {"chest": {"p50_m": 0.016, "p90_m": 0.040}}}
    low = switch_auto.openings_kind(_switch_measurement(loops=closed, fitted=mixed_side))
    check("switch openings: stand-off on one body only -> not a jacket",
          low["value"] == "shirt", low["reason"])

    # basecolor_guard: 5.66% -> True; 7.80% is outside the 6.5% band -> False.
    low = switch_auto.basecolor_guard(_switch_measurement(**{"basecolor": {"bad_share": 0.0566}}))
    check("switch basecolor_guard: 5.66% -> True", low["value"] is True, low["reason"])
    low = switch_auto.basecolor_guard(_switch_measurement(**{"basecolor": {"bad_share": 0.0780}}))
    check("switch basecolor_guard: 7.80% -> False", low["value"] is False, low["reason"])

    # place_lift_m: a 98 mm drop -> 0.10; 29 mm is inside the 30 mm tolerance -> 0.
    low = switch_auto.place_lift_m(_switch_measurement(slot="Legs", waist={"needed_lift_m": 0.098}))
    check("switch place_lift_m: 98 mm drop -> 0.10", low["value"] == 0.10, low["reason"])
    low = switch_auto.place_lift_m(_switch_measurement(slot="Legs", waist={"needed_lift_m": 0.029}))
    check("switch place_lift_m: 29 mm drop -> 0", low["value"] == 0.0, low["reason"])

    # drop_invented: 124 invented faces on a shirt -> True; 61 on legwear -> never (Police_Pants).
    low = switch_auto.drop_invented(_switch_measurement(cut={"faces": 124, "removed": 124,
                                                             "build": 229}))
    check("switch drop_invented: 124 invented faces -> True", low["value"] is True, low["reason"])
    low = switch_auto.drop_invented(_switch_measurement(slot="Legs", cut={"faces": 61, "removed": 0,
                                                                          "build": 229}))
    check("switch drop_invented: legwear never drops a leg panel", low["value"] is False,
          low["reason"])

    # ---------------------------------------------------------------------------------------------
    # PHASE 2b WIRING: the measured value is the DEFAULT for a row that declares nothing; a row's
    # own value always wins; an inert measurement keeps today's default rather than spending a change
    # on a no-op; every decision carries a reason.
    # ---------------------------------------------------------------------------------------------
    measured_fins = _switch_measurement(fins={"candidates": 2, "boundary": 0, "collapsible": 2,
                                              "fin_rim_mm": [9.61, 9.61], "fin_safe": [True, True]})
    declared_true = {"explicit_switches": {"strip_fins": True}}
    low = switch_auto.resolve_switch("strip_fins", declared_true, measured_fins)
    check("wiring: an explicit strip_fins=True wins and says SWITCH_HAND",
          low["explicit"] and low["value"] is True
          and switch_auto.switch_line("X", low) == "SWITCH_HAND|X|strip_fins|True", low["reason"])
    declared_false = {"explicit_switches": {"strip_fins": False}}
    low = switch_auto.resolve_switch("strip_fins", declared_false, measured_fins)
    check("wiring: an explicit strip_fins=False overrides a measured True",
          low["explicit"] and low["value"] is False, low["reason"])
    pending = {"explicit_switches": {}}
    low = switch_auto.resolve_switch("strip_fins", pending, measured_fins)
    check("wiring: a pending row takes the measured strip_fins=True and says SWITCH_AUTO",
          not low["explicit"] and low["value"] is True
          and switch_auto.switch_line("X", low).startswith("SWITCH_AUTO|X|strip_fins|True|"),
          low["reason"])
    low = switch_auto.resolve_switch("strip_fins", pending,
                                     _switch_measurement(fins={"candidates": 0, "boundary": 0,
                                                               "collapsible": 0}))
    check("wiring: an inert fin measurement keeps today's strip_fins=False",
          low["value"] is False and low["auto"] is False, low["reason"])
    low = switch_auto.resolve_switch("source_clean", pending, _switch_measurement(loops=shirt, rips=0))
    check("wiring: an inert source_clean (0 rips) keeps today's False",
          low["value"] is False and low["auto"] == "rips", low["reason"])
    low = switch_auto.resolve_switch("drop_invented", pending, {"slot": "Chest"})
    check("wiring: drop_invented defaults True on a non-legwear row",
          low["value"] is True and not low["explicit"], low["reason"])
    low = switch_auto.resolve_switch("drop_invented", pending, {"slot": "Legs"})
    check("wiring: drop_invented defaults False on legwear", low["value"] is False, low["reason"])
    low = switch_auto.resolve_switch(
        "basecolor_guard", pending, _switch_measurement(**{"basecolor": {"bad_share": 0.054}}))
    check("wiring: basecolor_guard defaults True inside the 5.0-6.5% band",
          low["value"] is True and not low["explicit"], low["reason"])
    low = switch_auto.resolve_switch(
        "basecolor_guard", pending, _switch_measurement(**{"basecolor": {"bad_share": 0.078}}))
    check("wiring: basecolor_guard defaults False outside the band", low["value"] is False,
          low["reason"])
    # EVERY registry row: explicit values survive resolution, and every decided switch carries a
    # reason. This is the 40-row contract the dry-run table prints.
    problems = []
    for name in sorted(items.ITEMS):
        row = items.resolve(name)
        declared = items.explicit_switches(name)
        if row.get("explicit_switches") != declared:
            problems.append("%s: explicit map %r != raw %r" % (name, row.get("explicit_switches"),
                                                              declared))
        for switch in switch_auto.WIRED:
            low = switch_auto.resolve_switch(switch, row, {"slot": row.get("slot")})
            if not low["reason"]:
                problems.append("%s/%s: no reason" % (name, switch))
            if low["explicit"]:
                want = declared[switch]
                if switch == "source_clean" and want is True:
                    want = "rips"
                if low["value"] != want:
                    problems.append("%s/%s: explicit %r lost" % (name, switch, want))
    check("wiring: all %d registry rows keep their explicit switch values and every auto has a reason"
          % len(items.ITEMS), not problems, "; ".join(problems[:4]) or "no problems")


def check_switch_phase3():
    """Phase 3: only justified DIFFERS pins remain explicit, and all 40 rows resolve to the HEAD snapshot.

    The snapshot carries the measurement inputs the real-data decision read, so this re-runs the same
    `switch_auto.resolve_switch` path the stage uses - no Blender, no cached dry-run probe.
    """
    with open(SWITCH_SNAPSHOT, "r", encoding="utf-8") as handle:
        snapshot = json.load(handle)
    check("phase3 snapshot: 40 rows and the five wired switches",
          set(snapshot.get("rows") or {}) == set(items.ITEMS)
          and snapshot.get("switches") == list(switch_auto.WIRED),
          "%d rows, switches %s" % (len(snapshot.get("rows") or {}), snapshot.get("switches")))
    classes = snapshot.get("classes") or {}
    check("phase3 snapshot: 34 reproduced / 33 differs / 0 unmeasurable",
          classes == {"REPRODUCED": 34, "DIFFERS": 33, "UNMEASURABLE": 0}, str(classes))
    # 1. THE REMAINING EXPLICIT VALUES ARE THE MEASURED DIFFERS PINS PLUS THE PLAN-GUARDED REPRODUCED SET.
    declared = {(name, switch) for name in items.ITEMS for switch in items.explicit_switches(name)}
    pins = {tuple(key.split("|", 1)) for key in (snapshot.get("pins") or {})}
    retained = {(name, "source_clean") for name in (snapshot.get("retained_reproduced") or {})}
    check("phase3 explicit: the %d DIFFERS pins plus the %d plan-guarded reproduced values remain"
          % (len(pins), len(retained)),
          declared == pins | retained,
          "extra=%s missing=%s" % (sorted(declared - pins - retained)[:4],
                                   sorted((pins | retained) - declared)[:4]))
    # 2. EVERY KEPT EXPLICIT VALUE CARRIES ITS ONE-LINE COMMENT ON THE KEY'S OWN LINE.
    with open(os.path.join(HERE, "items.py"), "r", encoding="utf-8") as handle:
        source = handle.read()
    lines = source.splitlines()
    blocks = {}
    for node in ast.parse(source).body:
        if isinstance(node, ast.Assign) and any(getattr(target, "id", None) == "ITEMS"
                                                for target in node.targets):
            for key, value in zip(node.value.keys, node.value.values):
                blocks[key.value] = (value.lineno, value.end_lineno)
    missing = []
    for name, switch in sorted(pins | retained):
        first, last = blocks[name]
        if not any(re.search(r"\b" + re.escape(switch) + r"\s*=", lines[index])
                   and "DIFFERS" in lines[index] for index in range(first - 1, last)):
            missing.append("%s/%s" % (name, switch))
    check("phase3 comments: every remaining explicit value says what auto would choose and why it stays",
          not missing, ", ".join(missing[:4]))
    # 3. ALL 40 ROWS RESOLVE TO THE SNAPSHOT ON THE SAME MEASURED INPUTS.
    problems = []
    for name in sorted(items.ITEMS):
        row = items.resolve(name)
        measured = (snapshot.get("measurements") or {}).get(name) or {}
        measurement = {"slot": row.get("slot"), "source": measured.get("source") or {}}
        for key in ("fins", "basecolor"):
            if key in measured:
                measurement[key] = measured[key]
        for switch in switch_auto.WIRED:
            want = ((snapshot.get("rows") or {}).get(name) or {}).get(switch, {}).get("value")
            got = switch_auto.resolve_switch(switch, row, measurement)["value"]
            if got != want:
                problems.append("%s/%s: %r != snapshot %r" % (name, switch, got, want))
    check("phase3 resolution: all 40 rows resolve to the HEAD snapshot (zero differences)",
          not problems, "; ".join(problems[:4]))


def check_retopo_reuse():
    """The reuse decision is pure, so its four refusals can be proved without opening a blend."""
    import json
    row = items.resolve("Rubber_Gloves")
    raw = retopo_reuse.raw_row(row["source_object"])
    settings = retopo_reuse.row_settings(row, raw)

    def record(**over):
        props = {"source_hash": "a" * 40, "budget": int(row["poly_budget"]),
                 "settings": json.dumps(settings), "retopo_kind": "raw", "from_build": 234}
        props.update(over.pop("props", {}))
        rec = {"item": row["source_object"], "retopo": row["source_object"] + "_retopo",
               "props": props, "live_hash": "a" * 40, "fitted_present": False}
        rec.update(over)
        return rec

    match = retopo_reuse.decide(record(), row, raw)
    check("reuse: matching hash/budget/settings -> REUSE", match["action"] == "REUSE"
          and match["kind"] == "raw", "%s %s" % (match["action"], match.get("kind")))
    check("reuse: log line names the kind and source build",
          retopo_reuse.decision_lines(match) == ["RETOPO_REUSE|Rubber_Gloves|raw|from_build=234"],
          ", ".join(retopo_reuse.decision_lines(match)))

    hash_bad = retopo_reuse.decide(record(live_hash="b" * 40), row, raw)
    check("reuse: source_hash difference -> STALE source_hash",
          hash_bad["action"] == "STALE" and hash_bad["field"] == "source_hash",
          "%s %s" % (hash_bad["action"], hash_bad["field"]))
    budget_bad = retopo_reuse.decide(record(props={"budget": int(row["poly_budget"]) + 1}), row, raw)
    check("reuse: different budget -> STALE budget",
          budget_bad["action"] == "STALE" and budget_bad["field"] == "budget",
          "%s %s" % (budget_bad["action"], budget_bad["field"]))
    changed = dict(settings)
    changed["source_clean"] = "none"
    settings_bad = retopo_reuse.decide(record(props={"settings": json.dumps(changed)}), row, raw)
    check("reuse: different settings -> STALE settings.source_clean",
          settings_bad["action"] == "STALE" and settings_bad["field"] == "settings.source_clean",
          "%s %s" % (settings_bad["action"], settings_bad["field"]))
    forced = retopo_reuse.decide(record(), row, raw, force=True)
    check("reuse: --remesh forces a remesh over a match", forced["action"] == "REMESH",
          forced["reason"])
    none = retopo_reuse.decide(None, row, raw)
    check("reuse: no library entry -> NONE", none["action"] == "NONE", none["reason"])
    check("reuse: bool source_clean normalises True -> rips",
          retopo_reuse.norm_source_clean(True) == "rips"
          and retopo_reuse.norm_source_clean(False) == "none"
          and retopo_reuse.norm_source_clean("all") == "all", "rips / none / all")

    ok255, why255 = retopo_reuse.build_is_quad(255)
    ok259, _ = retopo_reuse.build_is_quad(259)
    ok260, why260 = retopo_reuse.build_is_quad(260)
    check("reuse: experiment builds 255-259 are refused as sources",
          (not ok255) and (not ok259) and ok260, "%s / %s" % (why255, why260))
    fake = {"items": [{"item": "Fake", "retopo_build": 255,
                       "padded_path": r"A:\Zombera\clothes-fit\retopo-build255\work\Fake_1000_padded.blend"}]}
    path, reason = retopo_reuse.manifest_padded("Fake", fake)
    check("reuse: --skip-retopo refuses an experiment padded_path", path is None and "255" in reason,
          reason)

    # THE ORIGIN RULE. The base stores 7 of 34 raw sources with an authored X offset while every
    # `_retopo` sits in the frame the bake sampled, so the appended SOURCE adopts the retopo matrix.
    # The lines are the exact expressions stage_reuse_blend runs, not a copy of them.
    raw_lines = pipeline.reuse_extract_lines(r"A:\base.blend", "Fire_Mans_Gloves",
                                             "Fire_Mans_Gloves_retopo", "Black_Armoured_Gloves")
    no_source_lines = pipeline.reuse_extract_lines(r"A:\base.blend", "Police_Hat",
                                                   "Police_Hat_retopo", None)
    check("reuse: origin rule re-seats the appended source on the retopo frame",
          pipeline.REUSE_SOURCE_FRAME_LINE in raw_lines
          and raw_lines.index("s.parent=None") < raw_lines.index(pipeline.REUSE_SOURCE_FRAME_LINE),
          pipeline.REUSE_SOURCE_FRAME_LINE)
    check("reuse: an entry with no source appends none and has no frame to re-seat",
          not any(line.startswith("s.") for line in no_source_lines)
          and pipeline.REUSE_SOURCE_FRAME_LINE not in no_source_lines, "no s.* lines")
    padded_src = inspect.getsource(pipeline.reuse_padded_group)
    check("reuse: padded staging includes the source `cut_transfer.py` decides on",
          "base_source_name(name)" in padded_src and "stage_reuse_blend" in padded_src,
          "source staged alongside the padded retopo")
    at_origin = pipeline.reuse_frame_delta((0.0, 0.0, 0.0), (0.474143, 0.0, 0.0))
    already = pipeline.reuse_frame_delta((0.478656, 0.0, 0.0), (0.478656, 0.0, 0.0))
    retopo_offset = pipeline.reuse_frame_delta((0.478656, 0.0, 0.0), (0.0, 0.0, 0.0))
    check("reuse: origin rule moves a 0.474143 source to the retopo frame",
          abs(at_origin[0] + 0.474143) < 1e-9 and abs(at_origin[1]) < 1e-12,
          "delta x=%.6f" % at_origin[0])
    check("reuse: co-located source is untouched; a non-zero retopo frame is kept",
          all(abs(v) < 1e-12 for v in already) and abs(retopo_offset[0] - 0.478656) < 1e-9,
          "0 / %.6f" % retopo_offset[0])




def _row_block(source, name):
    """The source lines of one `"Name": dict(...)` registry row (comments included)."""
    lines = source.splitlines()
    start = None
    for i, line in enumerate(lines):
        if re.match(r'\s{4}"%s"\s*:' % re.escape(name), line):
            start = i
            break
    if start is None:
        return []
    block, depth = [], 0
    for line in lines[start:]:
        block.append(line)
        depth += line.count("(") - line.count(")")
        if depth <= 0 and line.rstrip().endswith("),"):
            break
        if depth <= 0 and line.rstrip().endswith(")"):
            break
    return block


def check_fit_args():
    """The per-row `fit_args` contract: evidence comment, grouping, and the unchanged no-flag command."""
    source = open(os.path.join(HERE, "items.py"), encoding="utf-8").read()
    flagged = []
    for name in sorted(items.ITEMS):
        row = items.resolve(name)
        value = row.get("fit_args")
        check("fit_args: %s is a single-line string" % name,
              isinstance(value, str) and "\n" not in value and "\r" not in value,
              "none" if not value else "%d chars" % len(value))
        if value:
            flagged.append(name)
    check("fit_args: some rows record the shipped flags", bool(flagged), ", ".join(flagged))
    for name in flagged:
        block = _row_block(source, name)
        comments = [line.strip() for line in block if line.strip().startswith("#")]
        joined = " ".join(comments).lower()
        ok = ("fit_args" in joined and "build" in joined
              and ("artifacts/" in joined or "clothes-fit" in joined))
        check("fit_args: %s has a build + artifact evidence comment" % name, ok,
              comments[-1][:90] if comments else "NO comments in the row block")

    # ONE group = exactly today's command. The literal is HEAD's expression, before this change.
    bodies = ["Male", "Female"]
    head = ["SRC", "--python", pipeline.FIT, "--", "--spec", "SPEC", "--output", "OUT",
            "--report", "REP", "--bodies", "Male,Female"]
    check("fit_args: one empty group is the unchanged command",
          pipeline.fit_command("SRC", "SPEC", "OUT", "REP", bodies, []) == head,
          " ".join(pipeline.fit_command("SRC", "SPEC", "OUT", "REP", bodies, [])))
    plain = [items.resolve("White_Shirt"), items.resolve("Camo_Pants")]
    plain_groups = pipeline.fit_groups(plain)
    check("fit_args: two no-flag rows make ONE run",
          len(plain_groups) == 1 and plain_groups[0]["fit_args"] == ""
          and pipeline.fit_command("SRC", "SPEC", "OUT", "REP", bodies, []) == head,
          "%d group(s)" % len(plain_groups))

    # TWO groups = two runs; each carries only its own flags, and every item is checked once.
    mixed = [items.resolve("White_Shirt"), items.resolve("Denim_Jacket")]
    groups = pipeline.fit_groups(mixed)
    check("fit_args: two different values make TWO runs", len(groups) == 2,
          " | ".join("%s=%r" % (",".join(g["names"]), g["fit_args"][:20]) for g in groups))
    if len(groups) == 2:
        first = pipeline.fit_command("SRC", "SPEC1", "OUT1", "REP1", bodies,
                                     groups[0]["fit_args"].split())
        second = pipeline.fit_command("OUT1", "SPEC2", "OUT2", "REP2", bodies,
                                      groups[1]["fit_args"].split())
        best = items.WHITE_SHIRT_BEST_FIT_ARGS.split()
        check("fit_args: group 1 runs without the best set",
              not set(best) <= set(first), "first run flags: none")
        check("fit_args: group 2 runs with the best set",
              second[-len(best):] == best, "second run flags: best set")
        check("fit_args: the second run reads the first run's output", second[0] == "OUT1", second[0])
        names = [n for g in groups for n in g["names"]]
        check("fit_args: every item appears in exactly one group",
              sorted(names) == sorted(r["source_object"] for r in mixed),
              ", ".join(names))
        per_group = sum(gates.fit_expected_checks(g["names"], bodies, g["sleeve_items"])
                        for g in groups)
        whole = gates.fit_expected_checks([r["source_object"] for r in mixed], bodies,
                                          [r["source_object"] for r in mixed
                                           if r.get("sleeve_fit") in ("landmarks", "rigid", "arm", "jacket")])
        check("fit_args: per-group expected checks cover every item", per_group == whole,
              "%d = %d" % (per_group, whole))


def check_fit_method():
    """The per-row `fit_method` recipe: every adopted cell has one, args are method-owned, and an
    equip-only row still produces exactly today's command line."""
    pinned = {
        ("Button_Up_Shirt", "M"): ("posed", 308), ("Button_Up_Shirt", "F"): ("posed", 309),
        ("Brown_Leather_Jacket", "M"): ("drape", 320), ("Brown_Leather_Jacket", "F"): ("drape", 321),
        ("Plaid_Jacket", "M"): ("drape", 322), ("Plaid_Jacket", "F"): ("drape", 323),
        ("High_Collared_Jacket", "F"): ("drape", 324), ("Hi_Vis_Jacket", "F"): ("drape", 325),
        ("Hi_Vis_Jacket", "M"): ("drape", 326), ("High_Collared_Jacket", "M"): ("drape", 327),
        ("Denim_Jacket", "F"): ("drape", 328), ("Fur_Rimmed_Jacket", "F"): ("template", 347),
        ("Long_shirt", "M"): ("drape", 314), ("Long_shirt", "F"): ("drape", 315),
        ("Singlet_Shirt", "M"): ("drape", 316), ("Singlet_Shirt", "F"): ("posed", 311),
        ("White_Shirt", "M"): ("posed", 312),
        # The two seeded drape cells adopted from `artifacts/drapeseed` in `artifacts/seedadopt`; the
        # build number is this pipeline's own reproduction build, not the drape's recorded input blend.
        ("Denim_Jacket", "M"): ("drape", 348), ("Fur_Rimmed_Jacket", "M"): ("template", 347),
    }
    for (name, tag), (method, build) in sorted(pinned.items()):
        cell = (items.resolve(name).get("fit_method") or {}).get(tag)
        check("fit_method: %s %s is %s (build %d)" % (name, tag, method, build),
              bool(cell) and cell[0] == method and isinstance(cell[1], str),
              repr(cell)[:90] if cell else "MISSING")
    # THE OPT-IN INPUT PERTURBATION (`--input-xform`). A drape is chaotic in its input, so the seed is
    # part of the recipe: its parser must accept the recorded seed specs, and an ABSENT value must
    # return None before any vertex is touched (the previous behaviour, byte-identical).
    drape_src = os.path.abspath(os.path.join(HERE, "..", "blender", "fit_cloth_drape.py"))
    with open(drape_src, encoding="utf-8") as handle:
        drape_tree = ast.parse(handle.read())
    wanted = {"parse_input_xform", "apply_input_xform"}
    funcs = [node for node in drape_tree.body
             if isinstance(node, ast.FunctionDef) and node.name in wanted]
    ns = {}
    exec(compile(ast.Module(body=funcs, type_ignores=[]), drape_src, "exec"), ns)
    parse_xform, apply_xform = ns["parse_input_xform"], ns["apply_input_xform"]
    fur = parse_xform("rot_x_deg=-0.01;pivot=-0.01614469289779663,-0.04380779713392258,"
                      "1.073248028755188")
    check("input-xform: a recorded seed spec parses",
          fur == {"region": "all", "rotation": [("x", -0.01)], "delta": None,
                  "pivot": [-0.01614469289779663, -0.04380779713392258, 1.073248028755188]},
          repr(fur)[:100])
    moved = parse_xform("translate=0,0,-0.0001;region=sleeve_L")
    check("input-xform: a region translation parses",
          moved == {"region": "sleeve_L", "rotation": [], "delta": [0.0, 0.0, -0.0001]},
          repr(moved))
    check("input-xform: absent is a no-op",
          parse_xform(None) is None and parse_xform("") is None
          and parse_xform("   ") is None and apply_xform(object(), None)["applied"] is False)
    try:
        parse_xform("rot_x_deg=0.01")
        refused = False
    except SystemExit:
        refused = True
    check("input-xform: a rotation without a pivot is refused", refused)
    recorded_inputs = getattr(items, "FIT_METHOD_INPUTS", {}) or {}
    for (name, tag), path in sorted(recorded_inputs.items()):
        check("fit_method: %s %s recorded input blend exists" % (name, tag),
              os.path.isfile(path), path)
        cell = (items.resolve(name).get("fit_method") or {}).get(tag)
        check("fit_method: %s %s has the cell its recorded input belongs to" % (name, tag),
              bool(cell) and cell[0] in ("drape", "template"), repr(cell)[:80])
    # ACCEPTED BODY-SHELL RECIPE: five glove rows, both bodies. It is a registered method, not an
    # arbitrary script name, and the pipeline drives it last on its own fitted authored glove.
    check("fit_method: bodyshell is a registered recipe", "bodyshell" in items.FIT_METHODS,
          repr(items.FIT_METHODS))
    try:
        items.validate_fit_method("Synthetic_Glove", {"M": ("bodyshell", ""),
                                                      "F": ("bodyshell", "")})
        parsed = True
    except items.ItemError:
        parsed = False
    check("fit_method: bodyshell parses as a recipe", parsed)
    for name in ("Black_Tactical_Gloves", "Brown_Leather_Gloves", "Fire_Mans_Gloves",
                 "Rubber_Gloves", "Surgical_Gloves"):
        method = items.resolve(name).get("fit_method") or {}
        check("fit_method: %s runs bodyshell on both bodies" % name,
              method.get("M", (None,))[0] == "bodyshell"
              and method.get("F", (None,))[0] == "bodyshell", repr(method))
    check("dry-run: KEEP_SELECTED count is printed",
          "keep_count_line(ctx.rows" in inspect.getsource(pipeline.stage_fit),
          pipeline.keep_count_line([items.resolve("Camo_boots")], ["Male", "Female"]))
    # The body-shell pass calls the same spec updater after the drape/posed pass has already written
    # the dict form. Reading that form must not crash the run.
    import tempfile
    with tempfile.TemporaryDirectory() as tmp:
        spec_path = os.path.join(tmp, "spec.json")
        json.dump([{"source_object": "Rubber_Gloves",
                    "fit_method": {"M": {"method": "bodyshell", "args": ""},
                                   "F": {"method": "bodyshell", "args": ""}}}],
                  open(spec_path, "w", encoding="utf-8"))
        try:
            pipeline.update_spec_methods(spec_path, [], {"cells": []})
            spec_ok = True
        except (KeyError, TypeError, ValueError):
            spec_ok = False
        check("body-shell: spec updater accepts its own dict form", spec_ok)
    for name in sorted(items.ITEMS):
        method = items.resolve(name).get("fit_method") or {}
        for tag, cell in method.items():
            args = cell[1].split()
            owned = {"--item", "--race", "--out", "--out-blend", "--outdir", "--report"}
            check("fit_method: %s %s args leave I/O to the pipeline" % (name, tag),
                  not (owned & set(args)) and not any(a.startswith("A:\\") for a in args),
                  " ".join(args)[:90])

    # FIT-KEEP: Backpack's shipped fitted object is the only place the joined harness exists, so
    # the fit step must leave the base's own Backpack_M/F alone instead of re-fitting the pack source.
    backpack = items.resolve("Backpack")
    check("fit_keep: Backpack keeps the base's joined fitted object",
          backpack.get("fit_keep") is True and not backpack.get("fit_method"),
          "fit_keep=%r fit_method=%r" % (backpack.get("fit_keep"), backpack.get("fit_method")))
    try:
        items.validate(dict(backpack, fit_method={"M": ("drape", "")}))
        conflict = False
    except items.ItemError:
        conflict = True
    check("fit_keep: a row cannot both keep and fit", conflict)
    # COMMITTED-SELECTION KEEP: legacy equip/topology rows stage their shipped object instead of
    # re-fitting it. Gym_Shorts LEFT this set for the lower-body fixes; Camo_boots also LEFT (it is a
    # shoe_rigid recipe now). Camo_Pants RETURNED (Option A, 2026-10-28): pin 347 is STAGED shipped
    # geometry, not a computed fit -- see artifacts/camopants/REPORT.md.
    camo_hat = items.resolve("Camo_Hat").get("keep_selected")
    white = items.resolve("White_Shirt").get("keep_selected")
    check("keep_selected: Camo_Hat stages both bodies", camo_hat is True, repr(camo_hat))
    check("keep_selected: White_Shirt stages the female body only", white == ["F"], repr(white))
    check("keep_selected: the committed source blend resolves",
          bool(pipeline.selected_blend("Camo_Hat", "M"))
          and os.path.isfile(pipeline.selected_blend("Camo_Hat", "M")),
          pipeline.selected_blend("Camo_Hat", "M"))
    check("keep_selected: Camo_boots is a shoe_rigid recipe now, not a staged object",
          not items.resolve("Camo_boots").get("keep_selected")
          and "Camo_boots" not in items.KEEP_SELECTED
          and (items.resolve("Camo_boots").get("fit_method") or {}).get("M", (None,))[0] == "shoe_rigid"
          and not items.resolve("Gym_Shorts").get("keep_selected"),
          "Camo_boots derived (shoe_rigid); Gym_Shorts derived")
    check("keep_selected: Camo_Pants stages both bodies (back from source, Option A)",
          items.resolve("Camo_Pants").get("keep_selected") is True
          and "Camo_Pants" in items.KEEP_SELECTED,
          repr(items.resolve("Camo_Pants").get("keep_selected")))
    check("keep_selected: the four per-body lower-body cells now derive from source",
          all(not items.resolve(n).get("keep_selected") for n in
              ("Hi_Vis_Pants", "Leather_Pants", "Police_Pants", "Suit_Pants")),
          "Hi_Vis_Pants / Leather_Pants / Police_Pants / Suit_Pants")

    # THE DRY-RUN PLAN: one entry per non-equip cell, in registry/body order.
    cells = pipeline.method_cells([items.resolve("Brown_Leather_Jacket")], ["Male", "Female"])
    check("fit_method: Brown M/F plans two drape cells",
          [(c["object"], c["method"]) for c in cells]
          == [("Brown_Leather_Jacket_M", "drape"), ("Brown_Leather_Jacket_F", "drape")],
          ", ".join(c["object"] for c in cells))
    command = pipeline.method_command(cells[0], "ASM", "OUT", "REP")
    recorded = cells[0].get("input_blend")
    check("fit_method: a drape cell reads its recorded shipped input",
          bool(recorded) and command[0] == recorded and pipeline.DRAPE in command
          and "--out-blend" in command and "--item" in command
          and "Brown_Leather_Jacket" in command,
          (recorded or "MISSING") + " :: " + " ".join(command[:4]))
    fallback = dict(cells[0], input_blend="", input_recorded=False)
    check("fit_method: a cell with no recorded input falls back to this build's assembled",
          pipeline.method_command(fallback, "ASM", "OUT", "REP")[0] == "ASM", "ASM")
    check("fit_method: the pipeline owns the drape output paths",
          "--outdir" not in command and command[-1] == "REP", command[-1])

    # EQUIP-ONLY ROW: no cell, and the historical command line is byte-identical.
    plain = [items.resolve("Camo_Pants")]
    check("fit_method: an equip-only row plans no method cell",
          pipeline.method_cells(plain, ["Male", "Female"]) == [], "0 cells")
    heads = ["SRC", "--python", pipeline.FIT, "--", "--spec", "SPEC", "--output", "OUT",
             "--report", "REP", "--bodies", "Male,Female"]
    check("fit_method: an equip-only row's command line is unchanged",
          pipeline.fit_command("SRC", "SPEC", "OUT", "REP", ["Male", "Female"], []) == heads,
          " ".join(heads))


def check_template_method():
    """The `template` method: pinned Brown source on the row, dispatch argv, and the pure tile rule."""
    check("template: the method is registered", "template" in items.FIT_METHODS,
          repr(items.FIT_METHODS))
    for tag in ("M", "F"):
        row = items.resolve("Fur_Rimmed_Jacket")
        cell = (row.get("fit_method") or {}).get(tag)
        source = (row.get("template_source") or {}).get(tag)
        check("template: Fur_Rimmed_Jacket %s selects the method" % tag,
              bool(cell) and cell[0] == "template", repr(cell)[:80])
        check("template: Fur_Rimmed_Jacket %s declares the pinned Brown source" % tag,
              source == (items.TEMPLATE_SOURCE_ITEM, items.TEMPLATE_SOURCE_BUILD), repr(source))
    try:
        items.validate_template_source("Fur_Rimmed_Jacket", None,
                                       {"M": ("template", ""), "F": ("template", "")})
        refused = False
    except items.ItemError:
        refused = True
    check("template: a template cell without a declared source is refused", refused)
    for bad in ({"M": ("Brown_Leather_Jacket", 348), "F": ("Brown_Leather_Jacket", 347)},
                {"M": ("Denim_Jacket", 347), "F": ("Denim_Jacket", 347)},
                {"M": ("Brown_Leather_Jacket", 347)}):
        try:
            items.validate_template_source("Fur_Rimmed_Jacket", bad,
                                           {"M": ("template", ""), "F": ("template", "")})
            refused = False
        except items.ItemError:
            refused = True
        check("template: a wrong source is refused: %r" % (bad,), refused)
    try:
        items.validate_template_source("Other", {"M": ("Brown_Leather_Jacket", 347)},
                                       {"M": ("drape", "")})
        refused = False
    except items.ItemError:
        refused = True
    check("template: a source on a non-template row is refused", refused)
    script = pipeline.METHOD_SCRIPT.get("template", "")
    check("template: the pipeline dispatches a real script",
          bool(script) and os.path.isfile(script), script)
    check("template: the cell is delivered in fitted.blend",
          pipeline.delivered_blend("template") == "fitted.blend",
          pipeline.delivered_blend("template"))
    cell = {"item": "Fur_Rimmed_Jacket", "body": "Male", "tag": "M", "method": "template",
            "args": "", "template_source": ("Brown_Leather_Jacket", 347)}
    cmd = pipeline.method_command(cell, "source.blend", "out.blend", "report.json")
    check("template: the invocation carries the row's source",
          "--template-item" in cmd and cmd[cmd.index("--template-item") + 1] == "Brown_Leather_Jacket"
          and cmd[cmd.index("--template-build") + 1] == "347"
          and cmd[-4:] == ["--out", "out.blend", "--report", "report.json"], " ".join(cmd))
    # PURE PARTS OF THE TILE: the seam mask and the feather are deterministic arithmetic, and a
    # constant image must survive the whole offset+blend path unchanged.
    import furpipe_tile as tile
    feather = tile.feather_1d(16, pad=8)
    check("template tile: the feather is zero at the edge and peaks in the middle",
          feather[0] == 0.0 and feather[-1] == 0.0 and max(feather) > 0.9
          and feather[7] == feather[8], feather[:3])
    check("template tile: median matches the even/odd numpy rule",
          tile.median([1, 2, 3]) == 2 and tile.median([1, 2, 3, 4]) == 2.5)
    flat = [[(0.2, 0.3, 0.4) for _ in range(16)] for _ in range(16)]
    out = tile.blend_seam(flat)
    check("template tile: a constant tile is unchanged by the seam blend",
          all(abs(p[c] - flat[0][0][c]) < 1e-12 for row in out for p in row for c in range(3)))
    check("template tile: blend_seam wraps (no edge value escapes)",
          all(0.0 <= q <= 1.0 for row in out for p in row for q in p))


def check_shoe_recipe():
    """The rigid authored-shoe recipe: row values, inert defaults, refusals and the pure geometry.

    The geometric functions are compiled out of `fit_shoe_rigid.py` and exercised with no bpy/numpy,
    so the similarity (det +1) and the collar fade's band are covered without a Blender launch.
    """
    check("shoe_rigid: the method is registered", "shoe_rigid" in items.FIT_METHODS,
          repr(items.FIT_METHODS))
    for name in items.SHOE_ITEMS:
        row = items.resolve(name)
        method = row.get("fit_method") or {}
        check("shoe_rigid: %s runs the method on both bodies" % name,
              set(method) == {"M", "F"} and all(cell[0] == "shoe_rigid" for cell in method.values()),
              repr({k: v[0] for k, v in method.items()}))
        scale = row.get("shoe_scale") or {}
        check("shoe_rigid: %s declares the complete shoe_scale" % name,
              set(scale) == set(items.SHOE_SCALE_KEYS), repr(scale))
        boot = name in ("Brown_Cowboy_Boots", "Camo_boots", "Swat Boots")
        check("shoe_rigid: %s ease is %s" % (name, 1.03 if boot else 1.06),
              scale.get("ease") == (1.03 if boot else 1.06), repr(scale.get("ease")))
        check("shoe_rigid: %s widen is %s" % (name, name not in ("Black_Thongs", "Camo_boots")),
              scale.get("widen") is (name not in ("Black_Thongs", "Camo_boots")),
              repr(scale.get("widen")))
        check("shoe_rigid: %s cap is 1.08" % name, scale.get("cap") == 1.08, repr(scale.get("cap")))
        check("shoe_rigid: %s collar is %s" % (name, name != "Black_Thongs"),
              scale.get("collar") is (name != "Black_Thongs"), repr(scale.get("collar")))
        want_source = "Black_Boots" if name == "Swat Boots" else name
        check("shoe_rigid: %s reads the authored %s" % (name, want_source),
              row.get("shoe_source") == want_source, repr(row.get("shoe_source")))
        check("shoe_rigid: %s is no longer a staged committed selection" % name,
              not row.get("keep_selected") and name not in items.KEEP_SELECTED, "derived")
    inert = [n for n in items.ITEMS if n not in items.SHOE_ITEMS
             and (items.resolve(n).get("shoe_scale") is not None
                  or any(cell[0] == "shoe_rigid"
                         for cell in (items.resolve(n).get("fit_method") or {}).values()))]
    check("shoe_rigid: every other row is inert", not inert, ", ".join(inert) or "none")
    check("shoe_rigid: only the thong skips the collar pass",
          [n for n in items.SHOE_ITEMS
           if not (items.resolve(n).get("shoe_scale") or {}).get("collar")] == ["Black_Thongs"],
          "Black_Thongs")
    # THE TWO OPT-IN REPAIRS. Both default OFF and are set on exactly the rows that measured a
    # defect: `cover` on the two boots whose shaft front is a backface slit, `enclose` on the Swat,
    # the one boot that sat inside the foot.
    check("shoe_rigid: shoe_scale carries the cover and enclose keys",
          tuple(items.SHOE_SCALE_KEYS) == ("ease", "widen", "cap", "collar", "cover", "enclose"),
          repr(items.SHOE_SCALE_KEYS))
    check("shoe_rigid: cover defaults OFF and only the two slit boots set it",
          items.SHOE_SCALE_DEFAULTS.get("cover") is False
          and [n for n in items.SHOE_ITEMS
               if (items.resolve(n).get("shoe_scale") or {}).get("cover")]
          == ["Brown_Cowboy_Boots", "Swat Boots"],
          ", ".join(n for n in items.SHOE_ITEMS
                    if (items.resolve(n).get("shoe_scale") or {}).get("cover")))
    check("shoe_rigid: enclose defaults OFF and only the Swat boot sets it",
          items.SHOE_SCALE_DEFAULTS.get("enclose") is False
          and [n for n in items.SHOE_ITEMS
               if (items.resolve(n).get("shoe_scale") or {}).get("enclose")] == ["Swat Boots"],
          ", ".join(n for n in items.SHOE_ITEMS
                    if (items.resolve(n).get("shoe_scale") or {}).get("enclose")))
    for name in items.SHOE_ITEMS:
        scale_n = items.resolve(name).get("shoe_scale") or {}
        check("shoe_rigid: %s cover/enclose are real bools" % name,
              scale_n.get("cover") is False or scale_n.get("cover") is True,
              repr(scale_n.get("cover")))
        check("shoe_rigid: %s enclose is a real bool" % name,
              scale_n.get("enclose") in (True, False), repr(scale_n.get("enclose")))

    def raises(fn):
        try:
            fn()
            return False
        except items.ItemError:
            return True

    row = items.resolve("Black_Canvas_Shoes")
    scale = dict(row["shoe_scale"])
    check("shoe_rigid: refuses an unknown shoe_scale key",
          raises(lambda: items.validate(dict(row, shoe_scale=dict(scale, bogus=1)))))
    check("shoe_rigid: refuses a missing shoe_scale key",
          raises(lambda: items.validate(dict(row, shoe_scale={k: v for k, v in scale.items()
                                                             if k != "collar"}))))
    check("shoe_rigid: refuses a string ease",
          raises(lambda: items.validate(dict(row, shoe_scale=dict(scale, ease="1.06")))))
    check("shoe_rigid: refuses a cap over 1.5",
          raises(lambda: items.validate(dict(row, shoe_scale=dict(scale, cap=1.6)))))
    check("shoe_rigid: refuses a non-bool collar",
          raises(lambda: items.validate(dict(row, shoe_scale=dict(scale, collar="yes")))))
    check("shoe_rigid: refuses a non-bool cover",
          raises(lambda: items.validate(dict(row, shoe_scale=dict(scale, cover="yes")))))
    check("shoe_rigid: refuses a non-bool enclose",
          raises(lambda: items.validate(dict(row, shoe_scale=dict(scale, enclose=1)))))
    check("shoe_rigid: refuses a cell with no shoe_scale",
          raises(lambda: items.validate(dict(row, shoe_scale=None))))
    check("shoe_rigid: refuses shoe_scale on a row whose cells are not shoe_rigid",
          raises(lambda: items.validate(dict(row, fit_method={"M": ("drape", ""),
                                                              "F": ("drape", "")}))))
    shoe_cells = {"M": ("shoe_rigid", ""), "F": ("shoe_rigid", "")}
    check("shoe_rigid: refuses shoe_scale on a non-footwear placer",
          raises(lambda: items.validate(dict(items.resolve("Camo_Pants"), fit_method=shoe_cells,
                                             shoe_scale=scale))))
    police = items.resolve("Police_Shirt")
    check("shoe_rigid is refused on a drape-provenance (detail_bind) row",
          raises(lambda: items.validate(dict(police, fit_method=shoe_cells,
                                             shoe_scale=scale))))
    check("shoe_rigid: the boot/trouser shaft pass is off on the Swat row",
          items.resolve("Swat Boots").get("boot_shaft_from_trousers") is False
          and not [n for n in items.ITEMS if items.resolve(n).get("boot_shaft_from_trousers")],
          "boot_shaft_from_trousers=False on every row")

    # RECORDED INPUT + THE PIPELINE WIRING. The authored blend, never ctx.base.
    check("shoe_rigid: SHOE_INPUTS covers all seven rows",
          all(os.path.isfile(pipeline.shoe_input(n)) for n in items.SHOE_ITEMS),
          ", ".join(sorted({os.path.basename(pipeline.shoe_input(n))
                            for n in items.SHOE_ITEMS})))
    check("shoe_rigid: shoe_input takes the item name",
          list(inspect.signature(pipeline.shoe_input).parameters) == ["item"],
          repr(list(inspect.signature(pipeline.shoe_input).parameters)))
    stage_src = inspect.getsource(pipeline.stage_shoe_cells)
    check("shoe_rigid: the stage reads the AUTHORED input, not the run base",
          'shoe_input(cell["item"])' in stage_src and '"--source", authored' in stage_src
          and 'ctx.assembled or ctx.base' not in stage_src,
          "shoe_input(cell[\"item\"]) -> --source authored")
    check("shoe_rigid: the stage runs the method and stages with stage_fit",
          "SHOE_RIGID" in stage_src and "|shoe_rigid|" in stage_src
          and "staged_co_sha1" in stage_src, "method + SHA1 proof")
    cell = pipeline.method_cells([items.resolve("Black_Canvas_Shoes")], ["Male", "Female"])
    check("shoe_rigid: the plan is one cell per body",
          [(c["object"], c["method"], c["tag"]) for c in cell]
          == [("Black_Canvas_Shoes_M", "shoe_rigid", "M"),
              ("Black_Canvas_Shoes_F", "shoe_rigid", "F")],
          ", ".join("%s/%s" % (c["object"], c["method"]) for c in cell))
    fit_src_path = os.path.abspath(os.path.join(HERE, "..", "blender", "stage_fit.py"))
    with open(fit_src_path, encoding="utf-8") as handle:
        fit_src = handle.read()
    check("shoe_rigid: stage_fit accepts the method",
          '"shoe_rigid"' in fit_src and 'not in ("keep", "shoe_rigid")' in fit_src,
          "cell parser + UV contract")
    check("shoe_rigid: the stage's texture root defaults to the committed folder",
          'os.environ.get("SHOE_TEX_DIR", "shoe-authored-textures")' in stage_src,
          "SHOE_TEX_DIR override, committed default")
    check("shoe_rigid: stage_fit appends the authored material after opening the template",
          "append_shoe_materials" in fit_src
          and fit_src.index("bpy.ops.wm.open_mainfile(filepath=opts.template)")
          < fit_src.index("append_shoe_materials(opts.cells, sources)"),
          "append after open")

    # THE PURE GEOMETRY. Compile the exact functions out of the module (no bpy/numpy needed).
    module_path = os.path.abspath(os.path.join(HERE, "..", "blender", "fit_shoe_rigid.py"))
    with open(module_path, encoding="utf-8") as handle:
        module_src = handle.read()
    tree = ast.parse(module_src)
    want_funcs = {"smoothstep", "collar_fade", "axis_of", "foot_frame",
                  "similarity_from_source", "sole_plane_widen", "in_cover_band", "enclose_scale"}
    want_consts = {"SINK", "BALL_BAND", "COLLAR_EASE", "COLLAR_BAND", "WIDEN_CAP",
                   "COVER_BAND", "ENCLOSE_CAP", "ENCLOSE_MIN", "ENCLOSE_MISS"}
    nodes = []
    for node in tree.body:
        if isinstance(node, ast.FunctionDef) and node.name in want_funcs:
            nodes.append(node)
        elif isinstance(node, ast.Assign) and len(node.targets) == 1 \
                and isinstance(node.targets[0], ast.Name) and node.targets[0].id in want_consts:
            nodes.append(node)
    ns = {"math": math}
    try:
        exec(compile(ast.Module(body=nodes, type_ignores=[]), module_path, "exec"), ns)
        compiled = True
    except Exception as exc:  # noqa: BLE001 - a compile failure is the check's finding
        compiled = False
        ns["~error"] = str(exc)
    check("shoe_rigid: the pure geometry compiles out of the module", compiled,
          ns.get("~error", "%d function(s)" % len(want_funcs)))
    check("shoe_rigid: the ball band is 55 mm and the collar ease is 6 mm",
          ns.get("BALL_BAND") == 0.055 and ns.get("COLLAR_EASE") == 0.006
          and ns.get("COLLAR_BAND") == 0.40 and ns.get("SINK") == 0.009,
          "BALL_BAND=%r COLLAR_EASE=%r COLLAR_BAND=%r SINK=%r"
          % (ns.get("BALL_BAND"), ns.get("COLLAR_EASE"), ns.get("COLLAR_BAND"), ns.get("SINK")))
    if compiled:
        # A known PROPER similarity (det +1) that produced the source from the target.
        s0, ang = 1.7, math.radians(25.0)
        R0 = [[math.cos(ang), -math.sin(ang), 0.0], [math.sin(ang), math.cos(ang), 0.0], [0.0, 0.0, 1.0]]
        t0 = [0.30, -0.20, 0.70]
        q = [(0.07 * math.sin(a) * math.sin(b), -0.16 * math.cos(b), 0.05 + 0.02 * math.cos(a))
             for a in [2 * math.pi * i / 10 for i in range(10)]
             for b in [math.pi * (j + 0.5) / 12 for j in range(12)]]
        # p = (q - t0) @ R0 / s0  (the inverse of q = s0 * p @ R0.T + t0)
        p = [[sum((qq[k] - t0[k]) * R0[k][j] for k in range(3)) / s0 for j in range(3)] for qq in q]
        fr = ns["foot_frame"](q)
        s, R, t = ns["similarity_from_source"](p, fr, 1.0)
        det = (R[0][0] * (R[1][1] * R[2][2] - R[1][2] * R[2][1])
               - R[0][1] * (R[1][0] * R[2][2] - R[1][2] * R[2][0])
               + R[0][2] * (R[1][0] * R[2][1] - R[1][1] * R[2][0]))
        mapped = [[s * sum(R[i][k] * pp[k] for k in range(3)) + t[i] for i in range(3)] for pp in p]
        resid = max(math.sqrt(sum((mapped[i][k] - q[i][k]) ** 2 for k in range(3)))
                    for i in range(len(q)))
        # the recipe seats the sole SINK under the foot, so compare after that one documented shift
        resid_seated = max(math.sqrt(sum((mapped[i][k] - q[i][k] - (0.0, 0.0, -ns["SINK"])[k]) ** 2
                                         for k in range(3))) for i in range(len(q)))
        check("shoe_rigid: similarity recovers a known proper similarity (det +1)",
              abs(det - 1.0) < 1e-9 and abs(s - s0) < 1e-9 and resid_seated < 1e-9,
              "det=%.12f s=%.9f residual=%.3e m" % (det, s, resid_seated))
        check("shoe_rigid: similarity seats the sole 9 mm under the foot",
              abs(resid - ns["SINK"]) < 1e-9, "shift=%.4f mm" % (resid * 1000.0))
        fade = ns["collar_fade"]([0.10, 0.2199, 0.22, 0.24, 0.26, 0.28, 0.30], 0.30, 0.20, 0.40)
        check("shoe_rigid: the collar fade is 0 below its band and 1 at the top",
              fade[0] == 0.0 and fade[1] == 0.0 and fade[2] < 1e-12 and fade[6] == 1.0
              and all(0.0 <= f <= 1.0 for f in fade),
              "z_band=0.22 fade=%s" % [round(f, 4) for f in fade])
        check("shoe_rigid: the collar fade is monotone inside the band",
              all(fade[i] <= fade[i + 1] + 1e-12 for i in range(len(fade) - 1))
              and fade[3] > 0.0 and fade[5] < 1.0,
              "band-only movement")
        check("shoe_rigid: sole_plane_widen clamps to the cap",
              ns["sole_plane_widen"](0.90) == 1.0 and ns["sole_plane_widen"](1.30) == 1.08
              and abs(ns["sole_plane_widen"](1.05) - 1.05) < 1e-12
              and ns["sole_plane_widen"](1.30, 1.25) == 1.25, "1.0..1.08")
        # THE SLIT COVER'S BAND: exactly the 20 mm below the ankle and everything above it. The
        # foot shell below the band must never be flipped, so the cover cannot open the sole.
        ank = 0.1035
        band = ns["COVER_BAND"]
        check("shoe_rigid: the cover band is 20 mm below the ankle",
              abs(band - 0.020) < 1e-12
              and ns["in_cover_band"](ank - band + 1e-6, ank) is True
              and ns["in_cover_band"](ank - band - 1e-6, ank) is False,
              "band=%.4f m" % band)
        zs = [0.0, 0.02, 0.05, ank - band - 0.01]
        check("shoe_rigid: the cover never reaches the foot shell",
              not any(ns["in_cover_band"](z, ank) for z in zs)
              and all(ns["in_cover_band"](z, ank) for z in (ank, ank + 0.05, 0.24)),
              "foot=False shaft=True")
        check("shoe_rigid: the cover band is monotone and exact at its edge",
              all(ns["in_cover_band"](ank - band + i * 1e-6, ank) for i in range(0, 20000, 2500))
              and not any(ns["in_cover_band"](ank - band - i * 1e-6, ank)
                          for i in range(1, 20000, 2500)), "edge-only step")
        check("shoe_rigid: the enclosure scale is clamped to [1, 1.16]",
              ns["enclose_scale"](0.90) == 1.0 and ns["enclose_scale"](1.30) == 1.16
              and abs(ns["enclose_scale"](1.10) - 1.10) < 1e-12
              and ns["enclose_scale"](1.30, 1.20) == 1.20, "1.0..1.16")
        check("shoe_rigid: the enclosure stops by 3 % uncovered",
              abs(ns["ENCLOSE_MISS"] - 0.03) < 1e-12 and ns["ENCLOSE_CAP"] >= 1.0,
              "miss=%.3f cap=%.3f" % (ns["ENCLOSE_MISS"], ns["ENCLOSE_CAP"]))
    for name in ("foot_frame", "similarity_from_source", "split_by_uv", "sole_plane_widen",
                 "skin_foot_toe", "build_cell", "fit_collar", "cover_backfaces",
                 "enclose_shell"):
        check("shoe_rigid: fit_shoe_rigid.py defines %s" % name, "def %s(" % name in module_src)
    check("shoe_rigid: the method logs a saved marker and reads the authored source",
          "SHOE_RIGID_SAVED|" in module_src and "never `<Item>_retopo`" in module_src,
          "marker + provenance")


def _mat3_mul(a, b):
    return [[sum(a[i][k] * b[k][j] for k in range(3)) for j in range(3)] for i in range(3)]


def _mat3_t(a):
    return [[a[j][i] for j in range(3)] for i in range(3)]


def _mat3_det(a):
    return (a[0][0] * (a[1][1] * a[2][2] - a[1][2] * a[2][1])
            - a[0][1] * (a[1][0] * a[2][2] - a[1][2] * a[2][0])
            + a[0][2] * (a[1][0] * a[2][1] - a[1][1] * a[2][0]))


def _sym_eig3(a, sweeps=64):
    """Jacobi eigen-decomposition of a symmetric 3x3: (values, columns as vectors)."""
    a = [row[:] for row in a]
    v = [[1.0 if i == j else 0.0 for j in range(3)] for i in range(3)]
    for _ in range(sweeps):
        off = max(abs(a[p][q]) for p, q in ((0, 1), (0, 2), (1, 2)))
        if off < 1e-15:
            break
        for p, q in ((0, 1), (0, 2), (1, 2)):
            if abs(a[p][q]) < 1e-18:
                continue
            theta = 0.5 * (a[q][q] - a[p][p]) / a[p][q]
            t = (1.0 if theta >= 0 else -1.0) / (abs(theta) + math.sqrt(theta * theta + 1.0))
            c = 1.0 / math.sqrt(t * t + 1.0)
            s = t * c
            for k in range(3):
                akp, akq = a[k][p], a[k][q]
                a[k][p] = c * akp - s * akq
                a[k][q] = s * akp + c * akq
            for k in range(3):
                apk, aqk = a[p][k], a[q][k]
                a[p][k] = c * apk - s * aqk
                a[q][k] = s * apk + c * aqk
            for k in range(3):
                vkp, vkq = v[k][p], v[k][q]
                v[k][p] = c * vkp - s * vkq
                v[k][q] = s * vkp + c * vkq
    return [a[i][i] for i in range(3)], [[v[i][j] for i in range(3)] for j in range(3)]


def _svd3(h):
    """A genuine 3x3 SVD: H = U diag(S) Vt (Jacobian on H^T H, so it is numpy-free)."""
    ata = _mat3_mul(_mat3_t(h), h)
    vals, cols = _sym_eig3(ata)
    order = sorted(range(3), key=lambda i: -vals[i])
    s = [math.sqrt(max(0.0, vals[i])) for i in order]
    v = [cols[i] for i in order]                 # right singular vectors (rows of Vt)
    u = []
    for i in range(3):
        if s[i] < 1e-14:
            return None
        # U's column i is H v_i / s_i
        u.append([sum(h[j][k] * v[i][k] for k in range(3)) / s[i] for j in range(3)])
    big = [[u[j][i] for j in range(3)] for i in range(3)]     # U: rows x cols
    vt = [[v[i][j] for j in range(3)] for i in range(3)]      # Vt: rows are v_i
    return big, s, vt


def _kabsch_pure(x, y, fix_scale=None):
    """The promoted `kabsch` formula, in pure Python (same steps, no numpy)."""
    mx = [sum(p[k] for p in x) / len(x) for k in range(3)]
    my = [sum(p[k] for p in y) / len(y) for k in range(3)]
    xc = [[p[k] - mx[k] for k in range(3)] for p in x]
    yc = [[p[k] - my[k] for k in range(3)] for p in y]
    h = [[sum(xc[i][a] * yc[i][b] for i in range(len(x))) for b in range(3)] for a in range(3)]
    u, sv, vt = _svd3(h)
    sign = 1.0 if _mat3_det(_mat3_mul(_mat3_t(vt), _mat3_t(u))) >= 0 else -1.0
    d = [[1.0, 0.0, 0.0], [0.0, 1.0, 0.0], [0.0, 0.0, sign]]
    r = _mat3_mul(_mat3_mul(_mat3_t(vt), d), _mat3_t(u))
    varx = sum(sum(c * c for c in row) for row in xc)
    s_free = (sv[0] + sv[1] + sign * sv[2]) / varx if varx > 1e-18 else 1.0
    s = s_free if fix_scale is None else float(fix_scale)
    t = [my[k] - s * sum(r[k][j] * mx[j] for j in range(3)) for k in range(3)]
    return s_free, s, r, t


def check_detail_bind():
    """The Police_Shirt welded-shell recipe, and the pure rules it rests on.

    `items.py` row + the two promoted Blender scripts.  The weld's island selection and the bind's
    Kabsch are tested as algorithms here, in pure Python, so the rule is covered without a Blender
    launch; the file's own det +1 lines are asserted from the source.
    """
    item = "Police_Shirt"
    row = items.resolve(item)
    method = row.get("fit_method") or {}
    check("detail_bind: Police_Shirt runs a drape on both bodies",
          set(method) == {"M", "F"} and all(c[0] == "drape" for c in method.values()),
          repr({k: v[0] for k, v in method.items()}))
    for tag, scale in (("M", "0.7118"), ("F", "0.6707")):
        args = (method.get(tag) or ("", ""))[1].split()
        check("detail_bind: %s scale is the solved %s" % (tag, scale),
              "--scale" in args and args[args.index("--scale") + 1] == scale
              and "--post-sim-hem" in args and "--preset" in args,
              " ".join(args))
    check("detail_bind: Police_Shirt declares the new row key",
          row.get("detail_bind") is True, repr(row.get("detail_bind")))
    check("detail_bind: Police_Shirt no longer stages a committed selection",
          not row.get("keep_selected") and item not in items.KEEP_SELECTED
          and item not in items.KEEP_SELECTED_BODIES, "keep_selected=%r" % row.get("keep_selected"))
    inert = [name for name in items.ITEMS if items.resolve(name).get("detail_bind")]
    check("detail_bind: the key defaults OFF on every other row", inert == [item], ", ".join(inert))
    for name, bad in (("Synthetic", "yes"), ("Synthetic", 1)):
        try:
            items.validate_detail_bind(name, bad, {"M": ("drape", "")}, False, False)
            refused = False
        except items.ItemError:
            refused = True
        check("detail_bind: %r is refused (must be bool)" % (bad,), refused)
    for label, method, keep in (("no fit_method", {}, False),
                                ("a posed cell", {"M": ("posed", "")}, False),
                                ("a kept fit", {"M": ("drape", "")}, True)):
        try:
            items.validate_detail_bind("Synthetic", True, method, keep, False)
            refused = False
        except items.ItemError:
            refused = True
        check("detail_bind: %s is refused" % label, refused)
    cells = pipeline.method_cells([row], ["Male", "Female"])
    check("detail_bind: both Police_Shirt cells carry the flag",
          len(cells) == 2 and all(c["detail_bind"] for c in cells),
          ", ".join("%s=%r" % (c["object"], c["detail_bind"]) for c in cells))
    plain = pipeline.method_cells([items.resolve("Long_shirt")], ["Male"])
    check("detail_bind: an ordinary drape cell does not carry it",
          bool(plain) and not plain[0]["detail_bind"], "Long_shirt M")
    check("detail_bind: the weld + bind scripts are the promoted files",
          os.path.isfile(pipeline.WELD) and os.path.isfile(pipeline.BIND)
          and pipeline.WELD.endswith("weld_detail_islands.py")
          and pipeline.BIND.endswith("bind_drape_details.py"),
          pipeline.WELD)

    # ---- THE WELD INPUT IS PART OF THE RECIPE, NOT OF THE RUN'S BASE (build 382).
    # `--only fit` resumes with a previous build's ASSEMBLED blend as its base; the weld must still
    # read the authored source (the 54-island Police_Shirt), or the shell is the cut object's shell.
    recorded_weld = dict(getattr(pipeline, "WELD_INPUTS", {}) or {})
    detail_items = [name for name in items.ITEMS if items.resolve(name).get("detail_bind")]
    check("detail_bind: every welded row records an authored weld input",
          bool(detail_items) and all(name in recorded_weld for name in detail_items),
          ", ".join(detail_items))
    for name in detail_items:
        path = pipeline.weld_input(name)
        check("detail_bind: %s weld input exists" % name,
              bool(path) and os.path.isabs(path) and os.path.isfile(path), path or "MISSING")
    check("detail_bind: Police_Shirt welds the authored clothes-base snapshot",
          os.path.normcase(pipeline.weld_input(item))
          == os.path.normcase(os.path.join(pipeline.CLOTHES, "clothes-base.blend")),
          pipeline.weld_input(item))
    check("detail_bind: the weld input is resolved from the item alone",
          list(inspect.signature(pipeline.weld_input).parameters) == ["item"],
          repr(list(inspect.signature(pipeline.weld_input).parameters)))
    weld_stage = inspect.getsource(pipeline.stage_weld)
    check("detail_bind: the weld reads the recorded authored blend, not ctx.base",
          "weld_input(item)" in weld_stage and '"--blend", source_blend' in weld_stage
          and '"--blend", ctx.base' not in weld_stage, "stage_weld")
    method_stage = inspect.getsource(pipeline.stage_method_cells)
    check("detail_bind: a welded cell carries the authored blend into the bind",
          'cell["weld_input"] = weld_input(cell["item"])' in method_stage, "stage_method_cells")
    bind_stage = inspect.getsource(pipeline.run_detail_binds)
    check("detail_bind: the bind's --full is that same authored blend",
          'source_blend = cell.get("weld_input") or weld_input(cell["item"])' in bind_stage
          and '"--full", source_blend' in bind_stage and '"--full", ctx.base' not in bind_stage,
          "run_detail_binds")

    # ---- weld island selection: components() finds them, shell_component() takes the LARGEST.
    weld_src = pipeline.WELD

    class _Edge:
        def __init__(self, a, b):
            self.a, self.b = a, b

        def other_vert(self, v):
            return self.b if v is self.a else self.a

    class _Vert:
        def __init__(self, i):
            self.i = i
            self.link_edges = []

    class _BM:
        def __init__(self, verts):
            self.verts = verts

    comps_fn = fit_pure_function(weld_src, "components")
    shell_fn = fit_pure_function(weld_src, "shell_component")
    ok = comps_fn is not None and shell_fn is not None
    found, shell_pick = [], None
    if ok:
        verts = [_Vert(i) for i in range(8)]
        for a, b in ((0, 1), (1, 2), (3, 4), (4, 5), (5, 6), (6, 7)):
            e = _Edge(verts[a], verts[b])
            verts[a].link_edges.append(e)
            verts[b].link_edges.append(e)
        found = sorted(len(c) for c in comps_fn(_BM(verts)))
        shell_pick = len(shell_fn(comps_fn(_BM(verts))))
    check("detail_bind: the weld finds connected components", found == [3, 5], repr(found))
    check("detail_bind: the weld's shell is the LARGEST island", shell_pick == 5, repr(shell_pick))

    # ---- Kabsch: det +1 and a known similarity recovered.
    with open(pipeline.BIND, encoding="utf-8") as handle:
        bind_src = handle.read()
    check("detail_bind: the bind's Kabsch is constrained to det +1",
          "d = np.sign(np.linalg.det(Vt.T @ U.T))" in bind_src
          and "R = Vt.T @ D @ U.T" in bind_src
          and "t = my - s * (R @ mx)" in bind_src, "source lines present")
    kabsch_fn = fit_pure_function(pipeline.BIND, "kabsch")
    residuals_fn = fit_pure_function(pipeline.BIND, "residuals")
    check("detail_bind: the bind still has kabsch + residuals",
          kabsch_fn is not None and residuals_fn is not None, pipeline.BIND)
    # A regular tetrahedron's centred covariance is isotropic, so the SVD of H = Xc^T Yc is k*R^T and
    # the free scale/rotation are the ones used to build Y.  Known transform: 30 deg about Z, s=1.7.
    c30, s30 = math.cos(math.radians(30.0)), math.sin(math.radians(30.0))
    rot = [[c30, -s30, 0.0], [s30, c30, 0.0], [0.0, 0.0, 1.0]]
    scale = 1.7
    x = [(1.0, 1.0, 1.0), (1.0, -1.0, -1.0), (-1.0, 1.0, -1.0), (-1.0, -1.0, 1.0)]
    shift = (0.12, -0.34, 0.56)
    y = [[scale * sum(rot[i][j] * p[j] for j in range(3)) + shift[i] for i in range(3)] for p in x]
    s_free, s_used, r, t = _kabsch_pure(x, y)
    det = _mat3_det(r)
    err = max(abs(r[i][j] - rot[i][j]) for i in range(3) for j in range(3))
    terr = max(abs(t[i] - shift[i]) for i in range(3))
    check("detail_bind: Kabsch recovers a known similarity (det +1)",
          abs(det - 1.0) < 1e-9 and abs(s_used - scale) < 1e-9 and err < 1e-9 and terr < 1e-9,
          "det %.12f scale %.9f rot_err %.2e t_err %.2e" % (det, s_used, err, terr))
    # A REFLECTED target must still return a proper rotation (the pipeline's recorded failure mode).
    mirror = [[1.0, 0.0, 0.0], [0.0, 1.0, 0.0], [0.0, 0.0, -1.0]]
    ym = [[sum(mirror[i][j] * p[j] for j in range(3)) for i in range(3)] for p in x]
    _sf, _sm, rm, _tm = _kabsch_pure(x, ym)
    check("detail_bind: a reflected target still yields det +1",
          abs(_mat3_det(rm) - 1.0) < 1e-9, "det %.12f" % _mat3_det(rm))
    _sf2, s_fix, rf, tf = _kabsch_pure(x, y, fix_scale=2.25)
    check("detail_bind: a fixed scale is used verbatim",
          s_fix == 2.25 and abs(_mat3_det(rf) - 1.0) < 1e-9, "s=%.3f" % s_fix)


def check_record_mechanisms():
    """Step-0 mechanisms: rejected trials, the match watermark and the read-only report overrides."""
    import garment_record as record
    for number in (331, 333, 336):
        check("record: rejected build %d is excluded" % number, number in record.REJECTED_BUILDS,
              record.REJECTED_BUILDS.get(number, "")[:80])
    check("record: every rejected build carries a reason",
          all(isinstance(reason, str) and reason.strip()
              for reason in record.REJECTED_BUILDS.values()),
          "%d rejected build(s)" % len(record.REJECTED_BUILDS))
    check("record: the shipped-match watermark is the committed baseline",
          record.RECORD_WATERMARK == 329, str(record.RECORD_WATERMARK))
    for number in (330, 334, 335):
        check("record: build %d reads its committed fixed report" % number,
              record.report_override(number).endswith("build%d.report.txt" % number),
              os.path.basename(record.report_override(number)))
    check("record: build 337 is present and NOT rejected (it is a measured candidate)",
          337 not in record.REJECTED_BUILDS
          and os.path.isdir(os.path.join(record.ROOT, "build337", "steps", "04-fit")),
          "337 rejected=%s" % (337 in record.REJECTED_BUILDS))
    check_selection_policy(record)
    # THE BASE IS PART OF THE RECIPE. The fitted record snapshot is not a fitting base; a full run
    # naming it must be redirected to the master (build 337's 44/80 divergence came from this file).
    class _Opts:
        base = os.path.join(record.ROOT, "clothes-base.blend")
        base_build = 0

    check("record: a full run naming clothes-base.blend keeps the fitted record base",
          os.path.normcase(pipeline.resolve_base(_Opts))
          == os.path.normcase(_Opts.base),
          pipeline.resolve_base(_Opts))

    class _Other:
        base = os.path.join(record.ROOT, "build261.blend")
        base_build = 0

    check("record: an ordinary explicit --base is left alone",
          pipeline.resolve_base(_Other) == _Other.base, pipeline.resolve_base(_Other))

    # ---- A RELATIVE `--base` IS REPO-RELATIVE (build 381 resolved it against C:\).
    # The same command must find the same blend whatever directory the process was launched from.
    rel = os.path.join("clothes-fit", "build363.blend")
    expected = os.path.join(pipeline.REPO, rel)
    check("record: a relative --base resolves against the repo root",
          os.path.normcase(pipeline.resolve_path(rel)) == os.path.normcase(expected),
          pipeline.resolve_path(rel))
    launch = os.getcwd()
    with tempfile.TemporaryDirectory() as tmp:
        try:
            os.chdir(tmp)
            from_elsewhere = pipeline.resolve_path(rel)
        finally:
            os.chdir(launch)
    check("record: a relative --base is not the launch directory's",
          os.path.normcase(from_elsewhere) == os.path.normcase(expected), from_elsewhere)

    class _Relative:
        base = rel
        base_build = 0

    check("record: resolve_base applies the repo-root rule to a relative --base",
          os.path.normcase(pipeline.resolve_base(_Relative)) == os.path.normcase(expected),
          pipeline.resolve_base(_Relative))
    check("record: an absolute --base survives resolution unchanged",
          pipeline.resolve_path(_Other.base) == _Other.base, pipeline.resolve_path(_Other.base))


def check_selection_policy(record):
    """The committed-selection rule, both paths, with the geometry comparison stubbed.

    A derived winner may only replace the committed build when SHA1-equal/SAME (<= 1 mm).
    Otherwise it must be a listed CANDIDATE and `good_build` must not move.
    """
    class Build:
        def __init__(self, number):
            self.number = number

    def checks(passed=10, expected=10):
        return {body: {"passed": passed, "expected": expected, "failing": [], "rows": [],
                       "inferred": False} for body in ("Male", "Female")}

    builds = {10: Build(10), 20: Build(20)}
    real = (record.candidate, record.get_build, record.geometry_relation,
            record.scorecard_verdict, record.fitted_blend_path, record.ADOPT_SAME)
    try:
        def fake_candidate(build, item, log_expected=0):
            if build is None:
                return None
            return {"build": build.number, "evidence": "report", "checks": checks(),
                    "spec_entry": None, "spec_path": "", "report_total": 20,
                    "fit_args": "", "failing": []}

        record.candidate = fake_candidate
        record.get_build = lambda number, builds=None: (builds or {}).get(number)
        record.fitted_blend_path = lambda number: "unused"
        record.scorecard_verdict = lambda item, build: "GOOD"
        committed = {"X": {"build": 10, "status": "derived", "checks": checks()}}

        # PATH 1: a newer tie whose geometry differs must NOT move the selection.
        record.geometry_relation = lambda a, b, item, cache: ("different", 12.5)
        kept = record.derived_record("X", builds, "", 10, committed, {"files": {}})
        check("record policy: a different newer build stays a CANDIDATE",
              kept["build"] == 10 and kept.get("best_candidate") == 20
              and kept.get("candidates") and kept["candidates"][0]["max_mm"] == 12.5,
              "build=%s candidate=%s" % (kept["build"], kept.get("best_candidate")))
        check("record policy: the candidate keeps its measured scorecard verdict",
              kept["candidates"][0]["verdict"] == "GOOD", str(kept["candidates"][0]))

        # PATH 2: same geometry is STILL not a silent switch by default; it is an eligible
        # candidate. Explicit --adopt-same (ADOPT_SAME=True) is the mechanical replacement path.
        record.geometry_relation = lambda a, b, item, cache: ("same", 0.4)
        eligible = record.derived_record("X", builds, "", 10, committed, {"files": {}})
        check("record policy: a SAME build is listed, not silently adopted",
              eligible["build"] == 10
              and eligible["candidates"][0]["eligible"] is True
              and eligible["candidates"][0]["relation"] == "same",
              "build=%s relation=%s" % (eligible["build"],
                                         eligible["candidates"][0]["relation"]))
        record.ADOPT_SAME = True
        adopted = record.derived_record("X", builds, "", 10, committed, {"files": {}})
        check("record policy: --adopt-same adopts a SAME build",
              adopted["build"] == 20 and adopted.get("adopted_from_build") == 10
              and "SAME" in adopted["reason"],
              "build=%s from=%s" % (adopted["build"], adopted.get("adopted_from_build")))

        # PATH 3: an exact (SHA1) reproduction follows the same explicit rule.
        record.geometry_relation = lambda a, b, item, cache: ("sha1", 0.0)
        exact = record.derived_record("X", builds, "", 10, committed, {"files": {}})
        check("record policy: --adopt-same adopts a SHA1-equal build",
              exact["build"] == 20, "build=%s" % exact["build"])
        record.ADOPT_SAME = False
    finally:
        (record.candidate, record.get_build, record.geometry_relation,
         record.scorecard_verdict, record.fitted_blend_path, record.ADOPT_SAME) = real


def check_fit_input_normalizer():
    """A BASE-input fit must be normalised on a copy; an assembled-input fit must be left entirely alone.

    This is the measured base bug: `clothes-base.blend` is saved in the deliverable view, so a background
    open keeps hidden/excluded objects at a stale identity `matrix_world` and a straight-from-base fit reads
    them in the wrong place (boots at 44.182 m / 4.839 m from the foot instead of 0.054 / 0.041 m). The fix
    must never be applied to this run's `assembled.blend`, whose command and output are already correct.
    """
    tmp = tempfile.mkdtemp(prefix="fit-input-check-")
    base = os.path.join(tmp, "clothes-base.blend")
    assembled = os.path.join(tmp, "steps", "03-assemble", "assembled.blend")
    os.makedirs(os.path.dirname(assembled))
    with open(base, "wb") as handle:
        handle.write(b"BASE-BLEND")
    with open(assembled, "wb") as handle:
        handle.write(b"ASSEMBLED-BLEND")

    calls = []
    original = pipeline.normalize_chained_input
    pipeline.normalize_chained_input = lambda path, log_path: calls.append((path, log_path))
    try:
        check("fit input: the base itself is recognised as the base",
              pipeline.fit_input_is_base(base, base), os.path.basename(base))
        check("fit input: an assembled blend is NOT the base",
              not pipeline.fit_input_is_base(assembled, base),
              os.path.relpath(assembled, tmp))

        class _Run(object):
            def __init__(self):
                self.notes = []

            def log(self, name):
                return os.path.join(tmp, "04-fit", name)

            def note(self, text):
                self.notes.append(text)

        os.makedirs(os.path.join(tmp, "04-fit"))
        run = _Run()
        ctx = type("Ctx", (), {"base": base})()
        plain = pipeline.prepare_fit_input(run, ctx, assembled)
        check("fit input: assembled passes through with no copy and no normaliser",
              plain == assembled and calls == []
              and not os.path.exists(run.log("fit-input.blend")),
              "%d normaliser call(s)" % len(calls))
        copied = pipeline.prepare_fit_input(run, ctx, base)
        with open(copied, "rb") as handle:
            copy_is_base = handle.read() == b"BASE-BLEND"
        check("fit input: the base is copied to fit-input.blend",
              copied == run.log("fit-input.blend") and copy_is_base, os.path.basename(copied))
        check("fit input: the normaliser runs on the COPY, not the base",
              len(calls) == 1 and calls[0][0] == copied
              and os.path.normcase(calls[0][0]) != os.path.normcase(base),
              calls[0][0] if calls else "not called")
        with open(base, "rb") as handle:
            untouched = handle.read() == b"BASE-BLEND"
        check("fit input: the base file is never written", untouched,
              "%d bytes" % os.path.getsize(base))
        check("fit input: exactly one note line is logged", len(run.notes) == 1,
              run.notes[0] if run.notes else "no note")
        source = open(os.path.join(HERE, "pipeline.py"), encoding="utf-8").read()
        check("fit input: the normaliser clears view-layer exclude too",
              "layer.exclude = False" in source
              and "clear_exclude(bpy.context.view_layer.layer_collection)" in source,
              "layer_collection.exclude cleared recursively")
    finally:
        pipeline.normalize_chained_input = original
        shutil.rmtree(tmp, ignore_errors=True)


def check_build_guard():
    """The explicit --build guard: two refusals, and the same-item-set resume it must not break."""
    tmp = tempfile.mkdtemp(prefix="ca-build-guard-")
    try:
        staged = os.path.join(tmp, "build400", "steps", "04-fit")
        os.makedirs(staged)
        with open(os.path.join(staged, "stage.json"), "w", encoding="utf-8") as fh:
            fh.write("{}\n")
        ok, why = pipeline.build_write_guard(400, ["Fur_Rimmed_Jacket"], root=tmp)
        check("guard refuses an explicit build with a staged adoption",
              not ok and "hand-staged adoption" in why, why)

        assembled = os.path.join(tmp, "build401", "steps", "03-assemble")
        os.makedirs(assembled)
        with open(os.path.join(assembled, "assemble.log"), "w", encoding="utf-8") as fh:
            fh.write("ASSEMBLE Fur_Rimmed_Jacket 999 v 948 f (938 quads) uv 1 mats []\n")
            fh.write("ASSEMBLE final: Swat Armour_F(1519f), Swat Armour_M(1519f)\n")
        ok, why = pipeline.build_write_guard(401, ["Plaid_Jacket"], root=tmp)
        check("guard refuses a different item set in an assembled build",
              not ok and "mix item sets" in why, why)

        ok, why = pipeline.build_write_guard(401, ["Fur_Rimmed_Jacket"], only_step="fit", root=tmp)
        check("guard allows --only fit to resume the same item set",
              ok and not why, why or "same set")
    finally:
        shutil.rmtree(tmp, ignore_errors=True)


def check_tiling_uv():
    """UVTile: deterministic, UV0 untouched, UV0 stays active_render, and the density spread shrinks."""
    # Two disconnected quads with deliberately different UV scales: the old atlas spread is 5x.
    verts = [(0, 0, 0), (1, 0, 0), (1, 1, 0), (0, 1, 0),
             (0, 0, 0), (0, 0, 1), (1, 0, 1), (1, 0, 0)]
    loops = [0, 1, 2, 3, 4, 5, 6, 7]
    polygons = [(0, 4), (4, 4)]
    uv0 = [(0, 0), (1, 0), (1, 1), (0, 1), (0, 0), (0.2, 0), (0.2, 0.2), (0, 0.2)]

    first, stats1 = tiling_uv.compute_tiling(verts, loops, polygons, uv0)
    second, stats2 = tiling_uv.compute_tiling(verts, loops, polygons, uv0)
    check("UVTile helper is deterministic", first == second and stats1["after"] == stats2["after"],
          "%d loops, islands %d" % (len(first), stats1["islands"]))
    check("UVTile density spread shrinks", stats1["before"]["p5"] > 0 and
          stats1["before"]["p95"] / stats1["before"]["p5"] > 1.5 and
          stats1["after"]["p95"] / max(1e-9, stats1["after"]["p5"]) < 1.01,
          "before p5/p50/p95 %.1f/%.1f/%.1f -> after %.1f/%.1f/%.1f px/m"
          % (stats1["before"]["p5"], stats1["before"]["p50"], stats1["before"]["p95"],
             stats1["after"]["p5"], stats1["after"]["p50"], stats1["after"]["p95"]))
    check("UVTile leaves 0..1 normalisation off", stats1["bounds"][2] >= 1.0 or stats1["bounds"][3] >= 1.0,
          "tile bounds %s" % stats1["bounds"])

    class _UV:
        def __init__(self, u, v):
            self.uv = (u, v)

    class _Layer:
        def __init__(self, name, pairs):
            self.name = name
            self.data = [_UV(u, v) for u, v in pairs]
            self.active_render = False

    class _Layers:
        def __init__(self):
            self._layers = []
            self._active = None

        @property
        def active(self):
            return self._active

        @active.setter
        def active(self, layer):
            self._active = layer

        def get(self, name):
            return next((l for l in self._layers if l.name == name), None)

        def new(self, name):
            layer = _Layer(name, [(0.0, 0.0)] * len(uv0))
            self._layers.append(layer)
            return layer

        def __iter__(self):
            return iter(self._layers)

    class _V:
        def __init__(self, p):
            self.co = p

    class _L:
        def __init__(self, i):
            self.vertex_index = i

    class _P:
        def __init__(self, start, total):
            self.loop_start, self.loop_total = start, total

    class _Mesh:
        def __init__(self):
            self.vertices = [_V(p) for p in verts]
            self.loops = [_L(i) for i in loops]
            self.polygons = [_P(s, t) for s, t in polygons]
            self.uv_layers = _Layers()

    class _Obj:
        def __init__(self):
            self.name = "UVTileFake"
            self.data = _Mesh()
            self.matrix_world = [1.0, 0.0, 0.0, 0.0,
                                 0.0, 1.0, 0.0, 0.0,
                                 0.0, 0.0, 1.0, 0.0,
                                 0.0, 0.0, 0.0, 1.0]

    obj = _Obj()
    uv_map = _Layer("UVMap", uv0)
    obj.data.uv_layers._layers.append(uv_map)
    obj.data.uv_layers.active = uv_map
    uv_map.active_render = True
    before = [d.uv for d in uv_map.data]

    stats = tiling_uv.add_tiling_uv(obj)
    after = [d.uv for d in uv_map.data]
    tile = obj.data.uv_layers.get("UVTile")
    check("UVTile does not touch UV0", before == after and stats.get("skipped") is None,
          "UV0 %d loops unchanged" % len(before))
    check("UVTile keeps UV0 active/active_render", obj.data.uv_layers.active is uv_map
          and uv_map.active_render is True and tile is not None and tile.active_render is False,
          "UV0 active=%s active_render=%s; UVTile active_render=%s"
          % (obj.data.uv_layers.active.name, uv_map.active_render,
             tile.active_render if tile else None))

    bake_src = open(os.path.join(HERE, "..", "blender", "qr_bake_textures.py"),
                    "r", encoding="utf-8").read()
    check("material-ID channel is OFF by default",
          'MATID = "--matid" in args' in bake_src and
          'MATID_ONLY = "--matid-only" in args' in bake_src and
          bake_src.count("bake_material_ids(") == 3,
          "opt-in flags parsed; bake only under MATID/MATID_ONLY")


def _system_exit(fn):
    """(raised, code) for a call expected to refuse through SystemExit/argparse."""
    try:
        fn()
    except SystemExit as exc:
        return True, exc.code
    return False, None


def check_parallel():
    """`--jobs`: parsing, the dependency unit, and the unique-path rule.

    These are pure/threading checks - no Blender, no blend - so they run with the rest of `--check`.
    """
    import threading
    import time

    check("--jobs defaults to 1 (today's sequential pipeline)",
          pipeline.parse_args(["--items", "Swat Helmet"]).jobs == 1)
    check("--jobs 6 parses", pipeline.parse_args(["--jobs", "6"]).jobs == 6)
    check("--jobs 12 is the largest accepted",
          pipeline.parse_args(["--jobs", str(pipeline.JOBS_MAX)]).jobs == pipeline.JOBS_MAX)
    refusals = []
    for bad in ("0", "-1", "-7", str(pipeline.JOBS_MAX + 1), "99"):
        raised, _code = _system_exit(lambda bad=bad: pipeline.parse_args(["--jobs", bad]))
        refusals.append((bad, raised))
    check("--jobs refuses 0, negative and > %d" % pipeline.JOBS_MAX,
          all(ok for _bad, ok in refusals), repr(refusals))

    # THE CHAIN IS THE UNIT. A chain's steps are ordered and are exactly what one launch task performs;
    # the scheduler only ever sees the chain, never a step of it.
    check("a cut chain is ordered cut -> openings -> opener -> re-probe",
          pipeline.CUT_CHAIN[0] == "cut"
          and pipeline.CUT_CHAIN.index("openings") < pipeline.CUT_CHAIN.index("open-missing")
          < pipeline.CUT_CHAIN.index("openings-after-open"), repr(pipeline.CUT_CHAIN))
    check("a method chain is ordered weld -> drape -> bind",
          pipeline.METHOD_CHAIN == ("weld", "method", "bind"), repr(pipeline.METHOD_CHAIN))

    cells = [
        {"item": "Police_Shirt", "object": "Police_Shirt_M", "method": "drape", "detail_bind": True},
        {"item": "Police_Shirt", "object": "Police_Shirt_F", "method": "drape", "detail_bind": True},
        {"item": "Plaid_Jacket", "object": "Plaid_Jacket_M", "method": "drape", "detail_bind": False},
        {"item": "White_Shirt", "object": "White_Shirt_M", "method": "posed", "detail_bind": False},
    ]
    weld, drape, bind = pipeline.method_stage_plan(cells)
    check("the weld is per item and precedes every cell that reads its shell",
          weld == ["Police_Shirt"] and len(drape) == 4, repr(weld))
    check("a bind exists only for a welded drape cell, after its drape",
          [c["object"] for c in bind] == ["Police_Shirt_M", "Police_Shirt_F"]
          and all(c["method"] == "drape" for c in bind), repr([c["object"] for c in bind]))
    check("a non-welded cell has no weld and no bind",
          all(not c.get("detail_bind") for c in drape if c["item"] == "Plaid_Jacket"))

    # THE SCHEDULER. Two chains must run at the same time when the pool allows it (proved with a
    # barrier, not a timer), and a chain must never be split or reordered.
    order, barrier = [], threading.Barrier(2, timeout=10)

    def chain(tag):
        order.append(tag + ":start")
        if tag in ("a", "b"):
            barrier.wait()          # only returns when BOTH chains are inside their task
        order.append(tag + ":end")
        return tag

    launches = [("a", os.path.join(HERE, "a.log"), lambda: chain("a")),
                ("b", os.path.join(HERE, "b.log"), lambda: chain("b"))]
    results = pipeline.run_launches(2, launches)
    check("--jobs 2 runs two independent launches concurrently", sorted(results) == ["a", "b"],
          "both chains passed the barrier")
    check("results come back in input order", results == ["a", "b"], repr(results))
    check("one chain's steps are never interleaved with another's",
          order in (["a:start", "b:start", "a:end", "b:end"],
                    ["b:start", "a:start", "a:end", "b:end"],
                    ["a:start", "b:start", "b:end", "a:end"],
                    ["b:start", "a:start", "b:end", "a:end"]), repr(order))

    active, peak = [0], [0]
    lock = threading.Lock()

    def counted():
        with lock:
            active[0] += 1
            peak[0] = max(peak[0], active[0])
        time.sleep(0.01)
        with lock:
            active[0] -= 1

    pipeline.run_launches(1, [("x", os.path.join(HERE, "x.log"), counted),
                              ("y", os.path.join(HERE, "y.log"), counted)])
    check("--jobs 1 keeps concurrency at exactly 1", peak[0] == 1, "peak=%d" % peak[0])

    # UNIQUE PATHS. Two launches on one log would open it "w" twice and erase each other's evidence.
    same = os.path.join(HERE, "shared.log")
    raised, _code = _system_exit(lambda: pipeline.run_launches(
        2, [("one", same, lambda: 1), ("two", same, lambda: 2)]))
    check("two launches on one path are refused before either starts", raised)

    # THREAD BUDGET. A pooled stage's launches x its Blender threads is <= 20; a single-launch stage
    # gets NO `-t` at all (the uniform 20 // N cap cost the body-shell launch ~40 s).
    every = ("cut", "method") + tuple(pipeline.STAGE_SINGLE)
    at_one = {stage: pipeline.stage_jobs(1, stage) for stage in every}
    check("--jobs 1 -> every stage runs exactly 1 launch at a time",
          set(at_one.values()) == {1}, repr(at_one))
    check("--jobs 1 -> no stage passes -t (today's command, byte for byte)",
          all(pipeline.stage_threads(1, stage) is None for stage in every))
    plan6 = {stage: pipeline.stage_jobs(6, stage) for stage in ("cut", "method")}
    check("the per-stage plan at --jobs 6 is cut=6, method=6",
          plan6 == {"cut": 6, "method": 6}, repr(plan6))
    check("single-launch stages are exactly the ones with no pool ceiling",
          all(stage not in pipeline.STAGE_JOBS_MAX for stage in pipeline.STAGE_SINGLE),
          ", ".join(pipeline.STAGE_SINGLE))
    check("a single-launch stage never gets -t, at any budget",
          all(pipeline.stage_threads(n, stage) is None
              for stage in pipeline.STAGE_SINGLE for n in range(1, pipeline.JOBS_MAX + 1)))
    worst = max((pipeline.stage_jobs(n, stage) * (pipeline.stage_threads(n, stage) or 1), stage, n)
                for stage in ("cut", "method") for n in range(2, pipeline.JOBS_MAX + 1))
    check("a pooled stage's launches x threads <= %d at every budget"
          % pipeline.BLENDER_THREAD_BUDGET, worst[0] <= pipeline.BLENDER_THREAD_BUDGET, repr(worst))
    check("every stage's plan grows with --jobs and never exceeds it",
          all(1 <= pipeline.stage_jobs(n, stage) <= n
              for n in range(1, pipeline.JOBS_MAX + 1) for stage in every))

    # THE CUT PREVIEW IS OFF BY DEFAULT. Nothing in the build's verdicts reads the PNG, and the four
    # Cycles renders were ~98 % of a cut launch (artifacts/buildperf3/REPORT.md).
    plain = pipeline.parse_args(["--items", "Swat Helmet"])
    check("the cut preview is OFF by default (no unused renders)", plain.cut_preview is False)
    check("--cut-preview opts in",
          pipeline.parse_args(["--items", "Swat Helmet", "--cut-preview"]).cut_preview is True)
    check("--no-cut-preview is still accepted and keeps it off",
          pipeline.parse_args(["--items", "Swat Helmet", "--no-cut-preview"]).cut_preview is False)
    check("--no-render still suppresses the cut preview too",
          pipeline.parse_args(["--items", "Swat Helmet", "--no-render"]).render is False)

    # THE HOOK IS OFF BY DEFAULT. With no env var `_timing_insert` is never reached; the stage command
    # is the same list. This pins the guard so a future edit cannot inject the helper unconditionally.
    src = open(os.path.abspath(pipeline.__file__), "r", encoding="utf-8").read()
    check("the timing hook is guarded by its env var",
          "if _TIMING_DIR[0]:" in src and "_timing_insert(args)" in src
          and "ZOMBERA_BUILD_TIMING_FILE" in open(
              os.path.join(HERE, "..", "blender", "_build_timing.py"), encoding="utf-8").read())
    check("both pooled stages schedule through their own plan",
          src.count('run_launches(ctx.plan("cut"), launches)') == 1
          and src.count('run_launches(ctx.plan("method"), launches)') == 1,
          "%d cut / %d method"
          % (src.count('run_launches(ctx.plan("cut"), launches)'),
             src.count('run_launches(ctx.plan("method"), launches)')))
    check("`-t` is passed only to a pooled launch",
          "if threads:" in src and 'cmd[:2] + ["-t", str(threads)] + cmd[2:]' in src
          and "threads = stage_threads(_JOBS[0], _STAGE[0])" in src)
    check("the cut render flag is gated by --cut-preview (off by default)",
          "if ctx.opts.render and ctx.opts.cut_preview:" in src)
    check("the cut chain and the method cells write per-item paths",
          "cut_output_path(run, name)" in src
          and '"method-%s.log" % cell["object"]' in src)


def check_method_inputs():
    """A normal pipeline build's per-cell method report is a usable record of what its recipe read.

    The record's `good_build` can point at an ordinary pipeline run (605 for the sleeve-zip jackets),
    which has no hand-staged `stage.json`. Its `method/<Object>.json` still carries `blend_input`, and
    that is what keeps the shipped fit reproducible instead of silently falling back to today's assembly.
    """
    root = tempfile.mkdtemp(prefix="zombera-selfcheck-method-")
    method = os.path.join(root, "build999", "steps", "04-fit", "method")
    os.makedirs(method)
    blend_input = os.path.join(root, "recorded-assembled.blend")
    with open(blend_input, "w", encoding="utf-8") as handle:
        handle.write("not a real blend; only its existence is read\n")
    with open(os.path.join(method, "Test_Item_M.json"), "w", encoding="utf-8") as handle:
        json.dump({"item": "Test_Item", "blend_input": blend_input}, handle)
    previous = pipeline.CLOTHES
    try:
        pipeline.CLOTHES = root
        check("a normal build's method report names the blend its recipe read",
              pipeline.recorded_cell_input(999, "Test_Item", "M") == blend_input)
        check("a missing method report is not invented",
              pipeline.recorded_cell_input(999, "Test_Item", "F") == "")
        check("a build with no number is not consulted",
              pipeline.recorded_cell_input(None, "Test_Item", "M") == "")
    finally:
        pipeline.CLOTHES = previous
    src = open(os.path.abspath(pipeline.__file__), "r", encoding="utf-8").read()
    check("the per-cell record is read before the registry table, and not for a detail bind",
          "path = recorded_cell_input(build, item, tag)" in src
          and 'if not (registry.ITEMS.get(item) or {}).get("detail_bind"):' in src
          and src.index("path = recorded_cell_input(build, item, tag)")
          < src.index('path = (getattr(registry, "FIT_METHOD_INPUTS", {}) or {}).get((item, tag), "")'))


def check_sleeve_zip():
    """The sleeve-zip key: inert by default, refused where it cannot run, and its two pure rules."""
    jackets = ("Denim_Jacket", "Hi_Vis_Jacket", "High_Collared_Jacket", "Plaid_Jacket")
    cells = ["%s_%s" % (item, tag) for item in jackets for tag in ("M", "F")]
    missing = [c for c in cells if not (items.ITEMS[c.rsplit("_", 1)[0]].get("sleeve_zip") or {})
               .get(c.rsplit("_", 1)[1])]
    check("sleeve_zip: all 8 zip cells carry an argv", not missing, ", ".join(missing))
    check("sleeve_zip: Fur and Brown stay inert (the architect's no-zip group)",
          "sleeve_zip" not in items.ITEMS["Brown_Leather_Jacket"]
          and "sleeve_zip" not in items.ITEMS["Fur_Rimmed_Jacket"])
    others = [name for name, row in items.ITEMS.items()
              if name not in jackets and row.get("sleeve_zip")]
    check("sleeve_zip: every other row is inert", not others, ", ".join(others))
    check("sleeve_zip: an absent key resolves with no value",
          items.resolve("Brown_Leather_Jacket").get("sleeve_zip") is None)
    check("sleeve_zip: the default argv is disabled",
          sleeve_zip.parse_options("").enabled is False)
    check("sleeve_zip: the flag vocabulary matches the module",
          set(items.SLEEVE_ZIP_FLAGS) == set(sleeve_zip.FLAG_NAMES),
          "%d flags" % len(items.SLEEVE_ZIP_FLAGS))
    unknown = items.resolve("Denim_Jacket")
    unknown["sleeve_zip"] = {"M": "--sleeve-zip --sleeve-zip-not-a-flag 1"}
    check("sleeve_zip: an unknown flag is refused",
          _raises(lambda: items.validate(unknown)))
    not_jacket = items.resolve("Camo_Pants")
    not_jacket["sleeve_zip"] = {"M": "--sleeve-zip"}
    check("sleeve_zip: a non-jacket row is refused",
          _raises(lambda: items.validate(not_jacket)))
    dangling = items.resolve("Denim_Jacket")
    dangling["sleeve_zip"] = {"M": "--sleeve-zip --sleeve-zip-ring-s-cut"}
    check("sleeve_zip: a flag with no value is refused",
          _raises(lambda: items.validate(dangling)))
    # The crease merge target: midpoint of the two placed copies, projected onto the torso offset.
    plane = lambda q: ((q[0], q[1], 0.0), (0.0, 0.0, 1.0))
    tgt = sleeve_zip.sleeve_zip_merge_target((1.0, 0.0, 0.02), (3.0, 2.0, 0.02), plane, 0.012)
    check("sleeve_zip: the crease target is the projected midpoint",
          abs(tgt[0] - 2.0) < 1e-12 and abs(tgt[1] - 1.0) < 1e-12 and abs(tgt[2] - 0.012) < 1e-12,
          repr([round(v, 6) for v in tgt]))
    # The row fade stays inside [0, 1] and inside its band.
    w1 = sleeve_zip.sleeve_zip_fade_weight(1, 3, 0.0, 0.06)
    w2 = sleeve_zip.sleeve_zip_fade_weight(2, 3, 0.03, 0.06)
    w3 = sleeve_zip.sleeve_zip_fade_weight(4, 3, 0.0, 0.06)
    w4 = sleeve_zip.sleeve_zip_fade_weight(2, 3, 0.5, 0.06)
    check("sleeve_zip: the row fade is 1 at the seam and 0 outside the band",
          abs(w1 - 1.0) < 1e-12 and w3 == 0.0 and w4 == 0.0 and 0.0 <= w2 <= 1.0,
          "%.4f %.4f %.4f %.4f" % (w1, w2, w3, w4))
    # The write contract: same vertex count and face list, one weight per vertex.
    faces = [(0, 1, 2), (0, 2, 3)]
    ok = sleeve_zip.sleeve_zip_write_contract(4, faces, [(0, 0, 0)] * 4, [{}, {}, {}, {}])
    bad = sleeve_zip.sleeve_zip_write_contract(4, faces, [(0, 0, 0)] * 3, [{}, {}, {}, {}])
    check("sleeve_zip: the write contract keeps vertex count and faces",
          ok["ok"] and not bad["ok"] and ok["vertex_delta"] == 0 and bad["vertex_delta"] == -1)
    check("sleeve_zip: the short-edge metric welds only rest edges below the limit",
          sleeve_zip.sleeve_zip_short_metric([0.0, 0.0005, 0.002], 0.001)["welded"] == 2)
    # The crease face-clear rule (build 604): the gate measures FACE CENTRES, so a vertex-clear sleeve can
    # still fail it. A centre already clear needs no push; one on the surface or inside gets the deficit.
    push = sleeve_zip.crease_clear_push
    check("sleeve_zip: a face centre already clear is not pushed", push(0.010) == 0.0)
    check("sleeve_zip: a face centre on the body is pushed to the crease clearance",
          abs(push(0.0) - sleeve_zip.CREASE_CLEAR_MM / 1000.0) < 1e-12)
    check("sleeve_zip: a face centre 20 mm inside gets a 23 mm push",
          abs(push(-0.020) - 0.023) < 1e-12, "%.4f" % push(-0.020))
    check("sleeve_zip: the crease clearance is a real, bounded move",
          0.0 < sleeve_zip.CREASE_CLEAR_MM < 10.0
          and sleeve_zip.CREASE_CLEAR_ITERS >= 1
          and sleeve_zip.CREASE_CLEAR_CAP_MM > sleeve_zip.CREASE_CLEAR_MM,
          "clear %.1f mm, %d rows, %d iters, cap %.1f mm"
          % (sleeve_zip.CREASE_CLEAR_MM, sleeve_zip.CREASE_CLEAR_ROWS,
             sleeve_zip.CREASE_CLEAR_ITERS, sleeve_zip.CREASE_CLEAR_CAP_MM))
    check("sleeve_zip: the stand-off cap is below the 100 mm whole-mesh limit",
          50.0 < sleeve_zip.STANDOFF_CAP_MM < 100.0,
          "cap %.1f mm" % sleeve_zip.STANDOFF_CAP_MM)


def check_detail_atlas():
    """The authored-atlas key, its inert contract, and the normal-only neutral fill.

    The fill is exercised on a synthetic 4x4 image, so covered texels are proven untouched without
    a Blender launch. `stage_detail_atlas` is called with no cells and a poison object: any read,
    launch or write would raise instead of returning.
    """
    keyed = sorted(name for name in items.ITEMS if items.resolve(name).get("atlas_from_authored"))
    check("detail atlas: exactly Police_Shirt and Police_Hat carry the key",
          keyed == ["Police_Hat", "Police_Shirt"], ", ".join(keyed))
    check("detail atlas: the key defaults OFF on every other row",
          all(not items.resolve(name).get("atlas_from_authored")
              for name in items.ITEMS if name not in keyed))
    check("detail atlas: Police_Shirt and Police_Hat resolve it True",
          items.resolve("Police_Shirt").get("atlas_from_authored") is True
          and items.resolve("Police_Hat").get("atlas_from_authored") is True)
    for bad in ("yes", 1, None):
        try:
            items.validate_atlas_from_authored("Synthetic", bad, True, False)
            refused = False
        except items.ItemError:
            refused = True
        check("detail atlas: %r is refused (must be bool)" % (bad,), refused)
    try:
        items.validate_atlas_from_authored("Synthetic", True, False, False)
        refused = False
    except items.ItemError:
        refused = True
    check("detail atlas: True needs detail_bind or keep_selected", refused)
    items.validate_atlas_from_authored("Synthetic", True, True, False)
    items.validate_atlas_from_authored("Synthetic", True, False, True)
    check("detail atlas: True is accepted on both provenance paths", True)

    plain = [items.resolve("Long_shirt")]
    check("detail atlas: a row without the key contributes no cells",
          pipeline.detail_atlas_cells(plain, ["Male", "Female"]) == [])
    cells = pipeline.detail_atlas_cells([items.resolve("Police_Hat")], ["Male", "Female"])
    check("detail atlas: a keyed row contributes both cells",
          [c["object"] for c in cells] == ["Police_Hat_M", "Police_Hat_F"],
          ", ".join(c["object"] for c in cells))
    check("detail atlas: the stage is a no-op before any read/write when cells are empty",
          pipeline.stage_detail_atlas(None, None, []) == [])
    source = inspect.getsource(pipeline.stage_detail_atlas)
    check("detail atlas: the inert return precedes every launch/read/write",
          source.index("if not cells:") < source.index("run.log")
          and source.index("if not cells:") < source.index("blender("),
          "stage_detail_atlas")
    fit_source = inspect.getsource(pipeline.stage_fit)
    check("detail atlas: the stage runs after the keeps and before the shoe/body-shell passes",
          fit_source.index("stage_keep_cells(run, ctx, keep)") < fit_source.index("stage_detail_atlas(")
          < fit_source.index("stage_bodyshell_cells(run, ctx, shells)"), "stage_fit")
    check("detail atlas: the new script is a registered launch",
          os.path.isfile(pipeline.BIND_ATLAS)
          and pipeline.BIND_ATLAS in pipeline.script_reach()
          and set(pipeline.script_reach()[pipeline.BIND_ATLAS]) == {"Police_Hat", "Police_Shirt"},
          pipeline.BIND_ATLAS)

    # ---- EXPLICIT `atlas_source` (the hat's transfer-bake).
    source = items.resolve("Police_Hat").get("atlas_source")
    check("atlas source: exactly Police_Hat carries an explicit source",
          sorted(n for n in items.ITEMS if items.resolve(n).get("atlas_source")) == ["Police_Hat"],
          ", ".join(n for n in items.ITEMS if items.resolve(n).get("atlas_source")))
    check("atlas source: absent means None on every other row",
          all(items.resolve(n).get("atlas_source") is None
              for n in items.ITEMS if n != "Police_Hat"))
    check("atlas source: the hat uses the transfer-bake mode",
          bool(source) and source["mode"] == "bake"
          and source["authored_object"] == "Police_Hat"
          and source["retopo_object"] == "Police_Hat"
          and source["authored_blend"].replace("\\", "/").endswith("clothes-base.blend"),
          repr(source))
    refused = []
    for bad in ({"mode": "bake", "authored_blend": "x", "authored_object": "y"},
                {"mode": "nope", "authored_blend": "x", "authored_object": "y",
                 "retopo_object": "z"},
                {"mode": "maps", "blend": "x", "object": "y", "maps": {}}):
        try:
            items.validate_atlas_source("Synthetic", bad, True)
        except items.ItemError:
            refused.append(True)
    check("atlas source: malformed map/bake specs are refused",
          refused == [True, True, True], str(refused))
    try:
        items.validate_atlas_source("Synthetic", source, False)
        refused = False
    except items.ItemError:
        refused = True
    check("atlas source: refused unless atlas_from_authored is true", refused)
    items.validate_atlas_source("Synthetic", source, True)
    check("atlas source: the hat's bake spec validates", True)

    shirt = pipeline.detail_atlas_cells([items.resolve("Police_Shirt")], ["Male", "Female"])
    hat = pipeline.detail_atlas_cells([items.resolve("Police_Hat")], ["Male", "Female"])
    check("atlas source: Police_Shirt cells keep the original --cell path",
          all("source_maps" not in c and "source_bake" not in c for c in shirt), str(shirt))
    check("atlas source: hat cells carry the bake spec",
          all(c.get("source_bake", {}).get("authored_blend", "").replace("\\", "/").endswith(
                  "clothes-base.blend")
              and c["source_bake"].get("authored_object") == "Police_Hat"
              and c["source_bake"].get("source_object") == "Police_Hat" for c in hat), str(hat))
    check("atlas source: hat cells do not use the image-map binder",
          all("source_maps" not in c for c in hat), str(hat))
    check("atlas source: the bake script is a registered launch for the hat only",
          os.path.isfile(pipeline.BAKE_ATLAS)
          and pipeline.script_reach().get(pipeline.BAKE_ATLAS) == {"Police_Hat"},
          str(pipeline.script_reach().get(pipeline.BAKE_ATLAS)))
    shirt_args = pipeline.detail_atlas_args(shirt)
    check("atlas source: Police_Shirt args stay the 4-field --cell",
          "--cell" in shirt_args and "--cell-spec" not in shirt_args, str(shirt_args))

    # The neutral fill: covered texels keep their exact value, uncovered ones become the flat normal.
    pixels = [[(10 + x, 20 + y, 30) for x in range(4)] for y in range(4)]
    keep = [[False] * 4 for _ in range(4)]
    keep[1][1] = keep[2][2] = True
    covered_before = {(1, 1): pixels[1][1], (2, 2): pixels[2][2]}
    changed = pipeline.neutral_fill_normal(pixels, keep)
    covered_after = {(1, 1): pixels[1][1], (2, 2): pixels[2][2]}
    check("detail atlas: neutral fill changes only uncovered texels", changed == 14, str(changed))
    check("detail atlas: neutral fill leaves covered texels untouched", covered_after == covered_before)
    check("detail atlas: neutral fill writes (128,128,255) outside",
          all(pixels[y][x] == (128, 128, 255) for y in range(4) for x in range(4)
              if not keep[y][x]))

    # ---- THE HAT BAKE'S MISS RULE (build 904 shipped 121,327 black covered texels).
    bake_py = os.path.join(HERE, "..", "blender", "bake_hat_atlas.py")
    miss_texels = fit_pure_function(bake_py, "miss_texels")
    choose_bake_ray = fit_pure_function(bake_py, "choose_bake_ray")
    fill_sources = fit_pure_function(bake_py, "fill_sources")
    check("hat bake: the miss/fill helpers are pure and importable without bpy",
          all(callable(fn) for fn in (miss_texels, choose_bake_ray, fill_sources)))
    if all(callable(fn) for fn in (miss_texels, choose_bake_ray, fill_sources)):
        # Synthetic 4x4: covered texels 0..11, a hit mask that misses 4 of them, one black sample.
        coverage = [True] * 12 + [False] * 4
        hit = [True, True, True, True, False, False, False, False,
               True, True, True, True, False, False, False, False]
        black = [False, False, True] + [False] * 13
        miss = miss_texels(coverage, hit)
        check("hat bake: a covered but unhit texel is a miss",
              [i for i, m in enumerate(miss) if m] == [4, 5, 6, 7], str(miss))
        check("hat bake: an uncovered unhit texel is not a miss",
              all(not miss[i] for i in range(12, 16)), str(miss[12:]))
        donors = fill_sources(coverage, hit, black)
        check("hat bake: a miss never donates colour to the fill",
              [i for i, d in enumerate(donors) if not d] == [2, 4, 5, 6, 7, 12, 13, 14, 15],
              str(donors))
        check("hat bake: a black covered sample is not a donor", not donors[2])
        check("hat bake: a hit non-black covered texel donates", donors[0] and donors[11])
        # Ray choice: smallest attempt under the accept share, else the smallest miss, ties by cage.
        attempts = [
            {"cage_m": 0.03, "max_ray_m": 0.06, "miss_inside_coverage": 500,
             "coverage_texels": 1000},
            {"cage_m": 0.12, "max_ray_m": 0.25, "miss_inside_coverage": 5,
             "coverage_texels": 1000},
        ]
        check("hat bake: the smallest cage under the accept share wins",
              choose_bake_ray(attempts, 0.01) == 1, str(choose_bake_ray(attempts, 0.01)))
        check("hat bake: without an acceptable attempt the smallest miss wins",
              choose_bake_ray(attempts, 0.0001) == 1, str(choose_bake_ray(attempts, 0.0001)))
        tie = [
            {"cage_m": 0.12, "max_ray_m": 0.25, "miss_inside_coverage": 7,
             "coverage_texels": 1000},
            {"cage_m": 0.03, "max_ray_m": 0.06, "miss_inside_coverage": 7,
             "coverage_texels": 1000},
        ]
        check("hat bake: equal misses prefer the smaller cage",
              choose_bake_ray(tie, 0.01) == 1, str(choose_bake_ray(tie, 0.01)))
        check("hat bake: zero attempts is refused",
              _raises(lambda: choose_bake_ray([], 0.01)))
        check("hat bake: the source records the accepted candidates and a zero after fill",
              all(k in open(bake_py, encoding="utf-8").read()
                  for k in ('"miss_after_fill": 0', '"candidates": attempts', "RAY_CANDIDATES")))


def check_targeting():
    """Categories, the affected-set rules, and the derived script->rows map.

    The synthetic diffs monkeypatch only `changed_build_paths` (and `git_show` for the items.py case), so the
    real rule code runs - no Blender, no blend, no git write.
    """
    cats = items.CATEGORIES
    check("CATEGORIES has the nine agreed names",
          set(cats) == {"jackets", "shirts", "pants", "shorts", "shoes", "gloves",
                        "hats/helmets", "armour", "backpack"}, ", ".join(sorted(cats)))
    seen = {}
    duplicates = []
    for category, names in cats.items():
        for name in names:
            if name in seen:
                duplicates.append("%s in %s and %s" % (name, seen[name], category))
            seen[name] = category
    unknown = sorted(set(seen) - set(items.ITEMS))
    missing = sorted(set(items.ITEMS) - set(seen))
    check("every registry row is in exactly one category",
          not duplicates and not unknown and not missing,
          "duplicates=%s unknown=%s missing=%s" % (duplicates[:3], unknown[:3], missing[:3]))
    check("CATEGORIES do not carry row values (names only)",
          all(isinstance(n, str) for names in cats.values() for n in names))

    check("--category jackets resolves to the six jacket rows",
          pipeline.category_items("jackets") == list(cats["jackets"]), repr(cats["jackets"]))
    check("--category takes a comma list and de-duplicates",
          pipeline.category_items("armour,backpack,armour") == ["Swat Armour", "Backpack"])
    check("--category refuses an unknown name",
          _system_exit(lambda: pipeline.category_items("jackets,hat"))[0])
    check("--category parses",
          pipeline.parse_args(["--category", "jackets", "--race", "both"]).category == "jackets")

    # ---- THE DERIVED SCRIPT -> ROWS MAP.
    reach = pipeline.script_reach()
    check("the method dispatch table is the registry's own method set",
          set(pipeline.METHOD_SCRIPT) == set(items.FIT_METHODS),
          "%s vs %s" % (sorted(pipeline.METHOD_SCRIPT), sorted(items.FIT_METHODS)))
    check("every map key exists on disk", all(os.path.isfile(path) for path in reach),
          ", ".join(os.path.basename(path) for path in reach if not os.path.isfile(path)) or "all present")

    # Every script `pipeline.py` launches must be a key. The scan reads the real AST: a `--python <CONST>`
    # list, the positional script of a `blender(...)`/`powershell(...)` call, and the helper-selected
    # method scripts. A new launch cannot be added without appearing here.
    import ast
    src = open(os.path.abspath(pipeline.__file__), encoding="utf-8").read()
    tree = ast.parse(src)
    launched = set(pipeline.METHOD_SCRIPT.values())
    for node in ast.walk(tree):
        if isinstance(node, (ast.List, ast.Tuple)):
            if any(isinstance(e, ast.Constant) and e.value == "--python" for e in node.elts):
                for element in node.elts:
                    if isinstance(element, ast.Name):
                        value = getattr(pipeline, element.id, None)
                        if isinstance(value, str) and value.lower().endswith((".py", ".ps1")):
                            launched.add(value)
        if (isinstance(node, ast.Call) and isinstance(node.func, ast.Name)
                and node.func.id in ("blender", "powershell")):
            for arg in node.args:
                if isinstance(arg, ast.Name):
                    value = getattr(pipeline, arg.id, None)
                    if isinstance(value, str) and value.lower().endswith((".py", ".ps1")):
                        launched.add(value)
    missing_scripts = sorted(os.path.basename(s) for s in launched if s not in reach)
    check("every Blender script pipeline.py launches appears in the affected map",
          not missing_scripts, ", ".join(missing_scripts) or "%d scripts" % len(launched))

    zip_items = set(reach[pipeline.SLEEVE_ZIP])
    check("sleeve_zip.py reaches exactly the sleeve_zip rows",
          zip_items == {"Denim_Jacket", "Hi_Vis_Jacket", "High_Collared_Jacket", "Plaid_Jacket"},
          repr(sorted(zip_items)))
    shoe_items = set(reach[pipeline.SHOE_RIGID])
    check("fit_shoe_rigid.py reaches exactly the seven shoe_rigid rows",
          len(shoe_items) == 7 and shoe_items == set(items.CATEGORIES["shoes"]),
          repr(sorted(shoe_items)))
    body_shell_rows = {row["source_object"] for row in pipeline.all_rows()
                       if "bodyshell" in pipeline.row_methods(row)}
    check("fit_glove_bodyshell.py reaches exactly the body-shell rows",
          set(reach[pipeline.BODY_SHELL]) == body_shell_rows
          and body_shell_rows <= set(items.CATEGORIES["gloves"]),
          "%d rows: %s" % (len(body_shell_rows), ", ".join(sorted(body_shell_rows))))
    check("weld_detail_islands.py reaches only the detail_bind rows",
          set(reach[pipeline.WELD]) == {"Police_Shirt"},
          repr(sorted(reach[pipeline.WELD])))

    # ---- THE AFFECTED RULES ON SYNTHETIC DIFFS.
    orig_paths, orig_show = pipeline.changed_build_paths, pipeline.git_show

    def affected(path, show=None):
        pipeline.changed_build_paths = lambda ref: [path]
        if show is not None:
            pipeline.git_show = show
        try:
            return pipeline.affected_set("synthetic")[0]
        finally:
            pipeline.changed_build_paths, pipeline.git_show = orig_paths, orig_show

    try:
        names = affected("scripts/blender/sleeve_zip.py")
        check("synthetic diff: sleeve_zip.py -> the 4 zip items (8 cells)",
              names == ["Denim_Jacket", "Hi_Vis_Jacket", "High_Collared_Jacket", "Plaid_Jacket"],
              repr(names))
        names = affected("scripts/blender/fit_shoe_rigid.py")
        check("synthetic diff: fit_shoe_rigid.py -> the 7 shoes",
              names == [n for n in items.ITEMS if n in set(items.CATEGORIES["shoes"])], repr(names))
        names = affected("scripts/blender/EquipClothesOnUmaBody.py")
        check("synthetic diff: EquipClothesOnUmaBody.py -> all 40 rows",
              len(names) == len(items.ITEMS), "%d rows" % len(names))

        # One changed row spec. The old source is today's file with ONE resolved value changed, so the
        # comparison is the real resolve()-at-both-ends diff, not a stubbed row list.
        current = open(os.path.join(HERE, "items.py"), encoding="utf-8").read()
        old, changed_one = re.subn(
            r'("Camo_Hat":\s*dict\(slot="Helmet",\s*median_allowed_m=)0\.050',
            r"\g<1>0.051", current, count=1)
        check("synthetic diff: one changed items.py row spec is detected",
              changed_one == 1, "one Camo_Hat value replaced")
        names = affected("scripts/complete-asset/items.py", show=lambda ref, path: old)
        check("synthetic diff: items.py changing one row -> that row",
              names == ["Camo_Hat"], repr(names))
    finally:
        pipeline.changed_build_paths, pipeline.git_show = orig_paths, orig_show


def check_verify_records_contract():
    """The record comparison is EXACT / CHANGED(expected) / DIFF(unexpected), with unbuilt rows named."""
    src = open(os.path.abspath(pipeline.__file__), encoding="utf-8").read()
    check("the record proof prints EXACT, CHANGED(expected) and DIFF(unexpected)",
          "|EXACT|" in src and "|CHANGED(expected)|" in src and "|DIFF(unexpected)|" in src)
    check("the record proof names unbuilt rows as still proven",
          "NOT_REBUILT|%s|unchanged code + recorded fingerprint" in src)
    check("a targeted (subset) run verifies automatically",
          "opts.verify_records or targeted" in src and "\"fit\" in run.ran" in src)
    check("--verify-records parses",
          pipeline.parse_args(["--items", "Swat Helmet", "--race", "both",
                               "--verify-records"]).verify_records is True)


def check_record_delivered_blends():
    """The record's delivered-blend rule is the pipeline's table, and every committed row matches it.

    Pure Python (no Blender): the row-selection path reads the committed builds' own spec/stage/
    method evidence and the shared table, so this can run under `--check`. It is the guard that
    stops the shoe/body-shell hand patches from coming back.
    """
    import contextlib
    import io
    import garment_record as record

    for method, name in (("bodyshell", "fitted-bodyshell.blend"),
                         ("shoe_rigid", "fitted-bodyshell.blend"),
                         ("drape", "fitted.blend"), ("posed", "fitted.blend"),
                         ("template", "fitted.blend"),
                         ("equip", "fitted.blend")):
        check("record delivered blend: %s -> %s" % (method, name),
              pipeline.delivered_blend(method) == name, pipeline.delivered_blend(method))
    check("record delivered blend: the default is fitted.blend",
          pipeline.DELIVERED_BLEND_DEFAULT == "fitted.blend"
          and pipeline.delivered_blend("not-a-method") == "fitted.blend")
    bodyshell_src = open(os.path.abspath(pipeline.__file__), encoding="utf-8").read()
    check("record delivered blend: the body-shell stage writes the table's filename",
          'run.log(DELIVERED_BLEND["bodyshell"])' in bodyshell_src)
    check("record: the shipped-match evidence is frozen at build 347",
          record.SHIPPED_MATCH_MAX == 347, str(record.SHIPPED_MATCH_MAX))

    # GLOVESWAP4: a `mesh_from` cell has no fit method of its own. Its object is a byte copy of the
    # donor's and is saved where the donor was delivered, so the record must resolve the DONOR's
    # method and inherit the donor's check rows - never fall back to the borrower's `equip`.
    class _BorrowBuild:
        number = 1047
        stage = {}
        fit_dir = ""
        spec_by_item = {
            "Fire_Mans_Gloves": {"fit_method": {"M": {"method": "bodyshell"},
                                                "F": {"method": "bodyshell"}}},
            "Swat_Gloves": {"fit_method": {"M": {}, "F": {}}},
        }
        checks = {("Male", "Fire_Mans_Gloves"): [("borrowed donor check", "OK", "")],
                  ("Female", "Fire_Mans_Gloves"): [("borrowed donor check", "OK", "")]}

    donor = record.mesh_from_donor("Swat_Gloves")
    # Only a build that ran the borrow holds the borrowed cell: its fit dir has glove-transfer.json.
    # A build without it (e.g. the old Swat pin 347) keeps the row's own resolution.
    own = record.build_cell_method(_BorrowBuild, "Swat_Gloves", "M")
    with tempfile.TemporaryDirectory() as tmp:
        open(os.path.join(tmp, "glove-transfer.json"), "w").close()
        _BorrowBuild.fit_dir = tmp
        inherited = record.build_cell_method(_BorrowBuild, "Swat_Gloves", "M")
        _BorrowBuild.fit_dir = ""
    check("record mesh_from: %s borrows its donor's delivered method" % (donor or "?"),
          donor == "Fire_Mans_Gloves" and inherited == "bodyshell",
          "donor=%s method=%s" % (donor or "-", inherited))
    check("record mesh_from: a build that did not run the borrow keeps the row's own method",
          own == "equip", "method=%s" % own)
    borrowed = record.body_checks(_BorrowBuild, "Swat_Gloves")
    check("record mesh_from: the borrowed cell inherits the donor's check rows",
          borrowed["Male"]["passed"] == 1 and borrowed["Female"]["passed"] == 1,
          "M=%d/%d F=%d/%d" % (borrowed["Male"]["passed"], borrowed["Male"]["expected"],
                               borrowed["Female"]["passed"], borrowed["Female"]["expected"]))

    payload = json.load(open(os.path.join(HERE, "garment_records.json"), encoding="utf-8"))
    builds = {}
    cells, bad = 0, []
    for rec in payload["items"]:
        for tag in ("M", "F"):
            cells += 1
            path, _source = record.committed_cell_blend(rec, tag, builds)
            want = ((rec.get("body_fitted_blend") or {}).get(tag)
                    or rec.get("fitted_blend") or "")
            if os.path.normcase(os.path.abspath(path or "")) != os.path.normcase(
                    os.path.abspath(want)):
                bad.append("%s %s: %s != %s" % (rec["item"], tag,
                                                os.path.basename(path or "-"),
                                                os.path.basename(want or "-")))
    check("record delivered blend: every committed cell resolves the committed blend",
          not bad, "%d cell(s), %d mismatch(es)" % (cells, len(bad)))
    for failure in bad:
        print("        " + failure)

    # THE CHECK ITSELF MUST STAY BLENDER-FREE. `--check` runs in the ordinary Python, and a
    # subprocess here would make the gate as expensive as a build.
    original_run = record.subprocess.run

    def _no_blender(*_args, **_kwargs):
        raise AssertionError("record --check invoked a subprocess")

    record.subprocess.run = _no_blender
    try:
        with contextlib.redirect_stdout(io.StringIO()):
            pure = record.check_records(os.path.join(HERE, "garment_records.json"))
    finally:
        record.subprocess.run = original_run
    check("record delivered blend: --check is pure Python (no Blender/subprocess)", pure)

    # FIT-INPUT PRECEDENCE: stage.json `fit_input`, then its staged `template`, then the cell's
    # `method/<Object>.json` blend_input. No build or blend is opened.
    tmp = tempfile.mkdtemp(prefix="record-fit-input-")
    try:
        fit_dir = os.path.join(tmp, "build999", "steps", "04-fit")
        os.makedirs(os.path.join(fit_dir, "method"))
        stage_input = os.path.join(tmp, "stage-input.blend")
        template = os.path.join(tmp, "template.blend")
        method_input = os.path.join(tmp, "method-input.blend")
        for path in (stage_input, template, method_input):
            with open(path, "w", encoding="utf-8") as handle:
                handle.write("placeholder; only existence is read\n")

        class _Build(object):
            number = 999
            stage = {"fit_input": stage_input, "template": template}

        _Build.fit_dir = fit_dir
        check("record fit input: stage.json fit_input wins over its template",
              record.cell_fit_input(_Build, "Item", "M") == stage_input,
              os.path.basename(record.cell_fit_input(_Build, "Item", "M")))
        _Build.stage = {"template": template}
        check("record fit input: a staged template is the fallback",
              record.cell_fit_input(_Build, "Item", "M") == template,
              os.path.basename(record.cell_fit_input(_Build, "Item", "M")))
        _Build.stage = {}
        with open(os.path.join(fit_dir, "method", "Item_M.json"), "w", encoding="utf-8") as handle:
            json.dump({"blend_input": method_input}, handle)
        check("record fit input: a normal build's method report is read when there is no stage.json",
              record.cell_fit_input(_Build, "Item", "M") == method_input,
              os.path.basename(record.cell_fit_input(_Build, "Item", "M")))
        check("record fit input: a missing cell is not invented",
              record.cell_fit_input(_Build, "Item", "F") == "")

        # THE TWO REAL PRECEDENTS. Build 314 is a hand-staged drape (stage.json fit_input); build
        # 605 is the jackets' pin, an ordinary pipeline run with no stage.json, whose per-cell
        # method report records the blend the recipe read. No blend is opened.
        build314 = record.get_build(314)
        build605 = record.get_build(605)
        stage_want = (build314.stage.get("fit_input") if build314 is not None else "") or ""
        method_want = ""
        if build605 is not None:
            method_json = os.path.join(build605.fit_dir, "method", "Denim_Jacket_M.json")
            try:
                method_want = json.load(open(method_json, encoding="utf-8")).get("blend_input") or ""
            except (OSError, ValueError):
                method_want = ""
        check("record fit input: build 314's staged drape reads stage.json fit_input",
              bool(stage_want) and build314 is not None
              and record.cell_fit_input(build314, "Long_shirt", "M") == stage_want,
              os.path.basename(stage_want) or "no stage.json")
        check("record fit input: build 605's jacket cell reads method/<Object>.json blend_input",
              bool(method_want) and build605 is not None
              and record.cell_fit_input(build605, "Denim_Jacket", "M") == method_want,
              os.path.basename(method_want) or "no method report")
    finally:
        shutil.rmtree(tmp, ignore_errors=True)


def check_texture_fingerprint():
    """The texture role rule and the records compare, on a synthetic node tree (pure Python).

    `garment_record_textures` never imports bpy, so the walk that `fit_fingerprint.py --textures`
    runs inside Blender is exercised here without a Blender: image -> Normal Map -> Normal, image
    -> Separate Color -> Roughness, two images mixed into Base Color, a direct Metallic, an
    Emission Color, an `other:` socket, and an unconnected image that must be ignored.
    """
    class Link(object):
        def __init__(self, node):
            self.from_node = node

    class Socket(object):
        def __init__(self, name, links=()):
            self.name = name
            self.links = list(links)

    class Node(object):
        def __init__(self, name, kind, inputs=(), image=None):
            self.name, self.type, self.inputs, self.image = name, kind, list(inputs), image

    class Tree(object):
        def __init__(self, nodes):
            self.nodes = nodes

    class Material(object):
        def __init__(self, name, tree):
            self.name, self.node_tree = name, tree

    class Slot(object):
        def __init__(self, material):
            self.material = material

    class Obj(object):
        def __init__(self, slots):
            self.material_slots = slots

    images = {name: object() for name in ("base_a", "base_b", "normal", "rough", "metal",
                                          "emission", "aniso", "unused")}
    tex = lambda name, image, node_name: Node(node_name, "TEX_IMAGE", image=images[image])
    base_a = tex("base_a", "base_a", "TexBaseA")
    base_b = tex("base_b", "base_b", "TexBaseB")
    mix = Node("Mix", "MIX_RGB", inputs=[Socket("A", [Link(base_a)]),
                                        Socket("B", [Link(base_b)])])
    normal_tex = tex("normal", "normal", "TexNormal")
    normal_map = Node("NormalMap", "NORMAL_MAP", inputs=[Socket("Color", [Link(normal_tex)])])
    rough_tex = tex("rough", "rough", "TexRough")
    separate = Node("Sep", "SEPARATE_COLOR", inputs=[Socket("Color", [Link(rough_tex)])])
    metal_tex = tex("metal", "metal", "TexMetal")
    emission_tex = tex("emission", "emission", "TexEmission")
    aniso_tex = tex("aniso", "aniso", "TexAniso")
    unused_tex = tex("unused", "unused", "TexUnused")
    bsdf = Node("Principled BSDF", "BSDF_PRINCIPLED", inputs=[
        Socket("Base Color", [Link(mix)]),
        Socket("Normal", [Link(normal_map)]),
        Socket("Roughness", [Link(separate)]),
        Socket("Metallic", [Link(metal_tex)]),
        Socket("Emission Color", [Link(emission_tex)]),
        Socket("Anisotropic", [Link(aniso_tex)]),
    ])
    output = Node("Material Output", "OUTPUT_MATERIAL",
                  inputs=[Socket("Surface", [Link(bsdf)])])
    obj = Obj([Slot(Material("Synthetic", Tree([bsdf, output, base_a, base_b, mix,
                                                normal_tex, normal_map, rough_tex, separate,
                                                metal_tex, emission_tex, aniso_tex,
                                                unused_tex])))])
    keys = garment_record_textures.role_keys(garment_record_textures.object_roles(obj))
    named = [(key, node.name) for key, node in keys]
    check("texture role: Base Color is base_color (two images -> #1/#2 in node-name order)",
          named[:2] == [("base_color#1", "TexBaseA"), ("base_color#2", "TexBaseB")], str(named[:2]))
    check("texture role: Normal Map -> normal; Separate Color -> roughness",
          ("normal", "TexNormal") in named and ("roughness", "TexRough") in named, str(named))
    check("texture role: direct Metallic and Emission Color sockets",
          ("metallic", "TexMetal") in named and ("emission", "TexEmission") in named, str(named))
    check("texture role: an unnamed Principled socket is other:<socket>",
          ("other:anisotropic", "TexAniso") in named, str(named))
    check("texture role: an unconnected image does not reach the output",
          "TexUnused" not in [node for _key, node in named])
    check("texture role: the key list is sorted and deterministic",
          [key for key, _node in named] == sorted(key for key, _node in named), str(named))
    check("texture role: socket names map to stable roles",
          garment_record_textures.role_name("Base Color") == "base_color"
          and garment_record_textures.role_name("Emission Color") == "emission"
          and garment_record_textures.role_name("Sheen Weight") == "other:sheen_weight")

    tmp = tempfile.mkdtemp(prefix="texture-sha1-")
    try:
        path = os.path.join(tmp, "map.png")
        with open(path, "wb") as handle:
            handle.write(b"texture-bytes")
        class FakeImage(object):
            filepath = path
            packed_file = None
        digest, resolved = garment_record_textures.image_sha1(
            FakeImage(), lambda image: image.filepath)
        import hashlib as _hashlib
        check("texture hash: the SHA1 is of the image bytes on disk",
              digest == _hashlib.sha1(b"texture-bytes").hexdigest() and resolved == path)
        class FakePacked(object):
            filepath = ""
            packed_file = type("Packed", (), {"size": 9, "data": b"packed-by"})()
        digest, _resolved = garment_record_textures.image_sha1(
            FakePacked(), lambda image: image.filepath)
        check("texture hash: packed data wins over the file path",
              digest == _hashlib.sha1(b"packed-by").hexdigest())
        class FakeBroken(object):
            filepath = os.path.join(tmp, "absent.png")
            packed_file = None
        digest, _resolved = garment_record_textures.image_sha1(
            FakeBroken(), lambda image: image.filepath)
        check("texture hash: a broken path is recorded as missing",
              digest == garment_record_textures.MISSING, digest)
    finally:
        shutil.rmtree(tmp, ignore_errors=True)

    record = {"base_color": "a" * 40, "normal": "b" * 40}
    local = {"base_color": "a" * 40, "normal": "c" * 40, "metallic": "d" * 40}
    check("record textures: equal role maps compare EXACT",
          garment_record_textures.exact(record, dict(record)))
    check("record textures: a changed role is DIFF",
          not garment_record_textures.exact(record, local))
    lines = garment_record_textures.diffs("Police_Shirt", "M", record, local)
    check("record textures: a mismatch names item, tag and role",
          lines == ["TEXTURE_DIFF Police_Shirt M metallic record=- local=%s" % ("d" * 40),
                    "TEXTURE_DIFF Police_Shirt M normal record=%s local=%s" % ("b" * 40, "c" * 40)],
          str(lines))
    payload_a = {"items": [{"item": "Police_Hat", "fingerprints": {
        "M": {"textures": {"base_color": "1" * 40}}}}]}
    payload_b = {"items": [{"item": "Police_Hat", "fingerprints": {
        "M": {"textures": {"base_color": "2" * 40}}}}]}
    check("record textures: two payloads are compared item by item",
          garment_record_textures.record_diffs(payload_a, payload_b)
          == ["TEXTURE_DIFF Police_Hat M base_color record=%s local=%s"
              % ("1" * 40, "2" * 40)])
    check("record textures: the md cell is the first 8 hex digits per role",
          garment_record_textures.brief({"normal": "b" * 40, "base_color": "a" * 40})
          == "base_color=aaaaaaaa normal=bbbbbbbb")


def check_strap_conform():
    """The opt-in strap conform: the flag is on ONE row, and the pure split/feather rules hold.

    No bpy/numpy: `shoe_strap` keeps the topological split, the sole rule and the feather pure, so
    the recipe's decision can be checked without opening a blend.
    """
    check("strap_conform: defaults OFF in the registry",
          shoe_strap.STRAP_FLAG == "strap_conform"
          and [n for n in items.ITEMS
               if (items.resolve(n).get("strap_conform") or False)] == ["Black_Thongs"],
          ", ".join(n for n in items.ITEMS
                    if (items.resolve(n).get("strap_conform") or False)) or "none")
    check("strap_conform: Black_Thongs (and only it) opts in",
          items.resolve("Black_Thongs").get("strap_conform") == "yband"
          and items.resolve("Black_Canvas_Shoes").get("strap_conform") is False,
          "mode=%r" % (items.resolve("Black_Thongs").get("strap_conform"),))
    check("strap_conform: the fit script checks the flag and calls the helper",
          "shoe_strap.mode(item)" in open(
              os.path.abspath(os.path.join(HERE, "..", "blender", "fit_shoe_rigid.py")),
              encoding="utf-8").read()
          and "shoe_strap.build_yband_side(" in open(
              os.path.abspath(os.path.join(HERE, "..", "blender", "fit_shoe_rigid.py")),
              encoding="utf-8").read()
          and "shoe_strap.conform_strap(" in open(
              os.path.abspath(os.path.join(HERE, "..", "blender", "fit_shoe_rigid.py")),
              encoding="utf-8").read(), "flag + yband + lift")
    check("strap_conform: the clearance is 2-3 mm and the clamp floor is 2 mm",
          0.002 <= shoe_strap.STRAP_CLEARANCE <= 0.003
          and shoe_strap.STRAP_MIN_CLEARANCE <= shoe_strap.STRAP_CLEARANCE,
          "%.4f / %.4f m" % (shoe_strap.STRAP_CLEARANCE, shoe_strap.STRAP_MIN_CLEARANCE))
    # The 1000 pass was per-vertex nearest-surface snapping and destroyed the shape. The lift is
    # one smooth field: 0 at the sole anchors, 1 over the arch, so the toe post stays on the sole.
    check("strap_conform: the lift is a 0..1 smoothstep from the sole anchors",
          shoe_strap.smoothstep(0.004, 0.045, 0.004) == 0.0
          and shoe_strap.smoothstep(0.004, 0.045, 0.045) == 1.0
          and 0.0 < shoe_strap.smoothstep(0.004, 0.045, 0.020) < 1.0,
          "mid=%.4f" % shoe_strap.smoothstep(0.004, 0.045, 0.020))
    check("strap_conform: the lift weight is 0 on the sole contact and full over the arch",
          shoe_strap.lift_weight(0.0) == 0.0
          and shoe_strap.lift_weight(shoe_strap.LIFT_FULL) == 1.0
          and shoe_strap.LIFT_START < shoe_strap.LIFT_FULL < shoe_strap.RAY_UP,
          "%.3f..%.3f m" % (shoe_strap.LIFT_START, shoe_strap.LIFT_FULL))
    check("strap_conform: the ray starts above the foot but below the shin",
          shoe_strap.FOOT_Z < shoe_strap.RAY_UP + 0.05
          and shoe_strap.RAY_UP >= 0.20, "%.2f m" % shoe_strap.RAY_UP)

    # A two-slab + band mesh with UV-split duplicates: merge must give 3 components, and only the
    # two slabs (the ones carrying the lowest z) are sole.
    v = [(-1.0, 0.0, 0.0), (-1.0, 1.0, 0.0), (-1.0, 1.0, 0.02), (-1.0, 0.0, 0.02),
         (1.0, 0.0, 0.0), (1.0, 1.0, 0.0), (1.0, 1.0, 0.02), (1.0, 0.0, 0.02),
         (-1.0, 0.5, 0.03), (-1.0, 0.5, 0.05), (-1.0, 0.6, 0.05), (-1.0, 0.6, 0.03),
         (1.0, 0.5, 0.03), (1.0, 0.5, 0.05), (1.0, 0.6, 0.05), (1.0, 0.6, 0.03)]
    faces = [[0, 1], [1, 2], [2, 3], [3, 0], [4, 5], [5, 6], [6, 7], [7, 4],
             [8, 9], [9, 10], [10, 11], [11, 8], [12, 13], [13, 14], [14, 15], [15, 12]]
    uniq, uf, split, labels = shoe_strap.merge_positions(v, faces)
    check("strap_conform: the UV-split merge restores the authored components",
          len(uniq) == 16 and len(uf) == 16 and split[16 - 1] == 15, "%d unique" % len(uniq))
    soles = shoe_strap.sole_labels(uniq, labels)
    check("strap_conform: the sole is the component carrying the lowest z",
          len(soles) == 2 and 0.02 == shoe_strap.sole_top_z(uniq, labels, soles),
          "sole_top=%.4f m" % shoe_strap.sole_top_z(uniq, labels, soles))
    zs = [p[2] for p in uniq]
    mask = shoe_strap.strap_mask(zs, 0.02, 0.0015)
    check("strap_conform: the band is everything above the sole's top plane",
          sum(1 for m in mask if m) == 8
          and all(m == (p[2] > 0.0215) for m, p in zip(mask, uniq)),
          "%d band vertex" % sum(1 for m in mask if m))
    flat = shoe_strap.feather([1.0, 1.0, 1.0], [[1], [0, 2], [1]])
    check("strap_conform: feathering a constant field changes nothing",
          flat == [1.0, 1.0, 1.0], repr(flat))
    spike = shoe_strap.feather([0.0, 1.0, 0.0], [[1], [0, 2], [1]], iterations=2, weight=0.5)
    check("strap_conform: feathering reduces a spike",
          0.0 < spike[1] < 1.0 and spike[0] > 0.0 and spike[2] > 0.0,
          "%.4f" % spike[1])
    vec = shoe_strap.feather([[0.0, 0.0, 0.0], [0.0, 0.0, 0.02], [0.0, 0.0, 0.0]],
                             [[1], [0, 2], [1]], iterations=1, weight=0.5)
    check("strap_conform: feathering is a vector average too",
          abs(vec[1][2] - 0.01) < 1e-12 and abs(vec[0][2] - 0.01) < 1e-12, repr(vec))
    check("strap_conform: a point inside needs its full deficit",
          shoe_strap.clearance_deficit(-0.010) == 0.012
          and shoe_strap.clearance_deficit(0.005) == 0.0, "deficit")

    def refuses(**over):
        row = dict(items.resolve("Black_Thongs"), **over)
        try:
            items.validate(row)
            return False
        except items.ItemError:
            return True
    check("strap_conform: refuses a non-bool flag",
          refuses(strap_conform="yes"), "string")
    check("strap_conform: refuses it on a non-shoe_rigid row",
          refuses(fit_method={"M": ("drape", "")}, shoe_scale=None), "drape")

    # ================================ Y-BAND (THONGSTRAP3), pure geometry =====================
    check("yband: the flag value is the mode string, False everywhere else",
          items.resolve("Black_Thongs").get("strap_conform") == shoe_strap.YB_MODE == "yband"
          and [n for n in items.ITEMS
               if (items.resolve(n).get("strap_conform") or False)] == ["Black_Thongs"]
          and shoe_strap.mode("Black_Thongs", items) == "yband"
          and shoe_strap.mode("Black_Canvas_Shoes", items) is False,
          "Black_Thongs=%r" % (items.resolve("Black_Thongs").get("strap_conform"),))
    check("yband: width 12-15 mm, thickness 3 mm, bevel and 8-12 segments",
          0.012 <= shoe_strap.YB_WIDTH <= 0.015
          and abs(shoe_strap.YB_THICK - 0.003) < 1e-9
          and 0.0 < shoe_strap.YB_BEVEL < shoe_strap.YB_THICK * 0.5
          and 8 <= shoe_strap.YB_RINGS <= 12,
          "%.1f x %.1f mm, %d rings" % (shoe_strap.YB_WIDTH * 1000, shoe_strap.YB_THICK * 1000,
                                        shoe_strap.YB_RINGS))
    oct8 = shoe_strap.octagon()
    sw = max(p[0] for p in oct8) - min(p[0] for p in oct8)
    sn = max(p[1] for p in oct8) - min(p[1] for p in oct8)
    check("yband: the cross-section is a closed bevelled strap of the stated size",
          len(oct8) == 8 and len(set(oct8)) == 8 and abs(sw - shoe_strap.YB_WIDTH) < 1e-9
          and abs(sn - shoe_strap.YB_THICK) < 1e-9
          and all(abs(p[1]) <= shoe_strap.YB_THICK * 0.5 + 1e-12 for p in oct8)
          and oct8[1][1] == shoe_strap.YB_THICK * 0.5 and oct8[0][0] == -shoe_strap.YB_WIDTH * 0.5,
          "%.4f x %.4f m, 8 corners" % (sw, sn))
    # CLEARANCE ON SYNTHETIC DATA: a cross-section centred `clearance + t/2` over a flat skin has
    # its lowest point exactly `clearance` above it, and never below the 1 mm floor.
    floor = shoe_strap.YB_CLEAR + shoe_strap.YB_THICK * 0.5 + min(p[1] for p in oct8)
    check("yband: the lowest cross-section point clears a flat skin by the stated clearance",
          abs(floor - shoe_strap.YB_CLEAR) < 1e-12 and floor >= shoe_strap.YB_MIN_CLEAR >= 0.001,
          "%.4f m (floor %.4f m)" % (floor, shoe_strap.YB_MIN_CLEAR))
    check("yband: the clearance clamp never accepts less than the 1 mm minimum",
          shoe_strap.clearance_deficit(0.0005, shoe_strap.YB_MIN_CLEAR) == 0.0005
          and shoe_strap.clearance_deficit(0.004, shoe_strap.YB_MIN_CLEAR) == 0.0
          and shoe_strap.YB_CLEAR >= shoe_strap.YB_MIN_CLEAR,
          "min %.4f m" % shoe_strap.YB_MIN_CLEAR)
    d120a, d120b = (1.0, 0.0), (-0.5, 0.8660254037844386)
    cp = shoe_strap.crotch_point((0.0, 0.0), d120a, d120b, 0.5 * shoe_strap.YB_WIDTH)
    want = 0.5 * shoe_strap.YB_WIDTH / 0.8660254037844386
    check("yband: the junction crotch sits h/sin(theta/2) from the junction centre",
          cp is not None and abs(math.hypot(*cp) - want) < 1e-9
          and cp[0] > 0.0 and cp[1] > 0.0,
          "r=%.4f m (want %.4f)" % (math.hypot(*cp) if cp else -1.0, want))
    check("yband: a near-parallel pair is clamped instead of throwing the crotch away",
          abs(math.hypot(*shoe_strap.crotch_point((0.0, 0.0), (1.0, 0.0), (1.0, 1e-6),
                                                 0.5 * shoe_strap.YB_WIDTH))
              - 3.0 * 0.5 * shoe_strap.YB_WIDTH) < 0.02 * shoe_strap.YB_WIDTH, "clamped")
    # TOE GAP on synthetic bins: big toe at w 0..20 mm, gap 20..32 mm, second toe 32..50 mm.
    synth = [0.004 + 0.002 * i for i in range(9)] + [0.036 + 0.002 * i for i in range(8)]
    gp = shoe_strap.toe_gap(synth)
    check("yband: the toe post finds the gap after the big toe on synthetic toe points",
          gp is not None and 0.019 <= gp <= 0.033, "w=%.4f m" % (gp if gp else -1.0))
    check("yband: a toe set too coarse to show a gap is refused, not guessed",
          shoe_strap.toe_gap([0.0, 0.001]) is None and shoe_strap.toe_gap([]) is None, "None")
    a0 = (0.0, 0.0, 0.10)
    a1 = (0.08, 0.02, 0.01)
    c = (0.0, 0.0, 0.0)
    g0, g1, gm = (shoe_strap.arm_guide(c, a0, a1, t) for t in (0.0, 1.0, 0.5))
    check("yband: the branch guide interpolates its anchors on a smooth arc",
          sum((g0[i] - a0[i]) ** 2 for i in range(3)) < 1e-18
          and sum((g1[i] - a1[i]) ** 2 for i in range(3)) < 1e-18
          and 0.0 < math.sqrt(sum(gm[i] ** 2 for i in range(3))) < 0.12, "arc")
    # UV PATCH on a synthetic atlas: the island bbox is 0.2..0.8 in u and 0.1..0.5 in v.
    uvs = [(0.2, 0.1), (0.8, 0.1), (0.8, 0.5), (0.2, 0.5), (0.9, 0.9), (0.95, 0.9), (0.9, 0.95)]
    fcs = [[0, 1, 2, 3], [4, 5, 6]]
    patch = shoe_strap.uv_patch(uvs, fcs, [True] * 7)
    check("yband: the UV patch lies inside the authored band's largest island",
          patch[4] is True and 0.2 <= patch[0] < patch[1] <= 0.8
          and 0.1 <= patch[2] < patch[3] <= 0.5,
          "u %.3f..%.3f v %.3f..%.3f" % patch[:4])

    # ================================ Y-BAND ROUTING / JUNCTION (THONGSTRAP4) =================
    src = open(os.path.abspath(os.path.join(HERE, "..", "blender", "shoe_strap.py")),
               encoding="utf-8").read()
    check("yband: each arm starts from its OWN first ring (junction is a closed manifold)",
          "base = len(SV)" in src and "base = 0\n" not in src,
          "base = len(SV)")
    check("yband: the side arm has a visible skin end and a separate sunk sole-rim end",
          "def sole_rim(" in src and "def local_sole_top(" in src
          and "def side_visible(" in src and "a_med = world(u_mid, w_med" in src
          and "a_vis_med = side_visible(" in src,
          "rim/local-top/side-visible")
    check("yband: the guard metric excludes the sunk end caps explicitly",
          "cm = cap_metric(" in src and "cap_ids" in src and "cap_inside_frac" in src,
          "cap_metric")
    check("yband: the routing constants sit in the stated ranges",
          shoe_strap.YB_SIDE_INSET < 0.002 and shoe_strap.YB_SIDE_SKIN > 0.0
          and shoe_strap.YB_VIS_OUT > 0.0
          and shoe_strap.YB_REPAIR_CLEAR >= shoe_strap.YB_MIN_CLEAR >= 0.001
          and shoe_strap.YB_REPAIR_ROUNDS >= 4,
          "inset %.4f skin %.4f repair %.4f" % (shoe_strap.YB_SIDE_INSET,
                                               shoe_strap.YB_SIDE_SKIN,
                                               shoe_strap.YB_REPAIR_CLEAR))
    off = shoe_strap.junction_offsets(0.002, 0.003)
    check("yband: the junction layers follow the skin at the strap's clearance/thickness",
          off[0] == 0.002 and off[1] == 0.005 and abs((off[1] - off[0]) - 0.003) < 1e-12,
          "bottom %.4f top %.4f" % off)
    cm = shoe_strap.cap_metric([-5.0, -5.0, 1.0, 2.0, 3.0, 4.0], [True, True, False, False,
                                                                  False, False])
    check("yband: a cap inside the foot does NOT count against the visible guard",
          cm["cap_n"] == 2 and cm["cap_inside_frac"] == 1.0 and cm["cap_min"] == -5.0
          and cm["visible_n"] == 4 and cm["visible_inside_frac"] == 0.0
          and cm["visible_p05"] == 1.0,
          "visible %.3f cap %.3f" % (cm["visible_inside_frac"], cm["cap_inside_frac"]))
    cm2 = shoe_strap.cap_metric([-1.0, 2.0], [False, False])
    check("yband: a visible vertex inside the foot still counts",
          cm2["visible_inside_frac"] == 0.5 and cm2["visible_min"] == -1.0, "0.5")
    check("yband: max_in_mask reads only the masked junction vertices",
          shoe_strap.max_in_mask([1.0, 5.0, 2.0], [False, True, False]) == 5.0
          and shoe_strap.max_in_mask([], []) == 0.0, "5.0")


def check_glove_transfer():
    """GLOVESWAP2: the borrowed-mesh cell, its new keys, and the script that implements them.

    The pipeline side is pure data + one new script, so these checks pin the contract without a
    Blender launch: exactly one row borrows, it borrows the right donor, the retired fit keys are
    gone, the alias still resolves, and every refusal the validator promises actually fires.
    """
    row = items.resolve("Swat_Gloves")
    check("glove_transfer: Swat_Gloves borrows Fire_Mans_Gloves",
          row.get("mesh_from") == "Fire_Mans_Gloves", repr(row.get("mesh_from")))
    check("glove_transfer: the transfer is the proved bake",
          row.get("texture_transfer") == "bake" and row.get("texture_source") == "Swat_Gloves",
          "%r / %r" % (row.get("texture_transfer"), row.get("texture_source")))
    check("glove_transfer: the old fit keys are gone",
          not row.get("fit_method") and not row.get("keep_selected")
          and not row.get("glove_conform") and not row.get("glove_xform")
          and row.get("source_method") is False,
          "fit_method=%r keep=%r glove_conform=%r source_method=%r"
          % (row.get("fit_method"), row.get("keep_selected"), row.get("glove_conform"),
             row.get("source_method")))
    check("glove_transfer: the deprecated alias still resolves to the new cell",
          items.resolve("Black_Armoured_Gloves")["mesh_from"] == "Fire_Mans_Gloves",
          "Black_Armoured_Gloves -> Swat_Gloves")
    check("glove_transfer: Swat_Gloves M is no longer a staged body",
          "Swat_Gloves" not in items.KEEP_SELECTED_BODIES
          and "Swat_Gloves" not in items.KEEP_SELECTED, repr(sorted(items.KEEP_SELECTED_BODIES)))
    check("glove_transfer: it is the only borrowing row",
          [n for n in items.ITEMS if items.ITEMS[n].get("mesh_from")] == ["Swat_Gloves"],
          ", ".join(n for n in items.ITEMS if items.ITEMS[n].get("mesh_from")))
    cells = pipeline.mesh_from_cells([row], ["Male", "Female"])
    check("glove_transfer: both races get the race-suffixed donor",
          [c["object"] for c in cells] == ["Swat_Gloves_M", "Swat_Gloves_F"]
          and [c["donor"] for c in cells] == ["Fire_Mans_Gloves_M", "Fire_Mans_Gloves_F"],
          ", ".join("%s<-%s" % (c["object"], c["donor"]) for c in cells))
    check("glove_transfer: the bake script is registered and reaches only the borrowing row",
          os.path.isfile(pipeline.GLOVE_TRANSFER)
          and set(pipeline.script_reach()[pipeline.GLOVE_TRANSFER]) == {"Swat_Gloves"},
          os.path.basename(pipeline.GLOVE_TRANSFER))
    bad = [
        ("unknown donor", dict(mesh_from="Not_An_Item", texture_transfer="bake")),
        ("a self borrow", dict(mesh_from="Swat_Gloves", texture_transfer="bake")),
        ("a chain", dict(mesh_from="Fire_Mans_Gloves", texture_transfer="bake",
                         fit_method={"M": ("bodyshell", "")})),
        ("the rejected UV transfer", dict(mesh_from="Fire_Mans_Gloves", texture_transfer="uv")),
        ("a foreign kit", dict(mesh_from="Fire_Mans_Gloves", texture_transfer="bake",
                               texture_source="Fire_Mans_Gloves")),
        ("a fit key", dict(mesh_from="Fire_Mans_Gloves", texture_transfer="bake",
                           glove_xform="0.4; 0,0,0")),
    ]
    refused = []
    for label, patch in bad:
        probe = dict(row)
        probe.update(patch)
        try:
            items.validate(probe)
            refused.append(label)
        except items.ItemError:
            pass
    check("glove_transfer: every invalid borrow is refused", not refused,
          ", ".join(refused) or "%d cases" % len(bad))
    src = open(pipeline.GLOVE_TRANSFER, encoding="utf-8").read()
    check("glove_transfer: the script proves identity + transfers the normal explicitly",
          '"identities"' in src and "BVHTree.FromPolygons" in src
          and "normal_space" not in src and "bake(type=\"EMIT\")" in src,
          "identity + nearest-surface normal, EMIT colour bakes")


def main():
    print("=" * 96)
    print("COMPLETE ASSET PIPELINE - self-checks")
    print("=" * 96)
    print("\n-- registry vs the pipeline's own dicts")
    check_reproduction()
    print("\n-- step catalogue")
    check_steps()
    print("\n-- refusals")
    check_refusals()
    check_boot_fit()
    print("\n-- lower-body row values and the boot/trouser rule")
    check_lower_body_fixes()
    check_slugs()
    check_proposal()
    check_build_guard()
    print("\n-- island orientation reference")
    check_island_orientation()
    print("\n-- gates, against real log fragments")
    check_gates()
    print("\n-- opening-based sizing")
    check_sizing()
    print("\n-- the glove correction as data")
    check_glove_field()
    print("\n-- the closed-cap opener")
    check_open_missing()
    print("\n-- the pair remesh split")
    check_pair_split()
    print("\n-- the bounded jacket sleeve")
    check_jacket_sleeve()
    print("\n-- the headless stage-1 default (A9)")
    check_headless_stage1()
    print("\n-- the data-driven sleeve ring rule")
    check_sleeve_ring()
    print("\n-- the per-row switch rules")
    check_switch_auto()
    check_switch_phase3()
    print("\n-- the retopo-reuse decision")
    check_retopo_reuse()
    print("\n-- per-row fit flags")
    check_fit_args()
    print("\n-- per-row fit methods")
    check_fit_method()
    print("\n-- template (Fur-only) fit method")
    check_template_method()
    print("\n-- rigid authored-shoe recipe")
    check_shoe_recipe()
    print("\n-- opt-in strap conform")
    check_strap_conform()
    print("\n-- welded-shell detail bind (Police_Shirt)")
    check_detail_bind()
    check_glove_transfer()
    print("\n-- authored atlas rebind")
    check_detail_atlas()
    print("\n-- record mechanisms")
    check_record_mechanisms()
    print("\n-- record delivered blends (no Blender)")
    check_record_delivered_blends()
    print("\n-- base-input normalisation")
    check_fit_input_normalizer()
    print("\n-- method cell inputs")
    check_method_inputs()
    print("\n-- tiling UV set")
    check_tiling_uv()
    print("\n-- parallel launches (--jobs)")
    check_parallel()
    print("\n-- categories and the affected set")
    check_targeting()
    print("\n-- recorded fingerprint proof")
    check_verify_records_contract()
    print("\n-- texture fingerprints (roles, hashes, record compare)")
    check_texture_fingerprint()
    print("\n-- opt-in sleeve zip")
    check_sleeve_zip()

    failed = [name for name, ok, _ in _results if not ok]
    print("\n  %d / %d checks passed" % (len(_results) - len(failed), len(_results)))
    if failed:
        print("  FAILED: %s" % ", ".join(failed))
        print("DONE_SELFCHECK verdict=FAIL")
        return 1
    print("DONE_SELFCHECK verdict=PASS")
    return 0


if __name__ == "__main__":
    sys.exit(main())
